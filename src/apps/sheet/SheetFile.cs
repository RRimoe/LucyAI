using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace LucyAI.Apps.Sheet
{
    // Reads and writes .xlsx (and .xlsm) and .csv. An opened file is kept as it was: saving replaces only the
    // cells, the widths and the styles that changed, so charts, macros and prints set up in Excel stay there.
    internal static class SheetFile
    {
        internal const long MaxFile = 24L * 1024 * 1024, MaxPart = 200L * 1024 * 1024;
        private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main",
                             Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships",
                             PackageRel = "http://schemas.openxmlformats.org/package/2006/relationships",
                             Types = "http://schemas.openxmlformats.org/package/2006/content-types";
        private static readonly DateTimeOffset Stamp = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        private static readonly XmlReaderSettings Safe = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreProcessingInstructions = true };

        internal static bool Text(string path)
        {
            string ext = (Path.GetExtension(path) ?? "").ToLowerInvariant();
            return ext == ".csv" || ext == ".tsv" || ext == ".txt";
        }

        internal static SheetBook Open(string path)
        {
            byte[] bytes;
            // Excel may have it open: reading is still fine.
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (file.Length > MaxFile) throw TooBig();
                bytes = new byte[file.Length];
                for (int at = 0, got; at < bytes.Length; at += got) if ((got = file.Read(bytes, at, bytes.Length - at)) == 0) throw new EndOfStreamException();
            }
            return Text(path) ? FromCsv(bytes, Path.GetFileNameWithoutExtension(path)) : FromXlsx(bytes);
        }

        private static SheetRefusal TooBig()
        {
            return new SheetRefusal(Lang.T("Questo file è troppo grande per il mio foglio: aprilo con Excel.", "This file is too big for my spreadsheet: open it in Excel."));
        }

        // --- .csv ------------------------------------------------------------------------------------

        internal static SheetBook FromCsv(byte[] bytes, string name)
        {
            string text;
            if (bytes.Length > 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) text = Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            else if (Array.IndexOf(bytes, (byte)0, 0, Math.Min(bytes.Length, 4000)) >= 0) throw new SheetRefusal(Lang.T("Questo non è un file CSV leggibile.", "This isn’t a readable CSV file."));
            else try { text = new UTF8Encoding(false, true).GetString(bytes); } catch (DecoderFallbackException) { text = Encoding.GetEncoding(1252).GetString(bytes); }
            var book = SheetBook.New();
            char separator = Sheets.DetectSeparator(text.TrimStart('\uFEFF'), Sheets.Separator(CultureInfo.CurrentCulture));
            var rows = Sheets.ReadCsv(text, separator, SheetBook.MaxCells + 1);
            book.Separator = separator;
            var locale = Numbers(book, separator);
            int cells = 0;
            for (int r = 0; r < rows.Count; r++)
                for (int c = 0; c < rows[r].Count; c++)
                {
                    string field = (string)rows[r][c];
                    if (field.Length == 0) continue;
                    if (++cells > SheetBook.MaxCells || r >= Sheets.ExcelRows || c >= Sheets.ExcelCols) throw TooBig();
                    string clean = SheetBook.Clean(field);
                    if (clean.Length > SheetBook.MaxText) clean = clean.Substring(0, SheetBook.MaxText);
                    SheetFormat format;
                    object value = SheetInput.Read(clean, locale, out format); // "=..." stays text: a file never brings formulas in this way
                    var style = format == null || !(value is double) ? SheetStyle.Plain : SheetStyle.Plain.With(s => s.Format = format);
                    book.Page.Cells[SheetPage.Key(r + 1, c + 1)] = new SheetCell(value, null, style) { Source = field };
                }
            string bare = Regex.Replace(name ?? "", @"[\[\]:*?/\\']", " ").Trim();
            if (bare.Length > 31) bare = bare.Substring(0, 31).Trim();
            if (SheetBook.BadName(bare) == null) book.Page.Name = bare;
            book.Page.Touched();
            Fit(book, book.Page);
            return book;
        }

        // Where commas divide the fields, the decimal mark is the point whatever this PC uses.
        private static SheetLocale Numbers(SheetBook book, char separator)
        {
            return separator == ',' && book.Locale.Decimal == ',' ? new SheetLocale('.', ',', book.Locale.Italian, book.Locale.DayFirst) : book.Locale;
        }

        // own: back to the .csv it came from, with its separator. Otherwise the one Excel expects on this PC.
        internal static byte[] ToCsv(SheetBook book, SheetPage page, bool own = false)
        {
            var text = new StringBuilder();
            char separator = own && book.Separator != 0 ? book.Separator : Sheets.Separator(CultureInfo.CurrentCulture);
            var locale = Numbers(book, separator);
            var used = page.Used;
            for (int r = 1; used != null && r <= used.Bottom; r++)
            {
                for (int c = 1; c <= used.Right; c++)
                {
                    if (c > 1) text.Append(separator);
                    var cell = page.At(r, c);
                    if (cell == null || cell.Empty) continue;
                    object value = book.Value(page, r, c);
                    string field;
                    if (cell.Source != null && separator == book.Separator) field = cell.Source;
                    else if (value is double && !cell.Style.Format.Dated)
                    {
                        // The number itself, not its rounded look.
                        field = SheetLocale.Exact((double)value);
                        if (field.IndexOf('E') < 0) field = SheetLocale.Exact(SheetMath.Round((double)value, 12));
                        if (locale.Decimal == ',') field = field.Replace('.', ',');
                    }
                    else field = cell.Style.Format.Show(value, locale);
                    if (field.IndexOf(separator) >= 0 || field.IndexOfAny(new[] { '"', '\n', '\r' }) >= 0 || field.StartsWith(" ") || field.EndsWith(" "))
                        field = "\"" + field.Replace("\"", "\"\"") + "\"";
                    text.Append(field);
                }
                text.Append("\r\n");
            }
            return new UTF8Encoding(true).GetPreamble().Concat(new UTF8Encoding(false).GetBytes(text.ToString())).ToArray();
        }

        // Column widths that show the content, for sheets that bring none.
        internal static void Fit(SheetBook book, SheetPage page)
        {
            var widths = new SortedDictionary<int, int>();
            foreach (var pair in page.Cells)
            {
                int row = SheetPage.RowOf(pair.Key), col = SheetPage.ColOf(pair.Key);
                if (row > 200 || pair.Value.Empty) continue;
                int length = book.Show(page, row, col).Split('\n').Max(l => l.Length), old;
                if (!widths.TryGetValue(col, out old) || length > old) widths[col] = length;
            }
            page.Spans.Clear();
            foreach (var pair in widths)
                if (pair.Value > 9) page.Spans.Add(new SheetSpan { Min = pair.Key, Max = pair.Key, Width = Math.Min(pair.Value + 2, 45) });
        }

        // --- .xlsx: reading --------------------------------------------------------------------------

        // Bytes of a part, never more than MaxPart: a small file can hide a huge one.
        private static byte[] Bytes(ZipArchiveEntry entry)
        {
            using (var from = entry.Open())
            using (var to = new MemoryStream())
            {
                var buffer = new byte[81920];
                for (int got; (got = from.Read(buffer, 0, buffer.Length)) > 0;)
                {
                    to.Write(buffer, 0, got);
                    if (to.Length > MaxPart) throw TooBig();
                }
                return to.ToArray();
            }
        }

        private static XDocument Xml(ZipArchive zip, string name)
        {
            var entry = Entry(zip, name);
            if (entry == null) return null;
            using (var reader = XmlReader.Create(new MemoryStream(Bytes(entry)), Safe)) return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }

        private static ZipArchiveEntry Entry(ZipArchive zip, string name)
        {
            return zip.Entries.FirstOrDefault(e => String.Equals(e.FullName.Replace('\\', '/').TrimStart('/'), name, StringComparison.OrdinalIgnoreCase));
        }

        private static IEnumerable<XElement> Kids(XElement parent, string name) { return parent == null ? Enumerable.Empty<XElement>() : parent.Elements().Where(e => e.Name.LocalName == name); }
        private static XElement Kid(XElement parent, string name) { return Kids(parent, name).FirstOrDefault(); }
        private static string Attr(XElement element, string name) { var a = element == null ? null : element.Attributes().FirstOrDefault(x => x.Name.LocalName == name); return a == null ? null : a.Value; }
        private static int Int(string text, int other) { int value; return Int32.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) ? value : other; }
        private static bool On(string text) { return text == "1" || text == "true"; }

        private static string RelsOf(string part)
        {
            int slash = part.LastIndexOf('/');
            return part.Substring(0, slash + 1) + "_rels/" + part.Substring(slash + 1) + ".rels";
        }

        private static string Resolve(string part, string target)
        {
            if (target.StartsWith("/")) return target.TrimStart('/');
            var folders = part.Split('/').ToList();
            folders.RemoveAt(folders.Count - 1);
            foreach (string piece in target.Split('/'))
            {
                if (piece == "..") { if (folders.Count > 0) folders.RemoveAt(folders.Count - 1); }
                else if (piece != ".") folders.Add(piece);
            }
            return String.Join("/", folders);
        }

        // Id -> (type, part) of the relationships of a part.
        private static Dictionary<string, KeyValuePair<string, string>> Links(ZipArchive zip, string part)
        {
            var links = new Dictionary<string, KeyValuePair<string, string>>();
            var rels = Xml(zip, RelsOf(part));
            if (rels == null) return links;
            foreach (var r in Kids(rels.Root, "Relationship"))
            {
                string id = Attr(r, "Id"), type = Attr(r, "Type") ?? "", target = Attr(r, "Target");
                if (id == null || target == null) continue;
                links[id] = new KeyValuePair<string, string>(type.Substring(type.LastIndexOf('/') + 1), Attr(r, "TargetMode") == "External" ? target : Resolve(part, target));
            }
            return links;
        }

        private static string WorkbookPart(ZipArchive zip)
        {
            var rels = Xml(zip, "_rels/.rels");
            var link = rels == null ? null : Kids(rels.Root, "Relationship").FirstOrDefault(r => (Attr(r, "Type") ?? "").EndsWith("/officeDocument"));
            return link == null ? "xl/workbook.xml" : (Attr(link, "Target") ?? "").TrimStart('/');
        }

        internal static SheetBook FromXlsx(byte[] bytes)
        {
            if (bytes.Length > 8 && bytes[0] == 0xD0 && bytes[1] == 0xCF)
                throw new SheetRefusal(Lang.T("È un vecchio file .xls, oppure è protetto da password: aprilo con Excel e salvalo come .xlsx senza password.", "It is an old .xls file, or it has a password: open it in Excel and save it as .xlsx without one."));
            try { using (var zip = new ZipArchive(new MemoryStream(bytes, false), ZipArchiveMode.Read)) return Read(zip, bytes); }
            catch (Exception e)
            {
                if (e is InvalidDataException || e is XmlException || e is FormatException || e is OverflowException || e is NullReferenceException || e is ArgumentException)
                    throw new SheetRefusal(Lang.T("Questo file Excel è danneggiato o non è un .xlsx.", "This Excel file is damaged or isn’t an .xlsx."));
                throw;
            }
        }

        private static SheetBook Read(ZipArchive zip, byte[] bytes)
        {
            string main = WorkbookPart(zip);
            var workbook = Xml(zip, main);
            if (workbook == null || workbook.Root.Name.LocalName != "workbook") throw new InvalidDataException();
            var links = Links(zip, main);
            if (On(Attr(Kid(workbook.Root, "workbookPr"), "date1904")))
                throw new SheetRefusal(Lang.T("Questo file usa le date dei vecchi Mac: aprilo con Excel.", "This file uses old Mac dates: open it in Excel."));
            var book = new SheetBook { Package = bytes, Named = Kids(Kid(workbook.Root, "definedNames"), "definedName").Any() || Kid(workbook.Root, "externalReferences") != null };
            var shared = Strings(zip, links.Values.Where(l => l.Key == "sharedStrings").Select(l => l.Value).FirstOrDefault());
            var styles = Styles(zip, links.Values.Where(l => l.Key == "styles").Select(l => l.Value).FirstOrDefault(), links.Values.Where(l => l.Key == "theme").Select(l => l.Value).FirstOrDefault());
            int left = SheetBook.MaxCells;
            var formulas = new List<Tuple<SheetPage, long, XElement, object>>();
            foreach (var sheet in Kids(Kid(workbook.Root, "sheets"), "sheet"))
            {
                KeyValuePair<string, string> link;
                string id = sheet.Attributes().Where(a => a.Name.LocalName == "id").Select(a => a.Value).FirstOrDefault();
                if (id == null || !links.TryGetValue(id, out link) || link.Key != "worksheet") continue; // a chart sheet stays in the file
                var page = new SheetPage { Id = "s" + book.NextId++, Name = Attr(sheet, "name") ?? "", Part = link.Value, Hidden = (Attr(sheet, "state") ?? "visible") != "visible" };
                var entry = Entry(zip, link.Value);
                if (entry == null) throw new InvalidDataException();
                using (var reader = XmlReader.Create(new MemoryStream(Bytes(entry)), Safe)) Sheet(reader, page, shared, styles, formulas, ref left);
                foreach (var part in Links(zip, link.Value).Values)
                {
                    if (part.Key == "table") Table(Xml(zip, part.Value), page);
                    if (part.Key == "table" || part.Key == "drawing" || part.Key == "pivotTable" || part.Key == "comments" || part.Key == "vmlDrawing" || part.Key == "threadedComment" || part.Key == "queryTable")
                        page.Rigid = Fixed();
                }
                book.Pages.Add(page);
            }
            if (book.Pages.Count == 0) throw new InvalidDataException();
            int active = Int(Attr(Kid(Kid(workbook.Root, "bookViews"), "workbookView"), "activeTab"), 0);
            string wanted = Kids(Kid(workbook.Root, "sheets"), "sheet").Skip(Math.Max(0, active)).Select(s => Attr(s, "name")).FirstOrDefault();
            book.Page = book.Find(wanted ?? "") ?? book.Pages.FirstOrDefault(p => !p.Hidden) ?? book.Pages[0];
            if (book.Page.Hidden) book.Page = book.Pages.FirstOrDefault(p => !p.Hidden) ?? book.Page;
            Formulas(book, formulas);
            foreach (var page in book.Pages) page.Touched();
            Distrust(book, formulas);
            return book;
        }

        private static string Fixed()
        {
            return Lang.T("Questo foglio ha tabelle, grafici, commenti o regole di Excel che non so spostare: posso cambiare le celle, ma righe e colonne vanno aggiunte o tolte in Excel.",
                          "This sheet has Excel tables, charts, comments or rules I can’t move: I can change cells, but add or remove rows and columns in Excel.");
        }

        private static void Table(XDocument table, SheetPage page)
        {
            int top, left, bottom, right;
            if (table == null || Int(Attr(table.Root, "headerRowCount"), 1) == 0 || !Sheets.ParseRange(Attr(table.Root, "ref"), out top, out left, out bottom, out right)) return;
            page.Headers.Add(new SheetArea(top, left, top, right));
        }

        private static List<string> Strings(ZipArchive zip, string part)
        {
            var strings = new List<string>();
            var entry = part == null ? null : Entry(zip, part);
            if (entry == null) return strings;
            long size = 0;
            using (var reader = XmlReader.Create(new MemoryStream(Bytes(entry)), Safe))
            {
                reader.MoveToContent();
                reader.Read();
                while (!reader.EOF)
                {
                    if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "si") { reader.Read(); continue; }
                    string text = Runs((XElement)XNode.ReadFrom(reader));
                    strings.Add(text);
                    if ((size += text.Length) > MaxPart / 4) throw TooBig();
                }
            }
            return strings;
        }

        // The text of a string item, plain or in formatted runs (phonetic hints left out).
        private static string Runs(XElement item)
        {
            var text = new StringBuilder();
            foreach (var kid in item.Elements())
            {
                if (kid.Name.LocalName == "t") text.Append(kid.Value);
                else if (kid.Name.LocalName == "r") foreach (var t in Kids(kid, "t")) text.Append(t.Value);
            }
            return text.ToString();
        }

        private static void Sheet(XmlReader reader, SheetPage page, List<string> shared, List<SheetStyle> styles, List<Tuple<SheetPage, long, XElement, object>> formulas, ref int left)
        {
            reader.MoveToContent();
            if (reader.LocalName != "worksheet") throw new InvalidDataException();
            reader.Read();
            while (!reader.EOF)
            {
                if (reader.NodeType != XmlNodeType.Element) { reader.Read(); continue; }
                switch (reader.LocalName)
                {
                    case "sheetData":
                        if (reader.IsEmptyElement) { reader.Read(); break; }
                        Rows(reader, page, shared, styles, formulas, ref left);
                        break;
                    case "cols":
                        foreach (var col in Kids((XElement)XNode.ReadFrom(reader), "col"))
                        {
                            double width;
                            Double.TryParse(Attr(col, "width"), NumberStyles.Float, CultureInfo.InvariantCulture, out width);
                            page.Spans.Add(new SheetSpan { Min = Int(Attr(col, "min"), 1), Max = Int(Attr(col, "max"), 1), Width = width, Hidden = On(Attr(col, "hidden")), Xf = Int(Attr(col, "style"), -1) });
                        }
                        break;
                    case "mergeCells":
                        foreach (var merge in Kids((XElement)XNode.ReadFrom(reader), "mergeCell"))
                        {
                            int top, l, bottom, right;
                            if (Sheets.ParseRange(Attr(merge, "ref"), out top, out l, out bottom, out right)) page.Merges.Add(new SheetArea(top, l, bottom, right));
                        }
                        break;
                    case "sheetProtection":
                        page.Locked = On(reader.GetAttribute("sheet"));
                        reader.Skip();
                        break;
                    case "conditionalFormatting": case "dataValidations": case "tableParts": case "drawing": case "legacyDrawing": case "extLst":
                    case "hyperlinks": case "autoFilter": case "sortState": case "rowBreaks": case "colBreaks": case "protectedRanges": case "scenarios": case "ignoredErrors": case "oleObjects": case "controls":
                        page.Rigid = Fixed();
                        reader.Skip();
                        break;
                    default: reader.Skip(); break;
                }
            }
        }

        private static void Rows(XmlReader reader, SheetPage page, List<string> shared, List<SheetStyle> styles, List<Tuple<SheetPage, long, XElement, object>> formulas, ref int left)
        {
            int row = 0, col = 0, depth = reader.Depth;
            reader.Read();
            while (!reader.EOF && reader.Depth > depth)
            {
                if (reader.NodeType != XmlNodeType.Element) { reader.Read(); continue; }
                if (reader.LocalName == "row")
                {
                    row = Int(reader.GetAttribute("r"), row + 1);
                    col = 0;
                    Dictionary<string, string> marks = null;
                    for (bool more = reader.MoveToFirstAttribute(); more; more = reader.MoveToNextAttribute())
                    {
                        if (reader.NamespaceURI.Length > 0 || reader.LocalName == "r" || reader.LocalName == "spans") continue;
                        if (marks == null) marks = new Dictionary<string, string>();
                        marks[reader.LocalName] = reader.Value;
                    }
                    if (marks != null) page.RowMarks[row] = marks;
                    reader.MoveToElement();
                    reader.Read();
                    continue;
                }
                if (reader.LocalName != "c") { reader.Skip(); continue; }
                int r, c;
                if (Sheets.ParseCell(reader.GetAttribute("r"), out r, out c)) { row = r; col = c; } else col++;
                if (row < 1 || row > Sheets.ExcelRows || col > Sheets.ExcelCols) throw new InvalidDataException();
                if (--left < 0) throw TooBig();
                string type = reader.GetAttribute("t") ?? "n", text = null;
                int xf = Int(reader.GetAttribute("s"), 0), index = -1;
                var style = xf >= 0 && xf < styles.Count ? styles[xf] : SheetStyle.Plain;
                XElement formula = null;
                if (reader.IsEmptyElement) reader.Read();
                else
                {
                    int inside = reader.Depth;
                    reader.Read();
                    while (reader.Depth > inside)
                    {
                        if (reader.NodeType != XmlNodeType.Element) { reader.Read(); continue; }
                        if (reader.LocalName == "v") text = reader.ReadElementContentAsString();
                        else if (reader.LocalName == "f") formula = (XElement)XNode.ReadFrom(reader);
                        else if (reader.LocalName == "is") text = Runs((XElement)XNode.ReadFrom(reader));
                        else reader.Skip();
                    }
                    reader.Read();
                }
                object value = null;
                if (text != null)
                    switch (type)
                    {
                        case "s":
                            index = Int(text, -1);
                            if (index < 0 || index >= shared.Count) throw new InvalidDataException();
                            value = shared[index];
                            break;
                        case "b": value = On(text.Trim()); break;
                        case "e": { SheetFault fault; int length; value = SheetLocale.FaultAt(text, 0, out fault, out length) ? fault : SheetFault.Value; break; }
                        case "str": case "inlineStr": value = text; break;
                        case "d":
                        {
                            DateTime when;
                            value = DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out when) ? when.ToOADate() : (object)text;
                            break;
                        }
                        default: if (text.Trim().Length > 0) value = Double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture); break;
                    }
                long key = SheetPage.Key(row, col);
                if (formula != null) formulas.Add(Tuple.Create(page, key, formula, value));
                page.Cells[key] = new SheetCell(value, null, style) { Shared = formula == null ? index : -1 };
            }
        }

        private static void Formulas(SheetBook book, List<Tuple<SheetPage, long, XElement, object>> formulas)
        {
            var masters = new Dictionary<string, Tuple<long, SheetNode>>();
            foreach (var one in formulas)
            {
                var page = one.Item1;
                var element = one.Item3;
                string kind = Attr(element, "t") ?? "normal", group = page.Part + "|" + Attr(element, "si");
                SheetNode node = null;
                if (kind == "normal" || kind == "shared")
                {
                    Tuple<long, SheetNode> master;
                    if (element.Value.Length > 0)
                    {
                        try { node = SheetParser.Parse(element.Value, SheetLocale.Xlsx); } catch (SheetSyntaxException) { }
                        if (node != null && !SheetFunctions.Knows(node)) node = null;
                        if (kind == "shared") masters[group] = Tuple.Create(one.Item2, node);
                    }
                    else if (masters.TryGetValue(group, out master) && master.Item2 != null)
                        node = master.Item2.Map(r => r.Moved(SheetPage.RowOf(one.Item2) - SheetPage.RowOf(master.Item1), SheetPage.ColOf(one.Item2) - SheetPage.ColOf(master.Item1)));
                }
                var cell = page.Cells[one.Item2];
                page.Cells[one.Item2] = node != null ? new SheetCell(null, node, cell.Style) : new SheetCell(cell.Value, null, cell.Style, element);
            }
        }

        // Where Excel had a result and Lucy finds an error, Excel is right: that formula is kept as it is.
        private static void Distrust(SheetBook book, List<Tuple<SheetPage, long, XElement, object>> formulas)
        {
            for (int pass = 0; pass < 20; pass++)
            {
                bool found = false;
                foreach (var one in formulas)
                {
                    var cell = one.Item1.Cells[one.Item2];
                    if (cell.Formula == null || one.Item4 == null || one.Item4 is SheetFault) continue;
                    if (!(book.Value(one.Item1, SheetPage.RowOf(one.Item2), SheetPage.ColOf(one.Item2)) is SheetFault)) continue;
                    // The first one to fail, not the ones that only read it.
                    bool inherited = false;
                    cell.Formula.Visit(n =>
                    {
                        var at = n as SheetRef;
                        if (at == null || at.Block) return;
                        var page = at.Sheet == null ? one.Item1 : book.Find(at.Sheet);
                        if (page != null && book.Value(page, at.Top, at.Left) is SheetFault) inherited = true;
                    });
                    if (inherited && pass < 10) continue;
                    var text = new XElement(XName.Get("f", Main), cell.Formula.Text(SheetLocale.Xlsx));
                    one.Item1.Cells[one.Item2] = new SheetCell(one.Item4, null, cell.Style, text);
                    found = true;
                }
                if (!found && pass != 9) { if (pass > 9) break; pass = 9; continue; }
                book.Version++;
            }
        }

        // --- styles ----------------------------------------------------------------------------------

        private static readonly Dictionary<int, string> BuiltIn = new Dictionary<int, string> {
            { 1, "0" }, { 2, "0.00" }, { 3, "#,##0" }, { 4, "#,##0.00" }, { 9, "0%" }, { 10, "0.00%" }, { 11, "0.00E+00" }, { 12, "# ?/?" }, { 13, "# ??/??" }, { 14, "m/d/yyyy" }, { 15, "d-mmm-yy" },
            { 16, "d-mmm" }, { 17, "mmm-yy" }, { 18, "h:mm AM/PM" }, { 19, "h:mm:ss AM/PM" }, { 20, "h:mm" }, { 21, "h:mm:ss" }, { 22, "m/d/yyyy h:mm" }, { 37, "#,##0" }, { 38, "#,##0" }, { 39, "#,##0.00" },
            { 40, "#,##0.00" }, { 45, "mm:ss" }, { 46, "[h]:mm:ss" }, { 47, "mm:ss.0" }, { 48, "##0.0E+0" }, { 49, "@" } };

        private static List<SheetStyle> Styles(ZipArchive zip, string part, string theme)
        {
            var styles = new List<SheetStyle>();
            var xml = part == null ? null : Xml(zip, part);
            if (xml == null) return styles;
            var colors = Theme(theme == null ? null : Xml(zip, theme));
            var codes = new Dictionary<int, string>(BuiltIn);
            foreach (var f in Kids(Kid(xml.Root, "numFmts"), "numFmt")) codes[Int(Attr(f, "numFmtId"), -1)] = Attr(f, "formatCode");
            var fonts = Kids(Kid(xml.Root, "fonts"), "font").ToList();
            var fills = Kids(Kid(xml.Root, "fills"), "fill").ToList();
            var formats = new Dictionary<string, SheetFormat>();
            int index = 0;
            foreach (var xf in Kids(Kid(xml.Root, "cellXfs"), "xf"))
            {
                var style = new SheetStyle { BaseXf = index++ };
                string code;
                codes.TryGetValue(Int(Attr(xf, "numFmtId"), 0), out code);
                code = code ?? "General";
                SheetFormat format;
                if (!formats.TryGetValue(code, out format)) formats[code] = format = SheetFormat.Read(code);
                style.Format = format;
                int font = Int(Attr(xf, "fontId"), 0), fill = Int(Attr(xf, "fillId"), 0);
                if (font >= 0 && font < fonts.Count)
                {
                    var b = Kid(fonts[font], "b");
                    var i = Kid(fonts[font], "i");
                    style.Bold = b != null && Attr(b, "val") != "0" && Attr(b, "val") != "false";
                    style.Italic = i != null && Attr(i, "val") != "0" && Attr(i, "val") != "false";
                    style.Ink = Color(Kid(fonts[font], "color"), colors);
                    if (style.Ink == 0) style.Ink = null;
                }
                if (fill >= 0 && fill < fills.Count)
                {
                    var pattern = Kid(fills[fill], "patternFill");
                    if (Attr(pattern, "patternType") == "solid") style.Fill = Color(Kid(pattern, "fgColor"), colors);
                }
                string align = Attr(Kid(xf, "alignment"), "horizontal");
                style.Align = align == "left" ? SheetAlign.Left : align == "center" || align == "centerContinuous" ? SheetAlign.Center : align == "right" ? SheetAlign.Right : SheetAlign.Auto;
                styles.Add(style);
            }
            return styles;
        }

        private static List<uint> Theme(XDocument theme)
        {
            var colors = new List<uint>();
            var scheme = theme == null ? null : theme.Descendants().FirstOrDefault(e => e.Name.LocalName == "clrScheme");
            foreach (string name in new[] { "lt1", "dk1", "lt2", "dk2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink" })
            {
                var one = Kid(scheme, name) == null ? null : Kid(scheme, name).Elements().FirstOrDefault();
                uint value;
                if (!UInt32.TryParse(Attr(one, "lastClr") ?? Attr(one, "val"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value)) value = name.StartsWith("lt") ? 0xFFFFFFu : 0;
                colors.Add(value & 0xFFFFFF);
            }
            return colors;
        }

        private static uint? Color(XElement color, List<uint> theme)
        {
            uint value;
            string rgb = Attr(color, "rgb");
            if (rgb != null && UInt32.TryParse(rgb, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value)) value &= 0xFFFFFF;
            else
            {
                int index = Int(Attr(color, "theme"), -1);
                if (index < 0 || index >= theme.Count) return null;
                value = theme[index];
            }
            double tint;
            if (!Double.TryParse(Attr(color, "tint"), NumberStyles.Float, CultureInfo.InvariantCulture, out tint) || tint == 0) return value;
            uint mixed = 0;
            for (int shift = 16; shift >= 0; shift -= 8)
            {
                double part = (value >> shift) & 0xFF;
                part = tint < 0 ? part * (1 + tint) : part + (255 - part) * tint;
                mixed |= (uint)Math.Max(0, Math.Min(255, Math.Round(part))) << shift;
            }
            return mixed;
        }

        // Adds to styles.xml what the cells need and gives each style its number.
        private sealed class Painter
        {
            private readonly XDocument xml;
            private readonly XNamespace ns;
            private readonly Dictionary<string, int> known = new Dictionary<string, int>();
            internal bool Changed;

            internal Painter(XDocument xml) { this.xml = xml; ns = xml.Root.Name.Namespace; }

            private XElement Group(string name, params string[] after)
            {
                var group = Kid(xml.Root, name);
                if (group != null) return group;
                group = new XElement(ns + name);
                var last = xml.Root.Elements().LastOrDefault(e => after.Contains(e.Name.LocalName));
                if (last != null) last.AddAfterSelf(group); else xml.Root.AddFirst(group);
                return group;
            }

            private static int Append(XElement group, XElement item)
            {
                var kids = group.Elements().ToList();
                for (int i = 0; i < kids.Count; i++) if (XNode.DeepEquals(kids[i], item)) return i;
                group.Add(item);
                group.SetAttributeValue("count", kids.Count + 1);
                return kids.Count;
            }

            internal int Of(SheetStyle style)
            {
                if (!style.Changed && style.BaseXf >= 0) return style.BaseXf;
                if (style == SheetStyle.Plain) return 0;
                int found;
                if (known.TryGetValue(style.Key, out found)) return found;
                Changed = true;
                var xfs = Group("cellXfs", "numFmts", "fonts", "fills", "borders", "cellStyleXfs");
                var from = xfs.Elements().ElementAtOrDefault(Math.Max(0, style.BaseXf));
                var xf = from == null ? new XElement(ns + "xf", new XAttribute("numFmtId", 0), new XAttribute("fontId", 0), new XAttribute("fillId", 0), new XAttribute("borderId", 0), new XAttribute("xfId", 0)) : new XElement(from);

                int format = -1;
                foreach (var pair in BuiltIn) if (pair.Value == style.Format.Code && format < 0) format = pair.Key;
                if (style.Format.Code == "General") format = 0;
                if (format < 0)
                {
                    var formats = Group("numFmts");
                    var same = formats.Elements().FirstOrDefault(f => Attr(f, "formatCode") == style.Format.Code);
                    if (same != null) format = Int(Attr(same, "numFmtId"), 0);
                    else
                    {
                        format = Math.Max(163, formats.Elements().Select(f => Int(Attr(f, "numFmtId"), 0)).DefaultIfEmpty(0).Max()) + 1;
                        Append(formats, new XElement(ns + "numFmt", new XAttribute("numFmtId", format), new XAttribute("formatCode", style.Format.Code)));
                    }
                }
                xf.SetAttributeValue("numFmtId", format);
                xf.SetAttributeValue("applyNumberFormat", 1);

                var fonts = Group("fonts", "numFmts");
                var oldFont = fonts.Elements().ElementAtOrDefault(Int(Attr(xf, "fontId"), 0));
                var font = oldFont == null ? new XElement(ns + "font", new XElement(ns + "sz", new XAttribute("val", 11)), new XElement(ns + "name", new XAttribute("val", "Calibri"))) : new XElement(oldFont);
                Switch(font, "i", style.Italic);
                Switch(font, "b", style.Bold);
                xf.SetAttributeValue("fontId", Append(fonts, font));
                xf.SetAttributeValue("applyFont", 1);

                if (style.Fill != null)
                {
                    var fills = Group("fills", "numFmts", "fonts");
                    var old = fills.Elements().ElementAtOrDefault(Int(Attr(xf, "fillId"), 0));
                    string rgb = "FF" + style.Fill.Value.ToString("X6");
                    // A theme colour that nobody touched stays a theme colour.
                    var pattern = Kid(old, "patternFill");
                    bool themed = Attr(pattern, "patternType") == "solid" && Attr(Kid(pattern, "fgColor"), "theme") != null && !style.Refilled;
                    if (!themed)
                    {
                        xf.SetAttributeValue("fillId", Append(fills, new XElement(ns + "fill", new XElement(ns + "patternFill", new XAttribute("patternType", "solid"),
                            new XElement(ns + "fgColor", new XAttribute("rgb", rgb)), new XElement(ns + "bgColor", new XAttribute("indexed", 64))))));
                        xf.SetAttributeValue("applyFill", 1);
                    }
                }
                else if (style.Refilled) xf.SetAttributeValue("fillId", 0);

                string align = style.Align == SheetAlign.Auto ? null : style.Align.ToString().ToLowerInvariant();
                var alignment = Kid(xf, "alignment");
                if (align != null && alignment == null) xf.AddFirst(alignment = new XElement(ns + "alignment"));
                string was = Attr(alignment, "horizontal");
                if (alignment != null && !(align == null && (was == "fill" || was == "justify" || was == "distributed" || was == "general")) && !(align == "center" && was == "centerContinuous")) alignment.SetAttributeValue("horizontal", align);
                if (align != null) xf.SetAttributeValue("applyAlignment", 1);
                int index = Append(xfs, xf);
                known[style.Key] = index;
                return index;
            }

            private void Switch(XElement font, string name, bool on)
            {
                var old = Kid(font, name);
                if (old != null && !on) old.Remove();
                else if (old == null && on) font.AddFirst(new XElement(ns + name));
                else if (old != null) old.SetAttributeValue("val", null);
            }
        }

        // --- .xlsx: writing --------------------------------------------------------------------------

        private static byte[] empty;

        // The smallest workbook Excel accepts: new books are written over it, like opened ones over themselves.
        private static byte[] Blank()
        {
            if (empty != null) return empty;
            using (var stream = new MemoryStream())
            {
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
                {
                    const string Head = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n";
                    Write(zip, "[Content_Types].xml", Head + "<Types xmlns=\"" + Types + "\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                        "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
                        "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/></Types>");
                    Write(zip, "_rels/.rels", Head + "<Relationships xmlns=\"" + PackageRel + "\"><Relationship Id=\"rId1\" Type=\"" + Rel + "/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
                    Write(zip, "xl/workbook.xml", Head + "<workbook xmlns=\"" + Main + "\" xmlns:r=\"" + Rel + "\"><sheets/></workbook>");
                    Write(zip, "xl/_rels/workbook.xml.rels", Head + "<Relationships xmlns=\"" + PackageRel + "\"><Relationship Id=\"rId1\" Type=\"" + Rel + "/styles\" Target=\"styles.xml\"/></Relationships>");
                    Write(zip, "xl/styles.xml", Head + "<styleSheet xmlns=\"" + Main + "\"><fonts count=\"1\"><font><sz val=\"11\"/><name val=\"Calibri\"/><family val=\"2\"/></font></fonts>" +
                        "<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>" +
                        "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>" +
                        "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
                        "<cellXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/></cellXfs>" +
                        "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>");
                }
                return empty = stream.ToArray();
            }
        }

        private static void Write(ZipArchive zip, string name, string text) { Write(zip, name, new UTF8Encoding(false).GetBytes(text)); }

        private static void Write(ZipArchive zip, string name, byte[] bytes)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.Fastest);
            entry.LastWriteTime = Stamp;
            using (var to = entry.Open()) to.Write(bytes, 0, bytes.Length);
        }

        private static byte[] Bytes(XDocument xml)
        {
            using (var stream = new MemoryStream())
            {
                using (var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false) })) xml.Save(writer);
                return stream.ToArray();
            }
        }

        // plain: a macro workbook saved as .xlsx must say so, and leaves the macros behind.
        internal static byte[] ToXlsx(SheetBook book, bool plain = false)
        {
            using (var from = new ZipArchive(new MemoryStream(book.Package ?? Blank(), false), ZipArchiveMode.Read))
            {
                string main = WorkbookPart(from);
                var workbook = Xml(from, main);
                var rels = Xml(from, RelsOf(main));
                var types = Xml(from, "[Content_Types].xml");
                XNamespace ns = workbook.Root.Name.Namespace, relNs = rels.Root.Name.Namespace, typeNs = types.Root.Name.Namespace;
                var links = Links(from, main);
                var parts = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase); // changed or new
                var gone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                string folder = main.Substring(0, main.LastIndexOf('/') + 1);

                string stylePart = links.Values.Where(l => l.Key == "styles").Select(l => l.Value).FirstOrDefault();
                var styles = stylePart == null ? null : Xml(from, stylePart);
                if (styles == null)
                {
                    using (var blank = new ZipArchive(new MemoryStream(Blank(), false), ZipArchiveMode.Read)) styles = Xml(blank, "xl/styles.xml");
                    stylePart = folder + "styles.xml";
                    Link(rels, types, relNs, typeNs, "styles", "styles.xml", "/" + stylePart, "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml");
                }
                var painter = new Painter(styles);

                // The old results are no longer good: Excel builds its own list again.
                foreach (var link in links.Where(l => l.Value.Key == "calcChain" || plain && l.Value.Key == "vbaProject").ToList())
                {
                    gone.Add(link.Value.Value);
                    if (link.Value.Key == "vbaProject") gone.Add(RelsOf(link.Value.Value));
                    Kids(rels.Root, "Relationship").First(r => Attr(r, "Id") == link.Key).Remove();
                    Untype(types, link.Value.Value);
                }
                if (plain)
                    foreach (var type in Kids(types.Root, "Override").Where(t => (Attr(t, "ContentType") ?? "").Contains("macroEnabled")))
                        type.SetAttributeValue("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml");

                var sheets = Kid(workbook.Root, "sheets");
                var old = new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase);
                foreach (var sheet in Kids(sheets, "sheet"))
                {
                    KeyValuePair<string, string> link;
                    if (links.TryGetValue(sheet.Attributes().First(a => a.Name.LocalName == "id").Value, out link) && link.Key == "worksheet") old[link.Value] = sheet;
                }
                int number = 0, sheetId = Kids(sheets, "sheet").Select(s => Int(Attr(s, "sheetId"), 0)).DefaultIfEmpty(0).Max();
                foreach (var page in book.Pages)
                {
                    XElement sheet;
                    if (page.Part != null && old.TryGetValue(page.Part, out sheet))
                    {
                        old.Remove(page.Part);
                        sheet.SetAttributeValue("name", page.Name);
                        parts[page.Part] = SheetXml(book, page, painter, Bytes(Entry(from, page.Part)));
                        continue;
                    }
                    string name;
                    do name = "worksheets/sheet" + ++number + ".xml"; while (Entry(from, folder + name) != null || parts.ContainsKey(folder + name));
                    string id = Link(rels, types, relNs, typeNs, "worksheet", name, "/" + folder + name, "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml");
                    sheets.Add(new XElement(ns + "sheet", new XAttribute("name", page.Name), new XAttribute("sheetId", ++sheetId), new XAttribute(XName.Get("id", Rel), id)));
                    parts[folder + name] = SheetXml(book, page, painter, new UTF8Encoding(false).GetBytes("<worksheet xmlns=\"" + Main + "\"><sheetData/></worksheet>"));
                }
                foreach (var pair in old)
                {
                    string id = pair.Value.Attributes().First(a => a.Name.LocalName == "id").Value;
                    pair.Value.Remove();
                    Kids(rels.Root, "Relationship").First(r => Attr(r, "Id") == id).Remove();
                    Untype(types, pair.Key);
                    gone.Add(pair.Key);
                    gone.Add(RelsOf(pair.Key));
                }
                // The tab in front, counted among all the sheets.
                int tab = Kids(sheets, "sheet").Select(s => Attr(s, "name")).ToList().IndexOf(book.Page.Name);
                var views = Kid(workbook.Root, "bookViews");
                if (views == null) sheets.AddBeforeSelf(views = new XElement(ns + "bookViews", new XElement(ns + "workbookView")));
                var view = Kid(views, "workbookView");
                if (view != null) { view.SetAttributeValue("activeTab", Math.Max(0, tab)); view.SetAttributeValue("firstSheet", null); }
                var calc = Kid(workbook.Root, "calcPr");
                if (calc == null)
                    workbook.Root.Elements().Last(e => new[] { "sheets", "functionGroups", "externalReferences", "definedNames" }.Contains(e.Name.LocalName)).AddAfterSelf(calc = new XElement(ns + "calcPr"));
                calc.SetAttributeValue("fullCalcOnLoad", 1);

                parts[main] = Bytes(workbook);
                parts[RelsOf(main)] = Bytes(rels);
                parts["[Content_Types].xml"] = Bytes(types);
                if (painter.Changed || Entry(from, stylePart) == null) parts[stylePart] = Bytes(styles);

                using (var stream = new MemoryStream())
                {
                    using (var to = new ZipArchive(stream, ZipArchiveMode.Create, true))
                    {
                        foreach (var entry in from.Entries)
                        {
                            string name = entry.FullName.Replace('\\', '/').TrimStart('/');
                            byte[] bytes;
                            if (name.EndsWith("/") || gone.Contains(name)) continue;
                            if (parts.TryGetValue(name, out bytes)) parts.Remove(name); else bytes = Bytes(entry);
                            Write(to, name, bytes);
                        }
                        foreach (var pair in parts) Write(to, pair.Key, pair.Value);
                    }
                    return stream.ToArray();
                }
            }
        }

        private static string Link(XDocument rels, XDocument types, XNamespace relNs, XNamespace typeNs, string type, string target, string part, string content)
        {
            int n = 1;
            while (Kids(rels.Root, "Relationship").Any(r => Attr(r, "Id") == "rId" + n)) n++;
            rels.Root.Add(new XElement(relNs + "Relationship", new XAttribute("Id", "rId" + n), new XAttribute("Type", Rel + "/" + type), new XAttribute("Target", target)));
            types.Root.Add(new XElement(typeNs + "Override", new XAttribute("PartName", part), new XAttribute("ContentType", content)));
            return "rId" + n;
        }

        private static void Untype(XDocument types, string part)
        {
            Kids(types.Root, "Override").Where(t => String.Equals((Attr(t, "PartName") ?? "").TrimStart('/'), part, StringComparison.OrdinalIgnoreCase)).ToList().ForEach(t => t.Remove());
        }

        // The sheet's XML again, with our cells, widths and merged cells in place of its own.
        private static byte[] SheetXml(SheetBook book, SheetPage page, Painter painter, byte[] old)
        {
            using (var stream = new MemoryStream())
            {
                using (var reader = XmlReader.Create(new MemoryStream(old), Safe))
                using (var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false) }))
                {
                    reader.MoveToContent();
                    string ns = reader.NamespaceURI;
                    writer.WriteStartElement(reader.Prefix, reader.LocalName, ns);
                    writer.WriteAttributes(reader, false);
                    bool hadCols = false;
                    reader.Read();
                    while (!reader.EOF)
                    {
                        if (reader.NodeType != XmlNodeType.Element) { reader.Read(); continue; }
                        switch (reader.LocalName)
                        {
                            case "dimension":
                                writer.WriteStartElement("dimension", ns);
                                writer.WriteAttributeString("ref", page.Used == null ? "A1" : page.Used.ToString());
                                writer.WriteEndElement();
                                reader.Skip();
                                break;
                            case "cols": Cols(writer, ns, page); hadCols = true; reader.Skip(); break;
                            case "sheetData":
                                if (!hadCols) Cols(writer, ns, page);
                                Data(writer, ns, book, page, painter);
                                reader.Skip();
                                break;
                            case "mergeCells":
                                if (page.Merges.Count > 0)
                                {
                                    writer.WriteStartElement("mergeCells", ns);
                                    writer.WriteAttributeString("count", page.Merges.Count.ToString(CultureInfo.InvariantCulture));
                                    foreach (var merge in page.Merges) { writer.WriteStartElement("mergeCell", ns); writer.WriteAttributeString("ref", merge.ToString()); writer.WriteEndElement(); }
                                    writer.WriteEndElement();
                                }
                                reader.Skip();
                                break;
                            default: writer.WriteNode(reader, false); break;
                        }
                    }
                    writer.WriteEndElement();
                }
                return stream.ToArray();
            }
        }

        private static void Cols(XmlWriter writer, string ns, SheetPage page)
        {
            if (page.Spans.Count == 0) return;
            writer.WriteStartElement("cols", ns);
            foreach (var span in page.Spans)
            {
                writer.WriteStartElement("col", ns);
                writer.WriteAttributeString("min", span.Min.ToString(CultureInfo.InvariantCulture));
                writer.WriteAttributeString("max", span.Max.ToString(CultureInfo.InvariantCulture));
                writer.WriteAttributeString("width", (span.Width > 0 ? span.Width : 9.140625).ToString("0.########", CultureInfo.InvariantCulture));
                if (span.Width > 0) writer.WriteAttributeString("customWidth", "1");
                if (span.Hidden) writer.WriteAttributeString("hidden", "1");
                if (span.Xf >= 0) writer.WriteAttributeString("style", span.Xf.ToString(CultureInfo.InvariantCulture));
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
        }

        private static void Data(XmlWriter writer, string ns, SheetBook book, SheetPage page, Painter painter)
        {
            var keys = page.Cells.Keys.ToArray();
            Array.Sort(keys);
            var rows = page.RowMarks.Keys.ToList();
            rows.Sort();
            // A shared formula Lucy could not read needs the cell that spells it out.
            var spelled = new HashSet<string>(page.Cells.Values.Where(c => c.Foreign != null && c.Foreign.Value.Length > 0 && Attr(c.Foreign, "si") != null).Select(c => Attr(c.Foreign, "si")));
            writer.WriteStartElement("sheetData", ns);
            int k = 0, m = 0;
            while (k < keys.Length || m < rows.Count)
            {
                int row = Math.Min(k < keys.Length ? SheetPage.RowOf(keys[k]) : Int32.MaxValue, m < rows.Count ? rows[m] : Int32.MaxValue);
                writer.WriteStartElement("row", ns);
                writer.WriteAttributeString("r", row.ToString(CultureInfo.InvariantCulture));
                if (m < rows.Count && rows[m] == row) foreach (var mark in page.RowMarks[rows[m++]]) writer.WriteAttributeString(mark.Key, mark.Value);
                for (; k < keys.Length && SheetPage.RowOf(keys[k]) == row; k++) Cell(writer, ns, book, page, painter, keys[k], spelled);
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
        }

        private static void Cell(XmlWriter writer, string ns, SheetBook book, SheetPage page, Painter painter, long key, HashSet<string> spelled)
        {
            var cell = page.Cells[key];
            int row = SheetPage.RowOf(key), col = SheetPage.ColOf(key), style = painter.Of(cell.Style);
            writer.WriteStartElement("c", ns);
            writer.WriteAttributeString("r", Sheets.Column(col) + row.ToString(CultureInfo.InvariantCulture));
            if (style > 0) writer.WriteAttributeString("s", style.ToString(CultureInfo.InvariantCulture));
            object value = book.Value(page, row, col);
            var text = value as string;
            if (text != null && !cell.Computed)
            {
                writer.WriteAttributeString("t", cell.Shared >= 0 ? "s" : "inlineStr");
                if (cell.Shared >= 0) writer.WriteElementString("v", ns, cell.Shared.ToString(CultureInfo.InvariantCulture));
                else
                {
                    writer.WriteStartElement("is", ns);
                    writer.WriteStartElement("t", ns);
                    if (text.Length > 0 && (Char.IsWhiteSpace(text[0]) || Char.IsWhiteSpace(text[text.Length - 1]) || text.IndexOf('\n') >= 0)) writer.WriteAttributeString("xml", "space", null, "preserve");
                    writer.WriteString(text);
                    writer.WriteEndElement();
                    writer.WriteEndElement();
                }
                writer.WriteEndElement();
                return;
            }
            string type = text != null ? "str" : value is bool ? "b" : value is SheetFault ? "e" : null;
            if (type != null) writer.WriteAttributeString("t", type);
            if (cell.Formula != null) writer.WriteElementString("f", ns, cell.Formula.Text(SheetLocale.Xlsx));
            else if (cell.Foreign != null && (cell.Foreign.Value.Length > 0 || Attr(cell.Foreign, "si") == null || spelled.Contains(Attr(cell.Foreign, "si"))))
            {
                writer.WriteStartElement("f", ns);
                foreach (var a in cell.Foreign.Attributes()) if (a.Name.NamespaceName.Length == 0 && !a.IsNamespaceDeclaration) writer.WriteAttributeString(a.Name.LocalName, a.Value);
                writer.WriteString(cell.Foreign.Value);
                writer.WriteEndElement();
            }
            if (value != null)
                writer.WriteElementString("v", ns, text ?? (value is bool ? (bool)value ? "1" : "0" : value is SheetFault ? (SheetFault)value == SheetFault.Circular ? "#REF!" : SheetLocale.Xlsx.Fault((SheetFault)value) : SheetLocale.Exact((double)value)));
            writer.WriteEndElement();
        }

        // --- to disk ---------------------------------------------------------------------------------

        // The old file stays whole until the new one is ready. Throws IOException when another program holds it.
        internal static void Put(string path, byte[] bytes)
        {
            string temp = path + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
            try
            {
                File.WriteAllBytes(temp, bytes);
                if (File.Exists(path)) File.Replace(temp, path, null, true); else File.Move(temp, path);
                temp = null;
            }
            finally { try { if (temp != null) File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
    }
}
