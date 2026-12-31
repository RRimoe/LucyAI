using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace LucyAI.Apps.Sheet
{
    // The table people mean when they say "la tabella": headings, rows and the total under them, found around
    // the selected cell. Lucy speaks of columns by name and never needs to read the rows herself.
    internal sealed class SheetTable
    {
        internal SheetBook Book;
        internal SheetPage Page;
        internal int Left, Right, Header;   // Header 0: no headings
        internal int First, Last;           // the rows between headings and total; Last < First when there are none
        internal int Total;                 // the row of the totals, or 0

        internal SheetArea Body { get { return new SheetArea(First, Left, Math.Max(First, Last), Right); } }
        internal int Count { get { return Math.Max(0, Last - First + 1); } }

        private static readonly Regex TotalWord = new Regex(@"^\s*(?:totale|totali|total|totals|somma|sum|media|average|minimo|minimum|massimo|maximum|conteggio|count)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static SheetTable Find(SheetBook book, int row, int col)
        {
            var page = book.Page;
            var used = page.Used;
            if (used == null) return null;
            if (!Filled(page, row, row, col, col))
            {
                // The nearest table: just under the last row people often click, otherwise the first one.
                int near = 0;
                for (int up = 1; up <= 3 && near == 0 && row - up >= 1; up++) if (Filled(page, row - up, row - up, col, col)) near = row - up;
                if (near > 0) row = near;
                else
                {
                    row = used.Top;
                    col = used.Left;
                    while (!Filled(page, row, row, col, col)) col++;
                }
            }
            int top = row, bottom = row, left = col, right = col;
            for (bool grown = true; grown;)
            {
                grown = false;
                while (top > 1 && Filled(page, top - 1, top - 1, left - 1, right + 1)) { top--; grown = true; }
                while (Filled(page, bottom + 1, bottom + 1, left - 1, right + 1)) { bottom++; grown = true; }
                while (left > 1 && Filled(page, top, bottom, left - 1, left - 1)) { left--; grown = true; }
                while (Filled(page, top, bottom, right + 1, right + 1)) { right++; grown = true; }
                if (grown) continue;
                // A row left empty inside the table, or just above its total, does not end it.
                for (int skip = 2; skip <= 6 && !grown; skip++)
                    if (Filled(page, bottom + skip, bottom + skip, left, right))
                    {
                        if (IsTotal(page, bottom + skip, left, right) || skip == 2 && Goes(page, bottom + skip, left, right)) { bottom += skip; grown = true; }
                        break;
                    }
                for (int skip = 2; skip <= 6 && !grown && top - skip >= 1; skip++)
                    if (Filled(page, top - skip, top - skip, left, right))
                    {
                        if (IsTotal(page, top, left, right) || skip == 2 && Goes(page, top, left, right)) { top -= skip; grown = true; }
                        break;
                    }
            }
            var table = new SheetTable { Book = book, Page = page, Left = left, Right = right };
            for (int r = top; r <= Math.Min(bottom, top + 4) && table.Header == 0; r++)
            {
                int texts = 0, others = 0;
                bool bold = true;
                for (int c = left; c <= right; c++)
                {
                    var cell = page.At(r, c);
                    if (cell == null || cell.Empty) continue;
                    if (cell.Value is string && !cell.Computed) { texts++; bold &= cell.Style.Bold; } else others++;
                }
                if (others > 0) break;
                bool enough = left == right ? texts == 1 && (bold || r < bottom && page.At(r + 1, left) != null && !(page.At(r + 1, left).Value is string)) : texts >= 2 && texts * 2 >= right - left + 1;
                if (enough && !IsTotal(page, r, left, right)) table.Header = r;
            }
            table.First = table.Header > 0 ? table.Header + 1 : top;
            table.Last = bottom;
            if (bottom > table.First - 1 && bottom > table.Header && IsTotal(page, bottom, left, right)) { table.Total = bottom; table.Last = bottom - 1; }
            return table;
        }

        private static bool Filled(SheetPage page, int top, int bottom, int left, int right)
        {
            for (int c = Math.Max(1, left); c <= right; c++)
                for (int r = top; r <= bottom; r++) { var cell = page.At(r, c); if (cell != null && !cell.Empty) return true; }
            return false;
        }

        private static bool IsTotal(SheetPage page, int row, int left, int right)
        {
            bool label = false, sums = false;
            for (int c = left; c <= right; c++)
            {
                var cell = page.At(row, c);
                if (cell == null || cell.Empty) continue;
                if (cell.Value is string && !cell.Computed) { if (!TotalWord.IsMatch((string)cell.Value)) return false; label = true; }
                var call = cell.Formula as SheetCall;
                if (call == null || call.Args.Length == 0) continue;
                var at = call.Args[call.Args.Length - 1] as SheetRef;
                sums |= at != null && at.Block && at.Left == c && at.Right == c && at.Bottom < row;
            }
            return sums || label && page.At(row - 1, left) != null;
        }

        // A row that carries on a table rather than starting another one.
        private static bool Goes(SheetPage page, int row, int left, int right)
        {
            int cells = 0, bold = 0;
            for (int c = left; c <= right; c++) { var cell = page.At(row, c); if (cell == null || cell.Empty) continue; cells++; if (cell.Style.Bold) bold++; }
            return cells * 2 > right - left + 1 && bold < cells && (left == 1 || !Filled(page, row, row, left - 1, left - 1)) && !Filled(page, row, row, right + 1, right + 1);
        }

        internal string Name(int col)
        {
            string name = Header == 0 ? "" : Book.Show(Page, Header, col).Trim();
            return name.Length == 0 ? Sheets.Column(col) : name;
        }

        internal IEnumerable<int> Columns { get { return Enumerable.Range(Left, Right - Left + 1); } }

        // Without accents, plurals and articles, so that "gli importi" finds "Importo".
        internal static string Stem(string text)
        {
            var words = Intent.Normalize(text).Split(' ').Where(w => w.Length > 0 && !Regex.IsMatch(w, "^(?:il|lo|la|i|gli|le|l|the|a|colonna|column|di|del|della|dei|degli|delle|of)$"));
            return String.Join(" ", words.Select(w => w.Length > 3 ? Regex.Replace(w, "(?:[aeio]|es|s)$", "") : w));
        }

        // A column by heading or letter. 0 when there is none; throws when two fit.
        internal int Column(string name)
        {
            string plain = Intent.Normalize(name), stem = Stem(name);
            if (plain.Length == 0) return 0;
            var names = Columns.Where(c => Header > 0).ToDictionary(c => c, c => Intent.Normalize(Name(c)));
            foreach (var match in new Func<int, bool>[] { c => names[c] == plain, c => Stem(names[c]) == stem && stem.Length > 0,
                                                          c => stem.Length > 2 && (" " + Stem(names[c]) + " ").Contains(" " + stem + " "),
                                                          c => Stem(names[c]).Length > 2 && (" " + stem + " ").Contains(" " + Stem(names[c]) + " ") })
            {
                var found = names.Keys.Where(match).ToList();
                if (found.Count == 1) return found[0];
                if (found.Count > 1) throw new SheetRefusal(Lang.T("Quale colonna: ", "Which column: ") + String.Join(Lang.T(" o ", " or "), found.Select(c => "«" + Name(c) + "»")) + "?");
            }
            var letter = Regex.Match(plain, @"^(?:(?:la |the )?(?:colonna|column) )?([a-z]{1,2})$");
            int row, col;
            return letter.Success && Sheets.ParseCell(letter.Groups[1].Value + "1", out row, out col) && col >= Left && col <= Right ? col : 0;
        }

        internal int Need(string name)
        {
            int col = Column(name);
            if (col == 0) throw new SheetRefusal(Lang.T("Non trovo la colonna «", "I can’t find the column “") + name + Lang.T("». Ci sono: ", "”. There are: ") + String.Join(", ", Columns.Take(12).Select(Name)) + ".");
            return col;
        }

        internal object Value(int row, int col) { return Book.Value(Page, row, col); }

        // How much a column is made of numbers to add up: codes, years and dates are not.
        internal bool Adds(int col)
        {
            int numbers = 0, others = 0;
            for (int r = First; r <= Last; r++)
            {
                object value = Value(r, col);
                if (value == null) continue;
                var cell = Page.At(r, col);
                if (value is double && !cell.Style.Format.Dated) numbers++; else others++;
            }
            if (numbers == 0 || others > numbers / 4) return false;
            return !Regex.IsMatch(Intent.Normalize(Name(col)), @"\b(?:id|anno|anni|year|years|codice|code|cap|zip|telefono|phone|cellulare|numero|n|nr|eta|age|percentuale|percent|mese|month)\b") &&
                   Enumerable.Range(First, Count).Select(r => Page.At(r, col)).Where(c => c != null && !c.Empty).Any(c => c.Style.Format.Kind != SheetKind.Percent);
        }

        internal bool Blank(int row) { return !Filled(Page, row, row, Left, Right); }

        internal IEnumerable<int> Rows { get { for (int r = First; r <= Last; r++) if (!Page.RowHidden(r) && !Blank(r)) yield return r; } }

        // How the numbers of a column look, for a result made from them.
        internal SheetFormat Format(int col)
        {
            for (int r = First; r <= Last; r++) { var cell = Page.At(r, col); if (cell != null && Value(r, col) is double) return cell.Style.Format; }
            return SheetFormat.General;
        }
    }

    // "importo > 100", "regione = Nord", "nome contiene rossi".
    internal sealed class SheetCondition
    {
        internal int Col;
        internal string Text;
        internal Func<object, string, bool> Holds;

        private static readonly Regex Shape = new Regex(
            @"^\s*(?<c>.+?)\s*(?:(?<op><=|>=|<>|!=|=|<|>)|\s(?<op>(?:(?:è|e'|sono|is|are)\s+)?(?:maggiore o uguale a|minore o uguale a|almeno|al massimo|at least|at most|maggior[ei] (?:di|a)|più di|sopra(?: i| a)?|superior[ei] a|oltre(?: i)?|greater than|more than|over|above|minor[ei] (?:di|a)|meno di|sotto(?: i)?|inferior[ei] a|less than|under|below|divers[oaie] da|not|ugual[ei] a|equals|equal to|contiene|contengono|contains|con)|è|e'|is)(?=\s))\s*(?<v>.+?)\s*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static SheetCondition Read(SheetTable table, string text)
        {
            var match = Shape.Match(text ?? "");
            int col = match.Success ? table.Column(match.Groups["c"].Value) : 0;
            string op = "=", wanted;
            if (col > 0)
            {
                wanted = match.Groups["v"].Value;
                op = Sign(match.Groups["op"].Value.ToLowerInvariant());
            }
            else
            {
                // Only a value: the column that has it.
                wanted = (text ?? "").Trim().Trim('«', '»', '"', '“', '”');
                string plain = Intent.Normalize(wanted);
                if (plain.Length == 0) throw Unclear(text);
                var with = table.Columns.Where(c => Enumerable.Range(table.First, table.Count).Any(r => Intent.Normalize(table.Book.Show(table.Page, r, c)) == plain)).ToList();
                if (with.Count == 0) { op = "~"; with = table.Columns.Where(c => Enumerable.Range(table.First, table.Count).Any(r => Intent.Normalize(table.Book.Show(table.Page, r, c)).Contains(plain))).ToList(); }
                if (with.Count == 0) throw Unclear(text);
                if (with.Count > 1) throw new SheetRefusal("«" + wanted + "»" + Lang.T(" è in più colonne: dimmi quale, per esempio «", " is in more than one column: tell me which, for example “") + table.Name(with[0]) + " = " + wanted + Lang.T("».", "”."));
                col = with[0];
            }
            wanted = wanted.Trim().Trim('«', '»', '"', '“', '”').Trim();
            SheetFormat format;
            object value = SheetInput.Read(wanted, table.Book.Locale, out format);
            string norm = Intent.Normalize(wanted);
            var condition = new SheetCondition { Col = col, Text = table.Name(col) + " " + (op == "~" ? Lang.T("contiene", "contains") : op) + " " + wanted };
            if (op == "~") condition.Holds = (v, shown) => Intent.Normalize(shown).Contains(norm);
            else if (op == "=" || op == "<>")
                condition.Holds = (v, shown) => (value is double && v is double ? Math.Abs((double)v - (double)value) < 1e-9 : Intent.Normalize(shown) == norm) == (op == "=");
            else
            {
                if (!(value is double)) throw Unclear(text);
                double limit = (double)value;
                condition.Holds = (v, shown) => v is double && (op == "<" ? (double)v < limit : op == ">" ? (double)v > limit : op == "<=" ? (double)v <= limit : (double)v >= limit);
            }
            return condition;
        }

        private static SheetRefusal Unclear(string text)
        {
            return new SheetRefusal(Lang.T("Non trovo righe per «", "I can’t find rows for “") + (text ?? "").Trim() + Lang.T("». Prova con «importo > 100» o «città = Roma».", "”. Try “amount > 100” or “city = Rome”."));
        }

        private static string Sign(string op)
        {
            if (Regex.IsMatch(op, "^[<>=!]")) return op == "!=" ? "<>" : op;
            if (Regex.IsMatch(op, "maggiore o|almeno|at least")) return ">=";
            if (Regex.IsMatch(op, "minore o|al massimo|at most")) return "<=";
            if (Regex.IsMatch(op, "divers|not")) return "<>";
            if (Regex.IsMatch(op, "maggior|pi[uù] di|sopra|superior|oltre|greater|more|over|above")) return ">";
            if (Regex.IsMatch(op, "minor|meno|sotto|inferior|less|under|below")) return "<";
            return Regex.IsMatch(op, "conti?en|contain|con$") ? "~" : "=";
        }

        internal bool Test(SheetTable table, int row) { return Holds(table.Value(row, Col), table.Book.Show(table.Page, row, Col)); }
    }
}
