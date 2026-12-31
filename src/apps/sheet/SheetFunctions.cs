using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LucyAI.Apps.Sheet
{
    // The value of a formula tree, seen from the cell it is in.
    internal sealed class SheetMath
    {
        internal sealed class Fail : Exception
        {
            internal readonly SheetFault Fault;
            internal Fail(SheetFault fault) { Fault = fault; }
        }

        internal readonly SheetBook Book;
        internal readonly SheetPage Page;
        internal readonly int Row, Col;

        internal SheetMath(SheetBook book, SheetPage page, int row, int col) { Book = book; Page = page; Row = row; Col = col; }

        // A block of cells, cut to the filled part of its sheet. Rows and Cols are its full size.
        internal sealed class Block
        {
            internal SheetPage Page;
            internal int Top, Left, Rows, Cols, LastRow, LastCol;
        }

        // The result for the cell itself: faults are values here, not exceptions.
        internal object Scalar(SheetNode node)
        {
            Book.Deeper();
            try { return Of(node); }
            catch (Fail fail) { return fail.Fault; }
            finally { Book.Higher(); }
        }

        // One value: double, string, bool or null (an empty cell). A fault is thrown.
        internal object Of(SheetNode node)
        {
            Book.Deeper();
            try
            {
                var constant = node as SheetConstant;
                if (constant != null)
                {
                    if (constant.Value is SheetFault) throw new Fail((SheetFault)constant.Value);
                    return constant.Value;
                }
                var at = node as SheetRef;
                if (at != null)
                {
                    var block = Area(at);
                    if (block.Rows != 1 || block.Cols != 1) throw new Fail(SheetFault.Value);
                    return Cell(block, 0, 0);
                }
                var unary = node as SheetUnary;
                if (unary != null)
                {
                    object of = Of(unary.Of);
                    return unary.Sign == '+' ? of : unary.Sign == '-' ? -Number(of) : Number(of) / 100;
                }
                var binary = node as SheetBinary;
                if (binary != null) return Combine(binary);
                var call = (SheetCall)node;
                if (call.Function == null) throw new Fail(SheetFault.Name);
                object result = call.Function.Run(this, call.Args);
                if (result is double && (Double.IsNaN((double)result) || Double.IsInfinity((double)result))) throw new Fail(SheetFault.Num);
                return result;
            }
            finally { Book.Higher(); }
        }

        private object Combine(SheetBinary node)
        {
            object a = Of(node.A), b = Of(node.B);
            switch (node.Sign)
            {
                case "&": return Text(a) + Text(b);
                case "=": return Rank(a, b) == 0;
                case "<>": return Rank(a, b) != 0;
                case "<": return Rank(a, b) < 0;
                case ">": return Rank(a, b) > 0;
                case "<=": return Rank(a, b) <= 0;
                case ">=": return Rank(a, b) >= 0;
            }
            double x = Number(a), y = Number(b), result;
            switch (node.Sign)
            {
                case "+": result = Settle(x + y, x, y); break;
                case "-": result = Settle(x - y, x, y); break;
                case "*": result = x * y; break;
                case "/": if (y == 0) throw new Fail(SheetFault.Div0); result = x / y; break;
                default: result = Power(x, y); break;
            }
            if (Double.IsNaN(result) || Double.IsInfinity(result)) throw new Fail(SheetFault.Num);
            return result;
        }

        internal static double Power(double x, double y)
        {
            if (x == 0 && y == 0) throw new Fail(SheetFault.Num);
            if (x == 0 && y < 0) throw new Fail(SheetFault.Div0);
            return Math.Pow(x, y);
        }

        // 0,1+0,2-0,3 is zero, not a leftover of binary fractions.
        private static double Settle(double result, double x, double y)
        {
            return Math.Abs(result) < Math.Max(Math.Abs(x), Math.Abs(y)) * 3e-16 ? 0 : result;
        }

        internal Block Area(SheetNode node)
        {
            var at = node as SheetRef;
            if (at == null) { Of(node); throw new Fail(SheetFault.Value); }
            var page = at.Sheet == null ? Page : Book.Find(at.Sheet);
            if (page == null) throw new Fail(SheetFault.Ref);
            var used = page.Used;
            return new Block { Page = page, Top = at.Top, Left = at.Left, Rows = at.Bottom - at.Top + 1, Cols = at.Right - at.Left + 1,
                               LastRow = Math.Min(at.Bottom, used == null ? 0 : used.Bottom) - at.Top, LastCol = Math.Min(at.Right, used == null ? 0 : used.Right) - at.Left };
        }

        // The value at an offset in a block. A fault in the cell is thrown.
        internal object Cell(Block block, int row, int col)
        {
            object value = Book.Value(block.Page, block.Top + row, block.Left + col);
            if (value is SheetFault) throw new Fail((SheetFault)value);
            return value;
        }

        internal object Raw(Block block, int row, int col) { return Book.Value(block.Page, block.Top + row, block.Left + col); }

        // Every filled value of the arguments. direct: written in the formula or a single result, not from a block.
        internal void Each(SheetNode[] args, int from, Action<object, bool> take)
        {
            for (int i = from; i < args.Length; i++)
            {
                var at = args[i] as SheetRef;
                if (at == null) { take(Of(args[i]), true); continue; }
                var block = Area(at);
                for (int r = 0; r <= block.LastRow; r++)
                    for (int c = 0; c <= block.LastCol; c++)
                    {
                        var cell = block.Page.At(block.Top + r, block.Left + c);
                        if (cell != null && !cell.Empty) take(Raw(block, r, c), false);
                    }
            }
        }

        internal List<double> Numbers(SheetNode[] args, int from = 0)
        {
            var numbers = new List<double>();
            Each(args, from, (value, direct) =>
            {
                if (value is SheetFault) throw new Fail((SheetFault)value);
                if (value is double) numbers.Add((double)value);
                else if (direct && value != null) numbers.Add(Number(value));
            });
            return numbers;
        }

        internal double Number(object value)
        {
            if (value == null) return 0;
            if (value is double) return (double)value;
            if (value is bool) return (bool)value ? 1 : 0;
            SheetFormat format;
            object read = SheetInput.Read((string)value, Book.Locale, out format);
            if (read is double) return (double)read;
            throw new Fail(SheetFault.Value);
        }

        internal double Number(SheetNode node) { return Number(Of(node)); }
        internal int Whole(SheetNode node)
        {
            double value = Math.Floor(Number(node));
            if (Math.Abs(value) > Int32.MaxValue) throw new Fail(SheetFault.Num);
            return (int)value;
        }

        internal string Text(object value)
        {
            return value == null ? "" : value is double ? Book.Locale.Number((double)value) : value is bool ? Book.Locale.Bool((bool)value) : (string)value;
        }

        internal string Text(SheetNode node) { return Text(Of(node)); }

        internal bool Truth(object value)
        {
            if (value is bool) return (bool)value;
            var text = value as string;
            if (text == null) return Number(value) != 0;
            if (text.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || text.Equals("VERO", StringComparison.OrdinalIgnoreCase)) return true;
            if (text.Equals("FALSE", StringComparison.OrdinalIgnoreCase) || text.Equals("FALSO", StringComparison.OrdinalIgnoreCase)) return false;
            throw new Fail(SheetFault.Value);
        }

        // Order of values: numbers, then text (capitals do not matter), then FALSE and TRUE, then faults.
        internal static int Rank(object a, object b)
        {
            if (a == null) a = b is string ? "" : b is bool ? false : (object)0.0;
            if (b == null) b = a is string ? "" : a is bool ? false : (object)0.0;
            int x = Class(a), y = Class(b);
            if (x != y) return x.CompareTo(y);
            if (x == 0) return ((double)a).CompareTo((double)b);
            if (x == 1) return String.Compare((string)a, (string)b, CultureInfo.CurrentCulture, CompareOptions.IgnoreCase);
            if (x == 2) return ((bool)a).CompareTo((bool)b);
            return 0;
        }

        private static int Class(object value) { return value is double ? 0 : value is string ? 1 : value is bool ? 2 : 3; }

        // Half away from zero, on the decimal digits people see: 2,675 becomes 2,68.
        internal static double Round(double value, int digits)
        {
            if (value == 0 || Double.IsNaN(value) || Double.IsInfinity(value)) return value;
            if (digits < 0)
            {
                double unit = Math.Pow(10, Math.Min(-digits, 300));
                return Round(value / unit, 0) * unit;
            }
            if (Math.Abs(value) > 1e15 || digits > 15) return value;
            return (double)Math.Round((decimal)value, digits, MidpointRounding.AwayFromZero);
        }

        // ">10", "<>x", "mela", "m*": the conditions of SUMIF and COUNTIF.
        internal Func<object, bool> Condition(SheetNode node)
        {
            object wanted = Of(node);
            var text = wanted as string;
            string sign = "=";
            if (text != null)
            {
                foreach (string s in new[] { "<=", ">=", "<>", "<", ">", "=" })
                    if (text.StartsWith(s, StringComparison.Ordinal)) { sign = s; text = text.Substring(s.Length); break; }
                SheetFormat format;
                wanted = text.Length == 0 ? null : SheetInput.Read(text, Book.Locale, out format);
                text = wanted as string;
            }
            else if (wanted == null) wanted = 0.0;
            if (sign == "=" || sign == "<>")
            {
                Func<object, bool> same;
                if (wanted == null) same = v => v == null || sign == "<>" && v is string && ((string)v).Length == 0;
                else if (text != null)
                {
                    var pattern = Wild(text);
                    same = v => v is string && pattern.IsMatch((string)v);
                }
                else
                {
                    SheetFormat format;
                    same = v => v is string && wanted is double ? Rank(SheetInput.Read((string)v, Book.Locale, out format), wanted) == 0 : v != null && Class(v) == Class(wanted) && Rank(v, wanted) == 0;
                }
                return sign == "=" ? same : v => !same(v);
            }
            return v =>
            {
                if (v == null || wanted == null || Class(v) != Class(wanted)) return false;
                int order = Rank(v, wanted);
                return sign == "<" ? order < 0 : sign == ">" ? order > 0 : sign == "<=" ? order <= 0 : order >= 0;
            };
        }

        // * and ? as wildcards, ~ before one of them for the character itself.
        internal static Regex Wild(string text)
        {
            var pattern = new StringBuilder("^");
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '~' && i + 1 < text.Length && "*?~".IndexOf(text[i + 1]) >= 0) pattern.Append(Regex.Escape(text[++i].ToString()));
                else pattern.Append(text[i] == '*' ? ".*" : text[i] == '?' ? "." : Regex.Escape(text[i].ToString()));
            }
            return new Regex(pattern + "$", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        }
    }

    internal sealed class SheetFunction
    {
        internal string Name, Italian;
        internal int Min, Max;
        internal string Blocks; // which arguments may be a block: "*" all, "+" only the odd ones (criteria pairs), or their numbers
        internal bool New;      // .xlsx files write it with _xlfn.
        internal Func<SheetMath, SheetNode[], object> Run;

        internal bool TakesBlock(int index)
        {
            return Blocks == "*" || Blocks == "even" && index % 2 == 0 || Blocks == "odd" && (index == 0 || index % 2 == 1) || Blocks.IndexOf((char)('0' + index)) >= 0 && index < 10 && Blocks[0] <= '9';
        }
    }

    internal static class SheetFunctions
    {
        private static readonly Dictionary<string, SheetFunction> All = new Dictionary<string, SheetFunction>(StringComparer.OrdinalIgnoreCase);

        internal static SheetFunction Find(string name)
        {
            SheetFunction function;
            return All.TryGetValue(name, out function) ? function : null;
        }

        private static SheetFunction Add(string name, string italian, int min, int max, string blocks, Func<SheetMath, SheetNode[], object> run)
        {
            var function = new SheetFunction { Name = name, Italian = italian, Min = min, Max = max, Blocks = blocks, Run = run };
            All.Add(name, function);
            if (!All.ContainsKey(italian)) All.Add(italian, function);
            return function;
        }

        // True when Lucy computes this tree as Excel does: known functions, and blocks only where they are taken as such.
        internal static bool Knows(SheetNode node)
        {
            if (node is SheetConstant) return true;
            var at = node as SheetRef;
            if (at != null) return at.Top == at.Bottom && at.Left == at.Right;
            var unary = node as SheetUnary;
            if (unary != null) return Knows(unary.Of);
            var binary = node as SheetBinary;
            if (binary != null) return Knows(binary.A) && Knows(binary.B);
            var call = (SheetCall)node;
            if (call.Function == null) return false;
            for (int i = 0; i < call.Args.Length; i++)
                if (!(call.Args[i] is SheetRef && call.Function.TakesBlock(i)) && !Knows(call.Args[i])) return false;
            return true;
        }

        // The look a new formula takes from what it adds up: euros give euros, dates give dates. null: none.
        internal static SheetFormat Format(SheetNode node, SheetBook book)
        {
            var call = node as SheetCall;
            if (call != null && call.Function != null)
            {
                switch (call.Function.Name)
                {
                    case "TODAY": case "DATE": case "EDATE": case "EOMONTH": return SheetFormat.Date;
                    case "NOW": return SheetFormat.Read("m/d/yyyy h:mm");
                    case "PMT": return SheetFormat.Number(2);
                    case "COUNT": case "COUNTA": case "COUNTIF": case "COUNTIFS": case "COUNTBLANK": case "LEN": case "MATCH": case "RANK":
                    case "YEAR": case "MONTH": case "DAY": case "WEEKDAY": case "DAYS": case "STDEV": case "SUMPRODUCT": case "PRODUCT": return null;
                }
            }
            var binary = node as SheetBinary;
            if (binary != null && binary.Strength <= 2) return null;
            SheetFormat found = null;
            bool mixed = false;
            node.Visit(n =>
            {
                var at = n as SheetRef;
                if (at == null || at.Sheet != null) return;
                for (int c = at.Left; c <= Math.Min(at.Right, at.Left + 50); c++)
                    for (int r = at.Top; r <= Math.Min(at.Bottom, at.Top + 200); r++)
                    {
                        var cell = book.Page.At(r, c);
                        if (cell == null || cell.Empty || cell.Value is string || cell.Style.Format.Kind == SheetKind.General) continue;
                        if (found == null) found = cell.Style.Format; else if (found.Code != cell.Style.Format.Code) mixed = true;
                    }
            });
            if (found == null || mixed || found.Kind == SheetKind.Text) return null;
            // The difference of two dates is a number of days; a price times a percentage is left to the user.
            if (binary != null && (found.Dated || found.Kind == SheetKind.Percent && binary.Strength >= 4)) return null;
            return found;
        }

        private static double Total(List<double> numbers)
        {
            // Kahan, so that long columns of cents stay exact.
            double sum = 0, lost = 0;
            foreach (double n in numbers) { double y = n - lost, t = sum + y; lost = t - sum - y; sum = t; }
            return sum;
        }

        private static double Mean(List<double> numbers)
        {
            if (numbers.Count == 0) throw new SheetMath.Fail(SheetFault.Div0);
            return Total(numbers) / numbers.Count;
        }

        private static double Spread(List<double> numbers)
        {
            if (numbers.Count < 2) throw new SheetMath.Fail(SheetFault.Div0);
            double mean = Mean(numbers), sum = 0;
            foreach (double n in numbers) sum += (n - mean) * (n - mean);
            return Math.Sqrt(sum / (numbers.Count - 1));
        }

        private static double Nth(List<double> numbers, int place, bool largest)
        {
            if (place < 1 || place > numbers.Count) throw new SheetMath.Fail(SheetFault.Num);
            numbers.Sort();
            return numbers[largest ? numbers.Count - place : place - 1];
        }

        private static double Median(List<double> numbers)
        {
            if (numbers.Count == 0) throw new SheetMath.Fail(SheetFault.Num);
            numbers.Sort();
            int half = numbers.Count / 2;
            return numbers.Count % 2 == 1 ? numbers[half] : (numbers[half - 1] + numbers[half]) / 2;
        }

        private static double Smallest(List<double> numbers, int sign)
        {
            if (numbers.Count == 0) return 0;
            double best = numbers[0];
            foreach (double n in numbers) if (n * sign < best * sign) best = n;
            return best;
        }

        // The numbers of the block "values" where every condition (block, criterion, block, criterion…) holds.
        private static List<double> Where(SheetMath m, SheetNode values, SheetNode[] args, int from, out int count)
        {
            if ((args.Length - from) % 2 != 0) throw new SheetMath.Fail(SheetFault.Value);
            var blocks = new List<SheetMath.Block>();
            var tests = new List<Func<object, bool>>();
            int rows = -1, cols = -1, fullRows = 0, fullCols = 0;
            for (int i = from; i < args.Length; i += 2)
            {
                var block = m.Area(args[i]);
                if (blocks.Count > 0 && (block.Rows != fullRows || block.Cols != fullCols)) throw new SheetMath.Fail(SheetFault.Value);
                fullRows = block.Rows; fullCols = block.Cols;
                blocks.Add(block);
                tests.Add(m.Condition(args[i + 1]));
                rows = Math.Max(rows, block.LastRow); cols = Math.Max(cols, block.LastCol);
            }
            var from2 = values == null ? null : m.Area(values);
            if (from2 != null) { rows = Math.Max(rows, Math.Min(fullRows - 1, from2.LastRow)); cols = Math.Max(cols, Math.Min(fullCols - 1, from2.LastCol)); }
            // Conditions that an empty cell satisfies count the whole block, unless it is a whole column.
            if (fullRows < 100000 && fullCols < 1000) { rows = fullRows - 1; cols = fullCols - 1; }
            var found = new List<double>();
            count = 0;
            for (int r = 0; r <= rows; r++)
                for (int c = 0; c <= cols; c++)
                {
                    bool all = true;
                    for (int i = 0; i < blocks.Count && all; i++) all = tests[i](m.Raw(blocks[i], r, c));
                    if (!all) continue;
                    count++;
                    if (from2 == null) continue;
                    object value = m.Cell(from2, r, c);
                    if (value is double) found.Add((double)value);
                }
            return found;
        }

        // The position (from 0) of a value along a block of one row or one column. Kind 0: equal; 1: the last one not above it; -1: not below.
        private static int Position(SheetMath m, object wanted, SheetMath.Block block, bool down, int kind)
        {
            if (wanted == null) wanted = 0.0;
            var text = wanted as string;
            var pattern = kind == 0 && text != null && text.IndexOfAny(new[] { '*', '?', '~' }) >= 0 ? SheetMath.Wild(text) : null;
            int best = -1, last = down ? block.LastRow : block.LastCol;
            for (int i = 0; i <= last; i++)
            {
                object value = down ? m.Raw(block, i, 0) : m.Raw(block, 0, i);
                if (value == null || value is SheetFault || value.GetType() != wanted.GetType()) continue;
                if (pattern != null) { if (pattern.IsMatch((string)value)) return i; continue; }
                int order = SheetMath.Rank(value, wanted);
                if (kind == 0) { if (order == 0) return i; }
                else if (order * kind <= 0) best = i;
                else break;
            }
            if (best < 0) throw new SheetMath.Fail(SheetFault.NA);
            return best;
        }

        private static DateTime Day(double serial)
        {
            if (serial < 0 || serial >= 2958466) throw new SheetMath.Fail(SheetFault.Num);
            return DateTime.FromOADate(Math.Floor(serial));
        }

        private static object Dated(double year, double month, double day)
        {
            if (year >= 0 && year < 1900) year += 1900;
            double months = year * 12 + month - 1;
            if (months < 1900 * 12 || months >= 9999 * 12) throw new SheetMath.Fail(SheetFault.Num);
            double serial = new DateTime((int)(months / 12), (int)(months % 12) + 1, 1).ToOADate() + day - 1;
            Day(serial);
            return serial;
        }

        private static object Months(double from, int add, bool end)
        {
            var day = Day(from);
            int months = day.Year * 12 + day.Month - 1 + add;
            if (months < 1900 * 12 || months >= 9999 * 12) throw new SheetMath.Fail(SheetFault.Num);
            int year = months / 12, month = months % 12 + 1, last = DateTime.DaysInMonth(year, month);
            return new DateTime(year, month, end ? last : Math.Min(day.Day, last)).ToOADate();
        }

        private static bool Any(SheetMath m, SheetNode[] args, bool all)
        {
            bool result = all, some = false;
            m.Each(args, 0, (value, direct) =>
            {
                if (value is SheetFault) throw new SheetMath.Fail((SheetFault)value);
                if (value == null || !direct && value is string) return;
                some = true;
                if (all) result &= m.Truth(value); else result |= m.Truth(value);
            });
            if (!some) throw new SheetMath.Fail(SheetFault.Value);
            return result;
        }

        private static object Subtotal(SheetMath m, int kind, SheetNode[] args)
        {
            bool visible = kind > 100;
            if (visible) kind -= 100;
            var numbers = new List<double>();
            int filled = 0;
            for (int i = 1; i < args.Length; i++)
            {
                var block = m.Area(args[i]);
                for (int r = 0; r <= block.LastRow; r++)
                {
                    if (visible && block.Page.RowHidden(block.Top + r)) continue;
                    for (int c = 0; c <= block.LastCol; c++)
                    {
                        var cell = block.Page.At(block.Top + r, block.Left + c);
                        if (cell == null || cell.Empty) continue;
                        var call = cell.Formula as SheetCall;
                        if (call != null && call.Name == "SUBTOTAL") continue;
                        object value = m.Cell(block, r, c);
                        filled++;
                        if (value is double) numbers.Add((double)value);
                    }
                }
            }
            switch (kind)
            {
                case 1: return Mean(numbers);
                case 2: return (double)numbers.Count;
                case 3: return (double)filled;
                case 4: return Smallest(numbers, -1);
                case 5: return Smallest(numbers, 1);
                case 7: return Spread(numbers);
                case 9: return Total(numbers);
            }
            throw new SheetMath.Fail(SheetFault.Value);
        }

        static SheetFunctions()
        {
            const int Many = 255;
            Add("SUM", "SOMMA", 1, Many, "*", (m, a) => Total(m.Numbers(a)));
            Add("AVERAGE", "MEDIA", 1, Many, "*", (m, a) => Mean(m.Numbers(a)));
            Add("MIN", "MIN", 1, Many, "*", (m, a) => Smallest(m.Numbers(a), 1));
            Add("MAX", "MAX", 1, Many, "*", (m, a) => Smallest(m.Numbers(a), -1));
            Add("MEDIAN", "MEDIANA", 1, Many, "*", (m, a) => Median(m.Numbers(a)));
            Add("STDEV", "DEV.ST", 1, Many, "*", (m, a) => Spread(m.Numbers(a)));
            Add("PRODUCT", "PRODOTTO", 1, Many, "*", (m, a) => { var n = m.Numbers(a); double p = n.Count == 0 ? 0 : 1; foreach (double x in n) p *= x; return p; });
            Add("COUNT", "CONTA.NUMERI", 1, Many, "*", (m, a) => { double n = 0; m.Each(a, 0, (v, d) => { if (v is double) n++; }); return n; });
            Add("COUNTA", "CONTA.VALORI", 1, Many, "*", (m, a) => { double n = 0; m.Each(a, 0, (v, d) => n++); return n; });
            Add("COUNTBLANK", "CONTA.VUOTE", 1, 1, "0", (m, a) =>
            {
                var block = m.Area(a[0]);
                double n = (double)block.Rows * block.Cols;
                m.Each(a, 0, (v, d) => { if (v != null && !(v is string && ((string)v).Length == 0)) n--; });
                return n;
            });
            Add("SUBTOTAL", "SUBTOTALE", 2, Many, "123456789", (m, a) => Subtotal(m, m.Whole(a[0]), a));
            Add("SUMPRODUCT", "MATR.SOMMA.PRODOTTO", 1, Many, "*", (m, a) =>
            {
                var blocks = new List<SheetMath.Block>();
                foreach (var arg in a) blocks.Add(m.Area(arg));
                double sum = 0;
                int rows = Int32.MaxValue, cols = Int32.MaxValue;
                foreach (var b in blocks)
                {
                    if (b.Rows != blocks[0].Rows || b.Cols != blocks[0].Cols) throw new SheetMath.Fail(SheetFault.Value);
                    rows = Math.Min(rows, b.LastRow); cols = Math.Min(cols, b.LastCol);
                }
                for (int r = 0; r <= rows; r++)
                    for (int c = 0; c <= cols; c++)
                    {
                        double product = 1;
                        foreach (var b in blocks) { object v = m.Cell(b, r, c); product *= v is double ? (double)v : 0; }
                        sum += product;
                    }
                return sum;
            });
            Add("COUNTIF", "CONTA.SE", 2, 2, "0", (m, a) => { int n; Where(m, null, a, 0, out n); return (double)n; });
            Add("COUNTIFS", "CONTA.PIÙ.SE", 2, Many, "even", (m, a) => { int n; Where(m, null, a, 0, out n); return (double)n; });
            Add("SUMIF", "SOMMA.SE", 2, 3, "02", (m, a) => { int n; return Total(Where(m, a.Length > 2 ? a[2] : a[0], new[] { a[0], a[1] }, 0, out n)); });
            Add("SUMIFS", "SOMMA.PIÙ.SE", 3, Many, "odd", (m, a) => { int n; return Total(Where(m, a[0], a, 1, out n)); });
            Add("AVERAGEIF", "MEDIA.SE", 2, 3, "02", (m, a) => { int n; return Mean(Where(m, a.Length > 2 ? a[2] : a[0], new[] { a[0], a[1] }, 0, out n)); });
            Add("AVERAGEIFS", "MEDIA.PIÙ.SE", 3, Many, "odd", (m, a) => { int n; return Mean(Where(m, a[0], a, 1, out n)); });
            Add("LARGE", "GRANDE", 2, 2, "0", (m, a) => Nth(m.Numbers(new[] { a[0] }), m.Whole(a[1]), true));
            Add("SMALL", "PICCOLO", 2, 2, "0", (m, a) => Nth(m.Numbers(new[] { a[0] }), m.Whole(a[1]), false));
            Add("RANK", "RANGO", 2, 3, "1", (m, a) =>
            {
                double x = m.Number(a[0]), place = 1;
                bool up = a.Length > 2 && m.Number(a[2]) != 0, found = false;
                foreach (double n in m.Numbers(new[] { a[1] })) { if (n == x) found = true; else if (up ? n < x : n > x) place++; }
                if (!found) throw new SheetMath.Fail(SheetFault.NA);
                return place;
            });

            Add("IF", "SE", 2, 3, "", (m, a) => m.Truth(m.Of(a[0])) ? m.Of(a[1]) ?? 0.0 : a.Length > 2 ? m.Of(a[2]) ?? 0.0 : false);
            Add("IFS", "PIÙ.SE", 2, Many, "", (m, a) =>
            {
                for (int i = 0; i + 1 < a.Length; i += 2) if (m.Truth(m.Of(a[i]))) return m.Of(a[i + 1]);
                throw new SheetMath.Fail(SheetFault.NA);
            }).New = true;
            Add("IFERROR", "SE.ERRORE", 2, 2, "", (m, a) => { try { return m.Of(a[0]); } catch (SheetMath.Fail) { return m.Of(a[1]); } });
            Add("IFNA", "SE.NON.DISP.", 2, 2, "", (m, a) => { try { return m.Of(a[0]); } catch (SheetMath.Fail e) { if (e.Fault != SheetFault.NA) throw; return m.Of(a[1]); } }).New = true;
            Add("AND", "E", 1, Many, "*", (m, a) => Any(m, a, true));
            Add("OR", "O", 1, Many, "*", (m, a) => Any(m, a, false));
            Add("NOT", "NON", 1, 1, "", (m, a) => !m.Truth(m.Of(a[0])));
            Add("TRUE", "VERO", 0, 0, "", (m, a) => true);
            Add("FALSE", "FALSO", 0, 0, "", (m, a) => false);
            Add("ISBLANK", "VAL.VUOTO", 1, 1, "", (m, a) => m.Of(a[0]) == null);
            Add("ISNUMBER", "VAL.NUMERO", 1, 1, "", (m, a) => { try { return m.Of(a[0]) is double; } catch (SheetMath.Fail) { return false; } });
            Add("ISTEXT", "VAL.TESTO", 1, 1, "", (m, a) => { try { return m.Of(a[0]) is string; } catch (SheetMath.Fail) { return false; } });
            Add("ISERROR", "VAL.ERRORE", 1, 1, "", (m, a) => { try { m.Of(a[0]); return false; } catch (SheetMath.Fail) { return true; } });

            Add("ROUND", "ARROTONDA", 2, 2, "", (m, a) => SheetMath.Round(m.Number(a[0]), m.Whole(a[1])));
            Add("ROUNDUP", "ARROTONDA.PER.ECC", 2, 2, "", (m, a) => Toward(m.Number(a[0]), m.Whole(a[1]), true));
            Add("ROUNDDOWN", "ARROTONDA.PER.DIF", 2, 2, "", (m, a) => Toward(m.Number(a[0]), m.Whole(a[1]), false));
            Add("INT", "INT", 1, 1, "", (m, a) => Math.Floor(m.Number(a[0])));
            Add("ABS", "ASS", 1, 1, "", (m, a) => Math.Abs(m.Number(a[0])));
            Add("SQRT", "RADQ", 1, 1, "", (m, a) => Math.Sqrt(m.Number(a[0])));
            Add("POWER", "POTENZA", 2, 2, "", (m, a) => SheetMath.Power(m.Number(a[0]), m.Number(a[1])));
            Add("PI", "PI.GRECO", 0, 0, "", (m, a) => Math.PI);
            Add("MOD", "RESTO", 2, 2, "", (m, a) =>
            {
                double x = m.Number(a[0]), y = m.Number(a[1]);
                if (y == 0) throw new SheetMath.Fail(SheetFault.Div0);
                return x - y * Math.Floor(x / y);
            });
            Add("PMT", "RATA", 3, 5, "", (m, a) =>
            {
                double rate = m.Number(a[0]), periods = m.Number(a[1]), now = m.Number(a[2]), end = a.Length > 3 ? m.Number(a[3]) : 0, first = a.Length > 4 && m.Number(a[4]) != 0 ? 1 : 0;
                if (periods == 0) throw new SheetMath.Fail(SheetFault.Num);
                if (rate == 0) return -(now + end) / periods;
                double growth = Math.Pow(1 + rate, periods);
                return -(now * growth + end) * rate / ((1 + rate * first) * (growth - 1));
            });

            Add("VLOOKUP", "CERCA.VERT", 3, 4, "1", (m, a) => Lookup(m, a, true));
            Add("HLOOKUP", "CERCA.ORIZZ", 3, 4, "1", (m, a) => Lookup(m, a, false));
            Add("MATCH", "CONFRONTA", 2, 3, "1", (m, a) =>
            {
                var block = m.Area(a[1]);
                if (block.Rows != 1 && block.Cols != 1) throw new SheetMath.Fail(SheetFault.NA);
                return Position(m, m.Of(a[0]), block, block.Cols == 1, a.Length > 2 ? Math.Sign(m.Number(a[2])) : 1) + 1.0;
            });
            Add("INDEX", "INDICE", 2, 3, "0", (m, a) =>
            {
                var block = m.Area(a[0]);
                int row = m.Whole(a[1]), col = a.Length > 2 ? m.Whole(a[2]) : 1;
                if (a.Length == 2 && block.Rows == 1) { col = row; row = 1; }
                if (row == 0 && block.Rows == 1) row = 1;
                if (col == 0 && block.Cols == 1) col = 1;
                if (row < 1 || col < 1) throw new SheetMath.Fail(SheetFault.Value);
                if (row > block.Rows || col > block.Cols) throw new SheetMath.Fail(SheetFault.Ref);
                return m.Cell(block, row - 1, col - 1);
            });
            Add("XLOOKUP", "CERCA.X", 3, 4, "12", (m, a) =>
            {
                var keys = m.Area(a[1]);
                var values = m.Area(a[2]);
                if (keys.Rows != 1 && keys.Cols != 1 || keys.Rows != values.Rows || keys.Cols != values.Cols) throw new SheetMath.Fail(SheetFault.Value);
                object wanted = m.Of(a[0]);
                // Unlike VLOOKUP, * and ? are plain characters here.
                if (wanted is string) wanted = Regex.Replace((string)wanted, "[*?~]", "~$0");
                int at;
                try { at = Position(m, wanted, keys, keys.Cols == 1, 0); }
                catch (SheetMath.Fail e) { if (a.Length < 4 || e.Fault != SheetFault.NA) throw; return m.Of(a[3]); }
                return keys.Cols == 1 ? m.Cell(values, at, 0) : m.Cell(values, 0, at);
            }).New = true;

            Add("TODAY", "OGGI", 0, 0, "", (m, a) => DateTime.Today.ToOADate());
            Add("NOW", "ADESSO", 0, 0, "", (m, a) => DateTime.Now.ToOADate());
            Add("DATE", "DATA", 3, 3, "", (m, a) => Dated(m.Whole(a[0]), m.Whole(a[1]), m.Whole(a[2])));
            Add("YEAR", "ANNO", 1, 1, "", (m, a) => (double)Day(m.Number(a[0])).Year);
            Add("MONTH", "MESE", 1, 1, "", (m, a) => (double)Day(m.Number(a[0])).Month);
            Add("DAY", "GIORNO", 1, 1, "", (m, a) => (double)Day(m.Number(a[0])).Day);
            Add("WEEKDAY", "GIORNO.SETTIMANA", 1, 2, "", (m, a) =>
            {
                int day = (int)Day(m.Number(a[0])).DayOfWeek, kind = a.Length > 1 ? m.Whole(a[1]) : 1;
                if (kind < 1 || kind > 3) throw new SheetMath.Fail(SheetFault.Num);
                return kind == 1 ? day + 1.0 : (day + 6) % 7 + (kind == 2 ? 1.0 : 0.0);
            });
            Add("DAYS", "GIORNI", 2, 2, "", (m, a) => Math.Floor(m.Number(a[0])) - Math.Floor(m.Number(a[1]))).New = true;
            Add("EDATE", "DATA.MESE", 2, 2, "", (m, a) => Months(m.Number(a[0]), m.Whole(a[1]), false));
            Add("EOMONTH", "FINE.MESE", 2, 2, "", (m, a) => Months(m.Number(a[0]), m.Whole(a[1]), true));

            Add("LEN", "LUNGHEZZA", 1, 1, "", (m, a) => (double)m.Text(a[0]).Length);
            Add("LEFT", "SINISTRA", 1, 2, "", (m, a) => { string t = m.Text(a[0]); return t.Substring(0, Length(m, a, 1, t.Length)); });
            Add("RIGHT", "DESTRA", 1, 2, "", (m, a) => { string t = m.Text(a[0]); return t.Substring(t.Length - Length(m, a, 1, t.Length)); });
            Add("MID", "STRINGA.ESTRAI", 3, 3, "", (m, a) =>
            {
                string t = m.Text(a[0]);
                int from = m.Whole(a[1]);
                if (from < 1) throw new SheetMath.Fail(SheetFault.Value);
                return from > t.Length ? "" : t.Substring(from - 1, Length(m, a, 2, t.Length - from + 1));
            });
            Add("UPPER", "MAIUSC", 1, 1, "", (m, a) => m.Text(a[0]).ToUpper(CultureInfo.CurrentCulture));
            Add("LOWER", "MINUSC", 1, 1, "", (m, a) => m.Text(a[0]).ToLower(CultureInfo.CurrentCulture));
            Add("TRIM", "ANNULLA.SPAZI", 1, 1, "", (m, a) => Regex.Replace(m.Text(a[0]).Trim(' '), " {2,}", " "));
            Add("CONCATENATE", "CONCATENA", 1, Many, "", (m, a) => { string t = ""; foreach (var arg in a) t = Short(t + m.Text(arg)); return t; });
            Add("CONCAT", "CONCAT", 1, Many, "*", (m, a) =>
            {
                var t = new StringBuilder();
                m.Each(a, 0, (v, d) => { if (v is SheetFault) throw new SheetMath.Fail((SheetFault)v); t.Append(m.Text(v)); if (t.Length > SheetBook.MaxText) Short(t.ToString()); });
                return t.ToString();
            }).New = true;
            Add("SUBSTITUTE", "SOSTITUISCI", 3, 3, "", (m, a) => { string old = m.Text(a[1]); return old.Length == 0 ? m.Text(a[0]) : Short(m.Text(a[0]).Replace(old, m.Text(a[2]))); });
        }

        private static string Short(string text)
        {
            if (text.Length > SheetBook.MaxText) throw new SheetMath.Fail(SheetFault.Value);
            return text;
        }

        private static int Length(SheetMath m, SheetNode[] args, int index, int max)
        {
            int length = args.Length > index ? m.Whole(args[index]) : 1;
            if (length < 0) throw new SheetMath.Fail(SheetFault.Value);
            return Math.Min(length, max);
        }

        private static double Toward(double value, int digits, bool away)
        {
            double unit = Math.Pow(10, digits), scaled = SheetMath.Round(value * unit, 9);
            double whole = away ? Math.Sign(scaled) * Math.Ceiling(Math.Abs(scaled)) : Math.Truncate(scaled);
            return digits >= 0 ? SheetMath.Round(whole / unit, digits) : whole / unit;
        }

        private static object Lookup(SheetMath m, SheetNode[] a, bool down)
        {
            var block = m.Area(a[1]);
            int index = m.Whole(a[2]);
            if (index < 1) throw new SheetMath.Fail(SheetFault.Value);
            if (index > (down ? block.Cols : block.Rows)) throw new SheetMath.Fail(SheetFault.Ref);
            int at = Position(m, m.Of(a[0]), block, down, a.Length < 4 || m.Truth(m.Of(a[3])) ? 1 : 0);
            return down ? m.Cell(block, at, index - 1) : m.Cell(block, index - 1, at);
        }
    }
}
