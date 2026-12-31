using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace LucyAI.Apps.Writer
{
    // 1.12: the pure part of Lucy's word processor: what a text document is, and how a .docx becomes one and back.
    // A .docx holds far more than this editor shows. So nothing is converted: every paragraph remembers where it
    // came from, an untouched one is written back exactly as it was, and a changed one keeps everything
    // but the change. What cannot be edited here is shown locked and goes back untouched.

    internal struct DocFormat : IEquatable<DocFormat>
    {
        internal bool Bold, Italic, Underline, Strike;
        internal double Size;                    // Points.
        internal string Font, Color, Mark, Link; // Colours as RRGGBB, "" for none.
        internal int Raise;                      // 1 superscript, -1 subscript.

        internal static DocFormat Plain { get { return new DocFormat { Size = 11, Font = "Calibri", Color = "", Mark = "", Link = "" }; } }

        internal static string Ink(string color) { return String.IsNullOrEmpty(color) || color == "000000" ? "" : color.ToUpperInvariant(); }

        public bool Equals(DocFormat o)
        {
            return Bold == o.Bold && Italic == o.Italic && Underline == o.Underline && Strike == o.Strike && Raise == o.Raise &&
                Math.Abs(Size - o.Size) < 0.26 && String.Equals(Font, o.Font, StringComparison.OrdinalIgnoreCase) &&
                Ink(Color) == Ink(o.Color) && (Mark ?? "") == (o.Mark ?? "") && (Link ?? "") == (o.Link ?? "");
        }

        public override bool Equals(object obj) { return obj is DocFormat && Equals((DocFormat)obj); }
        public override int GetHashCode() { return (Font ?? "").ToUpperInvariant().GetHashCode() ^ (Bold ? 1 : 0) ^ (Italic ? 2 : 0); }
    }

    // Some text with one look, or one object that travels as it is (Object is its key in the file).
    internal sealed class DocPiece
    {
        internal string Text = "", Object;
        internal DocFormat Format;
    }

    internal abstract class DocBlock { internal string Id; }

    internal sealed class DocPara : DocBlock
    {
        internal string Style = "", Align = "left", List = ""; // List: "", "bullet" or "number".
        internal int Level, Group, Start = 1;
        internal string Marker = ""; // decimal, lowerLetter… only for the screen.
        internal double Before, After, Left, First, Line; // Points, only for the screen. Line: a multiple, 0 when unset.
        internal readonly List<DocPiece> Pieces = new List<DocPiece>();

        internal string Text { get { return String.Concat(Pieces.Select(p => p.Object != null ? "\uFFFC" : p.Text)); } }

        internal DocPara Add(string text, DocFormat format)
        {
            var last = Pieces.Count == 0 ? null : Pieces[Pieces.Count - 1];
            if (text.Length == 0) return this;
            if (last != null && last.Object == null && last.Format.Equals(format)) last.Text += text;
            else Pieces.Add(new DocPiece { Text = text, Format = format });
            return this;
        }

        internal DocPara Copy()
        {
            var copy = new DocPara { Id = Id, Style = Style, Align = Align, List = List, Level = Level, Group = Group, Start = Start, Marker = Marker, Before = Before, After = After, Left = Left, First = First, Line = Line };
            copy.Pieces.AddRange(Pieces.Select(p => new DocPiece { Text = p.Text, Object = p.Object, Format = p.Format }));
            return copy;
        }

        internal bool Same(DocPara o)
        {
            if (Style != o.Style || Align != o.Align || List != o.List || (List.Length > 0 && Level != o.Level) || Pieces.Count != o.Pieces.Count) return false;
            for (int i = 0; i < Pieces.Count; i++)
                if (Pieces[i].Object != o.Pieces[i].Object || (Pieces[i].Object == null && (Pieces[i].Text != o.Pieces[i].Text || !Pieces[i].Format.Equals(o.Pieces[i].Format)))) return false;
            return true;
        }
    }

    internal sealed class DocLocked : DocBlock { }

    internal sealed class DocCell { internal string Id; internal int Span = 1; internal readonly List<DocBlock> Blocks = new List<DocBlock>(); }
    internal sealed class DocRow { internal string Id; internal readonly List<DocCell> Cells = new List<DocCell>(); }
    internal sealed class DocTable : DocBlock { internal readonly List<DocRow> Rows = new List<DocRow>(); }

    // What a locked object looks like on the screen.
    internal sealed class DocObject
    {
        internal string Kind, Text = ""; // image, table, revision, field, note, break, section, other
        internal byte[] Image;
        internal double Width, Height; // Points.
        internal bool Block;
    }

    internal sealed class DocxException : Exception { internal DocxException(string message) : base(message) { } }

    internal sealed class Docx
    {
        internal const long MaxBytes = 60L * 1024 * 1024, MaxUnpacked = 250L * 1024 * 1024;
        private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private static readonly XNamespace P = "http://schemas.openxmlformats.org/package/2006/relationships";
        private static readonly XNamespace T = "http://schemas.openxmlformats.org/package/2006/content-types";
        private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
        private const string RelBase = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";
        private const string MainType = "application/vnd.openxmlformats-officedocument.wordprocessingml.";

        // One character, or one object, of a paragraph in the file.
        private sealed class Atom
        {
            internal char Char;
            internal string Object;
            internal XElement Look, Shell; // Its run properties and the hyperlink around it.
            internal List<XElement> Before; // Bookmarks and comment marks just before it: no text, but not to be lost.
        }

        private sealed class Source
        {
            internal XElement Element;
            internal DocPara Model;
            internal List<Atom> Atoms;
            internal List<XElement> Tail;
        }

        private readonly List<KeyValuePair<string, byte[]>> parts = new List<KeyValuePair<string, byte[]>>();
        private readonly Dictionary<string, Source> paragraphs = new Dictionary<string, Source>();
        private readonly Dictionary<string, XElement> kept = new Dictionary<string, XElement>(); // Tables, rows, cells and locked blocks.
        private readonly Dictionary<string, XElement[]> inline = new Dictionary<string, XElement[]>();
        private readonly Dictionary<string, List<XElement>> leads = new Dictionary<string, List<XElement>>(); // Marks between two blocks.
        private readonly Dictionary<string, XElement> styles = new Dictionary<string, XElement>();
        private readonly Dictionary<string, string> targets = new Dictionary<string, string>(); // Relationship id -> target.
        internal readonly Dictionary<string, DocObject> Objects = new Dictionary<string, DocObject>();
        internal readonly List<DocBlock> Blocks = new List<DocBlock>();
        private string main, minor = "Calibri", major = "Calibri";
        private XDocument document, styleDoc, numberDoc, rels;
        private bool stylesChanged, numbersChanged, relsChanged;
        private int next, fieldDepth;

        // A4 with Word's Italian margins, unless the file says otherwise. Points.
        internal double PageWidth = 595.3, PageHeight = 841.9, MarginX = 56.7, MarginY = 70.85;
        internal bool Signed { get; private set; }
        internal bool Tracking { get; private set; }  // Word would record each change; this editor does not.
        internal bool Protected { get; private set; }

        private string NewId(string kind) { return kind + (++next).ToString(CultureInfo.InvariantCulture); }

        // --- opening ---------------------------------------------------------------------------------

        internal static Docx Open(byte[] data)
        {
            if (data.Length > 8 && data[0] == 0xD0 && data[1] == 0xCF && data[2] == 0x11 && data[3] == 0xE0)
                throw new DocxException(Lang.T("È protetto da password o è nel vecchio formato .doc. Aprilo in Word e salvalo come .docx senza password.",
                    "It has a password or uses the old .doc format. Open it in Word and save it as .docx without a password."));
            var doc = new Docx();
            try { doc.Load(data); }
            catch (DocxException) { throw; }
            catch (Exception e)
            {
                if (e is OutOfMemoryException) throw;
                throw new DocxException(Lang.T("Il file è danneggiato o non è un documento Word.", "The file is damaged or is not a Word document."));
            }
            return doc;
        }

        internal static Docx Blank()
        {
            var doc = new Docx();
            doc.Load(DocxBlank.Create());
            return doc;
        }

        private void Load(byte[] data)
        {
            long total = 0;
            using (var zip = new ZipArchive(new MemoryStream(data, false), ZipArchiveMode.Read))
                foreach (var entry in zip.Entries)
                {
                    using (var from = entry.Open())
                    using (var to = new MemoryStream())
                    {
                        // Counted while unpacking: the sizes written in the file cannot be trusted.
                        var buffer = new byte[81920];
                        for (int n; (n = from.Read(buffer, 0, buffer.Length)) > 0; to.Write(buffer, 0, n))
                            if ((total += n) > MaxUnpacked) throw new DocxException(Lang.T("Il documento è troppo grande per questo editor.", "The document is too big for this editor."));
                        parts.Add(new KeyValuePair<string, byte[]>(entry.FullName, to.ToArray()));
                    }
                }
            var top = Xml("_rels/.rels");
            var start = top.Root.Elements(P + "Relationship").FirstOrDefault(r => Attr(r, "Type").EndsWith("/officeDocument", StringComparison.Ordinal));
            main = Resolve("", Attr(start, "Target"));
            document = Xml(main);
            if (document.Root.Name != W + "document")
                throw new DocxException(document.Root.Name.LocalName == "document" ?
                    Lang.T("È salvato in «Open XML Strict». In Word scegli Salva con nome, Documento di Word (.docx).", "It is saved as “Strict Open XML”. In Word choose Save as, Word Document (.docx).") :
                    Lang.T("Non è un documento Word.", "It is not a Word document."));
            rels = Has(RelsName) ? Xml(RelsName) : new XDocument(new XElement(P + "Relationships"));
            foreach (var rel in rels.Root.Elements(P + "Relationship")) targets[Attr(rel, "Id")] = Attr(rel, "Target");
            styleDoc = Related("styles");
            numberDoc = Related("numbering");
            Theme(Related("theme"));
            if (styleDoc != null) foreach (var style in styleDoc.Root.Elements(W + "style")) styles[Attr(style, W + "styleId")] = style;
            var settings = Related("settings");
            if (settings != null)
            {
                Tracking = On(settings.Root, "trackRevisions");
                var guard = settings.Root.Element(W + "documentProtection");
                Protected = guard != null && Attr(guard, W + "enforcement").Length > 0 && Attr(guard, W + "enforcement") != "0" && Attr(guard, W + "enforcement") != "false";
            }
            Signed = parts.Any(p => p.Key.StartsWith("_xmlsignatures/", StringComparison.OrdinalIgnoreCase));
            var body = document.Root.Element(W + "body");
            var page = body.Element(W + "sectPr");
            if (page != null) Page(page);
            Read(body, Blocks, true);
            if (Blocks.Count == 0 || !(Blocks[Blocks.Count - 1] is DocPara)) Blocks.Add(new DocPara { Style = "" });
            SetStarts();
        }

        private string RelsName { get { int cut = main.LastIndexOf('/') + 1; return main.Substring(0, cut) + "_rels/" + main.Substring(cut) + ".rels"; } }

        private static string Resolve(string from, string target)
        {
            if (target.StartsWith("/", StringComparison.Ordinal)) return target.Substring(1);
            var path = from.Split('/').ToList();
            path.RemoveAt(path.Count - 1);
            foreach (string step in target.Split('/')) if (step == "..") { if (path.Count > 0) path.RemoveAt(path.Count - 1); } else if (step != ".") path.Add(step);
            return String.Join("/", path);
        }

        private bool Has(string name) { return parts.Any(p => p.Key == name); }
        private byte[] Part(string name) { return parts.FirstOrDefault(p => p.Key == name).Value; }

        private void Put(string name, byte[] data)
        {
            int at = parts.FindIndex(p => p.Key == name);
            var part = new KeyValuePair<string, byte[]>(name, data);
            if (at < 0) parts.Add(part); else parts[at] = part;
        }

        private XDocument Xml(string name)
        {
            var data = Part(name);
            if (data == null) throw new InvalidDataException(name);
            var rules = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using (var reader = XmlReader.Create(new MemoryStream(data, false), rules)) return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }

        private string RelatedName(string type)
        {
            var rel = rels.Root.Elements(P + "Relationship").FirstOrDefault(r => Attr(r, "Type") == RelBase + type);
            return rel == null ? null : Resolve(main, Attr(rel, "Target"));
        }

        private XDocument Related(string type)
        {
            string name = RelatedName(type);
            return name == null || !Has(name) ? null : Xml(name);
        }

        private void Theme(XDocument theme)
        {
            if (theme == null) return;
            var fonts = theme.Descendants(A + "fontScheme").FirstOrDefault();
            if (fonts == null) return;
            foreach (string which in new[] { "major", "minor" })
            {
                string name = Attr(fonts.Elements(A + (which + "Font")).Elements(A + "latin").FirstOrDefault(), "typeface");
                if (name.Length > 0) { if (which == "major") major = name; else minor = name; }
            }
        }

        private void Page(XElement section)
        {
            var size = section.Element(W + "pgSz");
            var edge = section.Element(W + "pgMar");
            double w = Twips(size, "w"), h = Twips(size, "h");
            if (w >= 150 && w <= 2000 && h >= 150 && h <= 2000) { PageWidth = w; PageHeight = h; }
            double x = Twips(edge, "left"), y = Twips(edge, "top");
            if (edge != null && x >= 0 && x < PageWidth / 3) MarginX = x;
            if (edge != null && Math.Abs(y) < PageHeight / 3) MarginY = Math.Abs(y);
        }

        private static string Attr(XElement e, XName name) { var a = e == null ? null : e.Attribute(name); return a == null ? "" : a.Value; }

        private static double Number(string text)
        {
            double n;
            return Double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out n) && !Double.IsInfinity(n) && !Double.IsNaN(n) ? n : 0;
        }

        private static int Whole(string text) { int n; return Int32.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n) ? n : 0; }
        private static double Twips(XElement e, string name) { return Number(Attr(e, W + name)) / 20; }

        private static bool On(XElement parent, string name)
        {
            var e = parent == null ? null : parent.Element(W + name);
            if (e == null) return false;
            string value = Attr(e, W + "val");
            return value != "0" && value != "false" && value != "off" && value != "none";
        }

        // --- blocks ----------------------------------------------------------------------------------

        private static readonly HashSet<string> Marks = new HashSet<string> { "bookmarkStart", "bookmarkEnd", "commentRangeStart", "commentRangeEnd",
            "permStart", "permEnd", "moveFromRangeStart", "moveFromRangeEnd", "moveToRangeStart", "moveToRangeEnd", "customXmlInsRangeStart", "customXmlInsRangeEnd",
            "customXmlDelRangeStart", "customXmlDelRangeEnd", "customXmlMoveFromRangeStart", "customXmlMoveFromRangeEnd", "customXmlMoveToRangeStart", "customXmlMoveToRangeEnd" };
        private static readonly HashSet<string> Revisions = new HashSet<string> { "ins", "del", "moveFrom", "moveTo", "rPrChange", "pPrChange", "tblPrChange", "trPrChange",
            "tcPrChange", "tblGridChange", "sectPrChange", "numberingChange", "cellIns", "cellDel", "cellMerge" };

        private void Read(XElement parent, List<DocBlock> into, bool body)
        {
            var waiting = new List<XElement>();
            foreach (var e in parent.Elements())
            {
                string name = e.Name.Namespace == W ? e.Name.LocalName : "";
                if (body && name == "sectPr" || name == "tcPr" || name == "proofErr") continue;
                if (Marks.Contains(name)) { waiting.Add(e); continue; }
                DocBlock block = name == "p" ? Paragraph(e) : name == "tbl" ? Table(e) : Lock(e, "other");
                if (waiting.Count > 0) { leads[block.Id] = waiting; waiting = new List<XElement>(); }
                into.Add(block);
            }
            if (waiting.Count > 0) leads["end" + (body ? "" : Attr(parent, "none") + NewId("x"))] = waiting;
        }

        private DocBlock Lock(XElement e, string kind)
        {
            string id = NewId("k");
            kept[id] = e;
            foreach (var mark in e.DescendantsAndSelf(W + "fldChar")) Field(mark);
            if (kind == "other")
                kind = e.Descendants(W + "docPartGallery").Any(g => Attr(g, W + "val").IndexOf("Contents", StringComparison.OrdinalIgnoreCase) >= 0) ? "contents" :
                    e.Name == W + "tbl" ? "table" : "other";
            Objects[id] = new DocObject { Kind = kind, Text = Words(e), Block = true };
            return new DocLocked { Id = id };
        }

        private void Field(XElement mark)
        {
            string type = Attr(mark, W + "fldCharType");
            if (type == "begin") fieldDepth++;
            else if (type == "end" && fieldDepth > 0) fieldDepth--;
        }

        // The visible words of something locked: removed text and field codes stay out.
        private static string Words(XElement e)
        {
            var text = new StringBuilder();
            foreach (var d in e.DescendantsAndSelf())
            {
                if (d.Name == W + "t") text.Append(d.Value);
                else if (d.Name == W + "tab") { if (d.Parent.Name == W + "r") text.Append('\t'); }
                else if (d.Name == W + "br" || d.Name == W + "cr") text.Append('\n');
                else if (d.Name == W + "p" && text.Length > 0) text.Append(d.Parent.Name == W + "tc" && d.ElementsBeforeSelf(W + "p").Any() == false && d.Parent.ElementsBeforeSelf(W + "tc").Any() ? "\t" : "\n");
                if (text.Length > 20000) break;
            }
            return text.ToString();
        }

        private DocBlock Table(XElement e)
        {
            // Vertical merges, nested tables and odd content are shown but not edited.
            bool simple = e.Elements().All(c => c.Name == W + "tblPr" || c.Name == W + "tblGrid" || c.Name == W + "tr") &&
                e.Elements(W + "tr").All(r => r.Elements().All(c => c.Name == W + "trPr" || c.Name == W + "tblPrEx" || c.Name == W + "tc") && r.Elements(W + "tc").Any()) &&
                e.Elements(W + "tr").Any() && !e.Descendants(W + "vMerge").Any() && !e.Descendants(W + "tbl").Any() && !e.Descendants(W + "gridBefore").Any() &&
                !e.Descendants().Any(d => d.Name.Namespace == W && Revisions.Contains(d.Name.LocalName)) && Balanced(e) && fieldDepth == 0;
            if (!simple) return Lock(e, "table");
            var table = new DocTable { Id = NewId("t") };
            kept[table.Id] = e;
            foreach (var tr in e.Elements(W + "tr"))
            {
                var row = new DocRow { Id = NewId("r") };
                kept[row.Id] = tr;
                foreach (var tc in tr.Elements(W + "tc"))
                {
                    var cell = new DocCell { Id = NewId("c"), Span = Math.Max(1, Math.Min(63, Whole(Attr(tc.Elements(W + "tcPr").Elements(W + "gridSpan").FirstOrDefault(), W + "val")))) };
                    kept[cell.Id] = tc;
                    Read(tc, cell.Blocks, false);
                    if (cell.Blocks.Count == 0) cell.Blocks.Add(new DocPara());
                    row.Cells.Add(cell);
                }
                table.Rows.Add(row);
            }
            return table;
        }

        private static bool Balanced(XElement e)
        {
            int depth = 0;
            foreach (var mark in e.Descendants(W + "fldChar"))
            {
                string type = Attr(mark, W + "fldCharType");
                if (type == "begin") depth++;
                else if (type == "end" && --depth < 0) return false;
            }
            return depth == 0;
        }

        private DocBlock Paragraph(XElement e)
        {
            var props = e.Element(W + "pPr");
            // Text under review, and a field such as a table of contents that runs over several paragraphs.
            if (e.Descendants().Any(d => d.Name.Namespace == W && Revisions.Contains(d.Name.LocalName))) return Lock(e, "revision");
            if (fieldDepth > 0 || !Balanced(e)) return Lock(e, "contents");
            var para = Shape(props, Attr(props == null ? null : props.Element(W + "pStyle"), W + "val"));
            para.Id = NewId("p");
            var source = new Source { Element = e, Model = para, Atoms = new List<Atom>() };
            var waiting = new List<XElement>();
            Flatten(e.Elements().Where(c => c.Name != W + "pPr"), null, source.Atoms, waiting);
            source.Tail = waiting;
            foreach (var atom in source.Atoms)
            {
                var format = Look(para.Style, atom.Look);
                format.Link = Address(atom.Shell);
                if (atom.Object != null) para.Pieces.Add(new DocPiece { Object = atom.Object, Format = format });
                else para.Add(atom.Char.ToString(), format);
            }
            paragraphs[para.Id] = source;
            source.Model = para.Copy(); // What it was, whatever happens to the one handed out.
            return para;
        }

        private void Flatten(IEnumerable<XElement> children, XElement shell, List<Atom> atoms, List<XElement> waiting)
        {
            List<XElement> field = null;
            int depth = 0;
            foreach (var e in children)
            {
                bool word = e.Name.Namespace == W;
                string name = word ? e.Name.LocalName : "";
                if (field == null && e.Name == W + "r" && e.Descendants(W + "fldChar").Any()) field = new List<XElement>();
                if (field != null)
                {
                    field.Add(e);
                    foreach (var mark in e.Descendants(W + "fldChar"))
                    {
                        string type = Attr(mark, W + "fldCharType");
                        depth += type == "begin" ? 1 : type == "end" ? -1 : 0;
                    }
                    if (depth > 0) continue;
                    var holder = new XElement(W + "x", field.SkipWhile(f => !f.Descendants(W + "fldChar").Any(m => Attr(m, W + "fldCharType") == "separate")));
                    Opaque(field.ToArray(), "field", Words(holder), field[0].Element(W + "rPr"), shell, atoms, waiting);
                    field = null;
                    continue;
                }
                if (name == "proofErr") continue;
                if (Marks.Contains(name)) { waiting.Add(e); continue; }
                if (name == "hyperlink" && shell == null && e.Elements().All(c => c.Name == W + "r" || c.Name == W + "proofErr")) { Flatten(e.Elements(), e, atoms, waiting); continue; }
                if (name != "r") { Opaque(new[] { e }, name == "fldSimple" || name == "sdt" ? "field" : "other", Words(e), null, shell, atoms, waiting); continue; }
                var look = e.Element(W + "rPr");
                foreach (var c in e.Elements())
                {
                    if (c == look) continue;
                    string part = c.Name.Namespace == W ? c.Name.LocalName : "";
                    string text = part == "t" ? c.Value : part == "tab" ? "\t" : part == "cr" || (part == "br" && (Attr(c, W + "type").Length == 0 || Attr(c, W + "type") == "textWrapping")) ? "\n" :
                        part == "noBreakHyphen" ? "\u2011" : part == "softHyphen" ? "\u00AD" : part == "lastRenderedPageBreak" ? "" : null;
                    if (text != null)
                    {
                        if (part == "t") text = text.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ').Replace("\uFFFC", "");
                        foreach (char ch in text) { atoms.Add(new Atom { Char = ch, Look = look, Shell = shell, Before = Take(waiting) }); }
                        continue;
                    }
                    var run = new XElement(W + "r", look, new XElement(c)); // XElement copies a node that already has a parent.
                    if (part == "commentReference" || part == "annotationRef") { waiting.Add(run); continue; }
                    string kind = part == "br" ? "break" : part == "footnoteReference" || part == "endnoteReference" ? "note" :
                        c.Descendants(A + "blip").Any() ? "image" : "other";
                    Opaque(new[] { run }, kind, part == "sym" ? "\u25A1" : kind == "note" ? "*" : Words(c), look, shell, atoms, waiting);
                }
            }
        }

        private static List<XElement> Take(List<XElement> waiting)
        {
            if (waiting.Count == 0) return null;
            var taken = waiting.ToList();
            waiting.Clear();
            return taken;
        }

        private void Opaque(XElement[] elements, string kind, string text, XElement look, XElement shell, List<Atom> atoms, List<XElement> waiting)
        {
            string id = NewId("o");
            inline[id] = elements;
            var shown = new DocObject { Kind = kind, Text = text };
            if (kind == "image")
            {
                var blip = elements[0].Descendants(A + "blip").First();
                string target;
                if (targets.TryGetValue(Attr(blip, R + "embed"), out target)) shown.Image = Part(Resolve(main, target));
                var size = elements[0].Descendants().FirstOrDefault(d => d.Name.LocalName == "extent");
                shown.Width = Math.Min(2000, Number(Attr(size, "cx")) / 12700);
                shown.Height = Math.Min(2000, Number(Attr(size, "cy")) / 12700);
            }
            Objects[id] = shown;
            atoms.Add(new Atom { Object = id, Look = look, Shell = shell, Before = Take(waiting) });
        }

        private string Address(XElement shell)
        {
            if (shell == null) return "";
            string target, anchor = Attr(shell, W + "anchor");
            targets.TryGetValue(Attr(shell, R + "id"), out target);
            string link = (target ?? "") + (anchor.Length > 0 ? "#" + anchor : "");
            return link.Length > 0 ? link : "#";
        }

        // --- looks -----------------------------------------------------------------------------------

        private string DefaultStyle
        {
            get { return styles.Where(s => Attr(s.Value, W + "type") == "paragraph" && Attr(s.Value, W + "default") != "" && Attr(s.Value, W + "default") != "0" && Attr(s.Value, W + "default") != "false").Select(s => s.Key).FirstOrDefault() ?? ""; }
        }

        // The style and those it is based on, from the most general one.
        private List<XElement> Chain(string id)
        {
            var chain = new List<XElement>();
            XElement style;
            while (id.Length > 0 && chain.Count < 20 && styles.TryGetValue(id, out style) && !chain.Contains(style))
            {
                chain.Insert(0, style);
                id = Attr(style.Element(W + "basedOn"), W + "val");
            }
            return chain;
        }

        private readonly Dictionary<string, DocFormat> looks = new Dictionary<string, DocFormat>();

        internal DocFormat StyleLook(string style)
        {
            DocFormat found;
            if (looks.TryGetValue(style, out found)) return found;
            var f = new DocFormat { Size = 10, Font = "Times New Roman", Color = "", Mark = "", Link = "" };
            if (styleDoc != null) Apply(ref f, styleDoc.Root.Elements(W + "docDefaults").Elements(W + "rPrDefault").Elements(W + "rPr").FirstOrDefault());
            foreach (var s in Chain(style.Length > 0 && styles.ContainsKey(style) ? style : DefaultStyle)) Apply(ref f, s.Element(W + "rPr"));
            return looks[style] = f;
        }

        private DocFormat Look(string style, XElement props)
        {
            var f = StyleLook(style);
            if (props == null) return f;
            foreach (var s in Chain(Attr(props.Element(W + "rStyle"), W + "val"))) Apply(ref f, s.Element(W + "rPr"));
            Apply(ref f, props);
            return f;
        }

        private void Apply(ref DocFormat f, XElement p)
        {
            if (p == null) return;
            if (p.Element(W + "b") != null) f.Bold = On(p, "b");
            if (p.Element(W + "i") != null) f.Italic = On(p, "i");
            if (p.Element(W + "u") != null) f.Underline = On(p, "u");
            if (p.Element(W + "strike") != null) f.Strike = On(p, "strike");
            var e = p.Element(W + "sz");
            double size = Number(Attr(e, W + "val")) / 2;
            if (size >= 1 && size <= 1638) f.Size = size;
            e = p.Element(W + "rFonts");
            string theme = Attr(e, W + "asciiTheme"), font = theme.Length == 0 ? Attr(e, W + "ascii") : theme.StartsWith("major", StringComparison.Ordinal) ? major : minor;
            if (font.Length > 0) f.Font = font;
            e = p.Element(W + "color");
            if (e != null) f.Color = Hex(Attr(e, W + "val"));
            e = p.Element(W + "highlight");
            string mark;
            if (e != null) f.Mark = Highlights.TryGetValue(Attr(e, W + "val"), out mark) ? mark : "";
            e = p.Element(W + "vertAlign");
            if (e != null) f.Raise = Attr(e, W + "val") == "superscript" ? 1 : Attr(e, W + "val") == "subscript" ? -1 : 0;
        }

        private static string Hex(string text)
        {
            return text.Length == 6 && text.All(Uri.IsHexDigit) ? text.ToUpperInvariant() : "";
        }

        internal static readonly Dictionary<string, string> Highlights = new Dictionary<string, string> {
            { "yellow", "FFFF00" }, { "green", "00FF00" }, { "cyan", "00FFFF" }, { "magenta", "FF00FF" }, { "blue", "0000FF" }, { "red", "FF0000" },
            { "darkBlue", "00008B" }, { "darkCyan", "008B8B" }, { "darkGreen", "006400" }, { "darkMagenta", "800080" }, { "darkRed", "8B0000" },
            { "darkYellow", "808000" }, { "darkGray", "A9A9A9" }, { "lightGray", "D3D3D3" }, { "black", "000000" }, { "white", "FFFFFF" } };

        // How a paragraph with these properties looks: also used for a style the user picks.
        internal DocPara Shape(string style) { return Shape(null, style); }

        private DocPara Shape(XElement props, string style)
        {
            var para = new DocPara { Style = style };
            var layers = new List<XElement>();
            if (styleDoc != null) layers.Add(styleDoc.Root.Elements(W + "docDefaults").Elements(W + "pPrDefault").Elements(W + "pPr").FirstOrDefault());
            layers.AddRange(Chain(style.Length > 0 && styles.ContainsKey(style) ? style : DefaultStyle).Select(s => s.Element(W + "pPr")));
            layers.Add(props);
            XElement number = null;
            bool heading = false;
            foreach (var layer in layers.Where(l => l != null))
            {
                string align = Attr(layer.Element(W + "jc"), W + "val");
                if (align.Length > 0) para.Align = align == "center" ? "center" : align == "right" || align == "end" ? "right" : align == "both" || align == "distribute" ? "justify" : "left";
                var space = layer.Element(W + "spacing");
                if (Attr(space, W + "before").Length > 0) para.Before = Clamp(Twips(space, "before"), 0, 200);
                if (Attr(space, W + "after").Length > 0) para.After = Clamp(Twips(space, "after"), 0, 200);
                string rule = Attr(space, W + "lineRule");
                if (Attr(space, W + "line").Length > 0) para.Line = rule == "" || rule == "auto" ? Clamp(Number(Attr(space, W + "line")) / 240, 0.7, 4) : 0;
                var indent = layer.Element(W + "ind");
                string side = Attr(indent, W + "left").Length > 0 ? "left" : "start";
                if (Attr(indent, W + side).Length > 0) para.Left = Clamp(Twips(indent, side), -50, 400);
                if (Attr(indent, W + "firstLine").Length > 0) para.First = Clamp(Twips(indent, "firstLine"), 0, 300);
                if (Attr(indent, W + "hanging").Length > 0) para.First = -Clamp(Twips(indent, "hanging"), 0, 300);
                if (layer.Element(W + "numPr") != null) number = layer.Element(W + "numPr");
                if (layer.Element(W + "outlineLvl") != null && Whole(Attr(layer.Element(W + "outlineLvl"), W + "val")) < 9) heading = true;
            }
            // Numbered headings keep their numbers in the file, but are not a list to edit here.
            int id = Whole(Attr(number == null ? null : number.Element(W + "numId"), W + "val"));
            if (id <= 0 || heading) return para;
            int level = Math.Max(0, Math.Min(8, Whole(Attr(number.Element(W + "ilvl"), W + "val"))));
            var rules = LevelOf(id, level);
            string format = Attr(rules == null ? null : rules.Element(W + "numFmt"), W + "val");
            if (rules == null || format == "none") return para;
            para.List = format == "bullet" ? "bullet" : "number";
            para.Marker = format;
            para.Level = level;
            para.Group = id;
            return para;
        }

        private static double Clamp(double n, double low, double high) { return Math.Max(low, Math.Min(high, n)); }

        private XElement LevelOf(int id, int level)
        {
            if (numberDoc == null) return null;
            string text = id.ToString(CultureInfo.InvariantCulture), at = level.ToString(CultureInfo.InvariantCulture);
            var num = numberDoc.Root.Elements(W + "num").FirstOrDefault(n => Attr(n, W + "numId") == text);
            if (num == null) return null;
            var own = num.Elements(W + "lvlOverride").Where(o => Attr(o, W + "ilvl") == at).Elements(W + "lvl").FirstOrDefault();
            string kind = Attr(num.Element(W + "abstractNumId"), W + "val");
            return own ?? numberDoc.Root.Elements(W + "abstractNum").Where(a => Attr(a, W + "abstractNumId") == kind).Elements(W + "lvl").FirstOrDefault(l => Attr(l, W + "ilvl") == at);
        }

        // The number each list item shows, since a list goes on after a paragraph in between.
        private void SetStarts()
        {
            var counts = new Dictionary<int, int[]>();
            foreach (var para in All(Blocks).Where(p => p.List.Length > 0))
            {
                int[] count;
                if (!counts.TryGetValue(para.Group, out count)) counts[para.Group] = count = new int[9];
                if (count[para.Level] == 0)
                {
                    string first = Attr(LevelOf(para.Group, para.Level).Element(W + "start"), W + "val");
                    string text = para.Group.ToString(CultureInfo.InvariantCulture), at = para.Level.ToString(CultureInfo.InvariantCulture);
                    string own = Attr(numberDoc.Root.Elements(W + "num").Where(n => Attr(n, W + "numId") == text).Elements(W + "lvlOverride").Where(o => Attr(o, W + "ilvl") == at).Elements(W + "startOverride").FirstOrDefault(), W + "val");
                    if (own.Length > 0) first = own;
                    count[para.Level] = first.Length > 0 ? Math.Max(0, Whole(first)) : 1;
                }
                else count[para.Level]++;
                for (int deeper = para.Level + 1; deeper < 9; deeper++) count[deeper] = 0;
                para.Start = Math.Max(1, count[para.Level]);
            }
        }

        internal DocPara Find(string id) { Source found; return paragraphs.TryGetValue(id, out found) ? found.Model : null; }

        internal static IEnumerable<DocPara> All(IEnumerable<DocBlock> blocks)
        {
            foreach (var block in blocks)
            {
                var table = block as DocTable;
                if (block is DocPara) yield return (DocPara)block;
                else if (table != null) foreach (var row in table.Rows) foreach (var cell in row.Cells) foreach (var para in All(cell.Blocks)) yield return para;
            }
        }

        // --- styles the editor offers ----------------------------------------------------------------

        // "", title, heading 1, heading 2, heading 3, quote -> the id this file uses for it. Added when missing.
        internal string StyleFor(string name)
        {
            if (name.Length == 0) return "";
            string found = styles.Where(s => Attr(s.Value, W + "type") == "paragraph" && String.Equals(Attr(s.Value.Element(W + "name"), W + "val"), name, StringComparison.OrdinalIgnoreCase)).Select(s => s.Key).FirstOrDefault();
            if (found != null) return found;
            if (styleDoc == null) styleDoc = Attach("styles", DocxBlank.EmptyStyles());
            var style = XDocument.Parse(DocxBlank.Styles).Root.Elements(W + "style").First(s => String.Equals(Attr(s.Element(W + "name"), W + "val"), name, StringComparison.OrdinalIgnoreCase));
            string id = Attr(style, W + "styleId"), free = id;
            for (int i = 2; styles.ContainsKey(free); i++) free = id + "Lucy" + i;
            style.SetAttributeValue(W + "styleId", free);
            string normal = DefaultStyle;
            foreach (string link in new[] { "basedOn", "next" })
            {
                var e = style.Element(W + link);
                if (e == null) continue;
                if (normal.Length == 0) e.Remove(); else e.SetAttributeValue(W + "val", normal);
            }
            styleDoc.Root.Add(style);
            styles[free] = style;
            looks.Clear();
            stylesChanged = true;
            return free;
        }

        // The other way round: which of the names above this style is, or its own name.
        internal string StyleName(string id)
        {
            XElement style;
            if (id.Length == 0 || id == DefaultStyle || !styles.TryGetValue(id, out style)) return "";
            return Attr(style.Element(W + "name"), W + "val").ToLowerInvariant();
        }

        // --- saving ----------------------------------------------------------------------------------

        // What the user would no longer find in the file, compared with the one that was opened.
        internal Dictionary<string, int> Missing(List<DocBlock> now)
        {
            var here = new HashSet<string>();
            Collect(now, here);
            var lost = new Dictionary<string, int>();
            foreach (var item in Objects.Where(o => !here.Contains(o.Key))) Count(lost, item.Value.Kind);
            foreach (var table in Tables(Blocks).Where(t => !here.Contains(t.Id))) Count(lost, "table");
            foreach (var source in paragraphs.Where(p => !here.Contains(p.Key)))
            {
                var e = source.Value.Element;
                if (e.Elements(W + "pPr").Elements(W + "sectPr").Any()) Count(lost, "section");
                foreach (var note in e.Descendants(W + "commentReference")) Count(lost, "comment");
            }
            return lost;
        }

        private static IEnumerable<DocTable> Tables(IEnumerable<DocBlock> blocks) { return blocks.OfType<DocTable>(); }
        private static void Count(Dictionary<string, int> all, string kind) { int n; all.TryGetValue(kind, out n); all[kind] = n + 1; }

        private static void Collect(IEnumerable<DocBlock> blocks, HashSet<string> ids)
        {
            foreach (var block in blocks)
            {
                if (block.Id != null) ids.Add(block.Id);
                var para = block as DocPara;
                var table = block as DocTable;
                if (para != null) foreach (var piece in para.Pieces) { if (piece.Object != null) ids.Add(piece.Object); }
                if (table != null) foreach (var row in table.Rows) foreach (var cell in row.Cells) Collect(cell.Blocks, ids);
            }
        }

        private sealed class Saving
        {
            internal readonly HashSet<string> Used = new HashSet<string>();
            internal readonly Dictionary<string, int> LastUse = new Dictionary<string, int>();
            internal readonly Dictionary<string, int> Numbers = new Dictionary<string, int>();
            internal int At;
        }

        // The new lists and links are worked out again at every save: what the document gains here is not kept.
        internal byte[] Save(List<DocBlock> now)
        {
            var before = new { Parts = parts.ToList(), Numbers = numberDoc, Rels = rels, Targets = targets.ToList() };
            bool numbersWere = numbersChanged, relsWere = relsChanged;
            if (numberDoc != null) numberDoc = new XDocument(numberDoc);
            rels = new XDocument(rels);
            links.Clear();
            try { return Pack(now); }
            finally
            {
                parts.Clear();
                parts.AddRange(before.Parts);
                numberDoc = before.Numbers;
                rels = before.Rels;
                numbersChanged = numbersWere;
                relsChanged = relsWere;
                targets.Clear();
                foreach (var target in before.Targets) targets[target.Key] = target.Value;
            }
        }

        private byte[] Pack(List<DocBlock> now)
        {
            var saving = new Saving();
            int order = 0;
            foreach (var para in All(now)) { order++; if (para.Id != null) saving.LastUse[para.Id] = order; }
            // A list the file already had keeps its own numbering, also for the items added to it.
            foreach (var para in All(now).Where(p => p.List.Length > 0 && p.Id != null))
            {
                Source source;
                string key = para.Group + para.List;
                if (!saving.Numbers.ContainsKey(key) && paragraphs.TryGetValue(para.Id, out source) && source.Model.List == para.List) saving.Numbers[key] = source.Model.Group;
            }
            var body = new XElement(document.Root.Element(W + "body"));
            var section = body.Element(W + "sectPr");
            body.RemoveNodes();
            foreach (var block in now) Write(block, body, saving);
            foreach (var lead in leads.Where(l => !saving.Used.Contains("lead" + l.Key) && (l.Key == "end" || Blocks.Any(b => b.Id == l.Key)))) body.Add(lead.Value);
            if (section != null) body.Add(section);
            var result = new XDocument(document);
            result.Root.Element(W + "body").ReplaceWith(body);

            var copy = new List<KeyValuePair<string, byte[]>>(parts);
            Action<string, XDocument> put = (name, xml) => {
                int at = copy.FindIndex(p => p.Key == name);
                var part = new KeyValuePair<string, byte[]>(name, Bytes(xml));
                if (at < 0) copy.Add(part); else copy[at] = part;
            };
            put(main, result);
            if (stylesChanged) put(RelatedName("styles"), styleDoc);
            if (numbersChanged) put(RelatedName("numbering"), numberDoc);
            if (relsChanged) put(RelsName, rels);
            using (var file = new MemoryStream())
            {
                using (var zip = new ZipArchive(file, ZipArchiveMode.Create, true))
                    foreach (var part in copy)
                        {
                            var entry = zip.CreateEntry(part.Key, Packed(part.Key) ? CompressionLevel.NoCompression : CompressionLevel.Fastest);
                            entry.LastWriteTime = Epoch; // The same document gives the same file.
                            using (var to = entry.Open()) to.Write(part.Value, 0, part.Value.Length);
                        }
                return file.ToArray();
            }
        }

        private static readonly DateTimeOffset Epoch = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
        private static bool Packed(string name) { return new[] { ".png", ".jpg", ".jpeg", ".gif", ".zip" }.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase)); }

        private static byte[] Bytes(XDocument xml)
        {
            using (var to = new MemoryStream())
            {
                using (var writer = XmlWriter.Create(to, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false, NewLineHandling = NewLineHandling.Entitize }))
                {
                    writer.WriteStartDocument(true);
                    xml.Root.WriteTo(writer);
                }
                return to.ToArray();
            }
        }

        private void Write(DocBlock block, XElement into, Saving saving)
        {
            bool first = block.Id != null && saving.Used.Add(block.Id);
            List<XElement> lead;
            if (first && leads.TryGetValue(block.Id, out lead)) { into.Add(lead); saving.Used.Add("lead" + block.Id); }
            var para = block as DocPara;
            var table = block as DocTable;
            if (para != null) into.Add(Write(para, first, saving));
            else if (table != null) into.Add(Write(table, first, saving));
            else if (first && kept.ContainsKey(block.Id)) into.Add(new XElement(kept[block.Id]));
        }

        private XElement Write(DocTable table, bool first, Saving saving)
        {
            XElement source = null;
            if (first) kept.TryGetValue(table.Id, out source);
            int columns = Math.Max(1, table.Rows.Select(r => r.Cells.Sum(c => c.Span)).DefaultIfEmpty(1).Max());
            int width = (int)((PageWidth - 2 * MarginX) * 20 / columns);
            var result = source != null ? new XElement(source) : new XElement(W + "tbl",
                new XElement(W + "tblPr", new XElement(W + "tblW", new XAttribute(W + "w", "0"), new XAttribute(W + "type", "auto")),
                    new XElement(W + "tblBorders", new[] { "top", "left", "bottom", "right", "insideH", "insideV" }.Select(side =>
                        new XElement(W + side, new XAttribute(W + "val", "single"), new XAttribute(W + "sz", "4"), new XAttribute(W + "space", "0"), new XAttribute(W + "color", "auto"))))),
                new XElement(W + "tblGrid", Enumerable.Range(0, columns).Select(i => new XElement(W + "gridCol", new XAttribute(W + "w", width)))));
            result.Elements(W + "tr").Remove();
            foreach (var row in table.Rows.Where(r => r.Cells.Count > 0))
            {
                XElement old = null;
                if (row.Id != null && saving.Used.Add(row.Id)) kept.TryGetValue(row.Id, out old);
                var tr = old != null ? new XElement(old) : new XElement(W + "tr");
                tr.Elements(W + "tc").Remove();
                foreach (var cell in row.Cells)
                {
                    XElement was = null;
                    if (cell.Id != null && saving.Used.Add(cell.Id)) kept.TryGetValue(cell.Id, out was);
                    var props = was == null ? null : was.Element(W + "tcPr");
                    if (props == null && was == null) props = new XElement(W + "tcPr", new XElement(W + "tcW", new XAttribute(W + "w", width * cell.Span), new XAttribute(W + "type", "dxa")),
                        cell.Span > 1 ? new XElement(W + "gridSpan", new XAttribute(W + "val", cell.Span)) : null);
                    var tc = new XElement(W + "tc", props == null ? null : new XElement(props));
                    foreach (var block in cell.Blocks) Write(block, tc, saving);
                    if (!(tc.LastNode is XElement) || ((XElement)tc.LastNode).Name != W + "p") tc.Add(new XElement(W + "p")); // Word calls the file damaged without it.
                    tr.Add(tc);
                }
                result.Add(tr);
            }
            return result;
        }

        private XElement Write(DocPara para, bool first, Saving saving)
        {
            saving.At++;
            Source source = null;
            if (para.Id != null) paragraphs.TryGetValue(para.Id, out source);
            bool last = source != null && saving.LastUse[para.Id] == saving.At;
            // The objects of an untouched paragraph count as used, so that a copy elsewhere does not repeat them.
            if (source != null && first && last && para.Same(source.Model) && Untouched(para, source, saving)) return new XElement(source.Element);
            var result = source != null && first ? new XElement(source.Element.Name, source.Element.Attributes()) : new XElement(W + "p");
            var props = source == null ? null : source.Element.Element(W + "pPr");
            props = props == null ? new XElement(W + "pPr") : new XElement(props);
            if (!last) props.Elements(W + "sectPr").Remove(); // A section ends once, after the last piece of a split paragraph.
            Shape(props, para, source, saving);
            if (props.HasElements) result.Add(props);

            // Which characters are still those of the file: the same start and the same end.
            var old = source == null || !first ? new List<Atom>() : source.Atoms;
            var chars = new List<KeyValuePair<DocPiece, char>>();
            foreach (var piece in para.Pieces)
                if (piece.Object != null) chars.Add(new KeyValuePair<DocPiece, char>(piece, '\uFFFC'));
                else foreach (char c in piece.Text) chars.Add(new KeyValuePair<DocPiece, char>(piece, c));
            Func<Atom, KeyValuePair<DocPiece, char>, bool> match = (a, c) => a.Object != null || c.Key.Object != null ? a.Object == c.Key.Object : a.Char == c.Value;
            int head = 0, tail = 0, passed = 0, most = Math.Min(old.Count, chars.Count);
            while (head < most && match(old[head], chars[head])) head++;
            while (tail < most - head && match(old[old.Count - 1 - tail], chars[chars.Count - 1 - tail])) tail++;

            var writer = new Runs { Doc = this, Into = result, Style = para.Style };
            var fallback = source != null && !first && source.Atoms.Count > 0 ? source.Atoms[source.Atoms.Count - 1].Look : null;
            var shells = (source == null ? new List<Atom>() : source.Atoms).Where(a => a.Shell != null).Select(a => a.Shell).Distinct().ToList();
            for (int i = 0; i < chars.Count; i++)
            {
                bool start = i < head, end = i >= chars.Count - tail;
                Atom from = start ? old[i] : end ? old[old.Count - (chars.Count - i)] : null;
                // Marks before the replaced words stay before the new ones, those between them go after.
                if (i == head && i < chars.Count - tail && old.Count - tail > head) { writer.Marks(old[head].Before); passed = 1; }
                if (i == chars.Count - tail) foreach (var gone in old.Skip(head + passed).Take(old.Count - tail - head - passed)) writer.Marks(gone.Before);
                if (from != null) writer.Marks(from.Before);
                // New words look like those they replace, or like what comes just before them.
                var near = from ?? (old.Count - tail > head ? old[head] : head > 0 ? old[head - 1] : old.Count > 0 ? old[0] : null);
                var look = near != null ? near.Look : fallback;
                var piece = chars[i].Key;
                var shell = from != null && Address(from.Shell) == piece.Format.Link ? from.Shell : piece.Format.Link.Length == 0 ? null :
                    shells.FirstOrDefault(s => Address(s) == piece.Format.Link) ?? NewLink(piece.Format.Link);
                if (piece.Object != null)
                {
                    XElement[] kept;
                    if (inline.TryGetValue(piece.Object, out kept) && saving.Used.Add(piece.Object)) writer.Object(kept, shell);
                }
                else writer.Char(chars[i].Value, look, piece.Format, shell);
            }
            if (tail == 0) foreach (var gone in old.Skip(head + passed)) writer.Marks(gone.Before);
            writer.Flush();
            if (source != null && first) result.Add(source.Tail);
            return result;
        }

        private static bool Untouched(DocPara para, Source source, Saving saving)
        {
            var objects = para.Pieces.Where(p => p.Object != null).Select(p => p.Object).ToList();
            if (objects.Any(saving.Used.Contains)) return false;
            foreach (string id in objects) saving.Used.Add(id);
            return true;
        }

        private void Shape(XElement props, DocPara para, Source source, Saving saving)
        {
            var before = source == null ? new DocPara() : source.Model;
            if (para.Style != before.Style)
            {
                props.Elements(W + "pStyle").Remove();
                if (para.Style.Length > 0) props.AddFirst(new XElement(W + "pStyle", new XAttribute(W + "val", para.Style)));
            }
            string key = para.Group + para.List;
            int number = 0;
            if (para.List.Length > 0 && !saving.Numbers.TryGetValue(key, out number)) saving.Numbers[key] = number = NewList(para.List);
            if (para.List != before.List || (para.List.Length > 0 && (para.Level != before.Level || number != before.Group)))
            {
                props.Elements(W + "numPr").Remove();
                props.Elements(W + "ind").Remove(); // The level brings its own indent.
                // A list that comes from the style is switched off with number 0.
                if (para.List.Length > 0 || Shape(props, para.Style).List.Length > 0)
                    Insert(props, new XElement(W + "numPr", new XElement(W + "ilvl", new XAttribute(W + "val", para.Level)), new XElement(W + "numId", new XAttribute(W + "val", number))), ParaOrder);
            }
            if (Shape(props, para.Style).Align != para.Align)
            {
                props.Elements(W + "jc").Remove();
                Insert(props, new XElement(W + "jc", new XAttribute(W + "val", para.Align == "justify" ? "both" : para.Align)), ParaOrder);
            }
        }

        private static readonly string[] ParaOrder = { "pStyle", "keepNext", "keepLines", "pageBreakBefore", "framePr", "widowControl", "numPr", "suppressLineNumbers", "pBdr", "shd", "tabs",
            "suppressAutoHyphens", "kinsoku", "wordWrap", "overflowPunct", "topLinePunct", "autoSpaceDE", "autoSpaceDN", "bidi", "adjustRightInd", "snapToGrid", "spacing", "ind",
            "contextualSpacing", "mirrorIndents", "suppressOverlap", "jc", "textDirection", "textAlignment", "textboxTightWrap", "outlineLvl", "divId", "cnfStyle", "rPr", "sectPr", "pPrChange" };
        private static readonly string[] RunOrder = { "rStyle", "rFonts", "b", "bCs", "i", "iCs", "caps", "smallCaps", "strike", "dstrike", "outline", "shadow", "emboss", "imprint", "noProof",
            "snapToGrid", "vanish", "webHidden", "color", "spacing", "w", "kern", "position", "sz", "szCs", "highlight", "u", "effect", "bdr", "shd", "fitText", "vertAlign", "rtl", "cs", "em", "lang" };

        // The schema fixes the order of properties, and Word refuses some files that ignore it.
        private static void Insert(XElement props, XElement e, string[] order)
        {
            int rank = Array.IndexOf(order, e.Name.LocalName);
            var after = props.Elements().LastOrDefault(x => x.Name.Namespace == W && Array.IndexOf(order, x.Name.LocalName) >= 0 && Array.IndexOf(order, x.Name.LocalName) < rank);
            if (after == null) props.AddFirst(e); else after.AddAfterSelf(e);
        }

        // The run properties of the file plus only what differs from the look on the screen.
        private XElement Dress(XElement look, string style, DocFormat want)
        {
            var had = Look(style, look);
            had.Link = want.Link;
            if (had.Equals(want)) return look;
            var props = look == null ? new XElement(W + "rPr") : new XElement(look);
            Action<string, object[]> set = (name, attributes) => {
                props.Elements(W + name).Remove();
                Insert(props, new XElement(W + name, attributes), RunOrder);
            };
            Func<string, object, XAttribute> a = (name, value) => new XAttribute(W + name, value);
            Action<string, bool> flag = (name, on) => set(name, on ? new object[0] : new object[] { a("val", "0") });
            if (had.Bold != want.Bold) flag("b", want.Bold);
            if (had.Italic != want.Italic) flag("i", want.Italic);
            if (had.Strike != want.Strike) flag("strike", want.Strike);
            if (had.Underline != want.Underline) set("u", new object[] { a("val", want.Underline ? "single" : "none") });
            if (Math.Abs(had.Size - want.Size) >= 0.26)
            {
                string half = Math.Max(2, Math.Round(want.Size * 2)).ToString(CultureInfo.InvariantCulture);
                set("sz", new object[] { a("val", half) });
                set("szCs", new object[] { a("val", half) });
            }
            if (!String.Equals(had.Font, want.Font, StringComparison.OrdinalIgnoreCase)) set("rFonts", new object[] { a("ascii", want.Font), a("hAnsi", want.Font), a("cs", want.Font) });
            if (DocFormat.Ink(had.Color) != DocFormat.Ink(want.Color)) set("color", new object[] { a("val", want.Color.Length == 0 ? "auto" : want.Color) });
            if ((had.Mark ?? "") != (want.Mark ?? "")) set("highlight", new object[] { a("val", Highlight(want.Mark)) });
            if (had.Raise != want.Raise) set("vertAlign", new object[] { a("val", want.Raise > 0 ? "superscript" : want.Raise < 0 ? "subscript" : "baseline") });
            return props;
        }

        // Word knows sixteen highlight colours: a pasted one becomes the nearest.
        private static string Highlight(string color)
        {
            if (String.IsNullOrEmpty(color)) return "none";
            Func<string, int[]> rgb = c => new[] { Convert.ToInt32(c.Substring(0, 2), 16), Convert.ToInt32(c.Substring(2, 2), 16), Convert.ToInt32(c.Substring(4, 2), 16) };
            var want = rgb(color);
            return Highlights.OrderBy(h => rgb(h.Value).Zip(want, (x, y) => (x - y) * (x - y)).Sum()).First().Key;
        }

        private sealed class Runs
        {
            internal Docx Doc;
            internal XElement Into;
            internal string Style;
            private readonly StringBuilder text = new StringBuilder();
            private XElement look, shell, open;
            private DocFormat format;

            internal void Char(char c, XElement look, DocFormat format, XElement shell)
            {
                if (text.Length > 0 && (this.look != look || !this.format.Equals(format) || this.shell != shell)) Flush();
                this.look = look;
                this.format = format;
                Enter(shell);
                text.Append(c);
            }

            internal void Object(XElement[] elements, XElement shell)
            {
                Flush();
                Enter(shell);
                (open ?? Into).Add(elements);
            }

            internal void Marks(List<XElement> marks)
            {
                if (marks == null) return;
                Flush();
                (open ?? Into).Add(marks);
            }

            private void Enter(XElement next)
            {
                if (shell == next) return;
                shell = next;
                open = null;
                if (next == null) return;
                open = new XElement(next.Name, next.Attributes());
                Into.Add(open);
            }

            internal void Flush()
            {
                if (text.Length == 0) return;
                var run = new XElement(W + "r", Doc.Dress(look, Style, format));
                if (run.Element(W + "rPr") != null && !run.Element(W + "rPr").HasElements) run.RemoveNodes();
                var words = new StringBuilder();
                Action end = delegate {
                    if (words.Length > 0) run.Add(new XElement(W + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), words.ToString()));
                    words.Clear();
                };
                for (int i = 0; i < text.Length; i++)
                {
                    char c = text[i];
                    string special = c == '\t' ? "tab" : c == '\n' ? "br" : c == '\u2011' ? "noBreakHyphen" : c == '\u00AD' ? "softHyphen" : null;
                    if (special != null) { end(); run.Add(new XElement(W + special)); }
                    else if (System.Char.IsHighSurrogate(c) && i + 1 < text.Length && System.Char.IsLowSurrogate(text[i + 1])) words.Append(c).Append(text[++i]);
                    else if (!System.Char.IsSurrogate(c) && XmlConvert.IsXmlChar(c)) words.Append(c);
                }
                end();
                text.Clear();
                (open ?? Into).Add(run);
            }
        }

        // --- parts added on the way ------------------------------------------------------------------

        private XDocument Attach(string type, XDocument content)
        {
            string name = type + ".xml", folder = main.Substring(0, main.LastIndexOf('/') + 1);
            for (int i = 2; Has(folder + name); i++) name = type + i + ".xml";
            Put(folder + name, Bytes(content));
            Relate(RelBase + type, name, false);
            var types = Xml("[Content_Types].xml");
            types.Root.Add(new XElement(T + "Override", new XAttribute("PartName", "/" + folder + name), new XAttribute("ContentType", MainType + type + "+xml")));
            Put("[Content_Types].xml", Bytes(types));
            return content;
        }

        private string Relate(string type, string target, bool external)
        {
            int n = 1;
            while (targets.ContainsKey("rIdLucy" + n)) n++;
            string id = "rIdLucy" + n;
            rels.Root.Add(new XElement(P + "Relationship", new XAttribute("Id", id), new XAttribute("Type", type), new XAttribute("Target", target), external ? new XAttribute("TargetMode", "External") : null));
            targets[id] = target;
            relsChanged = true;
            return id;
        }

        private readonly Dictionary<string, XElement> links = new Dictionary<string, XElement>();

        private XElement NewLink(string address)
        {
            XElement shell;
            if (links.TryGetValue(address, out shell)) return shell;
            shell = new XElement(W + "hyperlink");
            if (address[0] == '#') { if (address.Length == 1) return links[address] = null; shell.SetAttributeValue(W + "anchor", address.Substring(1)); }
            else shell.SetAttributeValue(R + "id", Relate(RelBase + "hyperlink", address, true));
            return links[address] = shell;
        }

        // A list of its own, so that its numbers start from one.
        private int NewList(string kind)
        {
            if (numberDoc == null) numberDoc = Attach("numbering", new XDocument(new XElement(W + "numbering", new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName))));
            var root = numberDoc.Root;
            string mark = kind == "bullet" ? "4C554359" : "4C55434E"; // "LUCY" and "LUCN": the shapes added here before.
            var shape = root.Elements(W + "abstractNum").FirstOrDefault(n => Attr(n.Element(W + "nsid"), W + "val") == mark);
            if (shape == null)
            {
                int free = root.Elements(W + "abstractNum").Select(n => Whole(Attr(n, W + "abstractNumId"))).DefaultIfEmpty(-1).Max() + 1;
                shape = DocxBlank.ListShape(kind, free, mark);
                var before = root.Elements(W + "abstractNum").LastOrDefault();
                if (before != null) before.AddAfterSelf(shape);
                else
                {
                    var pictures = root.Elements(W + "numPicBullet").LastOrDefault();
                    if (pictures != null) pictures.AddAfterSelf(shape); else root.AddFirst(shape);
                }
            }
            int id = root.Elements(W + "num").Select(n => Whole(Attr(n, W + "numId"))).DefaultIfEmpty(0).Max() + 1;
            var num = new XElement(W + "num", new XAttribute(W + "numId", id), new XElement(W + "abstractNumId", new XAttribute(W + "val", Attr(shape, W + "abstractNumId"))));
            if (kind == "number") num.Add(Enumerable.Range(0, 9).Select(i => new XElement(W + "lvlOverride", new XAttribute(W + "ilvl", i), new XElement(W + "startOverride", new XAttribute(W + "val", 1)))));
            var last = root.Elements(W + "num").LastOrDefault();
            if (last != null) last.AddAfterSelf(num); else root.Elements(W + "abstractNum").Last().AddAfterSelf(num);
            numbersChanged = true;
            return id;
        }
    }

    // A new, empty document and the styles added to files that lack them.
    internal static class DocxBlank
    {
        private const string Ns = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        private static readonly XNamespace W = Ns;

        private static string Heading(string id, string name, int level, int size, int before)
        {
            return "<w:style w:type=\"paragraph\" w:styleId=\"" + id + "\"><w:name w:val=\"" + name + "\"/><w:basedOn w:val=\"Normal\"/><w:next w:val=\"Normal\"/><w:qFormat/>" +
                "<w:pPr><w:keepNext/><w:keepLines/><w:spacing w:before=\"" + before + "\" w:after=\"80\"/><w:outlineLvl w:val=\"" + level + "\"/></w:pPr>" +
                "<w:rPr><w:b/><w:color w:val=\"1F3864\"/><w:sz w:val=\"" + size + "\"/><w:szCs w:val=\"" + size + "\"/></w:rPr></w:style>";
        }

        internal static readonly string Styles = "<w:styles xmlns:w=\"" + Ns + "\"><w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii=\"Calibri\" w:hAnsi=\"Calibri\" w:eastAsia=\"Calibri\" w:cs=\"Calibri\"/>" +
            "<w:sz w:val=\"22\"/><w:szCs w:val=\"22\"/></w:rPr></w:rPrDefault><w:pPrDefault><w:pPr><w:spacing w:after=\"160\" w:line=\"259\" w:lineRule=\"auto\"/></w:pPr></w:pPrDefault></w:docDefaults>" +
            "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/><w:qFormat/></w:style>" +
            Heading("Heading1", "heading 1", 0, 32, 360) + Heading("Heading2", "heading 2", 1, 26, 240) + Heading("Heading3", "heading 3", 2, 24, 200) +
            "<w:style w:type=\"paragraph\" w:styleId=\"Title\"><w:name w:val=\"Title\"/><w:basedOn w:val=\"Normal\"/><w:next w:val=\"Normal\"/><w:qFormat/>" +
            "<w:pPr><w:spacing w:after=\"200\"/></w:pPr><w:rPr><w:b/><w:color w:val=\"1F3864\"/><w:sz w:val=\"52\"/><w:szCs w:val=\"52\"/></w:rPr></w:style>" +
            "<w:style w:type=\"paragraph\" w:styleId=\"Quote\"><w:name w:val=\"Quote\"/><w:basedOn w:val=\"Normal\"/><w:next w:val=\"Normal\"/><w:qFormat/>" +
            "<w:pPr><w:ind w:left=\"567\" w:right=\"567\"/></w:pPr><w:rPr><w:i/><w:color w:val=\"404040\"/></w:rPr></w:style></w:styles>";

        internal static XDocument EmptyStyles() { return new XDocument(new XElement(W + "styles", new XAttribute(XNamespace.Xmlns + "w", Ns))); }

        internal static XElement ListShape(string kind, int id, string mark)
        {
            string[] bullets = { "\u2022", "\u25E6", "\u25AA" }, formats = { "decimal", "lowerLetter", "lowerRoman" };
            Func<string, object, XElement> e = (name, value) => new XElement(W + name, new XAttribute(W + "val", value));
            return new XElement(W + "abstractNum", new XAttribute(W + "abstractNumId", id), e("nsid", mark), e("multiLevelType", "hybridMultilevel"),
                Enumerable.Range(0, 9).Select(i => new XElement(W + "lvl", new XAttribute(W + "ilvl", i), e("start", 1), e("numFmt", kind == "bullet" ? "bullet" : formats[i % 3]),
                    e("lvlText", kind == "bullet" ? bullets[i % 3] : "%" + (i + 1) + "."), e("lvlJc", "left"),
                    new XElement(W + "pPr", new XElement(W + "ind", new XAttribute(W + "left", 720 * (i + 1)), new XAttribute(W + "hanging", 360))))));
        }

        internal static byte[] Create()
        {
            const string head = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>", office = "http://schemas.openxmlformats.org/officeDocument/2006/relationships",
                package = "http://schemas.openxmlformats.org/package/2006/", type = "application/vnd.openxmlformats-officedocument.wordprocessingml.";
            var files = new[] {
                new[] { "[Content_Types].xml", "<Types xmlns=\"" + package + "content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                    "<Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/word/document.xml\" ContentType=\"" + type + "document.main+xml\"/>" +
                    "<Override PartName=\"/word/styles.xml\" ContentType=\"" + type + "styles+xml\"/></Types>" },
                new[] { "_rels/.rels", "<Relationships xmlns=\"" + package + "relationships\"><Relationship Id=\"rId1\" Type=\"" + office + "/officeDocument\" Target=\"word/document.xml\"/></Relationships>" },
                new[] { "word/document.xml", "<w:document xmlns:w=\"" + Ns + "\" xmlns:r=\"" + office + "\"><w:body><w:p/><w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/>" +
                    "<w:pgMar w:top=\"1417\" w:right=\"1134\" w:bottom=\"1134\" w:left=\"1134\" w:header=\"708\" w:footer=\"708\" w:gutter=\"0\"/></w:sectPr></w:body></w:document>" },
                new[] { "word/styles.xml", Styles },
                new[] { "word/_rels/document.xml.rels", "<Relationships xmlns=\"" + package + "relationships\"><Relationship Id=\"rId1\" Type=\"" + office + "/styles\" Target=\"styles.xml\"/></Relationships>" }
            };
            using (var to = new MemoryStream())
            {
                using (var zip = new ZipArchive(to, ZipArchiveMode.Create, true))
                    foreach (var file in files)
                        using (var writer = new StreamWriter(zip.CreateEntry(file[0]).Open(), new UTF8Encoding(false))) writer.Write(head + file[1]);
                return to.ToArray();
            }
        }
    }
}
