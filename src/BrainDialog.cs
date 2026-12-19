using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace LucyAI
{
    // 1.0: "Configura cervello esterno…" from the tray. URL, model, API key, four presets, the consent text
    // naming the host the data goes to, a Test button and Save. In Lucy's colours, like the chat box.
    // The key typed here goes to Program once (Test or Save) and the box is cleared; it is never shown again.
    internal sealed class BrainDialog : Window
    {
        private static readonly Brush Accent = Solid(255, 74, 246, 214);
        private static readonly Brush AccentSoft = Solid(40, 74, 246, 214);
        private static readonly Brush Ink = Solid(255, 238, 242, 255);
        private static readonly Brush Dim = Solid(255, 150, 166, 196);
        private static readonly Brush Field = Solid(255, 20, 24, 48);
        private static readonly Brush FieldEdge = Solid(255, 70, 64, 120);
        private static readonly Brush Hover = Solid(60, 190, 167, 255);
        private static readonly Brush Warm = Solid(255, 255, 190, 60);
        private static readonly Brush Danger = Solid(255, 255, 122, 138);

        private readonly TextBox url, model;
        private readonly PasswordBox key;
        private readonly CheckBox vision, consent, escalate, facts; // 1.2 memory: facts
        private readonly TextBlock consentText, result, keyNote;
        private readonly Button test, save, removeKey;
        private bool hasKey, dropKey;

        // Test: url, model and the key typed now (null: use the saved one).
        internal event Action<string, string, string> TestRequested;
        // Save: the config to store (mode external), the new key (null: keep) and whether to delete the saved one.
        internal event Action<BrainConfig, string, bool> Saved;

        internal BrainDialog(BrainConfig current, bool savedKey)
        {
            hasKey = savedKey;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = true;
            SizeToContent = SizeToContent.Height;
            Width = 500;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Title = Lang.T("Lucy · Cervello esterno", "Lucy · External brain");
            FontFamily = new FontFamily("Segoe UI");
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            var body = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
            var heading = new TextBlock { Text = Lang.T("Cervello esterno (facoltativo)", "External brain (optional)"), Foreground = Ink,
                                          FontSize = 17, FontWeight = FontWeights.SemiBold };
            heading.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                try { DragMove(); } catch (InvalidOperationException) { }
            };
            body.Children.Add(heading);
            body.Children.Add(Note(Lang.T("Lucy resta locale finché non scegli «Esterno» nel menu Cervello. Va bene qualunque server compatibile OpenAI.",
                                          "Lucy stays local until you choose “External” in the Brain menu. Any OpenAI-compatible server works."), 4));

            var presets = new WrapPanel { Margin = new Thickness(0, 12, 0, 2) };
            foreach (var preset in BrainConfig.Presets)
            {
                string address = preset[1];
                var chip = MakeButton(new TextBlock { Text = preset[0], FontSize = 12, Foreground = Ink }, Solid(26, 190, 167, 255), Hover,
                                      new CornerRadius(13), new Thickness(12, 5, 12, 5));
                chip.Margin = new Thickness(0, 0, 6, 6);
                chip.BorderBrush = Solid(90, 137, 118, 191);
                chip.BorderThickness = new Thickness(1);
                chip.ToolTip = address;
                chip.Click += delegate { url.Text = address; url.Focus(); url.CaretIndex = url.Text.Length; };
                presets.Children.Add(chip);
            }
            body.Children.Add(presets);

            url = Input(current.Url);
            body.Children.Add(Label(Lang.T("Indirizzo (URL base, finisce con /v1)", "Address (base URL, ends with /v1)")));
            body.Children.Add(Box(url));
            model = Input(current.Model);
            body.Children.Add(Label(Lang.T("Modello (es. qwen3:8b, gpt-4o-mini)", "Model (e.g. qwen3:8b, gpt-4o-mini)")));
            body.Children.Add(Box(model));
            key = new PasswordBox { Foreground = Ink, CaretBrush = Accent, SelectionBrush = Accent, Background = Brushes.Transparent,
                                    BorderThickness = new Thickness(0), FontSize = 13, MaxLength = BrainConfig.MaxKey, Padding = new Thickness(2) };
            body.Children.Add(Label(Lang.T("Chiave API (vuota per Ollama e LM Studio)", "API key (empty for Ollama and LM Studio)")));
            body.Children.Add(Box(key));
            keyNote = Note("", 3);
            removeKey = MakeButton(new TextBlock { Text = Lang.T("Cancella la chiave salvata", "Delete the saved key"), FontSize = 11, Foreground = Danger },
                                   Brushes.Transparent, Hover, new CornerRadius(8), new Thickness(6, 2, 6, 2));
            removeKey.HorizontalAlignment = HorizontalAlignment.Left;
            removeKey.Click += delegate { dropKey = true; hasKey = false; Refresh(); };
            body.Children.Add(keyNote);
            body.Children.Add(removeKey);
            vision = new CheckBox { IsChecked = current.Vision, Foreground = Ink, FontSize = 12, Margin = new Thickness(0, 10, 0, 0),
                                    Content = Lang.T("Il modello vede le immagini («cosa vedi?» usa anche lui)", "The model can see images (“what do you see?” uses it too)") };
            body.Children.Add(vision);
            // 1.1 brain: the local model first; the external brain only when it is unsure or stuck.
            escalate = new CheckBox { IsChecked = current.Escalate, Foreground = Ink, FontSize = 12, Margin = new Thickness(0, 6, 0, 0),
                                      Content = Lang.T("Usa prima il modello locale: chiedi a questo solo quando è incerto o bloccato",
                                                       "Use the local model first: ask this one only when it is unsure or stuck") };
            body.Children.Add(escalate);
            // 1.2 memory: the facts the user asked Lucy to remember stay on the PC unless this is ticked.
            facts = new CheckBox { IsChecked = current.Facts, Foreground = Ink, FontSize = 12, Margin = new Thickness(0, 6, 0, 0),
                                   Content = Lang.T("Invia anche i ricordi al cervello esterno (solo quelli utili alla richiesta)",
                                                    "Also send what I remember about you to the external brain (only what fits the request)") };
            body.Children.Add(facts);

            consentText = new TextBlock { Foreground = Ink, FontSize = 12, TextWrapping = TextWrapping.Wrap, LineHeight = 17 };
            consent = new CheckBox { Foreground = Ink, FontSize = 12, Margin = new Thickness(0, 8, 0, 0),
                                     Content = Lang.T("Ho capito e voglio usarlo", "I understand and want to use it") };
            var consentBox = new Border { Margin = new Thickness(0, 14, 0, 0), Padding = new Thickness(12, 10, 12, 10), CornerRadius = new CornerRadius(12),
                                          Background = Solid(36, 255, 190, 60), BorderBrush = Solid(120, 255, 190, 60), BorderThickness = new Thickness(1) };
            var consentStack = new StackPanel();
            consentStack.Children.Add(consentText);
            consentStack.Children.Add(consent);
            consentBox.Child = consentStack;
            body.Children.Add(consentBox);

            result = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), Foreground = Dim };
            body.Children.Add(result);

            test = Action(Lang.T("Prova", "Test"), AccentSoft, Ink);
            test.Click += delegate { RequestTest(); };
            save = Action(Lang.T("Salva e usa", "Save and use"), Accent, Solid(255, 12, 18, 38));
            save.Click += delegate { Save(); };
            var cancel = Action(Lang.T("Annulla", "Cancel"), Brushes.Transparent, Dim);
            cancel.Click += delegate { Close(); };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            buttons.Children.Add(cancel);
            buttons.Children.Add(test);
            buttons.Children.Add(save);
            body.Children.Add(buttons);

            var fill = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(.4, 1) };
            fill.GradientStops.Add(new GradientStop(Color.FromArgb(250, 33, 31, 58), 0));
            fill.GradientStops.Add(new GradientStop(Color.FromArgb(250, 14, 18, 40), 1));
            var card = new Border { CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(1), Background = fill,
                                    BorderBrush = Solid(170, 74, 246, 214), Margin = new Thickness(10), Child = body };
            var shadow = new Border { CornerRadius = new CornerRadius(22), Background = Solid(150, 6, 4, 22), Margin = new Thickness(12, 15, 12, 7),
                                      Effect = new BlurEffect { Radius = 14 }, IsHitTestVisible = false };
            var frame = new Grid();
            frame.Children.Add(shadow);
            frame.Children.Add(card);
            Content = frame;
            MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                if (e.OriginalSource == card || e.OriginalSource == body) { try { DragMove(); } catch (InvalidOperationException) { } }
            };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
            url.TextChanged += delegate { Refresh(); };
            model.TextChanged += delegate { Refresh(); };
            consent.Checked += delegate { Refresh(); };
            consent.Unchecked += delegate { Refresh(); };
            Closed += delegate { key.Clear(); };
            Refresh();
        }

        // "OK" in green, anything else in red. Called by Program when the worker answers the Test.
        internal void ShowTest(string text, bool ok)
        {
            result.Text = text;
            result.Foreground = ok ? Accent : Danger;
            test.IsEnabled = true;
        }

        private void Refresh()
        {
            string normal = BrainConfig.NormalizeUrl(url.Text);
            consentText.Text = BrainConfig.ConsentText(BrainConfig.HostOf(url.Text), BrainConfig.OnThisPc(url.Text));
            keyNote.Text = hasKey ? Lang.T("Una chiave è già salvata (cifrata). Lascia vuoto per tenerla.", "A key is already saved (encrypted). Leave empty to keep it.")
                                  : dropKey ? Lang.T("La chiave salvata sarà cancellata.", "The saved key will be deleted.") : "";
            keyNote.Visibility = keyNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            removeKey.Visibility = hasKey ? Visibility.Visible : Visibility.Collapsed;
            bool ready = normal != null && BrainConfig.CleanModel(model.Text).Length > 0;
            test.IsEnabled = ready;
            save.IsEnabled = ready && consent.IsChecked == true;
            if (url.Text.Trim().Length > 0 && normal == null)
            {
                result.Text = BrainConfig.ProbeText("url");
                result.Foreground = Warm;
            }
            else if (result.Foreground == Warm) result.Text = "";
        }

        private string TypedKey()
        {
            return key.Password.Length == 0 ? null : key.Password;
        }

        private void RequestTest()
        {
            string typed = TypedKey();
            if (typed != null && BrainConfig.CleanKey(typed) == null) { ShowTest(Lang.T("La chiave contiene spazi o caratteri non validi.", "The key has spaces or invalid characters."), false); return; }
            test.IsEnabled = false;
            result.Text = Lang.T("Provo…", "Testing…");
            result.Foreground = Dim;
            var handler = TestRequested;
            if (handler != null) handler(BrainConfig.NormalizeUrl(url.Text), BrainConfig.CleanModel(model.Text), typed == null && !dropKey ? null : typed ?? "");
        }

        private void Save()
        {
            string typed = TypedKey();
            if (typed != null && BrainConfig.CleanKey(typed) == null) { ShowTest(Lang.T("La chiave contiene spazi o caratteri non validi.", "The key has spaces or invalid characters."), false); return; }
            var config = new BrainConfig {
                Mode = BrainConfig.External, Url = BrainConfig.NormalizeUrl(url.Text) ?? "", Model = BrainConfig.CleanModel(model.Text),
                Consent = BrainConfig.Today(), Vision = vision.IsChecked == true, Escalate = escalate.IsChecked == true,
                Facts = facts.IsChecked == true // 1.2 memory
            };
            if (!config.Configured || consent.IsChecked != true) return;
            var handler = Saved;
            if (handler != null) handler(config, typed, dropKey && typed == null);
            key.Clear();
            Close();
        }

        // --- look -----------------------------------------------------------------------------

        private static TextBox Input(string text)
        {
            return new TextBox { Text = text ?? "", Foreground = Ink, CaretBrush = Accent, SelectionBrush = Accent, Background = Brushes.Transparent,
                                 BorderThickness = new Thickness(0), FontSize = 13, MaxLength = BrainConfig.MaxUrl, Padding = new Thickness(2) };
        }

        private static Border Box(Control input)
        {
            var box = new Border { Background = Field, BorderBrush = FieldEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
                                   Padding = new Thickness(8, 5, 8, 5), Child = input };
            input.GotKeyboardFocus += delegate { box.BorderBrush = Accent; };
            input.LostKeyboardFocus += delegate { box.BorderBrush = FieldEdge; };
            return box;
        }

        private static TextBlock Label(string text)
        {
            return new TextBlock { Text = text, Foreground = Dim, FontSize = 11.5, Margin = new Thickness(2, 10, 0, 4) };
        }

        private static TextBlock Note(string text, double top)
        {
            return new TextBlock { Text = text, Foreground = Dim, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, top, 0, 0) };
        }

        private static Button Action(string text, Brush background, Brush foreground)
        {
            var button = MakeButton(new TextBlock { Text = text, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = foreground },
                                    background, Hover, new CornerRadius(15), new Thickness(16, 7, 16, 7));
            button.Margin = new Thickness(8, 0, 0, 0);
            button.Focusable = true;
            button.IsEnabledChanged += delegate { button.Opacity = button.IsEnabled ? 1 : .45; };
            return button;
        }

        private static Brush Solid(byte a, byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            return brush;
        }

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
    }
}
