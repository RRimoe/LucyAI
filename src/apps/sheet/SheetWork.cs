using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace LucyAI.Apps.Sheet
{
    // What Lucy can do to a table, in one step each: the code finds the cells, computes and answers with the
    // result alone. The buttons of the window call the same methods. Problems are SheetRefusal.
    internal sealed class SheetWork
    {
        internal SheetBook Book;
        internal int Row = 1, Col = 1;     // the selected cell
        internal object Data;              // the last result, for an external assistant

        internal SheetWork(SheetBook book) { Book = book; }

        internal SheetTable Table()
        {
            var table = SheetTable.Find(Book, Row, Col);
            if (table == null) throw new SheetRefusal(Lang.T("Il foglio è vuoto.", "The sheet is empty."));
            return table;
        }

        internal static readonly string[] Operations = { "sum", "average", "min", "max", "count" };

        private static string Called(string operation)
        {
            switch (operation)
            {
                case "average": return Lang.T("Media", "Average");
                case "min": return Lang.T("Minimo", "Minimum");
                case "max": return Lang.T("Massimo", "Maximum");
                case "count": return Lang.T("Conteggio", "Count");
                default: return Lang.T("Totale", "Total");
            }
        }

        private static string Function(string operation) { return operation == "average" ? "AVERAGE" : operation == "min" ? "MIN" : operation == "max" ? "MAX" : operation == "count" ? "COUNTA" : "SUM"; }

        private static string Rows(int count) { return count == 1 ? Lang.T("1 riga", "1 row") : count + Lang.T(" righe", " rows"); }

        // --- making ----------------------------------------------------------------------------------

        // A new book with these rows, the first one being the headings.
        internal static SheetBook Create(IList<List<object>> rows, string title)
        {
            var book = SheetBook.New();
            string name = Regex.Replace(SheetBook.Clean(title), @"[\[\]:*?/\\'\n\t]", " ").Trim();
            if (name.Length > 31) name = name.Substring(0, 31).Trim();
            if (SheetBook.BadName(name) == null) book.Page.Name = name;
            book.Do(() =>
            {
                for (int r = 0; r < rows.Count; r++)
                    for (int c = 0; c < rows[r].Count; c++) book.Set(r + 1, c + 1, r == 0 ? Heading(Convert.ToString(rows[r][c], CultureInfo.InvariantCulture)) : Made(book, rows[r][c]));
            });
            SheetFile.Fit(book, book.Page);
            return book;
        }

        private static readonly SheetStyle HeadingStyle = SheetStyle.Plain.With(s => { s.Bold = true; s.Fill = 0xD9F5EF; s.Refilled = true; });

        internal static SheetCell Heading(string text) { return new SheetCell(SheetBook.Clean(text).Trim(), null, HeadingStyle); }

        // A value from a model or a list: numbers and dates are recognised, a formula only if it can be read.
        private static SheetCell Made(SheetBook book, object value, SheetStyle style = null)
        {
            style = style ?? SheetStyle.Plain;
            if (value == null) return new SheetCell(null, null, style);
            if (value is double || value is bool) return new SheetCell(value, null, style);
            string text = Convert.ToString(value, CultureInfo.InvariantCulture).Trim();
            try { return book.Read(text, style); }
            catch (SheetSyntaxException) { return new SheetCell(SheetBook.Clean(text), null, style); }
        }

        // --- rows and columns ------------------------------------------------------------------------

        internal string AddRow(IList<object> values)
        {
            var table = SheetTable.Find(Book, Row, Col);
            int count = values == null ? 0 : values.Count;
            if (table == null)
            {
                if (count == 0) { Row = Col = 1; return Lang.T("Il foglio è vuoto: scrivi pure nella prima riga.", "The sheet is empty: just write in the first row."); }
                Book.Do(() => { for (int i = 0; i < count; i++) Book.Set(1, 1 + i, Made(Book, values[i])); });
                Row = Col = 1;
                return Lang.T("Ho scritto la prima riga.", "I wrote the first row.");
            }
            // Formula columns fill themselves: their values are not asked for.
            var free = table.Columns.Where(c => !Computed(table, c)).ToList();
            var into = count > free.Count ? table.Columns.ToList() : free;
            if (count > into.Count) throw new SheetRefusal(Lang.T("Sono ", "There are ") + count + Lang.T(" valori per ", " values for ") + into.Count + Lang.T(" colonne: ", " columns: ") + String.Join(", ", into.Take(10).Select(table.Name)) + ".");
            int row = table.Last + 1, model = table.Last;
            Book.Do(() =>
            {
                if (table.Count > 0 && table.Blank(table.Last)) { row = table.Last; model = row - 1; } // one is already waiting
                else if (table.Total > 0) { Book.Insert(true, table.Total, 1); Stretch(table, row); }
                while (model >= table.First && table.Blank(model)) model--;
                foreach (int c in table.Columns)
                {
                    var above = model >= table.First ? Book.Page.At(model, c) : null;
                    int index = into.IndexOf(c);
                    SheetCell cell = null;
                    if (index >= 0 && index < count) cell = Made(Book, values[index], above == null ? null : above.Style);
                    else if (count > 0 && above != null && above.Formula != null) cell = SheetBook.Moved(above, row - model, 0);
                    else if (above != null && above.Style != SheetStyle.Plain) cell = new SheetCell(null, null, above.Style);
                    if (cell != null) Book.Set(row, c, cell);
                }
            });
            Row = row;
            Col = table.Left;
            if (count == 0) return Lang.T("La riga ", "Row ") + row + Lang.T(" è pronta: scrivila o dettamela.", " is ready: type it or tell me what goes in.");
            return Lang.T("Ho aggiunto la riga ", "I added row ") + row + ": " + String.Join(", ", into.Take(Math.Min(count, 6)).Select(c => Book.Show(Book.Page, row, c)).Where(t => t.Length > 0)) + ".";
        }

        private bool Computed(SheetTable table, int col)
        {
            for (int r = table.Last; r >= table.First; r--) { var cell = table.Page.At(r, col); if (cell != null && !cell.Empty) return cell.Computed; }
            return false;
        }

        // The totals under the table take in the row just added above them.
        private void Stretch(SheetTable table, int row)
        {
            for (int c = table.Left; c <= table.Right; c++)
            {
                var cell = Book.Page.At(table.Total + 1, c);
                if (cell == null || cell.Formula == null) continue;
                var formula = cell.Formula.Map(r =>
                {
                    if (!r.Block || r.Sheet != null || r.Columns || r.Bottom != row - 1) return r;
                    var to = r.Copy(); to.Bottom = row; return to;
                });
                if (formula != cell.Formula) Book.Set(table.Total + 1, c, new SheetCell(null, formula, cell.Style));
            }
        }

        // The row the user means: a number of the sheet, "last", or words found in it.
        private int Which(SheetTable table, string row)
        {
            int number;
            string plain = Intent.Normalize(row);
            if (Int32.TryParse(plain, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number >= 1)
            {
                if (Book.Page.Used == null || number > Book.Page.Used.Bottom) throw new SheetRefusal(Lang.T("La riga ", "Row ") + number + Lang.T(" è vuota.", " is empty."));
                return number;
            }
            if (Regex.IsMatch(plain, @"^(?:l )?(?:ultima|last)(?: riga| row)?$") && table.Count > 0) return table.Last;
            if (plain.Length == 0) return Row;
            var found = Enumerable.Range(table.First, table.Count).Where(r => table.Columns.Any(c => Intent.Normalize(Book.Show(Book.Page, r, c)) == plain)).ToList();
            if (found.Count == 0) found = Enumerable.Range(table.First, table.Count).Where(r => table.Columns.Any(c => (" " + Intent.Normalize(Book.Show(Book.Page, r, c)) + " ").Contains(" " + plain + " "))).ToList();
            if (found.Count == 1) return found[0];
            throw new SheetRefusal(found.Count == 0 ? Lang.T("Non trovo una riga con «", "I can’t find a row with “") + row + Lang.T("».", "”.")
                                                    : "«" + row + "»" + Lang.T(" è in più righe (", " is in several rows (") + String.Join(", ", found.Take(6)) + (found.Count > 6 ? "…" : "") + Lang.T("): dimmi il numero.", "): tell me the number."));
        }

        internal string DeleteRow(string which)
        {
            var table = Table();
            int row = Which(table, which);
            string what = String.Join(", ", table.Columns.Select(c => Book.Show(Book.Page, row, c)).Where(t => t.Length > 0).Take(3));
            Book.Delete(true, row, 1);
            Row = row;
            return Lang.T("Ho tolto la riga ", "I removed row ") + row + (what.Length > 0 ? " (" + what + ")" : "") + ".";
        }

        internal string InsertRow(int row)
        {
            if (row < 1) row = Row;
            Book.Insert(true, row, 1);
            Row = row;
            return Lang.T("Ho inserito una riga vuota alla posizione ", "I inserted an empty row at ") + row + ".";
        }

        internal string AddColumn(string name, string formula)
        {
            var table = SheetTable.Find(Book, Row, Col);
            name = SheetBook.Clean(name).Trim();
            if (table == null)
            {
                Book.Set(1, 1, Heading(name));
                Row = 2; Col = 1;
                return Lang.T("Ho creato la colonna «", "I made the column “") + name + Lang.T("».", "”.");
            }
            if (table.Header > 0 && name.Length > 0 && table.Columns.Any(c => Intent.Normalize(table.Name(c)) == Intent.Normalize(name)))
                throw new SheetRefusal(Lang.T("C’è già una colonna «", "There is already a column “") + name + Lang.T("».", "”."));
            int col = table.Right + 1, filled = 0;
            SheetNode node = String.IsNullOrWhiteSpace(formula) ? null : Expression(table, formula);
            Book.Do(() =>
            {
                if (table.Header > 0 || name.Length > 0 && table.First > 1)
                {
                    var beside = table.Header > 0 ? Book.Page.At(table.Header, table.Right) : null;
                    Book.Set(table.Header > 0 ? table.Header : table.First - 1, col, beside == null ? Heading(name) : new SheetCell(name, null, beside.Style));
                }
                if (node == null) return;
                SheetFormat format = SheetFunctions.Format(node, Book);
                // A price times a quantity is still a price.
                if (format == null) format = Money(node);
                var style = format == null ? SheetStyle.Plain : SheetStyle.Plain.With(s => s.Format = format);
                for (int r = table.First; r <= table.Last; r++)
                {
                    if (table.Blank(r)) continue;
                    int dr = r - table.First;
                    Book.Set(r, col, new SheetCell(null, node.Map(x => x.Moved(dr, 0)), style));
                    filled++;
                }
            });
            Row = table.First; Col = col;
            return Lang.T("Ho aggiunto la colonna «", "I added the column “") + (name.Length > 0 ? name : Sheets.Column(col)) + Lang.T("»", "”") + (node == null ? "." : Lang.T(" e l’ho calcolata su ", " and computed it on ") + Rows(filled) + ".");
        }

        private SheetFormat Money(SheetNode node)
        {
            SheetFormat found = null;
            node.Visit(n => { var at = n as SheetRef; var cell = at == null ? null : Book.Page.At(at.Top, at.Left); if (cell != null && cell.Style.Format.Symbol.Length > 0) found = cell.Style.Format; });
            return found;
        }

        // "prezzo per quantità", "prezzo * 1,22", "=B2*C2": the formula for the first row.
        private SheetNode Expression(SheetTable table, string text)
        {
            string formula = text.Trim().TrimStart('=');
            formula = Regex.Replace(formula, @"(?<=[\s\w])\s+(?:moltiplicat[oa] per|per|times|x|×)\s+", " * ", RegexOptions.IgnoreCase);
            formula = Regex.Replace(formula, @"\s+(?:divis[oa](?: per)?|divided by|÷)\s+", " / ", RegexOptions.IgnoreCase);
            formula = Regex.Replace(formula, @"\s+(?:più|piu|plus)\s+", " + ", RegexOptions.IgnoreCase);
            formula = Regex.Replace(formula, @"\s+(?:meno|minus)\s+", " - ", RegexOptions.IgnoreCase);
            var marks = new List<string>();
            foreach (int c in table.Columns.Where(c => table.Header > 0).OrderByDescending(c => table.Name(c).Length))
            {
                string at = "\u0001" + marks.Count + "\u0002";
                marks.Add(Sheets.Column(c) + table.First);
                formula = Regex.Replace(formula, @"(?<![\p{L}\p{N}\u0001])" + Regex.Escape(table.Name(c)) + @"(?![\p{L}\p{N}(])", at, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }
            // The rest word by word, for plurals and missing accents.
            formula = Regex.Replace(formula, @"[\p{L}][\p{L}\p{N} ]*[\p{L}\p{N}](?!\s*\()", m =>
            {
                int row, col;
                if (Sheets.ParseCell(m.Value, out row, out col)) return m.Value;
                col = table.Column(m.Value);
                return col == 0 ? m.Value : Sheets.Column(col) + table.First;
            });
            formula = Regex.Replace(formula, "\u0001(\\d+)\u0002", m => marks[Int32.Parse(m.Groups[1].Value)]);
            try { return SheetParser.Parse(formula, Book.Locale); }
            catch (SheetSyntaxException e) { throw new SheetRefusal(e.Message + Lang.T(" Le colonne sono: ", " The columns are: ") + String.Join(", ", table.Columns.Take(12).Select(table.Name)) + "."); }
        }

        internal string DeleteColumn(string name)
        {
            var table = Table();
            int col = table.Need(name);
            string called = table.Name(col);
            Book.Delete(false, col, 1);
            Col = Math.Max(1, col - 1);
            return Lang.T("Ho tolto la colonna «", "I removed the column “") + called + Lang.T("».", "”.");
        }

        internal string RenameColumn(string name, string to)
        {
            var table = Table();
            int col = table.Need(name);
            if (table.Header == 0) throw new SheetRefusal(Lang.T("Questa tabella non ha intestazioni.", "This table has no headings."));
            string called = table.Name(col);
            var old = Book.Page.At(table.Header, col);
            Book.Set(table.Header, col, new SheetCell(SheetBook.Clean(to).Trim(), null, old == null ? HeadingStyle : old.Style));
            return "«" + called + "»" + Lang.T(" ora si chiama «", " is now called “") + to.Trim() + Lang.T("».", "”.");
        }

        // cell: "B3", or a row (number or words) with a column name.
        internal string SetCell(string cell, string row, string column, object value)
        {
            int r, c;
            if (!String.IsNullOrWhiteSpace(cell))
            {
                if (!Sheets.ParseCell(cell, out r, out c)) throw new SheetRefusal(Lang.T("Dimmi la cella così: B3.", "Tell me the cell like this: B3."));
            }
            else if (!String.IsNullOrWhiteSpace(column))
            {
                var table = Table();
                c = table.Need(column);
                r = Which(table, row ?? "");
            }
            else { r = Row; c = Col; }
            string text = value is double ? SheetLocale.Exact((double)value).Replace('.', Book.Locale.Decimal) : Convert.ToString(value, CultureInfo.InvariantCulture);
            Book.Type(r, c, text);
            Row = r; Col = c;
            string shown = Book.Show(Book.Page, r, c);
            return Sheets.Column(c) + r + (shown.Length == 0 ? Lang.T(" ora è vuota.", " is now empty.") : Lang.T(" ora è ", " is now ") + shown + ".");
        }

        // --- totals, order, look ---------------------------------------------------------------------

        // A row under the table, with formulas that follow later changes. One operation at a time.
        internal string Total(string column, string operation)
        {
            operation = operation ?? "sum";
            var table = Table();
            if (table.Count == 0) throw new SheetRefusal(Lang.T("La tabella non ha ancora righe.", "The table has no rows yet."));
            var cols = new List<int>();
            if (!String.IsNullOrWhiteSpace(column))
            {
                int one = table.Need(column);
                if (operation != "count" && !Enumerable.Range(table.First, table.Count).Any(r => table.Value(r, one) is double))
                    throw new SheetRefusal(Lang.T("Nella colonna «", "In the column “") + table.Name(one) + Lang.T("» non ci sono numeri.", "” there are no numbers."));
                cols.Add(one);
            }
            else cols.AddRange(table.Columns.Where(table.Adds));
            if (cols.Count == 0) throw new SheetRefusal(Lang.T("Non trovo colonne di numeri da calcolare.", "I can’t find columns of numbers to work on."));
            int row = table.Total > 0 ? table.Total : table.Last + 1;
            Book.Do(() =>
            {
                foreach (int c in cols)
                {
                    var old = Book.Page.At(row, c);
                    SheetNode formula = new SheetCall(Function(operation), SheetFunctions.Find(Function(operation)),
                        new SheetNode[] { new SheetRef { Block = true, Top = table.First, Bottom = table.Last, Left = c, Right = c } });
                    var format = operation == "count" ? SheetFormat.General : table.Format(c);
                    if (operation == "average" && format.Kind == SheetKind.General) format = SheetFormat.Number(2);
                    Book.Set(row, c, new SheetCell(null, formula, (old == null ? SheetStyle.Plain : old.Style).With(s => { s.Bold = true; s.Format = format; })));
                }
                int label = table.Columns.FirstOrDefault(c => { var cell = Book.Page.At(row, c); return !cols.Contains(c) && (cell == null || cell.Empty || cell.Value is string); });
                if (label > 0) Book.Set(row, label, new SheetCell(Called(operation), null, SheetStyle.Plain.With(s => s.Bold = true)));
            });
            Row = row; Col = cols[0];
            Data = cols.ToDictionary(c => table.Name(c), c => Plain(table.Value(row, c)));
            return Called(operation) + ": " + String.Join(", ", cols.Take(6).Select(c => (cols.Count > 1 || table.Header > 0 ? table.Name(c) + " " : "") + Book.Show(Book.Page, row, c))) + ".";
        }

        internal string Sort(string column, bool descending)
        {
            var table = Table();
            int col = String.IsNullOrWhiteSpace(column) ? Math.Max(table.Left, Math.Min(table.Right, Col)) : table.Need(column);
            if (table.Count < 2) throw new SheetRefusal(Lang.T("Non ci sono abbastanza righe da ordinare.", "There aren’t enough rows to sort."));
            Book.Sort(table.Body, col, descending);
            bool words = Enumerable.Range(table.First, table.Count).Any(r => table.Value(r, col) is string);
            return Lang.T("Ho ordinato ", "I sorted ") + Rows(table.Count) + Lang.T(" per «", " by “") + table.Name(col) + Lang.T("»", "”") +
                   (words ? descending ? Lang.T(", dalla Z alla A.", ", Z to A.") : Lang.T(", dalla A alla Z.", ", A to Z.") : descending ? Lang.T(", dal più grande.", ", largest first.") : Lang.T(", dal più piccolo.", ", smallest first."));
        }

        internal static readonly string[] Looks = { "euro", "dollar", "number", "integer", "percent", "date", "text", "bold" };

        internal static Func<SheetStyle, SheetStyle> Look(string look)
        {
            if (look == "bold") return s => s.With(x => x.Bold = true);
            var format = look == "euro" ? SheetFormat.Money("€") : look == "dollar" ? SheetFormat.Money("$") : look == "integer" ? SheetFormat.Number(0) : look == "percent" ? SheetFormat.Percent(0) :
                         look == "date" ? SheetFormat.Date : look == "text" ? SheetFormat.Text : SheetFormat.Number(2);
            return s => s.With(x => x.Format = format);
        }

        internal string Format(string column, string look)
        {
            var table = Table();
            int col = String.IsNullOrWhiteSpace(column) ? Math.Max(table.Left, Math.Min(table.Right, Col)) : table.Need(column);
            Book.Restyle(new SheetArea(table.First, col, table.Total > 0 ? table.Total : Math.Max(table.First, table.Last), col), Look(look));
            return Lang.T("Ho cambiato l’aspetto della colonna «", "I changed the look of the column “") + table.Name(col) + Lang.T("».", "”.");
        }

        // --- questions, answered without showing the rows to a model ---------------------------------

        internal string Filter(string condition)
        {
            var table = Table();
            var test = SheetCondition.Read(table, condition);
            var keep = new HashSet<int>(Enumerable.Range(table.First, table.Count).Where(r => !table.Blank(r) && test.Test(table, r)));
            if (keep.Count == 0) throw new SheetRefusal(Lang.T("Nessuna riga con ", "No row with ") + test.Text + ".");
            Book.Hide(Enumerable.Range(table.First, table.Count), r => !keep.Contains(r));
            Row = keep.Min();
            Data = new List<object> { (double)keep.Count };
            return Lang.T("Mostro ", "Showing ") + Rows(keep.Count) + Lang.T(" su ", " of ") + table.Count + " (" + test.Text + "). " + Lang.T("Di’ «mostra tutto» per rivederle tutte.", "Say “show everything” to see them all.");
        }

        internal string ShowAll()
        {
            var hidden = Book.Page.RowMarks.Keys.Where(Book.Page.RowHidden).ToList();
            if (hidden.Count == 0) return Lang.T("Le righe si vedono già tutte.", "Every row is already showing.");
            Book.Hide(hidden, r => false);
            return Lang.T("Ora si vedono tutte le righe.", "Every row is showing again.");
        }

        private static double Compute(string operation, List<double> numbers, int filled)
        {
            if (operation == "count") return filled;
            if (numbers.Count == 0) return 0;
            double sum = (double)numbers.Sum(n => Math.Abs(n) < 1e15 ? (decimal)n : 0m) + numbers.Where(n => Math.Abs(n) >= 1e15).Sum();
            return operation == "average" ? sum / numbers.Count : operation == "min" ? numbers.Min() : operation == "max" ? numbers.Max() : sum;
        }

        private static object Plain(object value) { return value is SheetFault ? SheetLocale.Xlsx.Fault((SheetFault)value) : value; }

        // The column to compute on when nobody named it: the only one with numbers.
        private static int Numbers(SheetTable table, string column, string operation, int except)
        {
            if (!String.IsNullOrWhiteSpace(column)) return table.Need(column);
            if (operation == "count") return 0;
            var cols = table.Columns.Where(c => c != except && table.Adds(c)).ToList();
            if (cols.Count == 1) return cols[0];
            throw new SheetRefusal(cols.Count == 0 ? Lang.T("Non trovo una colonna di numeri.", "I can’t find a column of numbers.") : Lang.T("Quale colonna: ", "Which column: ") + String.Join(", ", cols.Take(8).Select(table.Name)) + "?");
        }

        private sealed class Group { internal string Name; internal readonly List<double> Numbers = new List<double>(); internal int Filled; internal int First; }

        // The rows gathered by the text shown in column "by" (0: one group), in order of appearance.
        private static List<Group> Gather(SheetTable table, int by, int col, SheetCondition test)
        {
            var groups = new Dictionary<string, Group>(StringComparer.CurrentCultureIgnoreCase);
            var order = new List<Group>();
            foreach (int r in table.Rows)
            {
                if (test != null && !test.Test(table, r)) continue;
                string name = by == 0 ? "" : table.Book.Show(table.Page, r, by).Trim();
                Group group;
                if (!groups.TryGetValue(name, out group)) { groups[name] = group = new Group { Name = name, First = r }; order.Add(group); }
                object value = col == 0 ? null : table.Value(r, col);
                if (value is SheetFault) throw new SheetRefusal(Lang.T("C’è un errore nella cella ", "There is an error in cell ") + Sheets.Column(col) + r + ".");
                if (value is double) group.Numbers.Add((double)value);
                if (col == 0 || value != null) group.Filled++;
            }
            return order;
        }

        internal string Calculate(string operation, string column, string by, string condition)
        {
            operation = operation ?? "sum";
            var table = Table();
            var test = String.IsNullOrWhiteSpace(condition) ? null : SheetCondition.Read(table, condition);
            int group = String.IsNullOrWhiteSpace(by) ? 0 : table.Need(by), col = Numbers(table, column, operation, group);
            var groups = Gather(table, group, col, test);
            var format = operation == "count" ? SheetFormat.General : table.Format(col);
            if (operation == "average" && format.Kind == SheetKind.General) format = SheetFormat.Number(2);
            string where = (test == null ? "" : ", " + test.Text) + (Enumerable.Range(table.First, table.Count).Any(Book.Page.RowHidden) ? Lang.T(", solo righe visibili", ", visible rows only") : "");
            string what = Called(operation) + (col > 0 ? " " + Lang.T("di «", "of “") + table.Name(col) + Lang.T("»", "”") : "") + where;
            if (groups.Count == 0 || operation != "count" && groups.All(g => g.Numbers.Count == 0)) throw new SheetRefusal(Lang.T("Non ci sono valori da calcolare", "There are no values to work on") + where + ".");
            if (group == 0)
            {
                double value = Compute(operation, groups[0].Numbers, groups[0].Filled);
                Data = new Dictionary<string, object> { { "value", value }, { "rows", (double)groups[0].Filled } };
                return what + ": " + format.Show(value, Book.Locale) + ".";
            }
            var results = groups.Where(g => operation == "count" || g.Numbers.Count > 0).Select(g => new KeyValuePair<string, double>(g.Name.Length == 0 ? Lang.T("(vuoto)", "(empty)") : g.Name, Compute(operation, g.Numbers, g.Filled)))
                                .OrderByDescending(p => p.Value).ToList();
            if (operation == "min") results.Reverse();
            Data = results.Take(100).Select(p => (object)new Dictionary<string, object> { { "group", p.Key }, { "value", p.Value } }).ToList();
            return what + Lang.T(" per «", " by “") + table.Name(group) + Lang.T("»: ", "”: ") + String.Join(", ", results.Take(6).Select(p => p.Key + " " + format.Show(p.Value, Book.Locale))) +
                   (results.Count > 6 ? Lang.T(" e altri ", " and ") + (results.Count - 6) + Lang.T("", " more") : "") + ".";
        }

        // The same, on a new sheet, with formulas that follow the table.
        internal string Summary(string operation, string column, string by)
        {
            operation = operation ?? "sum";
            var table = Table();
            int group = table.Need(by), col = Numbers(table, column, operation, group);
            var groups = Gather(table, group, col, null).Where(g => g.Name.Length > 0).ToList();
            if (groups.Count == 0) throw new SheetRefusal(Lang.T("Non ci sono righe da raggruppare.", "There are no rows to group."));
            if (groups.Count > 5000) throw new SheetRefusal(Lang.T("«", "“") + table.Name(group) + Lang.T("» ha troppi valori diversi per un riepilogo.", "” has too many different values for a summary."));
            string source = table.Page.Name, name = Lang.T("Riepilogo", "Summary");
            for (int i = 2; Book.Find(name) != null; i++) name = Lang.T("Riepilogo ", "Summary ") + i;
            var format = operation == "count" ? SheetFormat.General : table.Format(col);
            if (operation == "average" && format.Kind == SheetKind.General) format = SheetFormat.Number(2);
            // Whole columns are wrong here: the total under the table would be counted as well.
            Func<int, SheetRef> block = c => new SheetRef { Sheet = source, Block = true, Top = table.First, Bottom = table.Last, Left = c, Right = c, TopFixed = true, BottomFixed = true, LeftFixed = true, RightFixed = true };
            bool live = operation == "sum" || operation == "average" || operation == "count";
            string heading = table.Name(group), second = Called(operation) + (col > 0 ? " " + table.Name(col) : "");
            Book.Do(() =>
            {
                var page = Book.AddPage(name);
                Book.Set(page, 1, 1, Heading(heading));
                Book.Set(page, 1, 2, Heading(second));
                for (int i = 0; i < groups.Count; i++)
                {
                    var from = table.Page.At(groups[i].First, group);
                    object key = table.Value(groups[i].First, group);
                    Book.Set(page, i + 2, 1, new SheetCell(key is string ? groups[i].Name : key, null, SheetStyle.Plain.With(s => s.Format = from.Style.Format)));
                    var style = SheetStyle.Plain.With(s => s.Format = format);
                    // A formula where Excel has one that matches text exactly; a value for the rest.
                    bool plain = live && !(key is string && Regex.IsMatch((string)key, @"[*?~]|^[<>=]")) && !(key is bool) && Same(table, group, groups[i]);
                    if (!plain || operation == "count" && col > 0) { Book.Set(page, i + 2, 2, new SheetCell(Compute(operation, groups[i].Numbers, groups[i].Filled), null, style)); continue; }
                    string function = operation == "count" ? "COUNTIF" : operation == "average" ? "AVERAGEIF" : "SUMIF";
                    var args = new List<SheetNode> { block(group), new SheetRef { Top = i + 2, Bottom = i + 2, Left = 1, Right = 1 } };
                    if (operation != "count") args.Add(block(col));
                    if (operation == "average" && groups[i].Numbers.Count == 0) continue;
                    Book.Set(page, i + 2, 2, new SheetCell(null, new SheetCall(function, SheetFunctions.Find(function), args.ToArray()), style));
                }
            });
            SheetFile.Fit(Book, Book.Page);
            Row = Col = 1;
            return Lang.T("Ho messo in «", "I put in “") + name + Lang.T("» ", "” ") + second.ToLower(CultureInfo.CurrentCulture) + Lang.T(" per ", " by ") + heading + ": " + groups.Count + (groups.Count == 1 ? Lang.T(" voce.", " entry.") : Lang.T(" voci.", " entries."));
        }

        // Every row of the group has the very value the formula will look for (no stray spaces, no hidden rows).
        private bool Same(SheetTable table, int by, Group group)
        {
            object key = table.Value(group.First, by);
            var text = key as string;
            if (text != null && text != group.Name) return false;
            SheetFormat format;
            if (text != null && !(SheetInput.Read(text, Book.Locale, out format) is string)) return false;
            for (int r = table.First; r <= table.Last; r++)
            {
                bool named = String.Equals(Book.Show(table.Page, r, by).Trim(), group.Name, StringComparison.CurrentCultureIgnoreCase);
                object value = table.Value(r, by);
                if (named && (table.Page.RowHidden(r) || value == null || value.GetType() != key.GetType() || SheetMath.Rank(value, key) != 0)) return false;
            }
            return true;
        }

        internal string Search(string text)
        {
            string plain = Intent.Normalize(text);
            var used = Book.Page.Used;
            if (plain.Length == 0 || used == null) throw new SheetRefusal(Lang.T("Non c’è niente da cercare.", "There is nothing to look for."));
            var keys = Book.Page.Cells.Keys.ToArray();
            Array.Sort(keys);
            int count = 0;
            var places = new List<string>();
            int row = 0, col = 0;
            foreach (long key in keys)
            {
                int r = SheetPage.RowOf(key), c = SheetPage.ColOf(key);
                if (!Intent.Normalize(Book.Show(Book.Page, r, c)).Contains(plain)) continue;
                // The next one after the selection, so that asking again moves on.
                if (row == 0 || (row < Row || row == Row && col <= Col) && (r > Row || r == Row && c > Col)) { row = r; col = c; }
                if (++count <= 5) places.Add(Sheets.Column(c) + r);
            }
            if (count == 0) throw new SheetRefusal(Lang.T("Non trovo «", "I can’t find “") + text.Trim() + Lang.T("» nel foglio.", "” in the sheet."));
            Row = row; Col = col;
            return "«" + text.Trim() + "»" + (count == 1 ? Lang.T(" è in ", " is in ") : Lang.T(" è in " + count + " celle: ", " is in " + count + " cells: ")) + String.Join(", ", places) + (count > 5 ? "…" : ".");
        }

        // --- what the models see ---------------------------------------------------------------------

        internal string State()
        {
            var text = new StringBuilder();
            var page = Book.Page;
            text.Append("Sheet \"").Append(page.Name).Append("\"");
            if (Book.Pages.Count > 1) text.Append(" of ").Append(Book.Pages.Count).Append(" (").Append(Short(String.Join(", ", Book.Pages.Take(8).Select(p => p.Name)), 150)).Append(")");
            var table = SheetTable.Find(Book, Row, Col);
            if (table == null) return text.Append(". Empty.").ToString();
            text.Append(". Table with ").Append(table.Count).Append(" rows. Columns: ");
            text.Append(Short(String.Join(", ", table.Columns.Take(20).Select(c => Short(table.Name(c), 30) + (table.Adds(c) ? " (numbers)" : ""))), 500)).Append(". ");
            if (table.Total > 0) text.Append("It has a total row. ");
            if (table.Count > 0) text.Append("First row: ").Append(Short(String.Join(" | ", table.Columns.Take(12).Select(c => Short(Book.Show(page, table.First, c), 30))), 220)).Append(". ");
            return Short(text.Append("Selected: ").Append(Sheets.Column(Col)).Append(Row).Append(" ").Append(Short(Book.Show(page, Row, Col), 60)).ToString(), 1200);
        }

        internal static string Short(string text, int max) { return text.Length <= max ? text : text.Substring(0, max - 1) + "…"; }

        internal string Content(int limit)
        {
            var text = new StringBuilder();
            var used = Book.Page.Used;
            for (int r = used == null ? 1 : used.Top; used != null && r <= used.Bottom && text.Length < limit; r++)
            {
                if (Book.Page.RowHidden(r)) continue;
                var cells = Enumerable.Range(used.Left, Math.Min(60, used.Right - used.Left + 1)).Select(c => Book.Show(Book.Page, r, c)).ToList();
                if (cells.Any(c => c.Length > 0)) text.Append(String.Join(" | ", cells)).Append('\n');
            }
            return text.Length > limit ? text.ToString(0, limit) : text.ToString();
        }
    }
}
