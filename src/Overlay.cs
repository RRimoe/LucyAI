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

        internal Glass(FrameworkElement content, double width, double height)
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = ShowActivated = Focusable = false;
            IsHitTestVisible = false;
            Topmost = true;
            Width = width;
            Height = height;
            Content = content;
            SourceInitialized += delegate {
                Handle = new WindowInteropHelper(this).Handle;
                // Extended window style is a 32-bit value even on x64.
                const int extended = -20, transparent = 0x20, tool = 0x80, noActivate = 0x08000000;
                Native.SetWindowLong(Handle, extended,
                    Native.GetWindowLong(Handle, extended) | transparent | tool | noActivate);
            };
            new WindowInteropHelper(this).EnsureHandle();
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
        private readonly Glass panel, marker, beacon;
        private readonly Border pulse;
        private readonly Canvas mascot;
        private readonly TranslateTransform move;
        private readonly ScaleTransform eyes;
        private readonly TextBlock name;
        private readonly Grid bubble;
        private readonly System.Windows.Threading.DispatcherTimer expire;
        internal IntPtr Handle { get { return panel.Handle; } }

        internal Overlay()
        {
            using (Stream xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("Lucy.xaml"))
                root = (Grid)XamlReader.Load(xaml);
            mascot = (Canvas)root.FindName("Mascot");
            move = (TranslateTransform)mascot.RenderTransform;
            eyes = (ScaleTransform)((Canvas)root.FindName("Eyes")).RenderTransform;
            name = (TextBlock)root.FindName("AppName");
            bubble = (Grid)root.FindName("Bubble");
            panel = new Glass(root, root.Width, root.Height);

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

        internal void Dock(IntPtr foreground, bool top)
        {
            var area = Forms.Screen.FromHandle(foreground).WorkingArea;
            if (Forms.Screen.FromHandle(panel.Handle).WorkingArea != area)
                panel.Place(area.Left, area.Top, 1, 1);
            double scale = Math.Max(96u, Native.GetDpiForWindow(panel.Handle)) / 96.0;
            int width = (int)Math.Round(root.Width * scale), height = (int)Math.Round(root.Height * scale);
            int pad = (int)(12 * scale);
            panel.Place(area.Right - width - pad, top ? area.Top + pad : area.Bottom - height - pad, width, height);
            if (!panel.IsVisible) panel.Show();
        }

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
            panel.Close();
        }
    }
}
