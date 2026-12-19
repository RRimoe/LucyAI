using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace LucyAI
{
    // 0.7.1: a small window to write to Lucy when speaking is not possible (Ctrl + Alt + C).
    // It never acts by itself: Program hands each line to the same path as a spoken request,
    // after giving the foreground back to the window the user was working in.
    internal sealed class ChatBox : Window
    {
        internal const int MaxText = 300, MaxLines = 40;
        private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(74, 246, 214));
        private static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(232, 240, 255));
        private static readonly Brush Dim = new SolidColorBrush(Color.FromRgb(150, 166, 196));
        private readonly StackPanel lines = new StackPanel();
        private readonly ScrollViewer scroll;
        private readonly TextBox input;
        private readonly TextBlock title, hint;

        // A line the user wrote and pressed Enter on, already trimmed and shortened.
        internal event Action<string> Sent;

        internal ChatBox()
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            Width = 380;
            Height = 300;
            Title = "LucyAI";

            title = new TextBlock { Foreground = Accent, FontWeight = FontWeights.Bold, FontSize = 12, Margin = new Thickness(0, 0, 0, 6) };
            var close = new TextBlock { Text = "✕", Foreground = Dim, FontSize = 13, Cursor = Cursors.Hand,
                                        HorizontalAlignment = HorizontalAlignment.Right };
            close.MouseLeftButtonUp += delegate { Hide(); };
            var header = new Grid { Background = Brushes.Transparent };
            header.Children.Add(title);
            header.Children.Add(close);
            header.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                if (e.OriginalSource != close) DragMove();
            };

            scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = lines };
            input = new TextBox {
                MaxLength = MaxText, FontSize = 14, Padding = new Thickness(6, 5, 6, 5),
                Foreground = Ink, CaretBrush = Accent, BorderBrush = Accent,
                Background = new SolidColorBrush(Color.FromArgb(255, 20, 28, 52))
            };
            input.KeyDown += OnKey;
            hint = new TextBlock { Foreground = Dim, FontSize = 11, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };

            var body = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(header, Dock.Top);
            DockPanel.SetDock(hint, Dock.Bottom);
            DockPanel.SetDock(input, Dock.Bottom);
            body.Children.Add(header);
            body.Children.Add(hint);
            body.Children.Add(input);
            body.Children.Add(scroll);
            Content = new Border {
                CornerRadius = new CornerRadius(12), Padding = new Thickness(12),
                BorderBrush = Accent, BorderThickness = new Thickness(1),
                Background = new SolidColorBrush(Color.FromArgb(238, 12, 18, 38)),
                Child = body
            };
            Labels();
        }

        // Alt + F4 only hides the box: a closed WPF window cannot be shown again.
        internal bool Quitting;
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (!Quitting) { e.Cancel = true; Hide(); }
            base.OnClosing(e);
        }

        internal void Labels()
        {
            title.Text = Lang.T("SCRIVI A LUCY", "WRITE TO LUCY");
            hint.Text = Lang.T("Invio per mandare · Esc per chiudere. Rispondo per iscritto, senza parlare.",
                               "Enter to send · Esc to close. I answer in writing, without speaking.");
        }

        // Shows the box in the lower left corner of the screen that holds the given window,
        // where it covers neither Lucy's bubble nor, usually, the controls being guided.
        internal void Open(IntPtr near)
        {
            if (!IsVisible)
            {
                var area = Forms.Screen.FromHandle(near).WorkingArea;
                var source = PresentationSource.FromVisual(this);
                double scale = source != null && source.CompositionTarget != null ? source.CompositionTarget.TransformToDevice.M11 : 1;
                Left = area.Left / scale + 16;
                Top = area.Bottom / scale - Height - 16;
            }
            ShowActivated = true;
            Show();
            Activate();
            input.Focus();
            Keyboard.Focus(input);
        }

        // Keeps the transcript visible while Lucy works in another window.
        internal void ShowQuietly()
        {
            ShowActivated = false;
            Show();
        }

        internal void Add(bool fromUser, string text)
        {
            if (String.IsNullOrEmpty(text)) return;
            var line = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 0, 0, 6),
                                       Foreground = fromUser ? Dim : Ink };
            line.Inlines.Add(new System.Windows.Documents.Run(fromUser ? Lang.T("Tu: ", "You: ") : "Lucy: ") {
                Foreground = fromUser ? Dim : Accent, FontWeight = FontWeights.SemiBold });
            line.Inlines.Add(new System.Windows.Documents.Run(text));
            lines.Children.Add(line);
            while (lines.Children.Count > MaxLines) lines.Children.RemoveAt(0);
            scroll.ScrollToEnd();
        }

        private void OnKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { e.Handled = true; Hide(); return; }
            if (e.Key != Key.Enter && e.Key != Key.Return) return;
            e.Handled = true;
            string text = Clean(input.Text);
            if (text.Length == 0) return;
            input.Clear();
            Add(true, text);
            var sent = Sent;
            if (sent != null) sent(text);
        }

        // One line of plain text: no control characters, collapsed spaces, at most MaxText characters.
        internal static string Clean(string text)
        {
            if (text == null) return "";
            var builder = new System.Text.StringBuilder(text.Length);
            bool space = false;
            foreach (char c in text)
            {
                if (Char.IsWhiteSpace(c) || Char.IsControl(c)) { space = builder.Length > 0; continue; }
                if (space) { builder.Append(' '); space = false; }
                builder.Append(c);
                if (builder.Length >= MaxText) break;
            }
            return builder.ToString();
        }
    }
}
