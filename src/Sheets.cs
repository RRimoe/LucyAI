using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LucyAI
{
    // 1.0 background jobs: the pure spreadsheet rules (A1 addresses, where a table goes, CSV) and the
    // checks on the arguments of the background MCP tools. Shared by LucyAI.exe and LucyMcp.exe, so it
    // needs nothing but MiniJson; Office.cs does the COM work with these numbers.
    internal static class Sheets
    {
        internal const int MaxRows = 200, MaxCols = 20, MaxReadCells = 2000, MaxCellText = 2000;
        internal const int ExcelRows = 1048576, ExcelCols = 16384;

        // 1 -> A, 27 -> AA.
        internal static string Column(int col)
        {
            var name = new StringBuilder();
            while (col > 0)
            {
                int rest = (col - 1) % 26;
                name.Insert(0, (char)('A' + rest));
                col = (col - 1) / 26;
            }
            return name.ToString();
        }

        private static readonly Regex CellPattern = new Regex(@"^\$?(?<c>[A-Za-z]{1,3})\$?(?<r>[0-9]{1,7})$");

        internal static bool ParseCell(string text, out int row, out int col)
        {
            row = col = 0;
            var match = CellPattern.Match((text ?? "").Trim());
            if (!match.Success) return false;
            foreach (char c in match.Groups["c"].Value.ToUpperInvariant()) col = col * 26 + (c - 'A' + 1);
            if (!Int32.TryParse(match.Groups["r"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out row)) return false;
            return row >= 1 && row <= ExcelRows && col >= 1 && col <= ExcelCols;
        }

        // "A1:C10", "c10:a1" (put in order) or one cell "B3". Sheet names and whole columns are not ranges here.
        internal static bool ParseRange(string text, out int top, out int left, out int bottom, out int right)
        {
            top = left = bottom = right = 0;
            var parts = (text ?? "").Split(':');
            if (parts.Length > 2) return false;
            int r1, c1, r2, c2;
            if (!ParseCell(parts[0], out r1, out c1)) return false;
            if (parts.Length == 1) { r2 = r1; c2 = c1; }
            else if (!ParseCell(parts[1], out r2, out c2)) return false;
            top = Math.Min(r1, r2); bottom = Math.Max(r1, r2);
            left = Math.Min(c1, c2); right = Math.Max(c1, c2);
            return true;
        }

        internal static string Address(int row, int col, int rows, int cols)
        {
            string first = Column(col) + row;
            if (rows <= 1 && cols <= 1) return first;
            return first + ":" + Column(col + Math.Max(cols, 1) - 1) + (row + Math.Max(rows, 1) - 1);
        }

        // The first row a new table goes to: row 1 of an empty sheet, otherwise the first empty row under
        // the used area, one more when the new block becomes an Excel table (tables must not touch).
        internal static int NextRow(int usedTop, int usedRows, bool empty, bool gap)
        {
            if (empty || usedRows <= 0) return 1;
            return usedTop + usedRows + (gap ? 1 : 0);
        }

        internal static bool Fits(int row, int col, int rows, int cols)
        {
            return row >= 1 && col >= 1 && rows >= 1 && cols >= 1 &&
                   (long)row + rows - 1 <= ExcelRows && (long)col + cols - 1 <= ExcelCols;
        }

        // How many rows of a block cols wide stay within the cell limit.
        internal static int ClipRows(int rows, int cols, int maxCells)
        {
            if (rows <= 0 || cols <= 0) return 0;
            return Math.Min(rows, Math.Max(1, maxCells / cols));
        }

        // A value as it goes into a cell. Text that Excel would run as a formula (=, +, -, @ not followed by
        // a number) gets Excel's own text mark, so a cell can never hold a formula or a DDE call from Lucy.
        internal static object Cell(object value)
        {
            if (value == null || value is double || value is bool) return value;
            if (value is int || value is long || value is float) return Convert.ToDouble(value, CultureInfo.InvariantCulture);
            string text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
            if (text.Length > MaxCellText) text = text.Substring(0, MaxCellText);
            return Risky(text) ? "'" + text : text;
        }

        internal static bool Risky(string text)
        {
            if (String.IsNullOrEmpty(text)) return false;
            char first = text[0];
            if (first == '=' || first == '@' || first == '\t' || first == '\r' || first == '\n') return true;
            if (first != '+' && first != '-') return false;
            double number;
            return !Double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number);
        }

        // The rows as a rectangle for Range.Value2 (short rows are padded with empty cells).
        internal static object[,] Grid(IList<List<object>> rows, out int width)
        {
            width = 0;
            foreach (var row in rows) width = Math.Max(width, row.Count);
            var grid = new object[rows.Count, Math.Max(width, 1)];
            for (int r = 0; r < rows.Count; r++)
                for (int c = 0; c < rows[r].Count; c++) grid[r, c] = Cell(rows[r][c]);
            return grid;
        }

        // A JSON value as table rows: a list of lists of strings, numbers, booleans or nulls, within the limits.
        internal static List<List<object>> Rows(object value, out string error)
        {
            error = null;
            var list = value as List<object>;
            if (list == null || list.Count == 0) { error = "rows must be a non-empty array of arrays."; return null; }
            if (list.Count > MaxRows) { error = "At most " + MaxRows + " rows."; return null; }
            var rows = new List<List<object>>();
            foreach (object item in list)
            {
                var row = item as List<object>;
                if (row == null) { error = "Each row must be an array."; return null; }
                if (row.Count > MaxCols) { error = "At most " + MaxCols + " columns."; return null; }
                foreach (object cell in row)
                {
                    if (cell != null && !(cell is string) && !(cell is double) && !(cell is bool)) { error = "Cells must be strings, numbers, booleans or null."; return null; }
                    var text = cell as string;
                    if (text != null && text.Length > MaxCellText) { error = "A cell holds at most " + MaxCellText + " characters."; return null; }
                }
                rows.Add(new List<object>(row));
            }
            int width = 0;
            foreach (var row in rows) width = Math.Max(width, row.Count);
            if (width == 0) { error = "rows are empty."; return null; }
            return rows;
        }

        // --- CSV ---------------------------------------------------------------------------------

        // Excel opens a CSV with the list separator of the user's region: ";" where the decimal mark is a comma (it-IT).
        internal static char Separator(CultureInfo culture)
        {
            return culture.NumberFormat.NumberDecimalSeparator == "," ? ';' : ',';
        }

        internal static string CsvField(object value, char separator, CultureInfo culture)
        {
            object cell = Cell(value);
            if (cell == null) return "";
            if (cell is bool) return (bool)cell ? "TRUE" : "FALSE";
            string text = cell is double ? ((double)cell).ToString("R", culture) : (string)cell;
            if (text.IndexOf(separator) >= 0 || text.IndexOf('"') >= 0 || text.IndexOf('\n') >= 0 || text.IndexOf('\r') >= 0 ||
                text.StartsWith(" ", StringComparison.Ordinal) || text.EndsWith(" ", StringComparison.Ordinal))
                return "\"" + text.Replace("\"", "\"\"") + "\"";
            return text;
        }

        // Lines end with CRLF, as Excel writes them.
        internal static string CsvText(IList<List<object>> rows, char separator, CultureInfo culture)
        {
            var text = new StringBuilder();
            foreach (var row in rows)
            {
                for (int c = 0; c < row.Count; c++)
                {
                    if (c > 0) text.Append(separator);
                    text.Append(CsvField(row[c], separator, culture));
                }
                text.Append("\r\n");
            }
            return text.ToString();
        }

        // The separator an existing file uses, from its first line (outside quotes).
        internal static char DetectSeparator(string text, char fallback)
        {
            int semicolons = 0, commas = 0, tabs = 0;
            bool quoted = false;
            foreach (char c in text ?? "")
            {
                if (c == '"') quoted = !quoted;
                else if (quoted) continue;
                else if (c == '\n' || c == '\r') break;
                else if (c == ';') semicolons++;
                else if (c == ',') commas++;
                else if (c == '\t') tabs++;
            }
            if (semicolons == 0 && commas == 0 && tabs == 0) return fallback;
            if (tabs > semicolons && tabs > commas) return '\t';
            return semicolons >= commas ? ';' : ',';
        }

        // What to append to an existing CSV: the new rows, after a line break if the file does not end with one.
        internal static string CsvAppend(string existing, IList<List<object>> rows, char separator, CultureInfo culture)
        {
            string lead = String.IsNullOrEmpty(existing) || existing.EndsWith("\n", StringComparison.Ordinal) ? "" : "\r\n";
            return lead + CsvText(rows, separator, culture);
        }

        // Reads CSV text into rows of strings (quotes and doubled quotes, CRLF or LF).
        internal static List<List<object>> ReadCsv(string text, char separator, int maxCells)
        {
            var rows = new List<List<object>>();
            var row = new List<object>();
            var field = new StringBuilder();
            bool quoted = false, any = false;
            int cells = 0;
            if (text != null && text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);
            for (int i = 0; text != null && i < text.Length; i++)
            {
                char c = text[i];
                if (quoted)
                {
                    if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else if (c == '"') quoted = false;
                    else field.Append(c);
                    continue;
                }
                if (c == '"') { quoted = true; any = true; }
                else if (c == separator) { row.Add(field.ToString()); field.Clear(); any = true; }
                else if (c == '\r' || c == '\n')
                {
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                    if (any || field.Length > 0) row.Add(field.ToString());
                    field.Clear();
                    any = false;
                    rows.Add(row);
                    cells += row.Count;
                    row = new List<object>();
                    if (cells >= maxCells) return rows;
                }
                else { field.Append(c); any = true; }
            }
            if (any || field.Length > 0) { row.Add(field.ToString()); rows.Add(row); }
            return rows;
        }

        // The part of rows inside a 1-based range (missing cells are null).
        internal static List<List<object>> Slice(IList<List<object>> rows, int top, int left, int bottom, int right)
        {
            var slice = new List<List<object>>();
            for (int r = top; r <= bottom && r <= rows.Count; r++)
            {
                var line = new List<object>();
                for (int c = left; c <= right; c++) line.Add(c <= rows[r - 1].Count ? rows[r - 1][c - 1] : null);
                slice.Add(line);
            }
            return slice;
        }
    }

    // The arguments of the background MCP tools, checked by LucyMcp.exe before they reach Lucy and again
    // by Lucy. Returns null when fine, otherwise a sentence for the external assistant.
    internal static class JobArgs
    {
        internal const int MaxSubject = 255, MaxBody = 20000, MaxTo = 1000, MaxPath = 260;
        private static readonly Regex BadSheet = new Regex(@"[\[\]:*?/\\]");

        internal static string Validate(string tool, IDictionary<string, object> args)
        {
            switch (tool)
            {
                case "draft_email":
                    return Only(args, "to", "subject", "body") ??
                           Text(args, "subject", true, MaxSubject) ?? Text(args, "body", true, MaxBody) ?? Text(args, "to", false, MaxTo);
                case "excel_read":
                {
                    string error = Only(args, "file", "sheet", "range") ?? Text(args, "file", true, MaxPath) ?? Sheet(args) ?? Text(args, "range", false, 30);
                    if (error != null) return error;
                    string range = MiniJson.Str(args, "range") ?? "";
                    int top, left, bottom, right;
                    if (range.Length == 0) return null;
                    if (!Sheets.ParseRange(range, out top, out left, out bottom, out right)) return "range must look like A1:C10.";
                    if ((long)(bottom - top + 1) * (right - left + 1) > Sheets.MaxReadCells) return "At most " + Sheets.MaxReadCells + " cells at a time.";
                    return null;
                }
                case "excel_write":
                {
                    string error = Only(args, "file", "sheet", "cell", "rows", "as_table") ?? Text(args, "file", true, MaxPath) ?? Sheet(args) ?? Text(args, "cell", false, 12);
                    if (error != null) return error;
                    object table;
                    if (args.TryGetValue("as_table", out table) && !(table is bool)) return "as_table must be true or false.";
                    if (!args.TryGetValue("rows", out table)) return "rows is required.";
                    var rows = Sheets.Rows(table, out error);
                    if (rows == null) return error;
                    string cell = MiniJson.Str(args, "cell") ?? "";
                    int row, col;
                    if (cell.Length > 0)
                    {
                        if (!Sheets.ParseCell(cell, out row, out col)) return "cell must look like B3.";
                        int width;
                        Sheets.Grid(rows, out width);
                        if (!Sheets.Fits(row, col, rows.Count, width)) return "The rows do not fit in the sheet from " + cell + ".";
                    }
                    return null;
                }
                case "background_status":
                    return Only(args);
            }
            return null;
        }

        private static string Only(IDictionary<string, object> args, params string[] names)
        {
            foreach (var key in args.Keys)
                if (Array.IndexOf(names, key) < 0) return "Unknown argument: " + key + ".";
            return null;
        }

        private static string Text(IDictionary<string, object> args, string name, bool required, int max)
        {
            object value;
            if (!args.TryGetValue(name, out value) || value == null) return required ? name + " is required." : null;
            var text = value as string;
            if (text == null) return name + " must be a string.";
            if (required && text.Trim().Length == 0) return name + " must not be empty.";
            if (text.Length > max) return name + " is longer than " + max + " characters.";
            return null;
        }

        private static string Sheet(IDictionary<string, object> args)
        {
            string error = Text(args, "sheet", false, 31);
            if (error != null) return error;
            string sheet = MiniJson.Str(args, "sheet") ?? "";
            return BadSheet.IsMatch(sheet) ? "sheet names cannot contain [ ] : * ? / \\." : null;
        }
    }
}
