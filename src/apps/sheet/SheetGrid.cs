using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace LucyAI.Apps.Sheet
{
    // The cells on screen. Only the visible ones are drawn, so a sheet of 100,000 rows costs as much as a small one.
    internal sealed class SheetGrid : Grid
    {
        private const double HeadHeight = 24, RowHeight = 24, HeadWidth = 52, ColWidth = 92;
        private static readonly Brush Head = Paint(238, 241, 248), HeadOn = Paint(200, 240, 232), Lines = Paint(218, 223, 234), HeadInk = Paint(86, 94, 122), Select = Paint(74, 246, 214, 46), Edge = Paint(12, 150, 128);
        private static readonly Typeface Plain = Face(false, false), Bold = Face(true, false), Italic = Face(false, true), Both = Face(true, true);

        private readonly SheetWork work;
        private readonly Surface surface;
        private readonly ScrollBar down = new ScrollBar { Orientation = Orientation.Vertical }, across = new ScrollBar { Orientation = Orientation.Horizontal };
        private readonly TextBox editor = new TextBox { Visibility = Visibility.Collapsed, BorderThickness = new Thickness(2), BorderBrush = Edge, Background = MiniUi.Paper, Foreground = MiniUi.Ink, FontSize = 13,
                                                        Padding = new Thickness(1, 0, 1, 0), VerticalContentAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        private int endRow = 1, endCol = 1;    // the other corner of the selection
        private string copied;
        private SheetCell[,] cells;
        private int copiedRow, copiedCol;

        internal event Action Selected;             // the selection moved
        internal event Action<string> Problem;      // a sentence to show
        internal event Action<string> Command;      // "undo", "redo", "insert_row"…

        private static Brush Paint(byte r, byte g, byte b, byte a = 255) { var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b)); brush.Freeze(); return brush; }
        private static Typeface Face(bool bold, bool italic) { return new Typeface(new FontFamily("Segoe UI"), italic ? FontStyles.Italic : FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal); }

        internal SheetGrid(SheetWork work)
        {
            this.work = work;
            Background = MiniUi.Paper;
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            surface = new Surface(this);
            var holder = new Grid { ClipToBounds = true };
            holder.Children.Add(surface);
            holder.Children.Add(editor);
            Children.Add(holder);
            SetColumn(down, 1); Children.Add(down);
            SetRow(across, 1); Children.Add(across);
            AutomationProperties.SetName(down, Lang.T("Scorri le righe", "Scroll rows"));
            AutomationProperties.SetName(across, Lang.T("Scorri le colonne", "Scroll columns"));
            AutomationProperties.SetName(editor, Lang.T("Contenuto della cella", "Cell content"));
            down.Minimum = across.Minimum = 1; down.Value = across.Value = 1;
            down.SmallChange = across.SmallChange = 1;
            down.ValueChanged += delegate { surface.InvalidateVisual(); Place(); };
            across.ValueChanged += delegate { surface.InvalidateVisual(); Place(); };
            surface.SizeChanged += delegate { Measure(); };
            MouseWheel += (s, e) => { if (Keyboard.Modifiers == ModifierKeys.Shift) across.Value -= Math.Sign(e.Delta); else down.Value = Step((int)down.Value, -Math.Sign(e.Delta) * 3); e.Handled = true; };
            editor.PreviewKeyDown += EditorKey;
            editor.LostKeyboardFocus += delegate { if (editor.IsVisible && !leaving) Commit(0, 0, false); };
        }

        private SheetPage Page { get { return work.Book.Page; } }
        internal SheetArea Area { get { return new SheetArea(Math.Min(work.Row, endRow), Math.Min(work.Col, endCol), Math.Max(work.Row, endRow), Math.Max(work.Col, endCol)); } }
        private int Top { get { return Math.Max(1, (int)down.Value); } }
        private int Left { get { return Math.Max(1, (int)across.Value); } }

        // After a change of the book or a selection made by an action.
        internal void Refresh(bool show)
        {
            if (show) { endRow = work.Row; endCol = work.Col; }
            Cancel();
            Measure();
            if (show) Show(work.Row, work.Col);
            surface.InvalidateVisual();
            Tell();
        }

        internal UIElement Screen { get { return surface; } } // for the tests
        internal TextBox Editor { get { return editor; } }

        internal void Home() { down.Value = across.Value = 1; }

        private void Measure()
        {
            var used = Page.Used;
            double rows = Math.Max(1, Math.Floor((surface.ActualHeight - HeadHeight) / RowHeight) - 1);
            down.Maximum = Math.Max(Math.Max(100, work.Row), (used == null ? 0 : used.Bottom) + 20);
            down.ViewportSize = down.LargeChange = rows;
            across.Maximum = Math.Max(Math.Max(26, work.Col), (used == null ? 0 : used.Right) + 5);
            across.ViewportSize = across.LargeChange = Math.Max(1, Math.Floor((surface.ActualWidth - HeadWidth) / ColWidth) - 1);
        }

        private double WidthOf(int col)
        {
            var span = Page.Span(col);
            return span == null ? ColWidth : span.Hidden ? 0 : span.Width > 0 ? Math.Round(span.Width * 7.2 + 6) : ColWidth;
        }

        private double HeightOf(int row)
        {
            Dictionary<string, string> marks;
            if (!Page.RowMarks.TryGetValue(row, out marks)) return RowHeight;
            if (Page.RowHidden(row)) return 0;
            string text;
            double height;
            return marks.TryGetValue("ht", out text) && Double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out height) ? Math.Max(18, Math.Min(400, height * 4 / 3)) : RowHeight;
        }

        // The next row that shows, count rows away.
        private int Step(int row, int count)
        {
            int way = Math.Sign(count), left = Math.Abs(count), last = row;
            while (left > 0 && row + way >= 1 && row + way <= Sheets.ExcelRows) { row += way; if (HeightOf(row) > 0) { last = row; left--; } }
            return last;
        }

        private int Side(int col, int way)
        {
            for (int to = col + way; to >= 1 && to <= Sheets.ExcelCols; to += way) if (WidthOf(to) > 0) return to;
            return col;
        }

        private void Show(int row, int col)
        {
            if (row < Top) down.Value = row;
            else
            {
                double y = 0, room = Math.Max(RowHeight, surface.ActualHeight - HeadHeight);
                int first = row;
                while (first >= 1 && (y += HeightOf(first)) <= room) first--;
                if (surface.ActualHeight > 0 && Top < first + 1) { if (down.Maximum < row) down.Maximum = row; down.Value = first + 1; }
            }
            if (col < Left) across.Value = col;
            else
            {
                double x = 0, room = Math.Max(ColWidth, surface.ActualWidth - HeadWidth);
                int first = col;
                while (first >= 1 && (x += WidthOf(first)) <= room) first--;
                if (surface.ActualWidth > 0 && Left < first + 1) { if (across.Maximum < col) across.Maximum = col; across.Value = Math.Min(col, first + 1); }
            }
        }

        private Rect Bounds(int row, int col)
        {
            double x = HeadWidth, y = HeadHeight;
            if (col >= Left) for (int c = Left; c < col && x < 20000; c++) x += WidthOf(c); else for (int c = col; c < Left; c++) x -= WidthOf(c);
            if (row >= Top) for (int r = Top; r < row && y < 20000; r++) y += HeightOf(r); else for (int r = row; r < Top && y > -20000; r++) y -= HeightOf(r);
            return new Rect(x, y, WidthOf(col), HeightOf(row));
        }

        // The cell under a point; row or column 0 on the headings.
        private void Hit(Point at, out int row, out int col)
        {
            row = col = 0;
            double x = HeadWidth, y = HeadHeight;
            if (at.X >= HeadWidth) for (col = Left; col < Sheets.ExcelCols && (x += WidthOf(col)) <= at.X; col++) { }
            if (at.Y >= HeadHeight) for (row = Top; row < Sheets.ExcelRows && (y += HeightOf(row)) <= at.Y; row++) { }
        }

        internal void Go(int row, int col, bool extend = false)
        {
            row = Math.Max(1, Math.Min(Sheets.ExcelRows, row));
            col = Math.Max(1, Math.Min(Sheets.ExcelCols, col));
            if (extend) { endRow = row; endCol = col; } else { work.Row = endRow = row; work.Col = endCol = col; }
            Show(row, col);
            surface.InvalidateVisual();
            Tell();
        }

        private void Tell()
        {
            var area = Area;
            string name = area.ToString() + " " + SheetWork.Short(work.Book.Show(Page, work.Row, work.Col), 200);
            AutomationProperties.SetName(surface, name);
            var peer = UIElementAutomationPeer.FromElement(surface);
            if (peer != null) peer.RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, "", name);
            var selected = Selected;
            if (selected != null) selected();
        }

        private void Say(string text) { var problem = Problem; if (problem != null) problem(text); }
        private void Ask(string command) { var handler = Command; if (handler != null) handler(command); }

        private bool Try(Action act)
        {
            try { act(); return true; }
            catch (SheetRefusal e) { Say(e.Message); }
            catch (SheetSyntaxException e) { Say(e.Message); }
            return false;
        }

        // --- writing in a cell -----------------------------------------------------------------------

        private bool leaving;
        private string original;

        internal void Edit(string start = null)
        {
            Show(work.Row, work.Col);
            UpdateLayout();
            original = work.Book.Typed(Page, work.Row, work.Col);
            editor.Text = start ?? original;
            editor.Visibility = Visibility.Visible;
            Place();
            editor.Focus();
            editor.CaretIndex = editor.Text.Length;
        }

        private void Place()
        {
            if (!editor.IsVisible) return;
            var at = Bounds(work.Row, work.Col);
            editor.Margin = new Thickness(at.X - 1, at.Y - 1, 0, 0);
            editor.MinWidth = Math.Max(at.Width, 60) + 2;
            editor.MaxWidth = Math.Max(editor.MinWidth, surface.ActualWidth - at.X);
            editor.Height = Math.Max(at.Height, RowHeight) + 2;
        }

        private void Cancel()
        {
            if (!editor.IsVisible) return;
            leaving = true;
            bool had = editor.IsKeyboardFocusWithin;
            editor.Visibility = Visibility.Collapsed;
            if (had) surface.Focus();
            leaving = false;
        }

        // Writes what was typed and moves. False, with the editor still there, when it cannot be read.
        private bool Commit(int dr, int dc, bool focus)
        {
            string text = editor.Text;
            if (text != original && !Try(() => work.Book.Type(work.Row, work.Col, text))) { if (!focus) Cancel(); return false; }
            Cancel();
            if (focus) surface.Focus();
            if (dr != 0 || dc != 0) Go(dr == 0 ? work.Row : Step(work.Row, dr), dc == 0 ? work.Col : Side(work.Col, dc));
            return true;
        }

        // An edit still open when an action arrives is written first.
        internal void Settle() { if (editor.IsVisible) Commit(0, 0, false); }

        // From the line above the grid.
        internal bool Write(string text)
        {
            if (text == work.Book.Typed(Page, work.Row, work.Col)) return true;
            return Try(() => work.Book.Type(work.Row, work.Col, text));
        }

        internal void Take() { surface.Focus(); }

        private void EditorKey(object sender, KeyEventArgs e)
        {
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            if (e.Key == Key.Enter) { Commit(shift ? -1 : 1, 0, true); e.Handled = true; }
            else if (e.Key == Key.Tab) { Commit(0, shift ? -1 : 1, true); e.Handled = true; }
            else if (e.Key == Key.Escape) { Cancel(); surface.Focus(); e.Handled = true; }
        }

        // --- keyboard, clipboard, mouse --------------------------------------------------------------

        private void Press(KeyEventArgs e)
        {
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0, ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) return;
            int row = shift ? endRow : work.Row, col = shift ? endCol : work.Col, page = Math.Max(1, (int)down.ViewportSize);
            var used = Page.Used;
            switch (e.Key)
            {
                case Key.Up: Go(ctrl ? 1 : Step(row, -1), col, shift); break;
                case Key.Down: Go(ctrl ? used == null ? 1 : used.Bottom : Step(row, 1), col, shift); break;
                case Key.Left: Go(row, ctrl ? 1 : Side(col, -1), shift); break;
                case Key.Right: Go(row, ctrl ? used == null ? 1 : used.Right : Side(col, 1), shift); break;
                case Key.PageUp: Go(Step(row, -page), col, shift); break;
                case Key.PageDown: Go(Step(row, page), col, shift); break;
                case Key.Home: Go(ctrl ? 1 : row, 1, shift); break;
                case Key.End: Go(ctrl && used != null ? used.Bottom : row, used == null ? 1 : used.Right, shift); break;
                case Key.Enter: Go(Step(row, shift ? -1 : 1), col); break;
                case Key.Tab:
                    if (ctrl) return;
                    Go(row, Side(work.Col, shift ? -1 : 1)); break;
                case Key.F2: Edit(); break;
                case Key.Delete: case Key.Back: Try(() => work.Book.Clear(Area)); break;
                case Key.Apps: return;
                default:
                    if (!ctrl) return;
                    if (e.Key == Key.C) Copy();
                    else if (e.Key == Key.X) { if (Copy()) Try(() => work.Book.Clear(Area)); }
                    else if (e.Key == Key.V) Paste();
                    else if (e.Key == Key.Z) Ask(shift ? "redo" : "undo");
                    else if (e.Key == Key.Y) Ask("redo");
                    else if (e.Key == Key.D) Try(() => work.Book.Fill(Area, true));
                    else if (e.Key == Key.A) { work.Row = work.Col = 1; endRow = used == null ? 1 : used.Bottom; endCol = used == null ? 1 : used.Right; surface.InvalidateVisual(); Tell(); }
                    else return;
                    break;
            }
            e.Handled = true;
        }

        private bool Copy()
        {
            var area = Area;
            var used = Page.Used;
            if (used == null) return false;
            int bottom = Math.Max(area.Top, Math.Min(area.Bottom, used.Bottom)), right = Math.Max(area.Left, Math.Min(area.Right, used.Right));
            if ((long)(bottom - area.Top + 1) * (right - area.Left + 1) > 200000) { Say(Lang.T("È troppo da copiare in una volta.", "That is too much to copy at once.")); return false; }
            var text = new StringBuilder();
            cells = new SheetCell[bottom - area.Top + 1, right - area.Left + 1];
            for (int r = area.Top; r <= bottom; r++)
            {
                for (int c = area.Left; c <= right; c++)
                {
                    cells[r - area.Top, c - area.Left] = Page.At(r, c);
                    string shown = work.Book.Show(Page, r, c);
                    if (shown.IndexOfAny(new[] { '\t', '\n', '"' }) >= 0) shown = "\"" + shown.Replace("\"", "\"\"") + "\"";
                    text.Append(c > area.Left ? "\t" : "").Append(shown);
                }
                if (r < bottom) text.Append("\r\n");
            }
            copied = text.ToString();
            copiedRow = area.Top; copiedCol = area.Left;
            try { Clipboard.SetText(copied.Length == 0 ? " " : copied); if (copied.Length == 0) copied = " "; return true; }
            catch (System.Runtime.InteropServices.ExternalException) { Say(Lang.T("Gli appunti sono occupati: riprova.", "The clipboard is busy: try again.")); return false; }
        }

        private void Paste()
        {
            string text;
            try { text = Clipboard.ContainsText() ? Clipboard.GetText() : ""; }
            catch (System.Runtime.InteropServices.ExternalException) { Say(Lang.T("Gli appunti sono occupati: riprova.", "The clipboard is busy: try again.")); return; }
            if (text.Length == 0) return;
            var area = Area;
            int rows = 0, cols = 0;
            Try(() => work.Book.Do(() =>
            {
                if (text == copied && cells != null)
                {
                    // Our own cells: formulas move with them, and one cell fills the whole selection.
                    bool one = cells.Length == 1;
                    rows = one ? Math.Min(area.Bottom - area.Top + 1, 10000) : cells.GetLength(0);
                    cols = one ? Math.Min(area.Right - area.Left + 1, 200) : cells.GetLength(1);
                    for (int r = 0; r < rows; r++)
                        for (int c = 0; c < cols; c++)
                        {
                            var cell = cells[one ? 0 : r, one ? 0 : c];
                            if (cell != null && cell.Foreign != null) cell = new SheetCell(cell.Value, null, cell.Style);
                            work.Book.Set(area.Top + r, area.Left + c, SheetBook.Moved(cell, area.Top + (one ? r : 0) - copiedRow, area.Left + (one ? c : 0) - copiedCol));
                        }
                    return;
                }
                var lines = Sheets.ReadCsv(text, '\t', SheetBook.MaxCells);
                rows = lines.Count;
                for (int r = 0; r < lines.Count; r++)
                    for (int c = 0; c < lines[r].Count; c++)
                    {
                        string value = (string)lines[r][c];
                        cols = Math.Max(cols, lines[r].Count);
                        try { work.Book.Type(area.Top + r, area.Left + c, value); }
                        catch (SheetSyntaxException) { work.Book.Type(area.Top + r, area.Left + c, "'" + value); }
                    }
            }));
            if (rows > 0) { work.Row = area.Top; work.Col = area.Left; endRow = area.Top + rows - 1; endCol = area.Left + Math.Max(1, cols) - 1; surface.InvalidateVisual(); Tell(); }
        }

        private ContextMenu Menu(int row, int col)
        {
            var menu = new ContextMenu();
            Action<string, string> add = (text, command) => { var item = new MenuItem { Header = text }; item.Click += delegate { Ask(command); }; menu.Items.Add(item); };
            add(Lang.T("Inserisci riga sopra", "Insert row above"), "insert_row");
            add(Lang.T("Elimina riga", "Delete row"), "remove_row");
            menu.Items.Add(new Separator());
            add(Lang.T("Inserisci colonna a sinistra", "Insert column to the left"), "insert_column");
            add(Lang.T("Elimina colonna", "Delete column"), "remove_column");
            menu.Items.Add(new Separator());
            add(Lang.T("Grassetto", "Bold"), "bold");
            foreach (string look in new[] { "euro", "percent", "number", "date" })
                add(look == "euro" ? "Euro" : look == "percent" ? Lang.T("Percentuale", "Percent") : look == "number" ? Lang.T("Numero", "Number") : Lang.T("Data", "Date"), look);
            return menu;
        }

        // --- drawing ---------------------------------------------------------------------------------

        private sealed class Surface : FrameworkElement
        {
            private readonly SheetGrid grid;
            private int sizing;             // the column whose edge is being dragged
            private double from, width;
            private double wanted;
            private bool dragging;

            internal Surface(SheetGrid grid) { this.grid = grid; Focusable = true; ClipToBounds = true; FocusVisualStyle = null; }

            protected override AutomationPeer OnCreateAutomationPeer() { return new Peer(this); }
            private sealed class Peer : FrameworkElementAutomationPeer
            {
                internal Peer(FrameworkElement owner) : base(owner) { }
                protected override string GetClassNameCore() { return "SheetGrid"; }
                protected override AutomationControlType GetAutomationControlTypeCore() { return AutomationControlType.Custom; }
                protected override bool IsControlElementCore() { return true; }
            }

            protected override HitTestResult HitTestCore(PointHitTestParameters p) { return new PointHitTestResult(this, p.HitPoint); }
            protected override void OnKeyDown(KeyEventArgs e) { grid.Press(e); if (!e.Handled) base.OnKeyDown(e); }
            protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) { InvalidateVisual(); }
            protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { InvalidateVisual(); }

            protected override void OnTextInput(TextCompositionEventArgs e)
            {
                if (e.Text.Length > 0 && !Char.IsControl(e.Text[0])) { grid.Edit(e.Text); e.Handled = true; }
                else base.OnTextInput(e);
            }

            private int EdgeAt(Point at)
            {
                if (at.Y > HeadHeight || at.X < HeadWidth) return 0;
                double x = HeadWidth;
                for (int c = grid.Left; x < ActualWidth; c++) { x += grid.WidthOf(c); if (Math.Abs(at.X - x) < 4) return c; }
                return 0;
            }

            protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
            {
                grid.Settle();
                Focus();
                var at = e.GetPosition(this);
                sizing = EdgeAt(at);
                if (sizing > 0) { from = at.X; width = wanted = grid.WidthOf(sizing); CaptureMouse(); return; }
                int row, col;
                grid.Hit(at, out row, out col);
                bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
                var used = grid.Page.Used;
                if (row == 0 && col == 0) return;
                if (row == 0) { grid.Go(1, col); grid.endRow = Math.Max(1, used == null ? 1 : used.Bottom); grid.Tell(); InvalidateVisual(); return; }
                if (col == 0) { grid.Go(row, 1); grid.endCol = Math.Max(1, used == null ? 1 : used.Right); grid.Tell(); InvalidateVisual(); return; }
                grid.Go(row, col, shift);
                if (e.ClickCount == 2) { grid.Edit(); return; }
                dragging = true;
                CaptureMouse();
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                var at = e.GetPosition(this);
                if (sizing > 0) { wanted = Math.Max(24, width + at.X - from); InvalidateVisual(); return; }
                if (!dragging) { Cursor = EdgeAt(at) > 0 ? Cursors.SizeWE : Cursors.Cross; return; }
                int row, col;
                grid.Hit(new Point(Math.Max(HeadWidth, at.X), Math.Max(HeadHeight, at.Y)), out row, out col);
                if (row != grid.endRow || col != grid.endCol) grid.Go(row, col, true);
            }

            protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
            {
                int col = sizing;
                sizing = 0;
                dragging = false;
                ReleaseMouseCapture();
                if (col > 0 && Math.Abs(wanted - width) > 1) grid.work.Book.Width(col, (wanted - 6) / 7.2);
            }

            protected override void OnLostMouseCapture(MouseEventArgs e) { sizing = 0; dragging = false; InvalidateVisual(); }

            protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
            {
                int row, col;
                grid.Settle();
                grid.Hit(e.GetPosition(this), out row, out col);
                row = Math.Max(1, row); col = Math.Max(1, col);
                if (!grid.Area.Has(row, col)) grid.Go(row, col);
                Open(row, col);
                e.Handled = true;
            }

            protected override void OnContextMenuOpening(ContextMenuEventArgs e) { e.Handled = true; }
            protected override void OnKeyUp(KeyEventArgs e) { if (e.Key == Key.Apps) { Open(grid.work.Row, grid.work.Col); e.Handled = true; } else base.OnKeyUp(e); }

            private void Open(int row, int col)
            {
                var menu = grid.Menu(row, col);
                menu.PlacementTarget = this;
                menu.IsOpen = true;
            }

            private FormattedText Text(string text, Typeface face, Brush ink, double size = 13)
            {
                if (text.Length > 500) text = text.Substring(0, 500);
                int line = text.IndexOf('\n');
                if (line >= 0) text = text.Substring(0, line).TrimEnd('\r') + " …";
                return new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, size, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            }

            private double WidthOf(int col) { return col == sizing ? wanted : grid.WidthOf(col); }

            protected override void OnRender(DrawingContext canvas)
            {
                var book = grid.work.Book;
                var page = grid.Page;
                canvas.DrawRectangle(MiniUi.Paper, null, new Rect(RenderSize));
                var cols = new List<KeyValuePair<int, double>>();
                var rows = new List<KeyValuePair<int, double>>();
                double x = HeadWidth, y = HeadHeight;
                for (int c = grid.Left; x < ActualWidth && c <= Sheets.ExcelCols; c++) { cols.Add(new KeyValuePair<int, double>(c, x)); x += WidthOf(c); }
                for (int r = grid.Top; y < ActualHeight && r <= Sheets.ExcelRows; r++) { double h = grid.HeightOf(r); if (h > 0) rows.Add(new KeyValuePair<int, double>(r, y)); y += h; }
                var pen = new Pen(Lines, 1);
                pen.Freeze();
                var area = grid.Area;

                foreach (var r in rows)
                    foreach (var c in cols)
                    {
                        var cell = page.At(r.Key, c.Key);
                        if (cell != null && cell.Style.Fill != null) canvas.DrawRectangle(Color(cell.Style.Fill.Value), null, new Rect(c.Value, r.Value, WidthOf(c.Key), grid.HeightOf(r.Key)));
                    }
                foreach (var c in cols) { double at = Math.Round(c.Value + WidthOf(c.Key)) - .5; canvas.DrawLine(pen, new Point(at, 0), new Point(at, ActualHeight)); }
                foreach (var r in rows) { double at = Math.Round(r.Value + grid.HeightOf(r.Key)) - .5; canvas.DrawLine(pen, new Point(0, at), new Point(ActualWidth, at)); }

                var shown = page.Merges.Where(m => rows.Count > 0 && cols.Count > 0 && m.Bottom >= rows[0].Key && m.Top <= rows[rows.Count - 1].Key && m.Right >= cols[0].Key && m.Left <= cols[cols.Count - 1].Key).ToList();
                foreach (var r in rows)
                    foreach (var c in cols)
                    {
                        var cell = page.At(r.Key, c.Key);
                        if (cell == null || cell.Empty || WidthOf(c.Key) < 4 || shown.Any(m => m.Has(r.Key, c.Key))) continue;
                        Cell(canvas, book, page, cell, r.Key, c.Key, new Rect(c.Value, r.Value, WidthOf(c.Key), grid.HeightOf(r.Key)), true);
                    }
                foreach (var m in shown)
                {
                    var first = grid.Bounds(m.Top, m.Left);
                    var last = grid.Bounds(m.Bottom, m.Right);
                    var all = new Rect(first.TopLeft, last.BottomRight);
                    var cell = page.At(m.Top, m.Left);
                    canvas.DrawRectangle(cell != null && cell.Style.Fill != null ? Color(cell.Style.Fill.Value) : MiniUi.Paper, pen, all);
                    if (cell != null && !cell.Empty) Cell(canvas, book, page, cell, m.Top, m.Left, all, false);
                }

                // The selection
                if (rows.Count > 0 && cols.Count > 0)
                {
                    var one = grid.Bounds(Math.Max(area.Top, rows[0].Key), Math.Max(area.Left, cols[0].Key));
                    var two = grid.Bounds(Math.Min(area.Bottom, rows[rows.Count - 1].Key), Math.Min(area.Right, cols[cols.Count - 1].Key));
                    if (area.Bottom >= rows[0].Key && area.Top <= rows[rows.Count - 1].Key && area.Right >= cols[0].Key && area.Left <= cols[cols.Count - 1].Key)
                    {
                        var box = new Rect(one.X, one.Y, Math.Max(0, two.Right - one.X), Math.Max(0, two.Bottom - one.Y));
                        canvas.DrawRectangle(area.Top != area.Bottom || area.Left != area.Right ? Select : null, new Pen(Edge, IsKeyboardFocused ? 2 : 1), box);
                    }
                }

                // The headings, over whatever scrolled under them
                canvas.DrawRectangle(Head, null, new Rect(0, 0, ActualWidth, HeadHeight));
                canvas.DrawRectangle(Head, null, new Rect(0, 0, HeadWidth, ActualHeight));
                foreach (var c in cols)
                {
                    double w = WidthOf(c.Key);
                    if (c.Key >= area.Left && c.Key <= area.Right) canvas.DrawRectangle(HeadOn, null, new Rect(c.Value, 0, w, HeadHeight));
                    var name = Text(Sheets.Column(c.Key), Plain, HeadInk, 12);
                    if (w > name.Width) canvas.DrawText(name, new Point(c.Value + (w - name.Width) / 2, (HeadHeight - name.Height) / 2));
                    canvas.DrawLine(pen, new Point(Math.Round(c.Value + w) - .5, 0), new Point(Math.Round(c.Value + w) - .5, HeadHeight));
                }
                foreach (var r in rows)
                {
                    double h = grid.HeightOf(r.Key);
                    if (r.Key >= area.Top && r.Key <= area.Bottom) canvas.DrawRectangle(HeadOn, null, new Rect(0, r.Value, HeadWidth, h));
                    var name = Text(r.Key.ToString(CultureInfo.InvariantCulture), Plain, HeadInk, 12);
                    canvas.DrawText(name, new Point(HeadWidth - 8 - name.Width, r.Value + (h - name.Height) / 2));
                    canvas.DrawLine(pen, new Point(0, Math.Round(r.Value + h) - .5), new Point(HeadWidth, Math.Round(r.Value + h) - .5));
                }
                canvas.DrawRectangle(Head, pen, new Rect(-1, -1, HeadWidth + .5, HeadHeight + .5));
            }

            private readonly Dictionary<uint, Brush> brushes = new Dictionary<uint, Brush>();
            private Brush Color(uint rgb)
            {
                Brush brush;
                if (!brushes.TryGetValue(rgb, out brush)) brushes[rgb] = brush = Paint((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
                return brush;
            }

            private void Cell(DrawingContext canvas, SheetBook book, SheetPage page, SheetCell cell, int row, int col, Rect at, bool spill)
            {
                object value = book.Value(page, row, col);
                string text = cell.Style.Format.Show(value, book.Locale);
                if (text.Length == 0) return;
                var style = cell.Style;
                var ink = value is SheetFault ? Brushes.Firebrick : cell.Foreign != null ? HeadInk : style.Ink != null ? Color(style.Ink.Value) : MiniUi.Ink;
                var drawn = Text(text, style.Bold ? style.Italic ? Both : Bold : style.Italic ? Italic : Plain, ink);
                bool number = value is double;
                var align = style.Align != SheetAlign.Auto ? style.Align : number ? SheetAlign.Right : value is bool || value is SheetFault ? SheetAlign.Center : SheetAlign.Left;
                if (number && drawn.Width > at.Width - 6 && at.Width > 8) drawn = Text(new string('#', Math.Max(1, (int)(at.Width / 8) - 1)), Plain, ink); // never a number cut short
                double right = at.Right;
                if (spill && !number && align == SheetAlign.Left)
                    for (int c = col + 1; right < at.X + drawn.Width + 8 && right < ActualWidth; c++) { var next = page.At(row, c); if (next != null && !next.Empty) break; right += WidthOf(c); }
                double x = align == SheetAlign.Right ? at.Right - 5 - drawn.Width : align == SheetAlign.Center ? at.X + (at.Width - drawn.Width) / 2 : at.X + 5;
                canvas.PushClip(new RectangleGeometry(new Rect(at.X + 1, at.Y, Math.Max(0, right - at.X - 2), at.Height)));
                // Text that runs over the next cells hides the lines between them.
                if (right > at.Right) canvas.DrawRectangle(style.Fill != null ? Color(style.Fill.Value) : MiniUi.Paper, null, new Rect(at.Right - 2, at.Y + 1, Math.Max(0, Math.Min(right, x + drawn.Width + 4) - at.Right + 2), Math.Max(0, at.Height - 2.5)));
                canvas.DrawText(drawn, new Point(Math.Max(x, align == SheetAlign.Right ? Math.Min(x, at.X + 5) : at.X + 2), at.Y + (at.Height - drawn.Height) / 2));
                canvas.Pop();
            }
        }
    }
}
