using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace LucyAI.Apps.Sheet
{
    // 1.12 Lucy's own spreadsheet: formulas. Typed text ("=SOMMA(A1:A5;B2)", Italian or English names, the
    // decimal mark of the PC) becomes a small tree, kept the way .xlsx files store it and printed again in
    // the user's language. Moving rows and columns only rewrites the references of the tree.

    internal enum SheetFault { Null, Div0, Value, Ref, Name, Num, NA, Circular }

    // How numbers, dates and functions are written: the PC's own way, or the fixed one of .xlsx files.
    internal sealed class SheetLocale
    {
        internal readonly char Decimal, Group;
        internal readonly bool Italian, DayFirst, File;

        internal SheetLocale(char mark, char group, bool italian, bool dayFirst, bool file = false)
        {
            Decimal = mark; Group = group; Italian = italian; DayFirst = dayFirst; File = file;
        }

        internal static readonly SheetLocale Xlsx = new SheetLocale('.', ',', false, false, true);

        internal static SheetLocale Of(CultureInfo culture, bool italian)
        {
            string mark = culture.NumberFormat.NumberDecimalSeparator, group = culture.NumberFormat.NumberGroupSeparator;
            char d = mark == "," ? ',' : '.';
            char g = group.Length == 1 && group[0] != d ? group[0] : d == ',' ? '.' : ',';
            string date = culture.DateTimeFormat.ShortDatePattern;
            return new SheetLocale(d, g, italian, date.IndexOf('M') > date.IndexOf('d'));
        }

        internal static SheetLocale Current { get { return Of(CultureInfo.CurrentCulture, !Lang.English); } }

        internal char ListSeparator { get { return Decimal == ',' ? ';' : ','; } }

        private static readonly string[] FaultsEn = { "#NULL!", "#DIV/0!", "#VALUE!", "#REF!", "#NAME?", "#NUM!", "#N/A", "#CIRC!" };
        private static readonly string[] FaultsIt = { "#NULLO!", "#DIV/0!", "#VALORE!", "#RIF!", "#NOME?", "#NUM!", "#N/D", "#CIRC!" };

        internal string Fault(SheetFault fault) { return (Italian ? FaultsIt : FaultsEn)[(int)fault]; }

        // The fault written at text[at], in either language.
        internal static bool FaultAt(string text, int at, out SheetFault fault, out int length)
        {
            for (int i = 0; i < FaultsEn.Length; i++)
                foreach (string name in new[] { FaultsEn[i], FaultsIt[i] })
                    if (String.Compare(text, at, name, 0, name.Length, StringComparison.OrdinalIgnoreCase) == 0)
                    { fault = (SheetFault)i; length = name.Length; return true; }
            fault = SheetFault.Value; length = 0;
            return false;
        }

        internal string Bool(bool value) { return Italian ? value ? "VERO" : "FALSO" : value ? "TRUE" : "FALSE"; }

        // A number the way "General" shows it.
        internal string Number(double value)
        {
            double size = Math.Abs(value);
            string text = size != 0 && (size >= 1e15 || size < 1e-9) ? value.ToString("0.#####E+0", CultureInfo.InvariantCulture)
                                                                     : value.ToString("0.##########", CultureInfo.InvariantCulture);
            if (text == "-0") text = "0";
            return Decimal == ',' ? text.Replace('.', ',') : text;
        }

        internal static string Exact(double value)
        {
            string text = value.ToString("R", CultureInfo.InvariantCulture);
            double back;
            if (!Double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out back) || back != value)
                text = value.ToString("G17", CultureInfo.InvariantCulture);
            return text;
        }
    }

    internal sealed class SheetSyntaxException : Exception
    {
        internal SheetSyntaxException(string message) : base(message) { }
    }

    internal abstract class SheetNode
    {
        // Binding strength, for the brackets when printing: compare 1, & 2, + - 3, * / 4, ^ 5, sign 6, % 7, the rest 8.
        internal virtual int Strength { get { return 8; } }
        internal abstract void Print(StringBuilder text, SheetLocale locale);
        // The same tree with every reference replaced by change(reference).
        internal virtual SheetNode Map(Func<SheetRef, SheetNode> change) { return this; }
        internal virtual void Visit(Action<SheetNode> look) { look(this); }

        internal string Text(SheetLocale locale)
        {
            var text = new StringBuilder();
            Print(text, locale);
            return text.ToString();
        }

        protected static void Print(StringBuilder text, SheetNode child, bool brackets, SheetLocale locale)
        {
            if (brackets) text.Append('(');
            child.Print(text, locale);
            if (brackets) text.Append(')');
        }
    }

    internal sealed class SheetConstant : SheetNode
    {
        internal readonly object Value; // double, string, bool, SheetFault, or null for an argument left empty
        internal SheetConstant(object value) { Value = value; }

        internal override void Print(StringBuilder text, SheetLocale locale)
        {
            if (Value is double)
            {
                string number = SheetLocale.Exact((double)Value);
                text.Append(locale.Decimal == ',' ? number.Replace('.', ',') : number);
            }
            else if (Value is bool) text.Append(locale.Bool((bool)Value));
            else if (Value is SheetFault) text.Append(locale.Fault((SheetFault)Value));
            else if (Value != null) text.Append('"').Append(((string)Value).Replace("\"", "\"\"")).Append('"');
        }
    }

    // A cell, a block, whole columns (Top 1, Bottom ExcelRows) or whole rows. Sheet is null for the formula's own.
    internal sealed class SheetRef : SheetNode
    {
        internal string Sheet;
        internal int Top, Left, Bottom, Right;
        internal bool TopFixed, LeftFixed, BottomFixed, RightFixed, Block;

        internal bool Columns { get { return Block && Top == 1 && Bottom == Sheets.ExcelRows; } }
        internal bool Rows { get { return Block && !Columns && Left == 1 && Right == Sheets.ExcelCols; } }

        internal SheetRef Copy() { return (SheetRef)MemberwiseClone(); }
        internal override SheetNode Map(Func<SheetRef, SheetNode> change) { return change(this); }

        internal override void Print(StringBuilder text, SheetLocale locale)
        {
            if (Sheet != null) text.Append(Quote(Sheet)).Append('!');
            if (Columns)
                text.Append(LeftFixed ? "$" : "").Append(Sheets.Column(Left)).Append(':').Append(RightFixed ? "$" : "").Append(Sheets.Column(Right));
            else if (Rows)
                text.Append(TopFixed ? "$" : "").Append(Top).Append(':').Append(BottomFixed ? "$" : "").Append(Bottom);
            else
            {
                text.Append(LeftFixed ? "$" : "").Append(Sheets.Column(Left)).Append(TopFixed ? "$" : "").Append(Top);
                if (Block) text.Append(':').Append(RightFixed ? "$" : "").Append(Sheets.Column(Right)).Append(BottomFixed ? "$" : "").Append(Bottom);
            }
        }

        private static string Quote(string sheet)
        {
            bool plain = sheet.Length > 0 && (Char.IsLetter(sheet[0]) || sheet[0] == '_');
            foreach (char c in sheet) if (!Char.IsLetterOrDigit(c) && c != '_') plain = false;
            int row, col;
            if (plain && (Sheets.ParseCell(sheet, out row, out col) || sheet.Length <= 3 || Char.ToUpperInvariant(sheet[0]) == 'R')) plain = false;
            return plain ? sheet : "'" + sheet.Replace("'", "''") + "'";
        }

        // As copied dr rows down and dc columns right: fixed parts ($) stay.
        internal SheetNode Moved(int dr, int dc)
        {
            var to = Copy();
            if (!Columns) { if (!TopFixed) to.Top += dr; if (!BottomFixed) to.Bottom += dr; }
            if (!Rows) { if (!LeftFixed) to.Left += dc; if (!RightFixed) to.Right += dc; }
            if (to.Top < 1 || to.Left < 1 || to.Bottom < 1 || to.Right < 1 || to.Top > Sheets.ExcelRows || to.Bottom > Sheets.ExcelRows ||
                to.Left > Sheets.ExcelCols || to.Right > Sheets.ExcelCols) return new SheetConstant(SheetFault.Ref);
            if (to.Top > to.Bottom) { int t = to.Top; to.Top = to.Bottom; to.Bottom = t; bool f = to.TopFixed; to.TopFixed = to.BottomFixed; to.BottomFixed = f; }
            if (to.Left > to.Right) { int t = to.Left; to.Left = to.Right; to.Right = t; bool f = to.LeftFixed; to.LeftFixed = to.RightFixed; to.RightFixed = f; }
            return to;
        }

        // After count rows (or columns) were added before "at", or removed from "at" on (count < 0).
        internal SheetNode Spliced(bool rows, int at, int count)
        {
            if (rows ? Columns : Rows) return this;
            int first = rows ? Top : Left, last = rows ? Bottom : Right, limit = rows ? Sheets.ExcelRows : Sheets.ExcelCols;
            if (!Splice(ref first, ref last, at, count, limit)) return new SheetConstant(SheetFault.Ref);
            if (first == (rows ? Top : Left) && last == (rows ? Bottom : Right)) return this;
            var to = Copy();
            if (rows) { to.Top = first; to.Bottom = last; } else { to.Left = first; to.Right = last; }
            return to;
        }

        // False when nothing of first..last is left.
        internal static bool Splice(ref int first, ref int last, int at, int count, int limit)
        {
            if (count >= 0)
            {
                if (first >= at) first += count;
                if (last >= at) last += count;
                last = Math.Min(last, limit);
                return first <= limit;
            }
            int end = at - count; // the first one that stays
            if (first >= at && last < end) return false;
            if (first >= end) first += count; else if (first >= at) first = at;
            if (last >= end) last += count; else if (last >= at) last = at - 1;
            return true;
        }
    }

    internal sealed class SheetUnary : SheetNode
    {
        internal readonly char Sign; // '-', '+' or '%'
        internal readonly SheetNode Of;
        internal SheetUnary(char sign, SheetNode of) { Sign = sign; Of = of; }
        internal override int Strength { get { return Sign == '%' ? 7 : 6; } }
        internal override SheetNode Map(Func<SheetRef, SheetNode> change) { var of = Of.Map(change); return of == Of ? this : new SheetUnary(Sign, of); }
        internal override void Visit(Action<SheetNode> look) { look(this); Of.Visit(look); }

        internal override void Print(StringBuilder text, SheetLocale locale)
        {
            if (Sign != '%') text.Append(Sign);
            Print(text, Of, Of.Strength < Strength, locale);
            if (Sign == '%') text.Append('%');
        }
    }

    internal sealed class SheetBinary : SheetNode
    {
        internal readonly string Sign;
        internal readonly SheetNode A, B;
        internal SheetBinary(string sign, SheetNode a, SheetNode b) { Sign = sign; A = a; B = b; }

        internal override int Strength
        {
            get { return Sign == "^" ? 5 : Sign == "*" || Sign == "/" ? 4 : Sign == "+" || Sign == "-" ? 3 : Sign == "&" ? 2 : 1; }
        }

        internal override SheetNode Map(Func<SheetRef, SheetNode> change)
        {
            var a = A.Map(change);
            var b = B.Map(change);
            return a == A && b == B ? this : new SheetBinary(Sign, a, b);
        }

        internal override void Visit(Action<SheetNode> look) { look(this); A.Visit(look); B.Visit(look); }

        internal override void Print(StringBuilder text, SheetLocale locale)
        {
            Print(text, A, A.Strength < Strength, locale);
            text.Append(Sign);
            Print(text, B, B.Strength <= Strength, locale);
        }
    }

    internal sealed class SheetCall : SheetNode
    {
        internal readonly string Name; // English, or as typed when unknown
        internal readonly SheetFunction Function; // null when unknown
        internal readonly SheetNode[] Args;
        internal SheetCall(string name, SheetFunction function, SheetNode[] args) { Name = name; Function = function; Args = args; }

        internal override SheetNode Map(Func<SheetRef, SheetNode> change)
        {
            SheetNode[] args = null;
            for (int i = 0; i < Args.Length; i++)
            {
                var arg = Args[i].Map(change);
                if (arg == Args[i]) continue;
                if (args == null) args = (SheetNode[])Args.Clone();
                args[i] = arg;
            }
            return args == null ? this : new SheetCall(Name, Function, args);
        }

        internal override void Visit(Action<SheetNode> look) { look(this); foreach (var arg in Args) arg.Visit(look); }

        internal override void Print(StringBuilder text, SheetLocale locale)
        {
            text.Append(Function == null ? Name : locale.File ? (Function.New ? "_xlfn." : "") + Name : locale.Italian ? Function.Italian : Name).Append('(');
            for (int i = 0; i < Args.Length; i++)
            {
                if (i > 0) text.Append(locale.ListSeparator);
                Args[i].Print(text, locale);
            }
            text.Append(')');
        }
    }

    internal sealed class SheetParser
    {
        internal const int MaxLength = 8192, MaxDepth = 250;
        private readonly string text;
        private readonly SheetLocale locale;
        private int at, depth;

        private SheetParser(string text, SheetLocale locale) { this.text = text; this.locale = locale; }

        // The formula without its "=". Throws SheetSyntaxException.
        internal static SheetNode Parse(string text, SheetLocale locale)
        {
            if (text.Length > MaxLength) throw new SheetSyntaxException(Lang.T("La formula è troppo lunga.", "The formula is too long."));
            var parser = new SheetParser(text, locale);
            var node = parser.Compare();
            parser.Blank();
            if (parser.at < text.Length) throw parser.Wrong();
            return node;
        }

        private SheetSyntaxException Wrong()
        {
            return new SheetSyntaxException(at >= text.Length ? Lang.T("La formula non è completa.", "The formula isn’t complete.")
                                                              : Lang.T("Non capisco la formula da «", "I can’t read the formula from “") + text.Substring(at, Math.Min(12, text.Length - at)) + Lang.T("».", "”."));
        }

        private void Blank() { while (at < text.Length && Char.IsWhiteSpace(text[at])) at++; }
        private char Next() { Blank(); return at < text.Length ? text[at] : '\0'; }

        private void Deeper()
        {
            if (++depth > MaxDepth) throw new SheetSyntaxException(Lang.T("La formula ha troppi passaggi.", "The formula has too many steps."));
        }

        private SheetNode Chain(Func<SheetNode> inner, Func<string> sign)
        {
            int before = depth;
            Deeper();
            var node = inner();
            for (string s = sign(); s != null; s = sign())
            {
                Deeper(); // a long chain is as deep a tree as nested brackets
                node = new SheetBinary(s, node, inner());
            }
            depth = before;
            return node;
        }

        private string Take(params string[] signs)
        {
            Blank();
            foreach (string sign in signs)
                if (String.CompareOrdinal(text, at, sign, 0, sign.Length) == 0) { at += sign.Length; return sign; }
            return null;
        }

        private SheetNode Compare() { return Chain(Join, () => Take("<=", ">=", "<>", "<", ">", "=")); }
        private SheetNode Join() { return Chain(Sum, () => Take("&")); }
        private SheetNode Sum() { return Chain(Product, () => Take("+", "-")); }
        private SheetNode Product() { return Chain(Power, () => Take("*", "/")); }
        private SheetNode Power() { return Chain(Signed, () => Take("^")); }

        private SheetNode Signed()
        {
            char c = Next();
            if (c == '-' || c == '+')
            {
                at++;
                Deeper();
                var node = new SheetUnary(c, Signed());
                depth--;
                return node;
            }
            var of = Primary();
            while (Next() == '%') { at++; Deeper(); of = new SheetUnary('%', of); }
            return of;
        }

        private SheetNode Primary()
        {
            char c = Next();
            if (c == '(')
            {
                at++;
                var inner = Compare();
                if (Next() != ')') throw Wrong();
                at++;
                return inner;
            }
            if (c == '"') return new SheetConstant(Quoted('"'));
            if (c == '#')
            {
                SheetFault fault;
                int length;
                if (!SheetLocale.FaultAt(text, at, out fault, out length)) throw Wrong();
                at += length;
                return new SheetConstant(fault);
            }
            if (c == '\'')
            {
                string sheet = Quoted('\'');
                if (at >= text.Length || text[at] != '!') throw Wrong();
                at++;
                return Reference(sheet);
            }
            if (Char.IsDigit(c) || (c == '.' || c == locale.Decimal) && at + 1 < text.Length && Char.IsDigit(text[at + 1]))
            {
                int colon = at;
                while (colon < text.Length && Char.IsDigit(text[colon])) colon++;
                if (colon > at && colon < text.Length && text[colon] == ':') return Reference(null);
                return Number();
            }
            if (Char.IsLetter(c) || c == '_' || c == '$')
            {
                int start = at;
                string word = Word();
                if (at < text.Length && text[at] == '!') { at++; return Reference(word); }
                if (Next() == '(') return Call(word);
                if (word.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || word.Equals("VERO", StringComparison.OrdinalIgnoreCase)) return new SheetConstant(true);
                if (word.Equals("FALSE", StringComparison.OrdinalIgnoreCase) || word.Equals("FALSO", StringComparison.OrdinalIgnoreCase)) return new SheetConstant(false);
                at = start;
                return Reference(null);
            }
            throw Wrong();
        }

        private string Quoted(char mark)
        {
            var value = new StringBuilder();
            for (at++; at < text.Length; at++)
            {
                if (text[at] != mark) { value.Append(text[at]); continue; }
                if (at + 1 < text.Length && text[at + 1] == mark) { value.Append(mark); at++; continue; }
                at++;
                return value.ToString();
            }
            throw Wrong();
        }

        private SheetNode Number()
        {
            int start = at;
            while (at < text.Length && Char.IsDigit(text[at])) at++;
            // "1.5" is a number for an Italian PC too; "1,5" only where the comma is the decimal mark.
            if (at < text.Length && (text[at] == '.' || text[at] == locale.Decimal))
            {
                at++;
                while (at < text.Length && Char.IsDigit(text[at])) at++;
            }
            if (at < text.Length && (text[at] == 'e' || text[at] == 'E'))
            {
                int mark = at++;
                if (at < text.Length && (text[at] == '+' || text[at] == '-')) at++;
                if (at < text.Length && Char.IsDigit(text[at])) while (at < text.Length && Char.IsDigit(text[at])) at++;
                else at = mark;
            }
            double value;
            if (!Double.TryParse(text.Substring(start, at - start).Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) || Double.IsInfinity(value))
            { at = start; throw Wrong(); }
            return new SheetConstant(value);
        }

        private string Word()
        {
            int start = at;
            while (at < text.Length && (Char.IsLetterOrDigit(text[at]) || text[at] == '_' || text[at] == '.' || text[at] == '$')) at++;
            return text.Substring(start, at - start);
        }

        private SheetNode Call(string name)
        {
            at++; // (
            Deeper();
            var args = new List<SheetNode>();
            if (Next() == ')') at++;
            else
                while (true)
                {
                    char c = Next();
                    if (c == ',' || c == ';' || c == ')') args.Add(new SheetConstant(null)); // left empty
                    else args.Add(Compare());
                    c = Next();
                    if (c != ')' && c != ',' && c != ';') throw Wrong();
                    at++;
                    if (c == ')') break;
                    if (args.Count > 255) throw Wrong();
                }
            depth--;
            if (name.StartsWith("_xlfn.", StringComparison.OrdinalIgnoreCase)) name = name.Substring(6);
            var function = SheetFunctions.Find(name);
            if (function != null && (args.Count < function.Min || args.Count > function.Max))
                throw new SheetSyntaxException(Lang.T("Numero di valori sbagliato in ", "Wrong number of values in ") + (locale.Italian ? function.Italian : function.Name) + ".");
            return new SheetCall(function == null ? name.ToUpperInvariant() : function.Name, function, args.ToArray());
        }

        private SheetNode Reference(string sheet)
        {
            int start = at;
            SheetFault fault;
            int length;
            if (sheet != null && SheetLocale.FaultAt(text, at, out fault, out length)) { at += length; return new SheetConstant(fault); }
            string first = Word(), second = null;
            if (at < text.Length && text[at] == ':') { at++; second = Word(); }
            int r1, c1, r2, c2;
            bool rf1, cf1, rf2, cf2;
            if (Part(first, out r1, out c1, out rf1, out cf1))
            {
                if (second == null && r1 > 0 && c1 > 0)
                    return new SheetRef { Sheet = sheet, Top = r1, Bottom = r1, Left = c1, Right = c1, TopFixed = rf1, BottomFixed = rf1, LeftFixed = cf1, RightFixed = cf1 };
                if (second != null && Part(second, out r2, out c2, out rf2, out cf2) && r1 > 0 == r2 > 0 && c1 > 0 == c2 > 0)
                {
                    if (r1 == 0) { r1 = 1; r2 = Sheets.ExcelRows; }
                    if (c1 == 0) { c1 = 1; c2 = Sheets.ExcelCols; }
                    bool upside = r1 > r2, mirrored = c1 > c2;
                    return new SheetRef { Sheet = sheet, Block = true, Top = Math.Min(r1, r2), Bottom = Math.Max(r1, r2), Left = Math.Min(c1, c2), Right = Math.Max(c1, c2),
                                          TopFixed = upside ? rf2 : rf1, BottomFixed = upside ? rf1 : rf2, LeftFixed = mirrored ? cf2 : cf1, RightFixed = mirrored ? cf1 : cf2 };
                }
            }
            at = start;
            throw new SheetSyntaxException(first.Length == 0 ? Wrong().Message : Lang.T("Non conosco «", "I don’t know “") + first + Lang.T("». I testi vanno tra virgolette.", "”. Text goes in quotes."));
        }

        // "B3", "$B$3", "B" (row 0) or "3" (column 0).
        private static bool Part(string word, out int row, out int col, out bool rowFixed, out bool colFixed)
        {
            row = col = 0;
            rowFixed = colFixed = false;
            int i = 0;
            bool dollar = i < word.Length && word[i] == '$';
            if (dollar) i++;
            int letters = i;
            while (i < word.Length && (word[i] >= 'A' && word[i] <= 'Z' || word[i] >= 'a' && word[i] <= 'z') && i - letters < 4) { col = col * 26 + (Char.ToUpperInvariant(word[i]) - 'A' + 1); i++; }
            if (i > letters)
            {
                colFixed = dollar;
                dollar = i < word.Length && word[i] == '$';
                if (dollar) i++;
            }
            if (i == word.Length) return !dollar && col >= 1 && col <= Sheets.ExcelCols;
            rowFixed = dollar;
            return Int32.TryParse(word.Substring(i), NumberStyles.None, CultureInfo.InvariantCulture, out row) && row >= 1 && row <= Sheets.ExcelRows && col <= Sheets.ExcelCols;
        }
    }
}
