using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace LucyAI
{
    internal sealed class Glass : Window
    {
        internal IntPtr Handle { get; private set; }

        internal Glass(FrameworkElement content, double width, double height, bool clickable = false)
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = ShowActivated = Focusable = false;
            IsHitTestVisible = clickable;
            Topmost = true;
            Width = width;
            Height = height;
            Content = content;
            SourceInitialized += delegate {
                Handle = new WindowInteropHelper(this).Handle;
                // Extended window style is a 32-bit value even on x64.
                const int extended = -20, transparent = 0x20, tool = 0x80, noActivate = 0x08000000;
                Native.SetWindowLong(Handle, extended,
                    Native.GetWindowLong(Handle, extended) | (clickable ? 0 : transparent) | tool | noActivate);
            };
            new WindowInteropHelper(this).EnsureHandle();
        }

        // Lets the pointer, and Lucy's own clicks, through to the window below.
        internal void Through(bool on)
        {
            int style = Native.GetWindowLong(Handle, -20);
            Native.SetWindowLong(Handle, -20, on ? style | 0x20 : style & ~0x20);
        }

        internal void Place(int left, int top, int width, int height)
        {
            // Physical screen pixels, including negative origins on secondary displays.
            Native.SetWindowPos(Handle, new IntPtr(-1), left, top, width, height, 0x0010);
        }
    }

    internal sealed class Overlay
    {
        private readonly Grid root;
        // 1.9.2: the bubble has a window of its own, which never takes a click; the character's does.
        private readonly Glass panel, speech, marker, beacon;
        private readonly System.Windows.Shapes.Path tail;
        private readonly Border pulse;
        private readonly Canvas mascot;
        private readonly TranslateTransform move;
        private readonly ScaleTransform eyes;
        private readonly TextBlock name;
        private readonly Grid bubble;
        private readonly System.Windows.Threading.DispatcherTimer expire;
        private bool pressed, dragging;
        private Drawing.Point pressedAt;
        internal IntPtr Handle { get { return panel.Handle; } }
        internal IntPtr SpeechHandle { get { return speech.Handle; } }

        // The user pressed the character, moved it, let it go; a click without moving; a right click.
        internal event Action Grabbed, Dragged, Dropped, Clicked, MenuAsked, MicClicked;

        internal Overlay()
        {
            using (Stream xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("Lucy.xaml"))
                root = (Grid)XamlReader.Load(xaml);
            mascot = (Canvas)root.FindName("Mascot");
            move = (TranslateTransform)mascot.RenderTransform;
            eyes = (ScaleTransform)((Canvas)root.FindName("Eyes")).RenderTransform;
            name = (TextBlock)root.FindName("AppName");
            bubble = (Grid)root.FindName("Bubble");
            tail = (System.Windows.Shapes.Path)root.FindName("Tail");
            ((Panel)bubble.Parent).Children.Remove(bubble);
            System.Windows.Documents.TextElement.SetFontFamily(bubble, new FontFamily("Segoe UI"));
            speech = new Glass(new Grid { Width = SpeechWidth, Height = root.Height, Children = { bubble } }, SpeechWidth, root.Height);
            panel = new Glass(root, root.Width, root.Height, true) { Cursor = System.Windows.Input.Cursors.Hand };
            Pointer();

            var outline = new Border {
                BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(8),
                BorderBrush = new SolidColorBrush(Color.FromRgb(74, 246, 214)),
                Background = new SolidColorBrush(Color.FromArgb(30, 60, 255, 222)),
                Child = new Border { BorderBrush = Brushes.MidnightBlue, BorderThickness = new Thickness(1),
                                     CornerRadius = new CornerRadius(5) }
            };
            marker = new Glass(outline, 40, 40);
            // Guide me: a warmer, pulsing frame so it is never confused with the inspection outline.
            pulse = new Border {
                BorderThickness = new Thickness(4), CornerRadius = new CornerRadius(10),
                BorderBrush = new SolidColorBrush(Color.FromRgb(255, 190, 60)),
                Background = new SolidColorBrush(Color.FromArgb(40, 255, 190, 60)),
                Child = new Border { BorderBrush = Brushes.MidnightBlue, BorderThickness = new Thickness(1),
                                     CornerRadius = new CornerRadius(7) }
            };
            beacon = new Glass(pulse, 40, 40);
            expire = new System.Windows.Threading.DispatcherTimer();
            expire.Tick += delegate { Clear(); };
            Animate(true);
        }

        private void Animate(bool enabled)
        {
            move.BeginAnimation(TranslateTransform.YProperty, null);
            eyes.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            if (!enabled || !SystemParameters.ClientAreaAnimation) return;
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -6, TimeSpan.FromSeconds(1.7)) {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });
            var blink = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
            blink.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(3.6))));
            blink.KeyFrames.Add(new LinearDoubleKeyFrame(.08, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(3.69))));
            blink.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(3.78))));
            eyes.BeginAnimation(ScaleTransform.ScaleYProperty, blink);
        }

        internal Drawing.Icon MakeIcon()
        {
            // Reuse the same vector drawing for the notification area.
            root.Measure(new Size(root.Width, root.Height));
            root.Arrange(new Rect(0, 0, root.Width, root.Height));
            var bitmap = new RenderTargetBitmap(116, 116, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(mascot);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var buffer = new MemoryStream())
            {
                encoder.Save(buffer);
                buffer.Position = 0;
                using (var source = new Drawing.Bitmap(buffer))
                using (var small = new Drawing.Bitmap(source, 32, 32))
                {
                    var icon = small.GetHicon();
                    try { using (var view = Drawing.Icon.FromHandle(icon)) return (Drawing.Icon)view.Clone(); }
                    finally { Native.DestroyIcon(icon); }
                }
            }
        }

        private const double SpeechWidth = 268, SpeechOverlap = 10;

        private void Pointer()
        {
            panel.MouseLeftButtonDown += delegate {
                pressed = panel.CaptureMouse();
                dragging = false;
                pressedAt = Forms.Cursor.Position;
                if (pressed) Raise(Grabbed);
            };
            panel.MouseMove += delegate {
                if (!pressed) return;
                var now = Forms.Cursor.Position;
                var still = Forms.SystemInformation.DragSize;
                if (!dragging && Math.Abs(now.X - pressedAt.X) <= still.Width && Math.Abs(now.Y - pressedAt.Y) <= still.Height) return;
                dragging = true;
                Raise(Dragged);
            };
            panel.MouseLeftButtonUp += delegate {
                bool click = pressed && !dragging;
                panel.ReleaseMouseCapture();
                if (click) Raise(Clicked);
            };
            panel.LostMouseCapture += delegate {
                if (!pressed) return;
                pressed = false;
                Raise(Dropped);
            };
            var mic = (Grid)root.FindName("Mic");
            bool micDown = false;
            mic.MouseLeftButtonDown += (sender, e) => { micDown = true; e.Handled = true; }; // Not a click on the character.
            mic.MouseLeave += delegate { micDown = false; };
            mic.MouseLeftButtonUp += (sender, e) => {
                if (pressed) return; // The end of a drag.
                e.Handled = true;
                if (micDown) Raise(MicClicked);
                micDown = false;
            };
            panel.MouseRightButtonUp += delegate { if (!pressed) Raise(MenuAsked); };
        }

        // on: the microphone is really open. hearing: a request is being recorded.
        internal void Mic(bool on, bool hearing, string tip)
        {
            var ink = new SolidColorBrush(hearing ? Color.FromRgb(36, 32, 60) : on ? Color.FromRgb(129, 255, 237) : Color.FromRgb(167, 159, 196));
            var shape = (System.Windows.Shapes.Path)root.FindName("MicShape");
            shape.Stroke = ink;
            shape.Fill = on || hearing ? ink : Brushes.Transparent;
            ((Ellipse)root.FindName("MicDisc")).Fill = hearing ? Brushes.Gold : new SolidColorBrush(Color.FromArgb(242, 36, 32, 60));
            ((UIElement)root.FindName("MicSlash")).Visibility = on || hearing ? Visibility.Hidden : Visibility.Visible;
            ((FrameworkElement)root.FindName("Mic")).ToolTip = tip;
        }

        private static void Raise(Action handler) { if (handler != null) handler(); }

        // The character's size in pixels on the screen with this work area, where it is first brought if needed.
        internal Drawing.Size Measure(Drawing.Rectangle area, out double scale)
        {
            if (Forms.Screen.FromHandle(panel.Handle).WorkingArea != area)
                panel.Place(area.Left, area.Top, 1, 1);
            scale = Math.Max(96u, Native.GetDpiForWindow(panel.Handle)) / 96.0;
            return new Drawing.Size((int)Math.Round(root.Width * scale), (int)Math.Round(root.Height * scale));
        }

        // chatRight: the chat is aligned to the character's right side, so the bubble goes to its left.
        internal void Place(Drawing.Rectangle body, bool chatRight)
        {
            double scale = body.Width / root.Width;
            int width = (int)Math.Round(SpeechWidth * scale), overlap = (int)Math.Round(SpeechOverlap * scale);
            var area = Forms.Screen.FromRectangle(body).WorkingArea;
            bool leftFits = body.Left + overlap - width >= area.Left, rightFits = body.Right - overlap + width <= area.Right;
            bool left = chatRight ? leftFits || !rightFits : !rightFits && leftFits;
            bubble.HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            bubble.Margin = left ? new Thickness(9, 0, 0, 27) : new Thickness(0, 0, 9, 27);
            tail.HorizontalAlignment = left ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            tail.Margin = left ? new Thickness(0, 0, -10, 28) : new Thickness(-10, 0, 0, 28);
            tail.RenderTransformOrigin = new Point(.5, .5);
            tail.RenderTransform = new ScaleTransform(left ? 1 : -1, 1);
            speech.Place(left ? body.Left + overlap - width : body.Right - overlap, body.Top, width, body.Height);
            panel.Place(body.Left, body.Top, body.Width, body.Height);
            if (!speech.IsVisible) speech.Show();
            if (!panel.IsVisible) panel.Show();
        }

        // While Lucy clicks for the user she must not be in her own way.
        internal void Through(bool on) { panel.Through(on); }

        private string badge;

        internal void Audio(string mode)
        {
            name.Text = mode == "listening" ? Lang.T("Ti ascolto", "Listening") : mode == "duplex" ? Lang.T("Parlo · mic ON", "Talk · mic ON") :
                        mode == "speaking" ? Lang.T("Sto parlando", "Speaking") : badge;
            ((Ellipse)root.FindName("Status")).Fill = mode == "listening" || mode == "duplex" ?
                Brushes.Gold : badge == Lang.T("In pausa", "Paused") ? Brushes.Plum : Brushes.Aquamarine;
            var mouth = (FrameworkElement)root.FindName("Mouth");
            var scale = (ScaleTransform)mouth.RenderTransform;
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            if ((mode == "speaking" || mode == "duplex") && SystemParameters.ClientAreaAnimation)
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(.55, 1.65,
                    TimeSpan.FromSeconds(.125)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
        }

        internal void Update(string app, bool paused)
        {
            badge = paused ? Lang.T("In pausa", "Paused") : app;
            Audio(null);
            panel.ToolTip = Lang.T("Clic: chat · Clic destro: menu · Trascina: sposta", "Click: chat · Right-click: menu · Drag: move");
            ((Ellipse)root.FindName("Status")).Fill = paused ? Brushes.Plum : Brushes.Aquamarine;
            ((Canvas)root.FindName("Eyes")).Visibility = paused ? Visibility.Hidden : Visibility.Visible;
            ((FrameworkElement)root.FindName("Sleeping")).Visibility = paused ? Visibility.Visible : Visibility.Hidden;
            ((FrameworkElement)root.FindName("Star")).Opacity = paused ? .3 : 1;
            Animate(!paused);
        }

        internal void Message(string kicker, string headline, string detail, string hint, int seconds)
        {
            Clear();
            ((TextBlock)root.FindName("Kicker")).Text = kicker;
            ((TextBlock)root.FindName("Headline")).Text = headline;
            ((TextBlock)root.FindName("Detail")).Text = detail;
            ((TextBlock)root.FindName("Hint")).Text = hint;
            bubble.Visibility = Visibility.Visible;
            expire.Interval = TimeSpan.FromSeconds(seconds);
            expire.Start();
        }

        internal void Mark(Rect bounds)
        {
            marker.Place((int)Math.Floor(bounds.Left) - 5, (int)Math.Floor(bounds.Top) - 5,
                         (int)Math.Ceiling(bounds.Width) + 10, (int)Math.Ceiling(bounds.Height) + 10);
            marker.Show();
        }

        // Separate lifetime from bubbles: messages may change while Lucy waits for the click.
        internal void Beacon(Rect bounds)
        {
            pulse.BeginAnimation(UIElement.OpacityProperty, null);
            if (bounds.IsEmpty || bounds.Width < 1 || bounds.Height < 1)
            {
                if (beacon.IsVisible) beacon.Hide();
                return;
            }
            beacon.Place((int)Math.Floor(bounds.Left) - 7, (int)Math.Floor(bounds.Top) - 7,
                         (int)Math.Ceiling(bounds.Width) + 14, (int)Math.Ceiling(bounds.Height) + 14);
            beacon.Show();
            if (SystemParameters.ClientAreaAnimation)
                pulse.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, .35, TimeSpan.FromSeconds(.7)) {
                    AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever
                });
        }

        internal void Clear()
        {
            expire.Stop();
            if (marker.IsVisible) marker.Hide();
            bubble.Visibility = Visibility.Collapsed;
            foreach (string field in new[] { "Kicker", "Headline", "Detail", "Hint" })
                ((TextBlock)root.FindName(field)).Text = "";
        }

        internal void Close()
        {
            Clear();
            Beacon(Rect.Empty);
            marker.Close();
            beacon.Close();
            speech.Close();
            panel.Close();
        }
    }
}
