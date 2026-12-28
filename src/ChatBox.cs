using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace LucyAI
{
    // 0.7.1: a small window to write to Lucy when speaking is not possible (Ctrl + Alt + C).
    // 1.0: a glass card in Lucy's colours with her mini mascot, message bubbles, a "thinking" row,
    // the task in progress with a Stop button, the current mode and quick suggestions.
    // It never acts by itself: Program hands each line to the same path as a spoken request,
    // after giving the foreground back to the window the user was working in.
    // Privacy: the transcript and the recent lines live in memory only, never in a file.
    internal sealed class ChatBox : Window
    {
        internal const int MaxText = 300, MaxLines = 40;
        internal const double MinW = 320, MinH = 300, MaxW = 760, MaxH = 980, StartW = 400, StartH = 480;
        internal static readonly TimeSpan ThinkingLimit = TimeSpan.FromSeconds(45);

        private static readonly Brush Accent = Solid(255, 74, 246, 214);
        private static readonly Brush AccentSoft = Solid(40, 74, 246, 214);
        private static readonly Brush AccentLine = Solid(110, 74, 246, 214);
        private static readonly Brush Ink = Solid(255, 238, 242, 255);
        private static readonly Brush Dim = Solid(255, 150, 166, 196);
        private static readonly Brush Lilac = Solid(255, 190, 167, 255);
        private static readonly Brush LucyFill = Solid(235, 41, 36, 72);
        private static readonly Brush LucyEdge = Solid(255, 90, 78, 140);
        private static readonly Brush Field = Solid(255, 20, 24, 48);
        private static readonly Brush FieldEdge = Solid(255, 70, 64, 120);
        private static readonly Brush Hover = Solid(60, 190, 167, 255);
        private static readonly Brush Warm = Solid(255, 255, 190, 60);
        private static readonly Brush WarmSoft = Solid(46, 255, 190, 60);
        private static readonly Brush Danger = Solid(255, 255, 122, 138);
        private static readonly Brush DangerSoft = Solid(40, 255, 122, 138);
        private static readonly Brush DangerHover = Solid(90, 255, 122, 138);

        private readonly Grid frame;
        private readonly TranslateTransform slide = new TranslateTransform();
        private readonly StackPanel lines = new StackPanel { Margin = new Thickness(2, 4, 6, 4) };
        private readonly ScrollViewer scroll;
        private readonly TextBox input;
        private readonly TextBlock title, status, hint, placeholder, welcome, thinkingText;
        private readonly TextBlock progressGoal, progressStep, progressLast, stopText, modeText;
        private readonly Ellipse statusDot, modeDot;
        private readonly Border progressBox, thinkingRow, inputBox;
        private readonly ColumnDefinition doneColumn, leftColumn;
        private readonly StackPanel empty;
        private readonly WrapPanel chips = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        private readonly Button modeButton, stopButton, sendButton, closeButton;
        private readonly Ellipse[] dots = new Ellipse[3];
        private readonly TranslateTransform mascotFloat;
        private readonly ScaleTransform mascotBlink;
        private readonly DispatcherTimer thinkingTimer = new DispatcherTimer();
        // 1.0.1: "Sta pensando… 12 s" while a slow local model works; ticks once a second while thinking.
        private readonly DispatcherTimer elapsedTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private DateTime thinkingSince;
        private readonly ChatHistory history = new ChatHistory();
        private bool thinking, placed;
        private string goal;
        private int step, maxSteps;
        private string lastStep;

        // A line the user wrote and pressed Enter on (or a suggestion clicked), already cleaned.
        internal event Action<string> Sent;
        // The "Ferma" button of the task strip: Program cancels everything in progress.
        internal event Action Stop;
        // The mode chip in the header: Program picks the next mode and calls SetMode.
        internal event Action ModeClicked;

        internal ChatBox()
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize; // Resized by our own corner grip: AllowsTransparency has no frame.
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            Width = StartW;
            Height = StartH;
            MinWidth = MinW;
            MinHeight = MinH;
            MaxWidth = MaxW;
            MaxHeight = MaxH;
            Title = "LucyAI";
            FontFamily = new FontFamily("Segoe UI");
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            // --- header: mini Lucy, name and state, mode chip, close ---------------------------
            FrameworkElement avatar = Mascot(out mascotFloat, out mascotBlink);
            statusDot = new Ellipse { Width = 9, Height = 9, Fill = Accent, Stroke = Field, StrokeThickness = 1.5,
                                      HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                                      Margin = new Thickness(0, 0, 1, 1) };
            var avatarBox = new Grid { Width = 40, Height = 40, Margin = new Thickness(0, 0, 10, 0) };
            avatarBox.Children.Add(new Ellipse { Fill = new RadialGradientBrush(Color.FromArgb(70, 74, 246, 214), Color.FromArgb(0, 74, 246, 214)) });
            avatarBox.Children.Add(avatar);
            avatarBox.Children.Add(statusDot);

            title = new TextBlock { Foreground = Ink, FontWeight = FontWeights.SemiBold, FontSize = 15 };
            status = new TextBlock { Foreground = Dim, FontSize = 11, Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            names.Children.Add(title);
            names.Children.Add(status);

            modeDot = new Ellipse { Width = 6, Height = 6, Fill = Accent, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            modeText = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center };
            var modeContent = new StackPanel { Orientation = Orientation.Horizontal };
            modeContent.Children.Add(modeDot);
            modeContent.Children.Add(modeText);
            modeButton = MakeButton(modeContent, AccentSoft, Hover, new CornerRadius(11), new Thickness(10, 4, 10, 4));
            modeButton.BorderBrush = AccentLine;
            modeButton.BorderThickness = new Thickness(1);
            modeButton.VerticalAlignment = VerticalAlignment.Center;
            modeButton.Margin = new Thickness(8, 0, 6, 0);
            modeButton.Click += delegate { var handler = ModeClicked; if (handler != null) handler(); FocusInput(); };

            closeButton = MakeButton(Glyph("M1,1 L9,9 M9,1 L1,9", Dim, 1.6), Brushes.Transparent, Hover, new CornerRadius(12), new Thickness(7));
            closeButton.VerticalAlignment = VerticalAlignment.Center;
            closeButton.Click += delegate { Hide(); };

            var header = new DockPanel { Background = Brushes.Transparent, Margin = new Thickness(14, 12, 10, 10), LastChildFill = true };
            DockPanel.SetDock(avatarBox, Dock.Left);
            DockPanel.SetDock(closeButton, Dock.Right);
            DockPanel.SetDock(modeButton, Dock.Right);
            header.Children.Add(avatarBox);
            header.Children.Add(closeButton);
            header.Children.Add(modeButton);
            header.Children.Add(names);
            header.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                if (e.ButtonState != MouseButtonState.Pressed) return;
                try { DragMove(); } catch (InvalidOperationException) { }
            };

            // --- task strip: goal, step count, a thin bar, Stop --------------------------------
            progressGoal = new TextBlock { Foreground = Ink, FontSize = 12, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
            progressStep = new TextBlock { Foreground = Accent, FontSize = 11, Margin = new Thickness(0, 2, 0, 0) };
            progressLast = new TextBlock { Foreground = Dim, FontSize = 11, Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            doneColumn = new ColumnDefinition { Width = new GridLength(0, GridUnitType.Star) };
            leftColumn = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
            var bar = new Grid { Height = 3, Margin = new Thickness(0, 6, 0, 0) };
            bar.ColumnDefinitions.Add(doneColumn);
            bar.ColumnDefinitions.Add(leftColumn);
            var done = new Border { CornerRadius = new CornerRadius(2), Background = Accent };
            var rest = new Border { CornerRadius = new CornerRadius(2), Background = Solid(40, 255, 255, 255) };
            Grid.SetColumn(rest, 1);
            bar.Children.Add(done);
            bar.Children.Add(rest);
            var progressText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            progressText.Children.Add(progressGoal);
            progressText.Children.Add(progressStep);
            progressText.Children.Add(progressLast);
            progressText.Children.Add(bar);
            stopText = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Danger, Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var stopContent = new StackPanel { Orientation = Orientation.Horizontal };
            stopContent.Children.Add(new Rectangle { Width = 8, Height = 8, RadiusX = 1.5, RadiusY = 1.5, Fill = Danger, VerticalAlignment = VerticalAlignment.Center });
            stopContent.Children.Add(stopText);
            stopButton = MakeButton(stopContent, DangerSoft, DangerHover, new CornerRadius(10), new Thickness(9, 4, 10, 4));
            stopButton.VerticalAlignment = VerticalAlignment.Center;
            stopButton.Margin = new Thickness(10, 0, 0, 0);
            stopButton.Click += delegate {
                Progress(null, 0, 0, null);
                Thinking(false);
                var handler = Stop;
                if (handler != null) handler();
                FocusInput();
            };
            var progressRow = new DockPanel();
            DockPanel.SetDock(stopButton, Dock.Right);
            progressRow.Children.Add(stopButton);
            progressRow.Children.Add(progressText);
            progressBox = new Border {
                Margin = new Thickness(12, 0, 12, 6), Padding = new Thickness(12, 8, 10, 9), CornerRadius = new CornerRadius(12),
                Background = Solid(30, 74, 246, 214), BorderBrush = Solid(70, 74, 246, 214), BorderThickness = new Thickness(1),
                Child = progressRow, Visibility = Visibility.Collapsed
            };

            // --- transcript and the empty state with suggestions -------------------------------
            scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                                        Content = lines, Margin = new Thickness(10, 0, 4, 0), Focusable = false };
            scroll.SizeChanged += delegate { FitBubbles(); };
            welcome = new TextBlock { Foreground = Dim, FontSize = 13, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
                                      Margin = new Thickness(18, 0, 18, 12) };
            empty = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) };
            empty.Children.Add(welcome);
            empty.Children.Add(chips);
            var middle = new Grid();
            middle.Children.Add(scroll);
            middle.Children.Add(empty);

            // --- "Lucy is thinking" row -------------------------------------------------------
            var dotRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            for (int i = 0; i < dots.Length; i++)
            {
                dots[i] = new Ellipse { Width = 6, Height = 6, Fill = Accent, Margin = new Thickness(0, 0, 4, 0), Opacity = .5 };
                dotRow.Children.Add(dots[i]);
            }
            thinkingText = new TextBlock { Foreground = Dim, FontSize = 12, FontStyle = FontStyles.Italic, VerticalAlignment = VerticalAlignment.Center };
            var thinkingContent = new StackPanel { Orientation = Orientation.Horizontal };
            thinkingContent.Children.Add(dotRow);
            thinkingContent.Children.Add(thinkingText);
            thinkingRow = new Border {
                Margin = new Thickness(14, 2, 14, 4), Padding = new Thickness(12, 7, 14, 7), CornerRadius = new CornerRadius(14, 14, 14, 4),
                Background = LucyFill, BorderBrush = LucyEdge, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left,
                Child = thinkingContent, Visibility = Visibility.Collapsed
            };
            thinkingTimer.Interval = ThinkingLimit;
            thinkingTimer.Tick += delegate { Thinking(false); }; // Never "thinking" forever when no answer comes.
            elapsedTimer.Tick += delegate { Refresh(); };

            // --- input: rounded field with placeholder and a send button ----------------------
            input = new TextBox {
                MaxLength = MaxText, FontSize = 14, Padding = new Thickness(2, 0, 2, 0), VerticalContentAlignment = VerticalAlignment.Center,
                Foreground = Ink, CaretBrush = Accent, SelectionBrush = Accent, Background = Brushes.Transparent,
                BorderThickness = new Thickness(0), AcceptsReturn = false, AcceptsTab = false, MinHeight = 24
            };
            input.PreviewKeyDown += OnInputKey;
            input.TextChanged += delegate { placeholder.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
            input.GotKeyboardFocus += delegate { inputBox.BorderBrush = AccentLine; };
            input.LostKeyboardFocus += delegate { inputBox.BorderBrush = FieldEdge; };
            placeholder = new TextBlock { Foreground = Dim, FontSize = 14, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center,
                                          Margin = new Thickness(4, 0, 0, 0), Opacity = .8 };
            sendButton = MakeButton(Glyph("M0,0 L13,6.5 L0,13 L2.5,6.5 Z", null, 0, Solid(255, 12, 18, 38)), Accent, Solid(255, 140, 255, 235),
                                    new CornerRadius(15), new Thickness(9, 8, 7, 8));
            sendButton.Width = 30;
            sendButton.Height = 30;
            sendButton.Click += delegate { Submit(input.Text); };
            var field = new Grid { VerticalAlignment = VerticalAlignment.Center };
            field.Children.Add(placeholder);
            field.Children.Add(input);
            var inputRow = new DockPanel();
            DockPanel.SetDock(sendButton, Dock.Right);
            inputRow.Children.Add(sendButton);
            inputRow.Children.Add(field);
            inputBox = new Border {
                Margin = new Thickness(12, 4, 12, 0), Padding = new Thickness(12, 4, 4, 4), CornerRadius = new CornerRadius(19),
                Background = Field, BorderBrush = FieldEdge, BorderThickness = new Thickness(1), Child = inputRow, Cursor = Cursors.IBeam
            };
            inputBox.MouseLeftButtonDown += delegate { FocusInput(); };
            hint = new TextBlock { Foreground = Dim, FontSize = 10.5, Margin = new Thickness(18, 6, 26, 10), TextTrimming = TextTrimming.CharacterEllipsis, Opacity = .85 };

            // --- the card -----------------------------------------------------------------
            var body = new Grid();
            foreach (var height in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto, GridLength.Auto })
                body.RowDefinitions.Add(new RowDefinition { Height = height });
            var separator = new Border { Height = 1, Margin = new Thickness(14, 0, 14, 8), VerticalAlignment = VerticalAlignment.Bottom,
                                         Background = new LinearGradientBrush(Color.FromArgb(0, 74, 246, 214), Color.FromArgb(0, 74, 246, 214), 0) };
            ((LinearGradientBrush)separator.Background).GradientStops.Insert(1, new GradientStop(Color.FromArgb(90, 74, 246, 214), .5));
            var top = new StackPanel();
            top.Children.Add(header);
            top.Children.Add(separator);
            Place(body, top, 0);
            Place(body, progressBox, 1);
            Place(body, middle, 2);
            Place(body, thinkingRow, 3);
            Place(body, inputBox, 4);
            Place(body, hint, 5);

            var shellFill = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(.4, 1) };
            shellFill.GradientStops.Add(new GradientStop(Color.FromArgb(246, 33, 31, 58), 0));
            shellFill.GradientStops.Add(new GradientStop(Color.FromArgb(246, 14, 18, 40), 1));
            var shellEdge = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            shellEdge.GradientStops.Add(new GradientStop(Color.FromArgb(170, 74, 246, 214), 0));
            shellEdge.GradientStops.Add(new GradientStop(Color.FromArgb(150, 137, 118, 191), .55));
            shellEdge.GradientStops.Add(new GradientStop(Color.FromArgb(90, 137, 118, 191), 1));
            var card = new Border {
                CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(1), BorderBrush = shellEdge, Background = shellFill,
                Margin = new Thickness(10), Child = body
            };
            // A soft shadow as a sibling, so typing and animations never re-render the blur.
            var shadow = new Border {
                CornerRadius = new CornerRadius(22), Background = Solid(150, 6, 4, 22), Margin = new Thickness(12, 15, 12, 7),
                Effect = new BlurEffect { Radius = 14, KernelType = KernelType.Gaussian }, IsHitTestVisible = false
            };
            var grip = new Thumb { Width = 18, Height = 18, Cursor = Cursors.SizeNWSE, HorizontalAlignment = HorizontalAlignment.Right,
                                   VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 13, 13), Template = GripTemplate() };
            grip.DragDelta += delegate(object sender, DragDeltaEventArgs e) {
                Width = Fit(Width + e.HorizontalChange, MinW, MaxW);
                Height = Fit(Height + e.VerticalChange, MinH, MaxH);
            };
            frame = new Grid { RenderTransform = slide };
            frame.Children.Add(shadow);
            frame.Children.Add(card);
            frame.Children.Add(grip);
            Content = frame;

            PreviewKeyDown += OnWindowKey;
            IsVisibleChanged += delegate { Idle(IsVisible); };
            // The HWND exists from now on, so the first Open already knows the monitor's scale.
            new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle();
            Labels();
            SetMode(Lang.T("Guidami", "Guide me"));
            Refresh();
        }

        // Alt + F4 only hides the box: a closed WPF window cannot be shown again.
        internal bool Quitting;
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (!Quitting) { e.Cancel = true; Hide(); }
            base.OnClosing(e);
        }

        // Every visible word, again after a language change.
        internal void Labels()
        {
            title.Text = "Lucy";
            placeholder.Text = Lang.T("Scrivi a Lucy…", "Write to Lucy…");
            hint.Text = Lang.T("Invio manda · ↑ messaggi precedenti · Ctrl+L pulisce · Esc chiude",
                               "Enter sends · ↑ previous messages · Ctrl+L clears · Esc closes");
            welcome.Text = Lang.T("Ciao! Scrivimi cosa ti serve nella finestra in cui stai lavorando. Rispondo per iscritto, senza parlare.",
                                  "Hi! Write what you need in the window you’re working in. I answer in writing, without speaking.");
            thinkingText.Text = ThinkingText(true, Elapsed);
            stopText.Text = Lang.T("Ferma", "Stop");
            modeButton.ToolTip = Lang.T("Cambia modalità (Guidami → Agisci → Osserva)", "Change mode (Guide me → Act → Observe)");
            stopButton.ToolTip = Lang.T("Ferma il compito (come Ctrl + Alt + X)", "Stop the task (like Ctrl + Alt + X)");
            sendButton.ToolTip = Lang.T("Manda (Invio)", "Send (Enter)");
            closeButton.ToolTip = Lang.T("Chiudi (Esc)", "Close (Esc)");
            System.Windows.Automation.AutomationProperties.SetName(input, Lang.T("Scrivi a Lucy", "Write to Lucy"));
            System.Windows.Automation.AutomationProperties.SetName(sendButton, Lang.T("Manda", "Send"));
            System.Windows.Automation.AutomationProperties.SetName(closeButton, Lang.T("Chiudi", "Close"));
            chips.Children.Clear();
            foreach (string suggestion in Suggestions())
            {
                string text = suggestion;
                var chip = MakeButton(new TextBlock { Text = text, FontSize = 12, Foreground = Ink }, Solid(26, 190, 167, 255), Hover,
                                      new CornerRadius(14), new Thickness(12, 6, 12, 6));
                chip.BorderBrush = Solid(90, 137, 118, 191);
                chip.BorderThickness = new Thickness(1);
                chip.Margin = new Thickness(4);
                chip.Click += delegate { Submit(text); };
                chips.Children.Add(chip);
            }
            Refresh();
        }

        // What the chips offer when the transcript is empty: each one is a request Lucy understands.
        internal static string[] Suggestions()
        {
            return new[] {
                Lang.T("Dove sono?", "Where am I?"),
                Lang.T("Cosa posso cliccare qui?", "What can I click here?"),
                Lang.T("Leggi l’errore", "Read the error"),
                Lang.T("Cosa sai fare?", "What can you do?")
            };
        }

        // Shows the box (first time: lower left corner of the screen that holds the given window,
        // where it covers neither Lucy's bubble nor, usually, the controls being guided). Later it
        // reopens where the user left it, with the size they chose, as long as it is still on a screen.
        internal void Open(IntPtr near)
        {
            if (!IsVisible && (!placed || !OnScreen()))
            {
                var area = Forms.Screen.FromHandle(near).WorkingArea;
                double scale = Scale();
                Width = Fit(Width, MinW, Math.Max(MinW, area.Width / scale - 32));
                Height = Fit(Height, MinH, Math.Max(MinH, area.Height / scale - 32));
                Left = area.Left / scale + 8;
                Top = area.Bottom / scale - Height - 8;
                placed = true;
            }
            bool appear = !IsVisible;
            ShowActivated = true;
            Show();
            if (appear) Appear();
            Activate();
            FocusInput();
        }

        // Keeps the transcript visible while Lucy works in another window.
        internal void ShowQuietly()
        {
            bool appear = !IsVisible;
            ShowActivated = false;
            Show();
            if (appear) Appear();
        }

        internal void Add(bool fromUser, string text, string learnUrl = null)
        {
            if (String.IsNullOrEmpty(text)) return;
            if (!fromUser) Thinking(false);
            var words = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13.5, Foreground = Ink, LineHeight = 19 };
            if (!fromUser && LearnClient.AllowedUrl(learnUrl))
            {
                var link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(
                    Lang.T("Apri su Microsoft Learn ↗", "Open on Microsoft Learn ↗"))) { Foreground = Accent, ToolTip = learnUrl };
                link.Click += delegate {
                    if (!LearnClient.AllowedUrl(learnUrl)) return;
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(learnUrl) { UseShellExecute = true }); }
                    catch (Exception) { Add(false, Lang.T("Non riesco ad aprire il browser. Copia il link con il tasto destro.", "Could not open your browser. Right-click to copy the link.")); }
                };
                words.Inlines.Add(new System.Windows.Documents.LineBreak());
                words.Inlines.Add(link);
                text += Environment.NewLine + learnUrl;
            }
            var time = new TextBlock { Text = DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture), FontSize = 10, Foreground = Dim, Opacity = .75,
                                       Margin = new Thickness(fromUser ? 0 : 6, 2, fromUser ? 6 : 0, 0),
                                       HorizontalAlignment = fromUser ? HorizontalAlignment.Right : HorizontalAlignment.Left };
            var bubble = new Border {
                Child = words, Padding = new Thickness(12, 8, 12, 9), BorderThickness = new Thickness(1),
                CornerRadius = fromUser ? new CornerRadius(16, 16, 4, 16) : new CornerRadius(16, 16, 16, 4),
                Background = fromUser ? (Brush)UserFill : LucyFill, BorderBrush = fromUser ? AccentLine : LucyEdge,
                HorizontalAlignment = fromUser ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                MaxWidth = BubbleWidth()
            };
            var copy = new MenuItem { Header = Lang.T("Copia", "Copy") };
            copy.Click += delegate {
                try { Clipboard.SetText(text); } catch (System.Runtime.InteropServices.ExternalException) { } // Clipboard busy: nothing lost.
            };
            bubble.ContextMenu = new ContextMenu();
            bubble.ContextMenu.Items.Add(copy);
            var item = new StackPanel { Margin = new Thickness(fromUser ? 40 : 0, 0, fromUser ? 0 : 40, 10),
                                        HorizontalAlignment = fromUser ? HorizontalAlignment.Right : HorizontalAlignment.Left };
            item.Children.Add(bubble);
            item.Children.Add(time);
            lines.Children.Add(item);
            while (lines.Children.Count > MaxLines) lines.Children.RemoveAt(0);
            Refresh();
            if (Motion)
            {
                var move = new TranslateTransform(0, 10);
                item.RenderTransform = move;
                item.Opacity = 0;
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                item.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
                move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
            }
            scroll.ScrollToEnd();
        }

        // "Lucy sta pensando…": three dots while a request is being handled. Turns itself off
        // after ThinkingLimit, and as soon as Lucy writes an answer.
        internal void Thinking(bool on)
        {
            thinkingTimer.Stop();
            if (on && !thinking) { thinkingTimer.Interval = ThinkingLimit; thinkingSince = DateTime.UtcNow; }
            if (on) thinkingTimer.Start();
            if (on == thinking) return;
            thinking = on;
            if (on) elapsedTimer.Start(); else elapsedTimer.Stop();
            thinkingRow.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            for (int i = 0; i < dots.Length; i++)
            {
                dots[i].BeginAnimation(UIElement.OpacityProperty, null);
                if (on && Motion)
                    dots[i].BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(.25, 1, TimeSpan.FromMilliseconds(420)) {
                        AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromMilliseconds(150 * i),
                        EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                    });
            }
            Refresh();
            if (on) scroll.ScrollToEnd();
        }

        // 1.0.1: the model said it may take this many seconds ("brain eta"): keep "thinking" on that long.
        internal void ThinkingFor(int seconds)
        {
            if (!thinking) return;
            var wanted = TimeSpan.FromSeconds(Math.Max(0, seconds) + 10);
            var left = ThinkingLimit - (DateTime.UtcNow - thinkingSince);
            thinkingTimer.Stop();
            thinkingTimer.Interval = wanted > left ? wanted : left > TimeSpan.Zero ? left : TimeSpan.FromSeconds(1);
            thinkingTimer.Start();
        }

        private int Elapsed { get { return thinking ? (int)Math.Max(0, (DateTime.UtcNow - thinkingSince).TotalSeconds) : 0; } }

        // "Sta pensando…" (status line) or "Lucy sta pensando…" (bubble), with the seconds after the first few.
        internal static string ThinkingText(bool bubble, int seconds)
        {
            string text = bubble ? Lang.T("Lucy sta pensando…", "Lucy is thinking…") : Lang.T("Sta pensando…", "Thinking…");
            return seconds >= 3 ? text + " " + seconds + " s" : text;
        }

        // The task in progress: its goal, "step N of M" and the last step done. goal null hides it.
        internal void Progress(string goal, int step, int maxSteps, string lastStep)
        {
            this.goal = String.IsNullOrEmpty(goal) ? null : goal;
            this.step = step;
            this.maxSteps = maxSteps;
            this.lastStep = lastStep;
            Refresh();
        }

        // The current mode as the chip shows it ("Osserva", "Guidami", "Agisci"). acting: tinted warm.
        internal void SetMode(string label)
        {
            modeText.Text = label ?? "";
            bool acting = label == Lang.T("Agisci", "Act");
            modeDot.Fill = acting ? Warm : Accent;
            modeButton.Background = acting ? WarmSoft : AccentSoft;
            modeButton.BorderBrush = acting ? Solid(120, 255, 190, 60) : AccentLine;
        }

        // Ctrl + L: an empty transcript, the suggestions come back. Recent lines (↑) are kept.
        internal void ClearTranscript()
        {
            lines.Children.Clear();
            Refresh();
        }

        // --- pure helpers, tested on any OS ----------------------------------------------------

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

        internal static double Fit(double value, double min, double max)
        {
            if (Double.IsNaN(value)) return min;
            return Math.Max(min, Math.Min(max, value));
        }

        // "Passo 2 di 8" / "Step 2 of 8"; the count never runs past the total, nor below 1.
        internal static string StepText(int step, int maxSteps)
        {
            if (maxSteps < 1) return Lang.T("Passo ", "Step ") + Math.Max(1, step);
            int shown = Math.Max(1, Math.Min(step, maxSteps));
            return Lang.T("Passo ", "Step ") + shown + Lang.T(" di ", " of ") + maxSteps;
        }

        // How much of the bar is filled: the steps already done, between 0 and 1.
        internal static double Done(int step, int maxSteps)
        {
            if (maxSteps < 1) return 0;
            return Math.Max(0, Math.Min(1, (step - 1) / (double)maxSteps));
        }

        // --- inside ---------------------------------------------------------------------------

        private static readonly Brush UserFill = UserGradient();

        private static Brush UserGradient()
        {
            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(80, 74, 246, 214), 0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(52, 60, 190, 230), 1));
            brush.Freeze();
            return brush;
        }

        private static bool Motion { get { return SystemParameters.ClientAreaAnimation; } }

        private void Refresh()
        {
            bool working = goal != null;
            empty.Visibility = lines.Children.Count == 0 && !thinking && !working ? Visibility.Visible : Visibility.Collapsed;
            progressBox.Visibility = working ? Visibility.Visible : Visibility.Collapsed;
            if (working)
            {
                progressGoal.Text = goal;
                progressGoal.ToolTip = goal;
                progressStep.Text = StepText(step, maxSteps);
                progressLast.Text = String.IsNullOrEmpty(lastStep) ? "" : Lang.T("Ultimo: ", "Last: ") + lastStep;
                progressLast.Visibility = String.IsNullOrEmpty(lastStep) ? Visibility.Collapsed : Visibility.Visible;
                double part = Done(step, maxSteps);
                doneColumn.Width = new GridLength(part, GridUnitType.Star);
                leftColumn.Width = new GridLength(1 - part, GridUnitType.Star);
            }
            int elapsed = Elapsed;
            thinkingText.Text = ThinkingText(true, elapsed);
            status.Text = thinking ? ThinkingText(false, elapsed) :
                          working ? Lang.T("Al lavoro · ", "Working · ") + StepText(step, maxSteps) :
                          Lang.T("Pronta · rispondo per iscritto", "Ready · I answer in writing");
            statusDot.Fill = thinking || working ? Warm : Accent;
        }

        private void Submit(string raw)
        {
            string text = Clean(raw);
            FocusInput();
            if (text.Length == 0) return;
            input.Clear();
            history.Add(text);
            Add(true, text);
            var sent = Sent;
            if (sent != null) sent(text);
        }

        private void FocusInput()
        {
            if (!IsVisible) return;
            input.Focus();
            Keyboard.Focus(input);
        }

        private void OnInputKey(object sender, KeyEventArgs e)
        {
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            switch (e.Key)
            {
                case Key.Enter:
                    e.Handled = true;
                    if (!shift) Submit(input.Text); // Shift + Enter: one line only, nothing happens.
                    return;
                case Key.Up:
                case Key.Down:
                    string recalled = e.Key == Key.Up ? history.Older(input.Text) : history.Newer();
                    if (recalled == null) return;
                    e.Handled = true;
                    input.Text = recalled;
                    input.CaretIndex = input.Text.Length;
                    return;
            }
        }

        private void OnWindowKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { e.Handled = true; Hide(); return; }
            if (e.Key == Key.L && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { e.Handled = true; ClearTranscript(); }
        }

        private double Scale()
        {
            var source = PresentationSource.FromVisual(this);
            return source != null && source.CompositionTarget != null ? source.CompositionTarget.TransformToDevice.M11 : 1;
        }

        // The header (where it is dragged from) is still on one of the screens.
        private bool OnScreen()
        {
            double scale = Scale();
            var header = new System.Drawing.Rectangle((int)(Left * scale), (int)(Top * scale), (int)(Width * scale), (int)(48 * scale));
            foreach (var screen in Forms.Screen.AllScreens)
            {
                var visible = System.Drawing.Rectangle.Intersect(screen.WorkingArea, header);
                if (visible.Width >= 80 * scale && visible.Height >= 20 * scale) return true;
            }
            return false;
        }

        private void Appear()
        {
            frame.BeginAnimation(UIElement.OpacityProperty, null);
            slide.BeginAnimation(TranslateTransform.YProperty, null);
            if (!Motion) return;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            frame.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
            slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
        }

        // The mini Lucy floats and blinks while the box is open, like the big one.
        private void Idle(bool on)
        {
            if (mascotFloat != null) mascotFloat.BeginAnimation(TranslateTransform.YProperty, null);
            if (mascotBlink != null) mascotBlink.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            if (!on || !Motion) return;
            if (mascotFloat != null)
                mascotFloat.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -5, TimeSpan.FromSeconds(1.7)) {
                    AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                });
            if (mascotBlink != null)
            {
                var blink = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
                blink.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(4.2))));
                blink.KeyFrames.Add(new LinearDoubleKeyFrame(.08, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(4.29))));
                blink.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(4.38))));
                mascotBlink.BeginAnimation(ScaleTransform.ScaleYProperty, blink);
            }
        }

        private double BubbleWidth()
        {
            double width = scroll.ViewportWidth > 0 ? scroll.ViewportWidth : scroll.ActualWidth;
            return width > 0 ? Math.Max(160, width * .82) : StartW * .75;
        }

        private void FitBubbles()
        {
            double width = BubbleWidth();
            foreach (UIElement child in lines.Children)
            {
                var item = child as StackPanel;
                if (item != null && item.Children.Count > 0) ((FrameworkElement)item.Children[0]).MaxWidth = width;
            }
        }

        private static void Place(Grid grid, UIElement element, int row)
        {
            Grid.SetRow(element, row);
            grid.Children.Add(element);
        }

        private static Brush Solid(byte a, byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            return brush;
        }

        private static Path Glyph(string data, Brush stroke, double thickness, Brush fill = null)
        {
            return new Path {
                Data = Geometry.Parse(data), Stroke = stroke, StrokeThickness = thickness, Fill = fill,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
        }

        // A flat rounded button: the template only draws a Border, lighter under the pointer.
        // Not focusable, so a click never takes the caret away from the text field.
        private static Button MakeButton(object content, Brush background, Brush hover, CornerRadius radius, Thickness padding)
        {
            var border = new FrameworkElementFactory(typeof(Border), "Chrome");
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            border.SetValue(Border.CornerRadiusProperty, radius);
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(presenter);
            var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
            var over = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            over.Setters.Add(new Setter(Border.BackgroundProperty, hover, "Chrome"));
            template.Triggers.Add(over);
            var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(UIElement.OpacityProperty, .7, "Chrome"));
            template.Triggers.Add(pressed);
            return new Button {
                Template = template, Content = content, Background = background, BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0), Padding = padding, Foreground = Ink, Cursor = Cursors.Hand, Focusable = false
            };
        }

        private static ControlTemplate GripTemplate()
        {
            var area = new FrameworkElementFactory(typeof(Grid));
            area.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
            var shape = Geometry.Parse("M14,4 L4,14 M14,9 L9,14");
            shape.Freeze();
            var lines = new FrameworkElementFactory(typeof(Path));
            lines.SetValue(Path.DataProperty, shape);
            lines.SetValue(Shape.StrokeProperty, Dim);
            lines.SetValue(Shape.StrokeThicknessProperty, 1.4);
            lines.SetValue(Shape.StrokeStartLineCapProperty, PenLineCap.Round);
            lines.SetValue(Shape.StrokeEndLineCapProperty, PenLineCap.Round);
            lines.SetValue(UIElement.OpacityProperty, .7);
            area.AppendChild(lines);
            return new ControlTemplate(typeof(Thumb)) { VisualTree = area };
        }

        // The same vector Lucy as the overlay (Lucy.xaml), scaled down for the header.
        private static FrameworkElement Mascot(out TranslateTransform float_, out ScaleTransform blink)
        {
            float_ = null;
            blink = null;
            try
            {
                Grid root;
                using (System.IO.Stream xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("Lucy.xaml"))
                {
                    if (xaml == null) return Fallback();
                    root = (Grid)XamlReader.Load(xaml);
                }
                var mascot = (Canvas)root.FindName("Mascot");
                var eyes = (Canvas)root.FindName("Eyes");
                if (mascot == null) return Fallback();
                ((Panel)mascot.Parent).Children.Remove(mascot);
                float_ = mascot.RenderTransform as TranslateTransform;
                blink = eyes == null ? null : eyes.RenderTransform as ScaleTransform;
                return new Viewbox { Child = mascot, Stretch = Stretch.Uniform, Margin = new Thickness(2) };
            }
            catch (XamlParseException) { return Fallback(); }
            catch (InvalidCastException) { return Fallback(); }
        }

        private static FrameworkElement Fallback()
        {
            return new Ellipse { Width = 26, Height = 26, Fill = Accent, Opacity = .8 };
        }
    }

    // The last lines sent, for ↑ / ↓ in the chat box. In memory only, at most Max of them.
    internal sealed class ChatHistory
    {
        internal const int Max = 20;
        private readonly List<string> items = new List<string>();
        private int index = -1;   // -1: the user is on their own draft, not on a recalled line.
        private string draft = "";

        internal int Count { get { return items.Count; } }

        internal void Add(string text)
        {
            Reset();
            if (String.IsNullOrEmpty(text)) return;
            if (items.Count > 0 && items[items.Count - 1] == text) return;
            items.Add(text);
            while (items.Count > Max) items.RemoveAt(0);
        }

        // ↑: an older line; the first press keeps what was being typed. null: nothing to recall.
        internal string Older(string current)
        {
            if (items.Count == 0) return null;
            if (index == -1) { draft = current ?? ""; index = items.Count - 1; }
            else if (index > 0) index--;
            return items[index];
        }

        // ↓: a newer line, and finally the draft again. null: not browsing.
        internal string Newer()
        {
            if (index == -1) return null;
            index++;
            if (index < items.Count) return items[index];
            string back = draft;
            Reset();
            return back;
        }

        internal void Reset()
        {
            index = -1;
            draft = "";
        }
    }
}
