using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace LucyAI.Apps.Sheet
{
    // 1.12 Lucy's own spreadsheet: the workbook in memory. Cells never change once made, so undo only keeps
    // the old ones. Nothing here knows about windows or files: SheetFile.cs reads and writes, SheetPad.cs shows.

    internal enum SheetKind { General, Number, Percent, Date, Time, DateTime, Text }
    internal enum SheetAlign { Auto, Left, Center, Right }

    internal sealed class SheetFormat
    {
        internal readonly SheetKind Kind;
        internal readonly int Decimals;
        internal readonly bool Thousands;
        internal readonly string Symbol; // "€", "$"…
        internal readonly string Code;   // as stored in .xlsx
        internal readonly bool SymbolFirst;

        private SheetFormat(SheetKind kind, int decimals, bool thousands, string symbol, bool first, string code)
        {
            Kind = kind; Decimals = decimals; Thousands = thousands; Symbol = symbol; SymbolFirst = first; Code = code;
        }

        internal static readonly SheetFormat General = new SheetFormat(SheetKind.General, 0, false, "", false, "General"),
            Text = new SheetFormat(SheetKind.Text, 0, false, "", false, "@"),
            Date = new SheetFormat(SheetKind.Date, 0, false, "", false, "m/d/yyyy"); // built-in 14: Excel shows it the PC's way

        internal static SheetFormat Number(int decimals, bool thousands = true)
        {
            return new SheetFormat(SheetKind.Number, decimals, thousands, "", false, (thousands ? "#,##0" : "0") + Tail(decimals));
        }

        internal static SheetFormat Percent(int decimals) { return new SheetFormat(SheetKind.Percent, decimals, false, "", false, "0" + Tail(decimals) + "%"); }

        internal static SheetFormat Money(string symbol, int decimals = 2)
        {
            bool first = symbol != "€";
            string number = "#,##0" + Tail(decimals), mark = "\"" + symbol + "\"";
            return new SheetFormat(SheetKind.Number, decimals, true, symbol, first, first ? mark + number : number + "\\ " + mark);
        }

        private static string Tail(int decimals) { return decimals <= 0 ? "" : "." + new string('0', decimals); }

        // What a stored format code means, as far as Lucy shows it. The code itself is kept.
        internal static SheetFormat Read(string code)
        {
            if (String.IsNullOrEmpty(code) || code.Equals("General", StringComparison.OrdinalIgnoreCase)) return General;
            if (code == "@") return Text;
            string part = code.Split(';')[0], symbol = "";
            var money = Regex.Match(part, @"\[\$([^\]-]+)[^\]]*\]");
            if (money.Success) symbol = money.Groups[1].Value.Trim();
            var plain = new StringBuilder();
            string bare = Regex.Replace(part, @"\[[^\]]*\]", "");
            int digit = -1, mark = money.Success ? money.Index : -1;
            if (mark >= 0) digit = part.IndexOfAny(new[] { '0', '#' });
            for (int i = 0; i < bare.Length; i++)
            {
                if (bare[i] == '"') { int end = bare.IndexOf('"', i + 1); if (end < 0) break; string quoted = bare.Substring(i + 1, end - i - 1); i = end; if (quoted.IndexOfAny(new[] { '€', '$', '£' }) < 0) continue; symbol = quoted.Trim(); mark = i; continue; }
                if (bare[i] == '\\' || bare[i] == '_' || bare[i] == '*') { i++; if (i < bare.Length && "€$£".IndexOf(bare[i]) >= 0) { symbol = bare[i].ToString(); mark = i; } continue; }
                if ("€$£".IndexOf(bare[i]) >= 0) { symbol = bare[i].ToString(); mark = i; continue; }
                if (digit < 0 && !money.Success && (bare[i] == '0' || bare[i] == '#')) digit = i;
                plain.Append(bare[i]);
            }
            string rest = plain.ToString();
            bool day = Regex.IsMatch(rest, "[dyDY]"), hour = Regex.IsMatch(rest, "[hHsS]");
            if (Regex.IsMatch(part, @"\[[hHmMsS]+\]")) hour = true;
            if (day || hour) return new SheetFormat(day && hour ? SheetKind.DateTime : hour ? SheetKind.Time : SheetKind.Date, 0, false, "", false, code);
            if (Regex.IsMatch(rest, "[mM]") && !Regex.IsMatch(rest, "[0#]")) return new SheetFormat(SheetKind.Date, 0, false, "", false, code);
            var tail = Regex.Match(rest, @"\.([0#?]+)");
            int decimals = tail.Success ? tail.Groups[1].Length : 0;
            if (rest.IndexOf('%') >= 0) return new SheetFormat(SheetKind.Percent, decimals, false, "", false, code);
            if (rest.IndexOfAny(new[] { '0', '#' }) < 0 || rest.IndexOf('E') >= 0 || rest.IndexOf('/') >= 0) return new SheetFormat(SheetKind.General, 0, false, "", false, code);
            return new SheetFormat(SheetKind.Number, decimals, Regex.IsMatch(rest, "[#0],[#0]"), symbol, mark >= 0 && mark < digit, code);
        }

        internal bool Dated { get { return Kind == SheetKind.Date || Kind == SheetKind.Time || Kind == SheetKind.DateTime; } }

        internal string Show(object value, SheetLocale locale)
        {
            if (value == null) return "";
            if (value is string) return (string)value;
            if (value is bool) return locale.Bool((bool)value);
            if (value is SheetFault) return locale.Fault((SheetFault)value);
            double number = (double)value;
            if (Dated)
            {
                if (number < 0 || number >= 2958466) return "########";
                var when = DateTime.FromOADate(number);
                string date = when.ToString(locale.DayFirst ? "dd'/'MM'/'yyyy" : "MM'/'dd'/'yyyy", CultureInfo.InvariantCulture);
                string time = when.ToString("HH':'mm", CultureInfo.InvariantCulture);
                return Kind == SheetKind.Date ? date : Kind == SheetKind.Time ? time : date + " " + time;
            }
            if (Kind != SheetKind.Number && Kind != SheetKind.Percent) return locale.Number(number);
            double shown = SheetMath.Round(Kind == SheetKind.Percent ? number * 100 : number, Decimals);
            if (Math.Abs(shown) >= 1e15) return locale.Number(number);
            var form = new NumberFormatInfo { NumberDecimalSeparator = locale.Decimal.ToString(), NumberGroupSeparator = Thousands ? locale.Group.ToString() : "" };
            string text = Math.Abs(shown).ToString("N" + Math.Min(Decimals, 15), form);
            if (Symbol.Length > 0) text = SymbolFirst ? Symbol + text : text + " " + Symbol;
            return (shown < 0 ? "-" : "") + text + (Kind == SheetKind.Percent ? "%" : "");
        }
    }

    // How a cell looks. BaseXf is the style of the opened file it started from (borders and fonts are kept).
    internal sealed class SheetStyle
    {
        internal SheetFormat Format = SheetFormat.General;
        internal bool Bold, Italic;
        internal SheetAlign Align;
        internal uint? Fill, Ink; // 0xRRGGBB
        internal int BaseXf = -1;
        internal bool Changed; // no longer what BaseXf says
        internal bool Refilled; // its colour was chosen here

        internal static readonly SheetStyle Plain = new SheetStyle();

        internal SheetStyle With(Action<SheetStyle> change)
        {
            var copy = (SheetStyle)MemberwiseClone();
            change(copy);
            copy.Changed = true;
            return copy;
        }

        internal string Key
        {
            get { return BaseXf + "|" + Format.Code + "|" + (Bold ? "b" : "") + (Italic ? "i" : "") + "|" + (int)Align + "|" + Fill + "|" + Ink + (Refilled ? "r" : ""); }
        }
    }

    internal sealed class SheetCell
    {
        internal readonly object Value;       // what was typed, or the last result of a formula Lucy cannot compute
        internal readonly SheetNode Formula;
        internal readonly XElement Foreign;   // that formula as the file has it
        internal readonly SheetStyle Style;
        internal int Shared = -1;             // text kept in the file's shared strings
        internal string Source;               // the field of an opened .csv, written back untouched

        internal object Result;
        internal int Stamp;
        internal bool Busy;

        internal SheetCell(object value, SheetNode formula, SheetStyle style, XElement foreign = null)
        {
            Value = value; Formula = formula; Style = style ?? SheetStyle.Plain; Foreign = foreign;
        }

        internal bool Empty { get { return Value == null && Formula == null && Foreign == null; } }
        internal bool Computed { get { return Formula != null || Foreign != null; } }

        internal SheetCell Styled(SheetStyle style)
        {
            return new SheetCell(Value, Formula, style, Foreign) { Shared = Shared, Source = Source };
        }
    }

    internal sealed class SheetSpan
    {
        internal int Min, Max;
        internal double Width; // in Excel's characters, 0 for the default
        internal bool Hidden;
        internal int Xf = -1;
        internal SheetSpan Copy() { return (SheetSpan)MemberwiseClone(); }
    }

    internal sealed class SheetArea
    {
        internal int Top, Left, Bottom, Right;
        internal SheetArea(int top, int left, int bottom, int right) { Top = top; Left = left; Bottom = bottom; Right = right; }
        internal bool Has(int row, int col) { return row >= Top && row <= Bottom && col >= Left && col <= Right; }
        public override string ToString() { return Sheets.Address(Top, Left, Bottom - Top + 1, Right - Left + 1); }
    }

    internal sealed class SheetPage
    {
        internal string Name;
        internal string Id = "";           // stays the same while the sheet exists, for those who use its table
        internal Dictionary<long, SheetCell> Cells = new Dictionary<long, SheetCell>();
        internal List<SheetSpan> Spans = new List<SheetSpan>();                                   // column widths
        internal Dictionary<int, Dictionary<string, string>> RowMarks = new Dictionary<int, Dictionary<string, string>>(); // height, hidden…
        internal List<SheetArea> Merges = new List<SheetArea>();
        internal string Part;              // its file inside the .xlsx, null for a new sheet
        internal bool Locked, Hidden;      // protected in Excel; hidden in Excel
        internal string Rigid;             // why rows and columns cannot be moved (charts, tables…), or null
        internal List<SheetArea> Headers = new List<SheetArea>(); // header rows of Excel tables: their text must not change

        internal static long Key(int row, int col) { return (long)row << 15 | (long)col; }
        internal static int RowOf(long key) { return (int)(key >> 15); }
        internal static int ColOf(long key) { return (int)(key & 0x7fff); }

        internal SheetCell At(int row, int col)
        {
            SheetCell cell;
            return Cells.TryGetValue(Key(row, col), out cell) ? cell : null;
        }

        private SheetArea used;
        private bool measured;
        internal void Touched() { measured = false; }

        // The block that holds every filled cell, or null.
        internal SheetArea Used
        {
            get
            {
                if (measured) return used;
                int top = Int32.MaxValue, left = Int32.MaxValue, bottom = 0, right = 0;
                foreach (var pair in Cells)
                {
                    if (pair.Value.Empty) continue;
                    int row = RowOf(pair.Key), col = ColOf(pair.Key);
                    if (row < top) top = row;
                    if (row > bottom) bottom = row;
                    if (col < left) left = col;
                    if (col > right) right = col;
                }
                used = bottom == 0 ? null : new SheetArea(top, left, bottom, right);
                measured = true;
                return used;
            }
        }

        internal bool RowHidden(int row)
        {
            Dictionary<string, string> marks;
            string hidden;
            return RowMarks.TryGetValue(row, out marks) && marks.TryGetValue("hidden", out hidden) && (hidden == "1" || hidden == "true");
        }

        internal SheetSpan Span(int col)
        {
            foreach (var span in Spans) if (col >= span.Min && col <= span.Max) return span;
            return null;
        }
    }

    // Something Lucy will not do, with the sentence to show.
    internal sealed class SheetRefusal : Exception
    {
        internal SheetRefusal(string message) : base(message) { }
    }

    internal sealed class SheetBook
    {
        internal const int MaxCells = 600000, MaxUndo = 100, MaxText = 32767;

        internal readonly List<SheetPage> Pages = new List<SheetPage>();
        internal int NextId = 1;
        internal SheetPage Page;
        internal SheetLocale Locale = SheetLocale.Current;
        internal byte[] Package;     // the opened .xlsx: everything Lucy does not know is written back from here
        internal bool Named;         // it has names or sheet links that Lucy cannot rewrite
        internal bool Dirty;
        internal char Separator;     // of the .csv it was opened from, 0 for none
        internal int Version = 1;    // grows at each change: results older than this are computed again
        internal event Action Changed;

        internal static SheetBook New()
        {
            var book = new SheetBook();
            book.Pages.Add(book.Page = new SheetPage { Name = Lang.T("Foglio1", "Sheet1"), Id = "s" + book.NextId++ });
            return book;
        }

        internal SheetPage Find(string name)
        {
            foreach (var page in Pages) if (String.Equals(page.Name, name, StringComparison.OrdinalIgnoreCase)) return page;
            return null;
        }

        // --- changes and undo ------------------------------------------------------------------------

        private readonly List<List<Action>> undo = new List<List<Action>>(), redo = new List<List<Action>>();
        private List<Action> step;
        private int nested;

        internal bool CanUndo { get { return undo.Count > 0; } }
        internal bool CanRedo { get { return redo.Count > 0; } }

        // One user action: undone as a whole, and undone at once if it fails half way.
        internal void Do(Action change)
        {
            if (nested > 0) { change(); return; }
            step = new List<Action>();
            nested = 1;
            bool fine = false;
            try { change(); fine = true; }
            finally
            {
                nested = 0;
                var done = step;
                step = null;
                if (!fine) { step = new List<Action>(); Back(done); step = null; }
                else if (done.Count > 0)
                {
                    undo.Add(done);
                    if (undo.Count > MaxUndo) undo.RemoveAt(0);
                    redo.Clear();
                    Dirty = true;
                }
                if (done.Count > 0) Notify();
            }
        }

        private static void Back(List<Action> actions) { for (int i = actions.Count - 1; i >= 0; i--) actions[i](); }

        private void Notify()
        {
            Version++;
            foreach (var page in Pages) page.Touched();
            var handler = Changed;
            if (handler != null) handler();
        }

        internal bool Undo() { return Turn(undo, redo); }
        internal bool Redo() { return Turn(redo, undo); }

        private bool Turn(List<List<Action>> from, List<List<Action>> to)
        {
            if (from.Count == 0) return false;
            var last = from[from.Count - 1];
            from.RemoveAt(from.Count - 1);
            step = new List<Action>();
            Back(last); // going back records how to go forward again
            to.Add(step);
            step = null;
            Dirty = true;
            Notify();
            return true;
        }

        private void Put(SheetPage page, long key, SheetCell cell)
        {
            SheetCell old;
            page.Cells.TryGetValue(key, out old);
            if (old == cell) return;
            step.Add(() => Put(page, key, old));
            if (cell == null) page.Cells.Remove(key); else page.Cells[key] = cell;
            page.Touched();
        }

        // Swaps a whole part of a sheet or of the book, with undo.
        private void Swap<T>(Func<T> get, Action<T> set, T value)
        {
            T old = get();
            step.Add(() => Swap(get, set, old));
            set(value);
        }

        internal void Set(int row, int col, SheetCell cell) { Set(Page, row, col, cell); }

        internal void Set(SheetPage page, int row, int col, SheetCell cell)
        {
            if (nested == 0) { Do(() => Set(page, row, col, cell)); return; }
            if (row < 1 || col < 1 || row > Sheets.ExcelRows || col > Sheets.ExcelCols) throw new SheetRefusal(Lang.T("Il foglio finisce qui.", "The sheet ends here."));
            Writable(page);
            var old = page.At(row, col);
            foreach (var header in page.Headers)
                if (header.Has(row, col) && (old == null || cell == null || !Equals(old.Value, cell.Value) || cell.Computed))
                    throw new SheetRefusal(Lang.T("Quella è l’intestazione di una tabella di Excel: posso cambiarla solo in Excel.", "That is the header of an Excel table: it can only be changed in Excel."));
            if (old == null && cell != null && page.Cells.Count >= MaxCells) throw new SheetRefusal(Lang.T("Il foglio è pieno.", "The sheet is full."));
            if (cell != null && cell.Empty && cell.Style == SheetStyle.Plain) cell = null;
            Put(page, SheetPage.Key(row, col), cell);
        }

        private static void Writable(SheetPage page)
        {
            if (page.Locked) throw new SheetRefusal(Lang.T("Questo foglio è protetto: togli la protezione in Excel per modificarlo.", "This sheet is protected: remove the protection in Excel to change it."));
        }

        // Text as typed in a cell. Throws SheetSyntaxException for a formula that cannot be read.
        internal void Type(int row, int col, string text)
        {
            var old = Page.At(row, col);
            Set(row, col, Read(text, old == null ? SheetStyle.Plain : old.Style));
        }

        internal SheetCell Read(string text, SheetStyle style)
        {
            text = Clean(text);
            if (text.Length == 0) return new SheetCell(null, null, style);
            if (text.Length > MaxText) throw new SheetRefusal(Lang.T("Il testo è troppo lungo per una cella.", "The text is too long for a cell."));
            if (style.Format.Kind == SheetKind.Text) return new SheetCell(text, null, style);
            if (text[0] == '\'') return new SheetCell(text.Substring(1), null, style);
            if (text[0] == '=' && text.Length > 1)
            {
                var formula = SheetParser.Parse(text.Substring(1), Locale);
                if (style.Format.Kind == SheetKind.General)
                {
                    var format = SheetFunctions.Format(formula, this);
                    if (format != null) style = style.With(s => s.Format = format);
                }
                return new SheetCell(null, formula, style);
            }
            SheetFormat found;
            object value = SheetInput.Read(text, Locale, out found);
            if (found != null && value is double)
            {
                bool dates = found.Dated != style.Format.Dated;
                if (style.Format.Kind == SheetKind.General || dates) style = style.With(s => s.Format = found);
            }
            return new SheetCell(value, null, style);
        }

        // Without the characters an .xlsx file cannot hold.
        internal static string Clean(string text)
        {
            if (String.IsNullOrEmpty(text)) return "";
            StringBuilder clean = null;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                bool fine = c >= ' ' && c < '\uD800' || c == '\n' || c == '\t' || c > '\uDFFF' && c < '\uFFFE';
                bool pair = Char.IsHighSurrogate(c) && i + 1 < text.Length && Char.IsLowSurrogate(text[i + 1]);
                if (!fine && !pair && clean == null) clean = new StringBuilder(text, 0, i, text.Length);
                if (clean != null && (fine || pair)) { clean.Append(c); if (pair) clean.Append(text[i + 1]); }
                if (pair) i++;
            }
            return clean == null ? text : clean.ToString();
        }

        // What the editor shows for a cell: the formula or the plain value.
        internal string Typed(SheetPage page, int row, int col)
        {
            var cell = page.At(row, col);
            if (cell == null) return "";
            if (cell.Formula != null) return "=" + cell.Formula.Text(Locale);
            if (cell.Foreign != null) return "=" + cell.Foreign.Value;
            if (cell.Value is double)
            {
                if (cell.Style.Format.Dated) return cell.Style.Format.Show(cell.Value, Locale);
                double number = (double)cell.Value;
                bool percent = cell.Style.Format.Kind == SheetKind.Percent;
                string text = SheetLocale.Exact(percent ? SheetMath.Round(number * 100, 12) : number);
                return (Locale.Decimal == ',' ? text.Replace('.', ',') : text) + (percent ? "%" : "");
            }
            if (cell.Value is string)
            {
                // Text that would be read as something else gets the mark that keeps it text.
                string text = (string)cell.Value;
                SheetFormat found;
                if (cell.Style.Format.Kind != SheetKind.Text && text.Length > 0 && (text[0] == '=' || text[0] == '\'' || !(SheetInput.Read(text, Locale, out found) is string))) return "'" + text;
                return text;
            }
            return cell.Style.Format.Show(cell.Value, Locale);
        }

        internal string Show(SheetPage page, int row, int col)
        {
            var cell = page.At(row, col);
            return cell == null || cell.Empty ? "" : cell.Style.Format.Show(Value(page, row, col), Locale);
        }

        internal void Restyle(SheetArea area, Func<SheetStyle, SheetStyle> change)
        {
            Do(() =>
            {
                Writable(Page);
                var used = Page.Used;
                // A whole column is formatted where it has something.
                int bottom = Math.Min(area.Bottom, Math.Max(used == null ? 0 : used.Bottom, area.Bottom - area.Top > 1000 ? area.Top : area.Bottom));
                int right = Math.Min(area.Right, Math.Max(used == null ? 0 : used.Right, area.Right - area.Left > 100 ? area.Left : area.Right));
                for (int r = area.Top; r <= bottom; r++)
                    for (int c = area.Left; c <= right; c++)
                    {
                        var cell = Page.At(r, c) ?? new SheetCell(null, null, SheetStyle.Plain);
                        if (Page.Cells.Count >= MaxCells && Page.At(r, c) == null) continue;
                        Put(Page, SheetPage.Key(r, c), cell.Styled(change(cell.Style)));
                    }
            });
        }

        internal void Clear(SheetArea area)
        {
            Do(() =>
            {
                foreach (long key in Keys(Page, area))
                {
                    var cell = Page.Cells[key];
                    if (!cell.Empty) Set(SheetPage.RowOf(key), SheetPage.ColOf(key), new SheetCell(null, null, cell.Style));
                }
            });
        }

        // The keys of the cells inside area, whichever way is shorter.
        internal static List<long> Keys(SheetPage page, SheetArea area)
        {
            var keys = new List<long>();
            if ((long)(area.Bottom - area.Top + 1) * (area.Right - area.Left + 1) < page.Cells.Count)
            {
                for (int r = area.Top; r <= area.Bottom; r++)
                    for (int c = area.Left; c <= area.Right; c++)
                        if (page.Cells.ContainsKey(SheetPage.Key(r, c))) keys.Add(SheetPage.Key(r, c));
            }
            else foreach (long key in page.Cells.Keys) if (area.Has(SheetPage.RowOf(key), SheetPage.ColOf(key))) keys.Add(key);
            return keys;
        }

        // --- rows and columns ------------------------------------------------------------------------

        internal void Insert(bool rows, int at, int count) { Splice(rows, at, count); }
        internal void Delete(bool rows, int at, int count) { Splice(rows, at, -count); }

        private void Splice(bool rows, int at, int count)
        {
            if (count == 0 || at < 1) return;
            var page = Page;
            Writable(page);
            if (page.Rigid != null) throw new SheetRefusal(page.Rigid);
            if (Named) throw new SheetRefusal(Lang.T("Questo file usa nomi o collegamenti che non so spostare: righe e colonne vanno aggiunte in Excel.",
                                                     "This file uses names or links I can’t move: add rows and columns in Excel."));
            int limit = rows ? Sheets.ExcelRows : Sheets.ExcelCols;
            var used = page.Used;
            if (count > 0 && used != null && (rows ? used.Bottom : used.Right) >= at && (rows ? used.Bottom : used.Right) + count > limit)
                throw new SheetRefusal(Lang.T("Non c’è più posto nel foglio.", "There is no room left in the sheet."));
            foreach (var other in Pages)
                foreach (var pair in other.Cells)
                    if (pair.Value.Foreign != null)
                        throw new SheetRefusal(Lang.T("In ", "") + other.Name + " " + Sheets.Column(SheetPage.ColOf(pair.Key)) + SheetPage.RowOf(pair.Key) +
                            Lang.T(" c’è una formula che non so spostare: questa modifica va fatta in Excel.", " has a formula I can’t move: make this change in Excel."));
            Do(() =>
            {
                var cells = new Dictionary<long, SheetCell>(page.Cells.Count);
                foreach (var pair in page.Cells)
                {
                    int row = SheetPage.RowOf(pair.Key), col = SheetPage.ColOf(pair.Key), place = rows ? row : col;
                    if (count < 0 && place >= at && place < at - count) continue;
                    if (place >= at) place += count;
                    if (place > limit) continue;
                    cells[rows ? SheetPage.Key(place, col) : SheetPage.Key(row, place)] = pair.Value;
                }
                Swap(() => page.Cells, v => { page.Cells = v; page.Touched(); }, cells);
                foreach (var other in Pages)
                {
                    var keys = new List<long>(other.Cells.Keys);
                    foreach (long key in keys)
                    {
                        var cell = other.Cells[key];
                        if (cell.Formula == null) continue;
                        var formula = cell.Formula.Map(r => (r.Sheet == null ? other : Find(r.Sheet)) == page ? r.Spliced(rows, at, count) : r);
                        if (formula != cell.Formula) Put(other, key, new SheetCell(null, formula, cell.Style));
                    }
                }
                var merges = new List<SheetArea>();
                foreach (var merge in page.Merges)
                {
                    int first = rows ? merge.Top : merge.Left, last = rows ? merge.Bottom : merge.Right;
                    if (!SheetRef.Splice(ref first, ref last, at, count, limit)) continue;
                    var moved = rows ? new SheetArea(first, merge.Left, last, merge.Right) : new SheetArea(merge.Top, first, merge.Bottom, last);
                    if (moved.Top != moved.Bottom || moved.Left != moved.Right) merges.Add(moved);
                }
                Swap(() => page.Merges, v => page.Merges = v, merges);
                if (rows)
                {
                    var marks = new Dictionary<int, Dictionary<string, string>>();
                    foreach (var pair in page.RowMarks)
                    {
                        if (count < 0 && pair.Key >= at && pair.Key < at - count) continue;
                        int row = pair.Key >= at ? pair.Key + count : pair.Key;
                        if (row <= limit) marks[row] = pair.Value;
                    }
                    Swap(() => page.RowMarks, v => page.RowMarks = v, marks);
                }
                else
                {
                    var spans = new List<SheetSpan>();
                    foreach (var span in page.Spans)
                    {
                        int first = span.Min, last = span.Max;
                        if (!SheetRef.Splice(ref first, ref last, at, count, limit)) continue;
                        var moved = span.Copy();
                        moved.Min = first; moved.Max = last;
                        spans.Add(moved);
                    }
                    Swap(() => page.Spans, v => page.Spans = v, spans);
                }
            });
        }

        internal void Hide(IEnumerable<int> rows, Func<int, bool> hidden)
        {
            Do(() =>
            {
                Writable(Page);
                var marks = new Dictionary<int, Dictionary<string, string>>(Page.RowMarks);
                foreach (int row in rows)
                {
                    bool hide = hidden(row);
                    if (hide == Page.RowHidden(row)) continue;
                    var own = marks.ContainsKey(row) ? new Dictionary<string, string>(marks[row]) : new Dictionary<string, string>();
                    if (hide) own["hidden"] = "1"; else own.Remove("hidden");
                    if (own.Count > 0) marks[row] = own; else marks.Remove(row);
                }
                var page = Page;
                Swap(() => page.RowMarks, v => page.RowMarks = v, marks);
            });
        }

        internal void Width(int col, double characters)
        {
            Do(() =>
            {
                var spans = new List<SheetSpan>();
                var own = new SheetSpan();
                foreach (var span in Page.Spans)
                {
                    if (col < span.Min || col > span.Max) { spans.Add(span); continue; }
                    own = span.Copy();
                    if (span.Min < col) { var left = span.Copy(); left.Max = col - 1; spans.Add(left); }
                    if (span.Max > col) { var right = span.Copy(); right.Min = col + 1; spans.Add(right); }
                }
                own.Min = own.Max = col;
                own.Width = Math.Max(1, Math.Min(255, characters));
                own.Hidden = false;
                spans.Add(own);
                spans.Sort((a, b) => a.Min.CompareTo(b.Min));
                var page = Page;
                Swap(() => page.Spans, v => page.Spans = v, spans);
            });
        }

        // The rows area.Top..Bottom in the order of column col. Formulas move with their row; empty cells go last.
        internal void Sort(SheetArea area, int col, bool descending)
        {
            foreach (var merge in Page.Merges)
                if (merge.Bottom >= area.Top && merge.Top <= area.Bottom && merge.Right >= area.Left && merge.Left <= area.Right)
                    throw new SheetRefusal(Lang.T("Qui ci sono celle unite: vanno separate prima di ordinare.", "There are merged cells here: split them before sorting."));
            foreach (long key in Keys(Page, area))
                if (Page.Cells[key].Foreign != null) throw new SheetRefusal(Lang.T("Qui c’è una formula che non so spostare: ordina in Excel.", "There is a formula here I can’t move: sort it in Excel."));
            int count = area.Bottom - area.Top + 1;
            var order = new List<int>(count);
            var values = new object[count];
            for (int i = 0; i < count; i++) { order.Add(i); values[i] = Value(Page, area.Top + i, col); if (values[i] is string && ((string)values[i]).Length == 0) values[i] = null; }
            order.Sort((x, y) =>
            {
                object a = values[x], b = values[y];
                int diff = a == null || b == null ? (a == null ? 1 : 0) - (b == null ? 1 : 0) : SheetMath.Rank(a, b) * (descending ? -1 : 1);
                return diff != 0 ? diff : x.CompareTo(y);
            });
            Do(() =>
            {
                Writable(Page);
                var old = new SheetCell[count, area.Right - area.Left + 1];
                for (int r = 0; r < count; r++) for (int c = area.Left; c <= area.Right; c++) old[r, c - area.Left] = Page.At(area.Top + r, c);
                for (int r = 0; r < count; r++)
                {
                    if (order[r] == r) continue;
                    for (int c = area.Left; c <= area.Right; c++) Set(area.Top + r, c, Moved(old[order[r], c - area.Left], r - order[r], 0));
                }
            });
        }

        internal static SheetCell Moved(SheetCell cell, int dr, int dc)
        {
            if (cell == null || cell.Formula == null) return cell;
            return new SheetCell(null, cell.Formula.Map(r => r.Moved(dr, dc)), cell.Style);
        }

        // Copies the first row (or column) of area over the rest of it.
        internal void Fill(SheetArea area, bool down)
        {
            Do(() =>
            {
                for (int r = area.Top; r <= area.Bottom; r++)
                    for (int c = area.Left; c <= area.Right; c++)
                    {
                        int fr = down ? area.Top : r, fc = down ? c : area.Left;
                        if (fr == r && fc == c) continue;
                        var from = Page.At(fr, fc);
                        if (from != null && from.Foreign != null) from = new SheetCell(from.Value, null, from.Style);
                        Set(r, c, Moved(from, r - fr, c - fc));
                    }
            });
        }

        // --- sheets ----------------------------------------------------------------------------------

        internal static string BadName(string name)
        {
            if (String.IsNullOrWhiteSpace(name) || name.Length > 31 || name.IndexOfAny(new[] { '[', ']', ':', '*', '?', '/', '\\' }) >= 0 || name.StartsWith("'") || name.EndsWith("'"))
                return Lang.T("Il nome del foglio ha al massimo 31 caratteri, senza [ ] : * ? / \\.", "A sheet name has at most 31 characters, without [ ] : * ? / \\.");
            return null;
        }

        internal SheetPage AddPage(string name = null)
        {
            if (name == null)
                for (int i = Pages.Count + 1; name == null || Find(name) != null; i++) name = Lang.T("Foglio", "Sheet") + i;
            name = Clean(name).Trim();
            string bad = BadName(name) ?? (Find(name) != null ? Lang.T("C’è già un foglio con questo nome.", "There is already a sheet with this name.") : null);
            if (bad != null) throw new SheetRefusal(bad);
            var page = new SheetPage { Name = name, Id = "s" + NextId++ };
            Do(() => { Swap(() => new List<SheetPage>(Pages), SetPages, new List<SheetPage>(Pages) { page }); Swap(() => Page, p => Page = p, page); });
            return page;
        }

        private void SetPages(List<SheetPage> pages) { Pages.Clear(); Pages.AddRange(pages); if (!Pages.Contains(Page)) Page = Pages[0]; }

        internal void Rename(SheetPage page, string name)
        {
            name = Clean(name).Trim();
            if (name == page.Name) return;
            var same = Find(name);
            string bad = BadName(name) ?? (same != null && same != page ? Lang.T("C’è già un foglio con questo nome.", "There is already a sheet with this name.") : null);
            if (bad != null) throw new SheetRefusal(bad);
            if (page.Part != null && (Named || page.Rigid != null || Foreign())) throw new SheetRefusal(Lang.T("Altre parti di questo file usano il nome del foglio: cambialo in Excel.", "Other parts of this file use the sheet’s name: change it in Excel."));
            string old = page.Name;
            Do(() =>
            {
                foreach (var other in Pages)
                    foreach (long key in new List<long>(other.Cells.Keys))
                    {
                        var cell = other.Cells[key];
                        if (cell.Formula == null) continue;
                        var formula = cell.Formula.Map(r => { if (!String.Equals(r.Sheet, old, StringComparison.OrdinalIgnoreCase)) return r; var to = r.Copy(); to.Sheet = name; return to; });
                        if (formula != cell.Formula) Put(other, key, new SheetCell(null, formula, cell.Style));
                    }
                Swap(() => page.Name, v => page.Name = v, name);
            });
        }

        internal void Remove(SheetPage page)
        {
            int visible = 0;
            foreach (var other in Pages) if (!other.Hidden) visible++;
            if (visible < 2) throw new SheetRefusal(Lang.T("È l’unico foglio.", "It is the only sheet."));
            if (page.Part != null && (Named || page.Rigid != null || Foreign())) throw new SheetRefusal(Lang.T("Altre parti di questo file usano quel foglio: eliminalo in Excel.", "Other parts of this file use that sheet: delete it in Excel."));
            Do(() =>
            {
                foreach (var other in Pages)
                    foreach (long key in new List<long>(other.Cells.Keys))
                    {
                        var cell = other.Cells[key];
                        if (other == page || cell.Formula == null) continue;
                        var formula = cell.Formula.Map(r => String.Equals(r.Sheet, page.Name, StringComparison.OrdinalIgnoreCase) ? (SheetNode)new SheetConstant(SheetFault.Ref) : r);
                        if (formula != cell.Formula) Put(other, key, new SheetCell(null, formula, cell.Style));
                    }
                var left = new List<SheetPage>(Pages);
                int at = left.IndexOf(page);
                left.Remove(page);
                var next = Page;
                if (next == page) { next = left[Math.Min(at, left.Count - 1)]; foreach (var other in left) if (next.Hidden && !other.Hidden) next = other; }
                Swap(() => Page, p => Page = p, next);
                Swap(() => new List<SheetPage>(Pages), SetPages, left);
            });
        }

        private bool Foreign()
        {
            foreach (var page in Pages) foreach (var cell in page.Cells.Values) if (cell.Foreign != null) return true;
            return false;
        }

        // --- results ---------------------------------------------------------------------------------

        private sealed class Later : Exception
        {
            internal readonly SheetPage Page;
            internal readonly int Row, Col;
            internal Later(SheetPage page, int row, int col) { Page = page; Row = row; Col = col; }
        }

        private int deep;

        // The value of a cell. Long chains of formulas are followed without using up the stack.
        internal object Value(SheetPage page, int row, int col)
        {
            var cell = page.At(row, col);
            if (cell == null) return null;
            if (cell.Formula == null) return cell.Value;
            if (cell.Stamp == Version) return cell.Result;
            if (deep > 0) return Follow(page, row, col, cell);
            var chain = new List<Later> { new Later(page, row, col) };
            var waiting = new HashSet<SheetCell>();
            while (chain.Count > 0)
            {
                var top = chain[chain.Count - 1];
                var one = top.Page.At(top.Row, top.Col);
                try { Follow(top.Page, top.Row, top.Col, one); waiting.Remove(one); chain.RemoveAt(chain.Count - 1); }
                catch (Later later)
                {
                    if (waiting.Add(later.Page.At(later.Row, later.Col))) chain.Add(later);
                    else { one.Result = SheetFault.Circular; one.Stamp = Version; }
                }
            }
            return cell.Result;
        }

        private object Follow(SheetPage page, int row, int col, SheetCell cell)
        {
            if (cell.Stamp == Version) return cell.Result;
            if (cell.Busy) return SheetFault.Circular;
            if (deep > SheetParser.MaxDepth) throw new Later(page, row, col);
            int before = deep;
            cell.Busy = true;
            try
            {
                deep++;
                object result = new SheetMath(this, page, row, col).Scalar(cell.Formula);
                cell.Result = result ?? 0.0;
                cell.Stamp = Version;
                return cell.Result;
            }
            finally { cell.Busy = false; deep = before; }
        }

        internal void Deeper() { deep++; }
        internal void Higher() { deep--; }
    }

    // What typed text means: a number, a percentage, an amount, a date, TRUE/FALSE or just text.
    internal static class SheetInput
    {
        private static readonly Regex DatePattern = new Regex(@"^(?<a>\d{1,4})(?<s>[/.\-])(?<b>\d{1,2})\k<s>(?<c>\d{4}|\d{2})(?:[ T](?<h>\d{1,2}):(?<m>\d{2})(?::\d{2})?)?$"),
                                      TimePattern = new Regex(@"^(?<h>\d{1,2}):(?<m>\d{2})$");

        internal static object Read(string text, SheetLocale locale, out SheetFormat format)
        {
            format = null;
            string bare = text.Trim();
            if (bare.Length == 0 || bare.Length > 40) return text;
            if (bare.Equals("VERO", StringComparison.OrdinalIgnoreCase) && locale.Italian || bare.Equals("TRUE", StringComparison.OrdinalIgnoreCase)) return true;
            if (bare.Equals("FALSO", StringComparison.OrdinalIgnoreCase) && locale.Italian || bare.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) return false;
            char first = bare[0], end = bare[bare.Length - 1];
            if (!Char.IsDigit(first) && "+-.,€$£(".IndexOf(first) < 0) return text;
            double value;
            var date = DatePattern.Match(bare);
            if (date.Success)
            {
                if (!Day(date, locale, out value)) return text;
                format = date.Groups["h"].Success ? SheetFormat.Read("m/d/yyyy h:mm") : SheetFormat.Date;
                return value;
            }
            var time = TimePattern.Match(bare);
            if (time.Success)
            {
                int hour = Int32.Parse(time.Groups["h"].Value), minute = Int32.Parse(time.Groups["m"].Value);
                if (hour > 23 || minute > 59) return text;
                format = SheetFormat.Read("h:mm");
                return (hour * 60 + minute) / 1440.0;
            }
            if (end == '%')
            {
                if (!Number(bare.Substring(0, bare.Length - 1).TrimEnd(), locale, out value)) return text;
                format = SheetFormat.Percent(value == Math.Floor(value) ? 0 : 2);
                return value / 100;
            }
            string symbol = null;
            bool minus = first == '-' && bare.Length > 1 && "€$£".IndexOf(bare[1]) >= 0;
            if (minus) bare = bare.Substring(1);
            if ("€$£".IndexOf(bare[0]) >= 0) { symbol = bare[0].ToString(); bare = bare.Substring(1).TrimStart(); }
            else if ("€$£".IndexOf(end) >= 0) { symbol = end.ToString(); bare = bare.Substring(0, bare.Length - 1).TrimEnd(); }
            if (!Number(bare, locale, out value)) return text;
            if (symbol != null) format = SheetFormat.Money(symbol);
            return minus ? -value : value;
        }

        // Digits with the PC's decimal mark and well placed thousands. Codes stay text: "00123" (a postcode, a
        // phone number) and more digits than a number can hold (a card, an account).
        internal static bool Number(string text, SheetLocale locale, out double value)
        {
            value = 0;
            var match = Regex.Match(text, @"^(?<s>[+-]?)(?<i>\d[\d.,'\u00A0\u202F ]*)?(?<e>[eE][+-]?\d{1,3})?$");
            if (!match.Success && !Regex.IsMatch(text, @"^[+-]?[.,]\d+$")) return false;
            string sign = "", body = text, power = "";
            if (body[0] == '+' || body[0] == '-') { sign = body.Substring(0, 1); body = body.Substring(1); }
            if (sign == "+" ) { if (body.Length > 6) return false; } // +39 333…
            int e = body.IndexOfAny(new[] { 'e', 'E' });
            if (e >= 0) { power = body.Substring(e); body = body.Substring(0, e); }
            string whole = body, tail = "";
            int mark = body.LastIndexOf(locale.Decimal);
            if (mark >= 0) { whole = body.Substring(0, mark); tail = body.Substring(mark + 1); }
            string group = Regex.Escape(locale.Group.ToString());
            if (locale.Group == '\u00A0' || locale.Group == '\u202F') group = "[ \u00A0\u202F]";
            if (Regex.IsMatch(whole, @"^\d{1,3}(?:" + group + @"\d{3})+$")) whole = Regex.Replace(whole, group, "");
            else if (mark < 0 && locale.Decimal == ',' && Regex.IsMatch(whole, @"^\d+\.\d+$")) // 1.5 typed out of habit
            { int dot = whole.IndexOf('.'); tail = whole.Substring(dot + 1); whole = whole.Substring(0, dot); }
            if (!Regex.IsMatch(whole, @"^\d*$") || !Regex.IsMatch(tail, @"^\d*$") || whole.Length + tail.Length == 0) return false;
            if (whole.Length > 1 && whole[0] == '0' || whole.Length > 15) return false;
            return Double.TryParse(sign + (whole.Length == 0 ? "0" : whole) + (tail.Length == 0 ? "" : "." + tail) + power, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                   !Double.IsInfinity(value);
        }

        private static bool Day(Match date, SheetLocale locale, out double value)
        {
            value = 0;
            int a = Int32.Parse(date.Groups["a"].Value), b = Int32.Parse(date.Groups["b"].Value), c = Int32.Parse(date.Groups["c"].Value), year, month, day;
            if (date.Groups["a"].Length == 4) { if (date.Groups["c"].Length == 4) return false; year = a; month = b; day = c; }
            else if (date.Groups["a"].Length > 2) return false;
            else
            {
                year = c; day = locale.DayFirst ? a : b; month = locale.DayFirst ? b : a;
                if (date.Groups["c"].Length == 2) year += year < 50 ? 2000 : 1900;
            }
            if (year < 1901 || month < 1 || month > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)) return false;
            value = new DateTime(year, month, day).ToOADate();
            if (!date.Groups["h"].Success) return true;
            int hour = Int32.Parse(date.Groups["h"].Value), minute = Int32.Parse(date.Groups["m"].Value);
            if (hour > 23 || minute > 59) return false;
            value += (hour * 60 + minute) / 1440.0;
            return true;
        }
    }
}
