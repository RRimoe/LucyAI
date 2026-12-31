using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace LucyAI.Apps.Pdf
{
    // The pages, one below the other. Only the ones on screen and their neighbours are kept drawn, so a book weighs
    // as much as a letter. Drawing happens on a background thread, one page at a time.
    internal sealed class PdfPages : FrameworkElement
    {
        internal const double Gap = 12, MinZoom = .1, MaxZoom = 6;
        private const double PerPoint = 96.0 / 72;
        private const int MaxPixels = 4000000; // For a page, 16 MB. Above, the page is drawn softer and the part on screen again, sharp.

        internal enum Fit { Width, Page, Free }

        private sealed class Shot { internal BitmapSource Image; internal int Width; } // Width: of the whole page, in pixels.
        private sealed class Patch { internal int Page, Width; internal Int32Rect Area; internal BitmapSource Image; }

        private PdfFile file;
        private double[] tops = new double[0]; // Points and gaps are kept apart: tops are in points, without gaps.
        private double widest = 1;
        private readonly Dictionary<int, Shot> shots = new Dictionary<int, Shot>();
        private readonly Dictionary<int, PdfPageText> texts = new Dictionary<int, PdfPageText>();
        private Patch patch;
        private bool working, dragging;
        private int version;
        private readonly DispatcherTimer settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
        private double x, y, zoom = 1;
        private Fit fit = Fit.Width;

        // The selection: from a gap between characters to another, in either direction.
        private struct Spot { internal int Page, At; }
        private Spot anchor, active;

        internal IList<PdfHit> Hits = new PdfHit[0];
        internal int Hit = -1;
        internal event Action Moved;                    // Page, zoom, size or selection: the bars follow.
        internal event Action<PdfLink> LinkClicked;
        internal Func<int, PdfPageText> Reader;         // Runs in the background.

        internal PdfPages()
        {
            Focusable = true;
            ClipToBounds = true;
            FocusVisualStyle = null;
            settle.Tick += delegate { settle.Stop(); Work(); };
            IsVisibleChanged += delegate { Work(); };
        }

        internal PdfFile File { get { return file; } }
        internal double Zoom { get { return zoom; } }
        internal Fit Mode { get { return fit; } }
        internal double ScrollX { get { return x; } }
        internal double ScrollY { get { return y; } }
        internal double FullWidth { get { return widest * Scale + 2 * Gap; } }
        internal double FullHeight { get { return file == null ? 0 : Top(file.Pages); } }
        private double Scale { get { return zoom * PerPoint; } }

        internal void Show(PdfFile next)
        {
            version++;
            file = next;
            shots.Clear(); texts.Clear(); patch = null;
            anchor = active = new Spot();
            Hits = new PdfHit[0]; Hit = -1;
            x = y = 0;
            widest = 1;
            tops = new double[next == null ? 1 : next.Pages + 1];
            if (next != null)
                for (int i = 0; i < next.Pages; i++) { tops[i + 1] = tops[i] + next.Height(i); widest = Math.Max(widest, next.Width(i)); }
            Refit();
            Changed();
        }

        // Where page i starts in the whole column, in the window's units.
        private double Top(int i) { return tops[i] * Scale + (i + 1) * Gap; }

        private Rect Place(int i)
        {
            double w = file.Width(i) * Scale, h = file.Height(i) * Scale, room = Math.Max(ActualWidth, FullWidth);
            return new Rect(Round((room - w) / 2 - x), Round(Top(i) - y), w, h);
        }

        private double Dpi { get { var source = PresentationSource.FromVisual(this); return source == null ? 1 : source.CompositionTarget.TransformToDevice.M11; } }
        private double Round(double value) { double dpi = Dpi; return Math.Round(value * dpi) / dpi; } // On whole pixels the text stays sharp.

        // The page across a height of the column.
        private int PageAt(double height)
        {
            int low = 0, high = file.Pages - 1;
            while (low < high) { int middle = (low + high + 1) / 2; if (Top(middle) - Gap <= height) low = middle; else high = middle - 1; }
            return low;
        }

        // The one people would say they are reading.
        internal int Current { get { return file == null ? 0 : y >= FullHeight - ActualHeight - 1 && y > 0 && Place(file.Pages - 1).Top > 0 ? file.Pages - 1 : PageAt(y + ActualHeight / 3); } }

        private IEnumerable<int> Visible()
        {
            if (file == null || ActualHeight <= 0) yield break;
            for (int i = PageAt(y); i < file.Pages && Top(i) < y + ActualHeight; i++) yield return i;
        }

        internal void ScrollTo(double left, double top)
        {
            double oldX = x, oldY = y;
            x = Math.Max(0, Math.Min(left, FullWidth - ActualWidth));
            y = Math.Max(0, Math.Min(top, FullHeight - ActualHeight));
            if (x != oldX || y != oldY) Changed();
        }

        internal void GoTo(int page) { if (file != null) ScrollTo(x, Top(Math.Max(0, Math.Min(page, file.Pages - 1))) - Gap); }

        // A place on a page, a third of the way down the window.
        internal void Reveal(int page, PdfBox box)
        {
            if (file == null) return;
            var place = Place(page);
            var spot = new Rect(place.Left + box.Left * Scale, place.Top + box.Top * Scale, (box.Right - box.Left) * Scale, (box.Bottom - box.Top) * Scale);
            double left = spot.Left < 0 || spot.Right > ActualWidth ? x + spot.Left - 40 : x;
            double top = spot.Top < 20 || spot.Bottom > ActualHeight - 20 ? y + spot.Top - ActualHeight / 3 : y;
            ScrollTo(left, top);
        }

        internal void SetFit(Fit mode) { int page = Current; fit = mode; Refit(); if (mode == Fit.Page) GoTo(page); Changed(); }

        // The point of the document under "at" stays where it is.
        internal void SetZoom(double value, Point? at = null)
        {
            fit = Fit.Free;
            Scaled(Math.Max(MinZoom, Math.Min(MaxZoom, value)), at ?? new Point(ActualWidth / 2, 0));
            Changed();
        }

        private void Scaled(double value, Point at)
        {
            if (file == null || value == zoom) { zoom = value; return; }
            int page = PageAt(y + at.Y);
            var old = Place(page);
            double px = (at.X - old.Left) / Scale, py = (at.Y - old.Top) / Scale;
            zoom = value;
            x = y = 0;
            var now = Place(page);
            ScrollTo(now.Left + px * Scale - at.X, now.Top + py * Scale - at.Y);
        }

        private void Refit()
        {
            if (file == null || fit == Fit.Free || ActualWidth < 50 || ActualHeight < 50) return;
            int page = Current;
            double across = (ActualWidth - 2 * Gap) / (widest * PerPoint);
            double down = (ActualHeight - 2 * Gap) / (file.Height(page) * PerPoint);
            // As wide as the window, but never bigger than comfortable on a wide screen.
            Scaled(Math.Max(MinZoom, fit == Fit.Width ? Math.Min(across, 2) : Math.Min(down, (ActualWidth - 2 * Gap) / (file.Width(page) * PerPoint))), new Point(ActualWidth / 2, 0));
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo info)
        {
            base.OnRenderSizeChanged(info);
            Refit();
            ScrollTo(x, y);
            Changed();
        }

        protected override void OnDpiChanged(DpiScale old, DpiScale now) { base.OnDpiChanged(old, now); Changed(); }

        private void Changed()
        {
            InvalidateVisual();
            var moved = Moved;
            if (moved != null) moved();
            settle.Stop();
            settle.Start();
            Work();
        }

        // ---- drawing

        private int PixelsAcross(int page) { return Math.Max(1, (int)Math.Round(file.Width(page) * Scale * Dpi)); }
        private int Capped(int page)
        {
            int wide = PixelsAcross(page);
            double all = (double)wide * wide * file.Height(page) / file.Width(page);
            return all <= MaxPixels ? wide : Math.Max(1, (int)(wide * Math.Sqrt(MaxPixels / all)));
        }

        // Starts the most useful piece of work, if none is running.
        private async void Work()
        {
            if (working || file == null || !IsVisible) return;
            working = true;
            try
            {
                while (file != null)
                {
                    int now = version;
                    var source = file;
                    var seen = Visible().ToList();
                    if (seen.Count == 0) return;
                    var near = seen.Concat(new[] { seen[seen.Count - 1] + 1, seen[0] - 1 }).Where(i => i >= 0 && i < source.Pages).ToList();
                    foreach (int old in shots.Keys.Where(k => !near.Contains(k)).ToList()) shots.Remove(old);
                    foreach (int old in texts.Keys.Where(k => !near.Contains(k)).ToList()) texts.Remove(old);
                    if (patch != null && !seen.Contains(patch.Page)) patch = null;

                    Shot shot;
                    int page = seen.Concat(near).FirstOrDefault(i => !shots.TryGetValue(i, out shot) || (shot.Width != Capped(i) && !settle.IsEnabled), -1);
                    if (page >= 0)
                    {
                        int w = Capped(page), h = Math.Max(1, (int)Math.Round(w * (double)source.Height(page) / source.Width(page)));
                        var image = await Task.Run(() => Draw(source, page, w, h, new Int32Rect(0, 0, w, h)));
                        if (now != version) continue;
                        shots[page] = new Shot { Image = image, Width = w };
                        InvalidateVisual();
                        continue;
                    }
                    var reader = Reader;
                    page = seen.FirstOrDefault(i => !texts.ContainsKey(i), -1);
                    if (page >= 0 && reader != null)
                    {
                        var text = await Task.Run(() => reader(page));
                        if (now != version) continue;
                        texts[page] = text;
                        InvalidateVisual();
                        continue;
                    }
                    if (settle.IsEnabled) return; // Comes back when the scrolling stops.
                    page = seen.FirstOrDefault(i => shots[i].Width < PixelsAcross(i) && !Covered(i), -1);
                    if (page < 0) return;
                    {
                        int w = PixelsAcross(page), h = Math.Max(1, (int)Math.Round(w * (double)source.Height(page) / source.Width(page)));
                        var area = Part(page, w, h);
                        if (area.Width <= 0 || area.Height <= 0 || seen.Count > 1 && patch != null && patch.Width == w && Bigger(patch.Page, page)) return;
                        var image = await Task.Run(() => Draw(source, page, w, h, area));
                        if (now != version) continue;
                        if (image == null) return;
                        patch = new Patch { Page = page, Width = w, Area = area, Image = image };
                        InvalidateVisual();
                    }
                }
            }
            finally { working = false; }
        }

        // The part of a page on screen, in its pixels.
        private Int32Rect Part(int page, int w, int h)
        {
            var place = Place(page);
            double dpi = Dpi;
            int left = Math.Max(0, (int)Math.Floor(-place.Left * dpi)), top = Math.Max(0, (int)Math.Floor(-place.Top * dpi));
            int right = Math.Min(w, (int)Math.Ceiling((ActualWidth - place.Left) * dpi)), bottom = Math.Min(h, (int)Math.Ceiling((ActualHeight - place.Top) * dpi));
            return new Int32Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
        }

        private bool Covered(int page)
        {
            if (patch == null || patch.Page != page || patch.Width != PixelsAcross(page)) return false;
            var need = Part(page, patch.Width, Int32.MaxValue / 4);
            need.Height = Math.Min(need.Height, (int)Math.Round(patch.Width * (double)file.Height(page) / file.Width(page)) - need.Y);
            return need.X >= patch.Area.X && need.Y >= patch.Area.Y && need.X + need.Width <= patch.Area.X + patch.Area.Width && need.Y + need.Height <= patch.Area.Y + patch.Area.Height;
        }

        // With two pages on screen only the one that fills more of it is drawn sharp.
        private bool Bigger(int a, int b) { return Seen(a) >= Seen(b) && Covered(a); }
        private double Seen(int page) { var p = Place(page); return Math.Min(p.Bottom, ActualHeight) - Math.Max(p.Top, 0); }

        private static BitmapSource Draw(PdfFile source, int page, int w, int h, Int32Rect area)
        {
            BitmapSource image = null;
            try
            {
                source.Render(page, w, h, area.X, area.Y, area.Width, area.Height, false, (pixels, stride) => {
                    image = BitmapSource.Create(area.Width, area.Height, 96, 96, PixelFormats.Bgr32, null, pixels, stride * area.Height, stride);
                    image.Freeze();
                });
            }
            catch (OutOfMemoryException) { image = null; } // The page stays white: better than closing Lucy.
            return image;
        }

        private static readonly Brush Paper = MiniUi.Paper, Found = Tint(120, 255, 214, 0), Here = Tint(150, 255, 140, 0), Picked = Tint(90, 40, 120, 255);
        private static Brush Tint(byte a, byte r, byte g, byte b) { var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b)); brush.Freeze(); return brush; }

        protected override void OnRender(DrawingContext canvas)
        {
            canvas.DrawRectangle(MiniUi.Dark, null, new Rect(0, 0, ActualWidth, ActualHeight)); // Also what takes the mouse.
            if (file == null) return;
            double dpi = Dpi;
            foreach (int i in Visible())
            {
                var place = Place(i);
                canvas.DrawRectangle(Paper, null, place);
                Shot shot;
                if (shots.TryGetValue(i, out shot) && shot.Image != null)
                {
                    bool exact = shot.Width == PixelsAcross(i);
                    canvas.DrawImage(shot.Image, exact ? new Rect(place.Left, place.Top, shot.Image.PixelWidth / dpi, shot.Image.PixelHeight / dpi) : place);
                }
                if (patch != null && patch.Page == i && patch.Width == PixelsAcross(i))
                    canvas.DrawImage(patch.Image, new Rect(place.Left + patch.Area.X / dpi, place.Top + patch.Area.Y / dpi, patch.Area.Width / dpi, patch.Area.Height / dpi));
                PdfPageText text;
                if (!texts.TryGetValue(i, out text)) continue;
                for (int k = First(i); k < Hits.Count && Hits[k].Page == i; k++) Fill(canvas, k == Hit ? Here : Found, place, text.Lines(Hits[k].From, Hits[k].To));
                int from, to;
                if (Chosen(i, out from, out to)) Fill(canvas, Picked, place, text.Lines(from, to));
            }
        }

        private void Fill(DrawingContext canvas, Brush brush, Rect place, List<PdfBox> boxes)
        {
            foreach (var b in boxes) canvas.DrawRectangle(brush, null, new Rect(place.Left + b.Left * Scale, place.Top + b.Top * Scale, (b.Right - b.Left) * Scale, (b.Bottom - b.Top) * Scale));
        }

        // Hits are in page order.
        private int First(int page)
        {
            int low = 0, high = Hits.Count;
            while (low < high) { int middle = (low + high) / 2; if (Hits[middle].Page < page) low = middle + 1; else high = middle; }
            return low;
        }

        // ---- selection

        private static bool Before(Spot a, Spot b) { return a.Page < b.Page || (a.Page == b.Page && a.At < b.At); }
        internal bool HasSelection { get { return file != null && (anchor.Page != active.Page || anchor.At != active.At); } }

        // The characters selected on a page; to may go beyond its end.
        internal bool Chosen(int page, out int from, out int to)
        {
            var a = Before(anchor, active) ? anchor : active;
            var b = Before(anchor, active) ? active : anchor;
            from = page == a.Page ? a.At : 0;
            to = page == b.Page ? b.At : Int32.MaxValue;
            return HasSelection && page >= a.Page && page <= b.Page && from < to;
        }

        internal int SelectionStart { get { return Math.Min(anchor.Page, active.Page); } }
        internal int SelectionEnd { get { return Math.Max(anchor.Page, active.Page); } }

        internal void SelectAll()
        {
            if (file == null) return;
            anchor = new Spot();
            active = new Spot { Page = file.Pages - 1, At = Int32.MaxValue };
            Changed();
        }

        internal PdfPageText TextOf(int page) { PdfPageText text; return texts.TryGetValue(page, out text) ? text : null; }

        // Newly read text of a page (a scan just recognized).
        internal void Update(int page, PdfPageText text) { if (texts.ContainsKey(page)) { texts[page] = text; InvalidateVisual(); } }

        private Spot? Under(Point point, out PdfPageText text, out Point inside)
        {
            text = null;
            inside = new Point();
            if (file == null) return null;
            int page = PageAt(y + Math.Max(0, Math.Min(point.Y, ActualHeight)));
            if (!texts.TryGetValue(page, out text)) return null;
            var place = Place(page);
            inside = new Point((point.X - place.Left) / Scale, (point.Y - place.Top) / Scale);
            return new Spot { Page = page, At = text.Caret(inside.X, inside.Y) };
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            Focus();
            PdfPageText text;
            Point inside;
            var spot = Under(e.GetPosition(this), out text, out inside);
            e.Handled = true;
            if (spot == null) return;
            if (e.ClickCount == 1)
            {
                if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0) anchor = spot.Value;
                active = spot.Value;
                dragging = CaptureMouse();
            }
            else
            {
                int from, to;
                text.Word(inside.X, inside.Y, out from, out to);
                anchor = new Spot { Page = spot.Value.Page, At = from };
                active = new Spot { Page = spot.Value.Page, At = to };
            }
            Changed();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var point = e.GetPosition(this);
            PdfPageText text;
            Point inside;
            if (dragging)
            {
                if (point.Y < 0) ScrollTo(x, y + point.Y); else if (point.Y > ActualHeight) ScrollTo(x, y + point.Y - ActualHeight);
                var spot = Under(point, out text, out inside);
                if (spot == null || (spot.Value.Page == active.Page && spot.Value.At == active.At)) return;
                active = spot.Value;
                Changed();
                return;
            }
            var under = Under(point, out text, out inside);
            var link = under == null ? null : text.LinkAt(inside.X, inside.Y);
            Cursor = link != null ? Cursors.Hand : under != null && text.Over(inside.X, inside.Y) ? Cursors.IBeam : Cursors.Arrow;
            // The real address, before clicking.
            string tip = link == null || link.Address == null ? null : link.Address.Length > 200 ? link.Address.Substring(0, 200) + "…" : link.Address;
            if (!Equals(ToolTip, tip)) ToolTip = tip;
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (!dragging) return;
            dragging = false;
            ReleaseMouseCapture();
            if (HasSelection) return;
            PdfPageText text;
            Point inside;
            if (Under(e.GetPosition(this), out text, out inside) == null) return;
            var link = text.LinkAt(inside.X, inside.Y);
            var clicked = LinkClicked;
            if (link != null && clicked != null) clicked(link);
        }

        protected override void OnLostMouseCapture(MouseEventArgs e) { dragging = false; }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            e.Handled = true;
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) SetZoom(zoom * Math.Pow(1.0015, e.Delta), e.GetPosition(this));
            else if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) ScrollTo(x - e.Delta, y);
            else ScrollTo(x, y - e.Delta * .8);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            double most = Math.Max(40, ActualHeight - 60);
            bool control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            e.Handled = true;
            if (control && e.Key == Key.A) SelectAll();
            else if (e.Key == Key.Down) ScrollTo(x, y + 60);
            else if (e.Key == Key.Up) ScrollTo(x, y - 60);
            else if (e.Key == Key.Right) { if (FullWidth > ActualWidth) ScrollTo(x + 60, y); else GoTo(Current + 1); }
            else if (e.Key == Key.Left) { if (FullWidth > ActualWidth) ScrollTo(x - 60, y); else GoTo(Current - 1); }
            else if (e.Key == Key.PageDown || (e.Key == Key.Space && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)) ScrollTo(x, y + most);
            else if (e.Key == Key.PageUp || e.Key == Key.Space) ScrollTo(x, y - most);
            else if (e.Key == Key.Home) ScrollTo(x, 0);
            else if (e.Key == Key.End) ScrollTo(x, FullHeight);
            else e.Handled = false;
        }
    }

    internal static class PdfLinq
    {
        internal static int FirstOrDefault(this IEnumerable<int> list, Func<int, bool> fits, int none) { foreach (int i in list) if (fits(i)) return i; return none; }
    }
}
