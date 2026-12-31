using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LucyAI.Apps.Writer
{
    // The document on the screen, built from the model and read back from what the user edited. Tags tie each piece to the
    // file: strings, because undo in a RichTextBox recreates what was deleted from its saved values.
    internal sealed class WriterFlow : IValueConverter
    {
        private const double Px = 96.0 / 72;
        internal readonly Docx File;

        internal WriterFlow(Docx file) { File = file; }

        internal FlowDocument Build(IEnumerable<DocBlock> blocks)
        {
            var flow = new FlowDocument { PagePadding = new Thickness(0), Foreground = Brushes.Black, Background = Brushes.White, TextAlignment = TextAlignment.Left, IsOptimalParagraphEnabled = false, IsHyphenationEnabled = false };
            // Locked objects carry only their key: the picture or the note comes from this template, also after an undo.
            var shown = new FrameworkElementFactory(typeof(ContentPresenter));
            shown.SetBinding(ContentPresenter.ContentProperty, new Binding("Tag") { RelativeSource = RelativeSource.TemplatedParent, Converter = this });
            var style = new Style(typeof(ContentControl));
            style.Setters.Add(new Setter(UIElement.FocusableProperty, false));
            style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(ContentControl)) { VisualTree = shown }));
            flow.Resources.Add(typeof(ContentControl), style);
            foreach (var block in Blocks(blocks.ToList())) flow.Blocks.Add(block);
            if (flow.Blocks.Count == 0) flow.Blocks.Add(Paragraph(new DocPara()));
            return flow;
        }

        internal List<Block> Blocks(IList<DocBlock> blocks)
        {
            var result = new List<Block>();
            for (int i = 0; i < blocks.Count;)
            {
                var para = blocks[i] as DocPara;
                if (para != null && para.List.Length > 0) { result.Add(Items(blocks, ref i, para.Level, 0, para.Group)); continue; }
                result.Add(para != null ? Paragraph(para) : blocks[i] is DocTable ? (Block)Table((DocTable)blocks[i]) : new BlockUIContainer(new ContentControl { Tag = blocks[i].Id }) { Margin = new Thickness(0, 4, 0, 8) });
                i++;
            }
            return result;
        }

        private List Items(IList<DocBlock> blocks, ref int i, int level, int depth, int group)
        {
            var first = (DocPara)blocks[i];
            var list = new List { MarkerStyle = Marker(first), StartIndex = first.Start, Margin = new Thickness(0, 0, 0, depth == 0 ? 8 : 0), Padding = new Thickness(32, 0, 0, 0) };
            if (level != depth) list.Tag = level.ToString(CultureInfo.InvariantCulture);
            while (i < blocks.Count)
            {
                var para = blocks[i] as DocPara;
                if (para == null || para.List.Length == 0 || para.Group != group || para.Level < level || (para.Level == level && para.List != first.List)) break;
                if (para.Level > level) { list.ListItems.LastListItem.Blocks.Add(Items(blocks, ref i, para.Level, depth + 1, group)); continue; }
                list.ListItems.Add(new ListItem(Paragraph(para)));
                i++;
            }
            return list;
        }

        private static TextMarkerStyle Marker(DocPara para)
        {
            if (para.List == "bullet") return para.Level % 3 == 0 ? TextMarkerStyle.Disc : para.Level % 3 == 1 ? TextMarkerStyle.Circle : TextMarkerStyle.Square;
            string kind = para.Marker.Length > 0 ? para.Marker : new[] { "decimal", "lowerLetter", "lowerRoman" }[para.Level % 3];
            return kind == "lowerLetter" ? TextMarkerStyle.LowerLatin : kind == "upperLetter" ? TextMarkerStyle.UpperLatin : kind == "lowerRoman" ? TextMarkerStyle.LowerRoman :
                kind == "upperRoman" ? TextMarkerStyle.UpperRoman : TextMarkerStyle.Decimal;
        }

        private Table Table(DocTable table)
        {
            var result = new Table { Tag = table.Id, CellSpacing = 0, Margin = new Thickness(0, 4, 0, 12), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0.5) };
            int columns = table.Rows.Select(r => r.Cells.Sum(c => c.Span)).DefaultIfEmpty(1).Max();
            for (int i = 0; i < columns; i++) result.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
            var group = new TableRowGroup();
            result.RowGroups.Add(group);
            foreach (var row in table.Rows)
            {
                var tr = new TableRow { Tag = row.Id };
                group.Rows.Add(tr);
                foreach (var cell in row.Cells)
                {
                    var td = new TableCell { Tag = cell.Id, ColumnSpan = cell.Span, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0.5), Padding = new Thickness(6, 3, 6, 3) };
                    foreach (var block in Blocks(cell.Blocks)) td.Blocks.Add(block);
                    tr.Cells.Add(td);
                }
            }
            return result;
        }

        internal Paragraph Paragraph(DocPara para)
        {
            var result = new Paragraph();
            Fill(result, para);
            return result;
        }

        // Not Tag: a RichTextBox undoes only the properties that change how the text looks, and the style has to come back too.
        internal static readonly DependencyProperty KeyProperty = DependencyProperty.RegisterAttached("Key", typeof(string), typeof(WriterFlow),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
        internal static string KeyOf(Paragraph p) { return p.GetValue(KeyProperty) as string ?? "|"; }

        internal static string TagOf(DocPara para) { return (para.Id ?? "") + "|" + para.Style; }

        // Writes the model into a paragraph, new or already on the screen.
        internal void Fill(Paragraph target, DocPara para)
        {
            var shape = File.Shape(para.Style);
            var look = File.StyleLook(para.Style);
            bool own = para.Id != null, list = para.List.Length > 0;
            string tag = TagOf(para);
            if (tag != KeyOf(target)) target.SetValue(KeyProperty, tag);
            double before = own ? para.Before : shape.Before, after = own ? para.After : shape.After, line = own ? para.Line : shape.Line, left = own ? para.Left : shape.Left, first = own ? para.First : shape.First;
            target.Margin = new Thickness(list ? 0 : Math.Max(0, left) * Px, before * Px, 0, (list ? Math.Min(4, after) : after) * Px);
            target.TextIndent = list ? 0 : Math.Max(first, -Math.Max(0, left)) * Px;
            double height = line > 1.02 ? look.Size * Px * 1.2 * line : Double.NaN;
            if (Double.IsNaN(height)) target.ClearValue(Block.LineHeightProperty);
            else { target.LineHeight = height; target.LineStackingStrategy = LineStackingStrategy.MaxHeight; }
            target.TextAlignment = para.Align == "center" ? TextAlignment.Center : para.Align == "right" ? TextAlignment.Right : para.Align == "justify" ? TextAlignment.Justify : TextAlignment.Left;
            target.FontFamily = Family(look.Font);
            target.FontSize = look.Size * Px;
            target.FontWeight = look.Bold ? FontWeights.Bold : FontWeights.Normal;
            target.FontStyle = look.Italic ? FontStyles.Italic : FontStyles.Normal;
            target.Foreground = Paint(look.Color);
            target.Inlines.Clear();
            Hyperlink link = null;
            string address = "";
            foreach (var piece in para.Pieces)
            {
                string to = piece.Format.Link ?? "";
                if (to != address) link = null;
                address = to;
                if (to.Length > 0 && link == null)
                {
                    link = new Hyperlink { TextDecorations = null, Foreground = target.Foreground, Tag = to, ToolTip = to };
                    target.Inlines.Add(link);
                }
                var into = link != null ? link.Inlines : target.Inlines;
                if (piece.Object != null) { into.Add(new InlineUIContainer(new ContentControl { Tag = piece.Object }) { BaselineAlignment = BaselineAlignment.Bottom }); continue; }
                string[] lines = piece.Text.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    if (i > 0) into.Add(new LineBreak());
                    if (lines[i].Length > 0) into.Add(Run(lines[i], piece.Format, look));
                }
            }
        }

        private static Run Run(string text, DocFormat f, DocFormat look)
        {
            var run = new Run(text);
            if (f.Bold != look.Bold) run.FontWeight = f.Bold ? FontWeights.Bold : FontWeights.Normal;
            if (f.Italic != look.Italic) run.FontStyle = f.Italic ? FontStyles.Italic : FontStyles.Normal;
            if (Math.Abs(f.Size - look.Size) > 0.2) run.FontSize = f.Size * Px;
            if (!String.Equals(f.Font, look.Font, StringComparison.OrdinalIgnoreCase)) run.FontFamily = Family(f.Font);
            if (DocFormat.Ink(f.Color) != DocFormat.Ink(look.Color)) run.Foreground = Paint(f.Color);
            if (!String.IsNullOrEmpty(f.Mark)) run.Background = Paint(f.Mark);
            if (f.Raise != 0) run.BaselineAlignment = f.Raise > 0 ? BaselineAlignment.Superscript : BaselineAlignment.Subscript;
            if (f.Underline || f.Strike)
            {
                var lines = new TextDecorationCollection();
                if (f.Underline) lines.Add(TextDecorations.Underline);
                if (f.Strike) lines.Add(TextDecorations.Strikethrough);
                run.TextDecorations = lines;
            }
            return run;
        }

        private static readonly Dictionary<string, FontFamily> Families = new Dictionary<string, FontFamily>(StringComparer.OrdinalIgnoreCase);
        internal static FontFamily Family(string name)
        {
            FontFamily found;
            if (Families.TryGetValue(name, out found)) return found;
            try { found = new FontFamily(name); } catch (Exception) { found = new FontFamily("Calibri"); }
            return Families[name] = found;
        }

        internal static SolidColorBrush Paint(string color)
        {
            if (String.IsNullOrEmpty(color)) return Brushes.Black;
            var brush = new SolidColorBrush(Color.FromRgb(Convert.ToByte(color.Substring(0, 2), 16), Convert.ToByte(color.Substring(2, 2), 16), Convert.ToByte(color.Substring(4, 2), 16)));
            brush.Freeze();
            return brush;
        }

        private static string Hex(Brush brush)
        {
            var solid = brush as SolidColorBrush;
            if (solid == null || solid.Color.A == 0) return "";
            return solid.Color.R.ToString("X2") + solid.Color.G.ToString("X2") + solid.Color.B.ToString("X2");
        }

        // --- reading back ----------------------------------------------------------------------------

        internal List<DocBlock> Read(FlowDocument flow)
        {
            var result = new List<DocBlock>();
            int group = 0;
            Read(flow.Blocks, result, ref group);
            return result;
        }

        private void Read(IEnumerable<Block> blocks, List<DocBlock> into, ref int group)
        {
            foreach (var block in blocks)
            {
                var para = block as Paragraph;
                var list = block as List;
                var table = block as Table;
                var ui = block as BlockUIContainer;
                if (para != null) into.Add(Read(para));
                else if (list != null) { group++; Read(list, 0, group, into, ref group); }
                else if (block is Section) Read(((Section)block).Blocks, into, ref group);
                else if (ui != null)
                {
                    string id = ui.Child is ContentControl ? ((ContentControl)ui.Child).Tag as string : null;
                    DocObject what;
                    if (id == null || !File.Objects.TryGetValue(id, out what)) continue;
                    if (what.Block) { into.Add(new DocLocked { Id = id }); continue; }
                    var alone = new DocPara();
                    alone.Pieces.Add(new DocPiece { Object = id, Format = File.StyleLook("") });
                    into.Add(alone);
                }
                else if (table != null)
                {
                    var result = new DocTable { Id = table.Tag as string };
                    foreach (var tr in table.RowGroups.SelectMany(g => g.Rows))
                    {
                        var row = new DocRow { Id = tr.Tag as string };
                        foreach (var td in tr.Cells)
                        {
                            var cell = new DocCell { Id = td.Tag as string, Span = Math.Max(1, td.ColumnSpan) };
                            Read(td.Blocks, cell.Blocks, ref group);
                            row.Cells.Add(cell);
                        }
                        if (row.Cells.Count > 0) result.Rows.Add(row);
                    }
                    if (result.Rows.Count > 0) into.Add(result);
                }
            }
        }

        private void Read(List list, int depth, int group, List<DocBlock> into, ref int next)
        {
            int level = depth, own;
            if (Int32.TryParse(list.Tag as string, out own) && own >= 0 && own < 9) level = own;
            level = Math.Min(8, level);
            foreach (var item in list.ListItems)
            {
                bool first = true;
                foreach (var block in item.Blocks)
                {
                    var para = block as Paragraph;
                    if (block is List) Read((List)block, level + 1, group, into, ref next);
                    else if (para == null || !first) Read(new[] { block }, into, ref next);
                    else
                    {
                        var model = Read(para);
                        model.List = Kind(list);
                        model.Level = level;
                        model.Group = group;
                        into.Add(model);
                    }
                    first = false;
                }
            }
        }

        internal static string Kind(List list)
        {
            var m = list.MarkerStyle;
            return m == TextMarkerStyle.Decimal || m == TextMarkerStyle.LowerLatin || m == TextMarkerStyle.UpperLatin || m == TextMarkerStyle.LowerRoman || m == TextMarkerStyle.UpperRoman ? "number" : "bullet";
        }

        // The words and look of one paragraph; whether it is in a list is told by what is around it.
        internal DocPara Read(Paragraph source)
        {
            string[] tag = KeyOf(source).Split(new[] { '|' }, 2);
            var para = new DocPara { Id = tag[0].Length > 0 ? tag[0] : null, Style = tag.Length > 1 ? tag[1] : "" };
            // How the file spaces it, which the screen does not say in a way that can be read back.
            var was = para.Id == null ? null : File.Find(para.Id);
            var shape = was != null && was.Style == para.Style ? was : File.Shape(para.Style);
            para.Before = shape.Before; para.After = shape.After; para.Left = shape.Left; para.First = shape.First; para.Line = shape.Line; para.Marker = shape.Marker;
            var align = source.TextAlignment;
            para.Align = align == TextAlignment.Center ? "center" : align == TextAlignment.Right ? "right" : align == TextAlignment.Justify ? "justify" : "left";
            Read(source.Inlines, para, "");
            return para;
        }

        private void Read(InlineCollection inlines, DocPara para, string link)
        {
            foreach (var inline in inlines)
            {
                var run = inline as Run;
                var ui = inline as InlineUIContainer;
                var web = inline as Hyperlink;
                if (run != null) para.Add(run.Text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\uFFFC", ""), Look(run, link));
                else if (inline is LineBreak) para.Add("\n", Look(inline, link));
                else if (ui != null)
                {
                    string id = ui.Child is ContentControl ? ((ContentControl)ui.Child).Tag as string : null;
                    if (id != null && File.Objects.ContainsKey(id)) para.Pieces.Add(new DocPiece { Object = id, Format = Look(inline, link) });
                }
                else if (web != null) Read(web.Inlines, para, web.Tag as string ?? (web.NavigateUri != null && web.NavigateUri.IsAbsoluteUri ? web.NavigateUri.AbsoluteUri : ""));
                else if (inline is Span) Read(((Span)inline).Inlines, para, link);
            }
        }

        private static DocFormat Look(Inline inline, string link)
        {
            var f = new DocFormat {
                Bold = inline.FontWeight.ToOpenTypeWeight() >= 600, Italic = inline.FontStyle != FontStyles.Normal, Size = Math.Max(1, Math.Round(inline.FontSize / Px * 2) / 2),
                Font = inline.FontFamily.Source.Split(',')[0].Trim(), Color = DocFormat.Ink(Hex(inline.Foreground)), Mark = "", Link = link };
            // These are not inherited, so a word inside a span has to ask around itself.
            for (DependencyObject at = inline; at is Inline; at = ((Inline)at).Parent)
            {
                var around = (Inline)at;
                if (around.TextDecorations != null)
                    foreach (var line in around.TextDecorations) { if (line.Location == TextDecorationLocation.Underline) f.Underline = true; else if (line.Location == TextDecorationLocation.Strikethrough) f.Strike = true; }
                if (f.Mark.Length == 0) f.Mark = Hex(around.Background);
                if (f.Raise == 0 && !(around is InlineUIContainer))
                    f.Raise = around.BaselineAlignment == BaselineAlignment.Superscript ? 1 : around.BaselineAlignment == BaselineAlignment.Subscript ? -1 : 0;
            }
            return f;
        }

        // --- locked objects --------------------------------------------------------------------------

        internal static string Name(string kind, int count = 1)
        {
            bool one = count == 1;
            return kind == "image" ? (one ? Lang.T("immagine", "picture") : Lang.T("immagini", "pictures")) :
                kind == "table" ? (one ? Lang.T("tabella", "table") : Lang.T("tabelle", "tables")) :
                kind == "revision" ? (one ? Lang.T("paragrafo con revisioni", "paragraph with tracked changes") : Lang.T("paragrafi con revisioni", "paragraphs with tracked changes")) :
                kind == "contents" ? (one ? Lang.T("sommario o campo", "table of contents or field") : Lang.T("sommari o campi", "tables of contents or fields")) :
                kind == "field" ? (one ? Lang.T("campo automatico", "automatic field") : Lang.T("campi automatici", "automatic fields")) :
                kind == "note" ? (one ? Lang.T("nota", "note") : Lang.T("note", "notes")) :
                kind == "break" ? (one ? Lang.T("interruzione di pagina", "page break") : Lang.T("interruzioni di pagina", "page breaks")) :
                kind == "section" ? (one ? Lang.T("sezione", "section") : Lang.T("sezioni", "sections")) :
                kind == "comment" ? (one ? Lang.T("commento", "comment") : Lang.T("commenti", "comments")) :
                (one ? Lang.T("oggetto", "object") : Lang.T("oggetti", "objects"));
        }

        private object Show(string id)
        {
            DocObject what;
            if (id == null || !File.Objects.TryGetValue(id, out what)) return null;
            double room = Math.Max(120, (File.PageWidth - 2 * File.MarginX) * Px);
            if (what.Image != null)
            {
                try
                {
                    double width = what.Width > 0 ? what.Width * Px : 300;
                    var picture = new BitmapImage();
                    picture.BeginInit();
                    picture.CacheOption = BitmapCacheOption.OnLoad;
                    picture.DecodePixelWidth = (int)Math.Min(1600, Math.Max(16, Math.Min(room, width) * 1.5)); // Never the full photo in memory.
                    picture.StreamSource = new MemoryStream(what.Image, false);
                    picture.EndInit();
                    picture.Freeze();
                    var image = new Image { Source = picture, MaxWidth = room, Width = width, Stretch = Stretch.Uniform };
                    System.Windows.Automation.AutomationProperties.SetName(image, Name("image"));
                    return image;
                }
                catch (Exception) { }
            }
            string name = Name(what.Kind);
            if (!what.Block)
            {
                if (what.Kind == "field" && what.Text.Length > 0 || what.Kind == "note")
                    return new TextBlock { Text = what.Text, Background = Brushes.Gainsboro, Foreground = Brushes.Black, TextWrapping = TextWrapping.Wrap, MaxWidth = room, ToolTip = name };
                return new Border { BorderBrush = Brushes.DarkGray, BorderThickness = new Thickness(0.5), Background = Brushes.WhiteSmoke, Padding = new Thickness(4, 0, 4, 0),
                    Child = new TextBlock { Text = what.Text.Length > 0 && what.Text.Length < 200 ? what.Text : name, Foreground = Brushes.DimGray, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = room } };
            }
            var body = new StackPanel();
            body.Children.Add(new TextBlock { Text = Lang.T("Solo lettura · ", "Read-only · ") + name, FontSize = 11, Foreground = Brushes.DimGray, FontFamily = new FontFamily("Segoe UI") });
            string text = what.Text.Length > 4000 ? what.Text.Substring(0, 4000) + "…" : what.Text;
            if (text.Trim().Length > 0) body.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Black, FontSize = 14, Margin = new Thickness(0, 4, 0, 0) });
            return new Border { BorderBrush = Brushes.DarkGray, BorderThickness = new Thickness(3, 0, 0, 0), Background = Brushes.WhiteSmoke, Padding = new Thickness(8, 4, 8, 4), Child = body };
        }

        object IValueConverter.Convert(object value, Type type, object parameter, CultureInfo culture) { return Show(value as string); }
        object IValueConverter.ConvertBack(object value, Type type, object parameter, CultureInfo culture) { throw new NotSupportedException(); }
    }
}
