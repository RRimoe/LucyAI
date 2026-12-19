using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace LucyAI
{
    // 1.2 memory: "Cosa ricordo di te… / What I remember…" from the tray. One editable line per fact, × forgets
    // it, + adds one, Save keeps the changes (passwords and codes are refused, as when spoken). In Lucy's
    // colours, like BrainDialog and the chat box. It edits a copy: nothing changes until Save.
    internal sealed class FactsWindow : Window
    {
        private static readonly Brush Accent = Solid(255, 74, 246, 214);
        private static readonly Brush AccentSoft = Solid(40, 74, 246, 214);
        private static readonly Brush Ink = Solid(255, 238, 242, 255);
        private static readonly Brush Dim = Solid(255, 150, 166, 196);
        private static readonly Brush Field = Solid(255, 20, 24, 48);
        private static readonly Brush FieldEdge = Solid(255, 70, 64, 120);
        private static readonly Brush Hover = Solid(60, 190, 167, 255);
        private static readonly Brush Danger = Solid(255, 255, 122, 138);

        private readonly StackPanel rows = new StackPanel();
        private readonly TextBlock result, count;

        // Save: the new list, in the order shown.
        internal event Action<List<Fact>> Saved;

        internal FactsWindow(IList<Fact> facts)
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = true;
            SizeToContent = SizeToContent.Height;
            Width = 540;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Title = Lang.T("Lucy · Cosa ricordo di te", "Lucy · What I remember");
            FontFamily = new FontFamily("Segoe UI");
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            var body = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
            var heading = new TextBlock { Text = Lang.T("Cosa ricordo di te", "What I remember about you"), Foreground = Ink, FontSize = 17, FontWeight = FontWeights.SemiBold };
            heading.MouseLeftButtonDown += delegate { try { DragMove(); } catch (InvalidOperationException) { } };
            body.Children.Add(heading);
            body.Children.Add(Note(Lang.T("Salvati solo su questo PC, cifrati per il tuo utente Windows. Modifica una riga o premi × per dimenticarla. " +
                                          "Non salvo password, PIN, codici o numeri di carta.",
                                          "Kept only on this PC, encrypted for your Windows user. Edit a line or press × to forget it. " +
                                          "I don’t keep passwords, PINs, codes or card numbers.")));
            count = Note("");
            body.Children.Add(count);
            body.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 10, 0, 0) });
            foreach (var fact in facts) AddRow(fact);

            var add = MakeButton(new TextBlock { Text = Lang.T("+ Aggiungi", "+ Add"), FontSize = 12, Foreground = Accent },
                                 Brushes.Transparent, Hover, new CornerRadius(10), new Thickness(8, 3, 8, 3));
            add.HorizontalAlignment = HorizontalAlignment.Left;
            add.Margin = new Thickness(0, 6, 0, 0);
            add.Click += delegate { if (rows.Children.Count < Facts.MaxFacts) ((TextBox)((DockPanel)AddRow(null)).Tag).Focus(); };
            body.Children.Add(add);

            result = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Foreground = Danger };
            body.Children.Add(result);

            var cancel = Action(Lang.T("Annulla", "Cancel"), Brushes.Transparent, Dim);
            cancel.Click += delegate { Close(); };
            var save = Action(Lang.T("Salva", "Save"), Accent, Solid(255, 12, 18, 38));
            save.Click += delegate { Save(); };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            buttons.Children.Add(cancel);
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
            Count();
        }

        // One line: the text box (row.Tag) and its ×. The original fact, if any, is the box's Tag.
        private UIElement AddRow(Fact fact)
        {
            var box = new TextBox { Text = fact == null ? "" : fact.Text, Tag = fact, Foreground = Ink, CaretBrush = Accent, SelectionBrush = Accent,
                                    Background = Brushes.Transparent, BorderThickness = new Thickness(0), FontSize = 13, MaxLength = Facts.MaxText,
                                    Padding = new Thickness(2), TextWrapping = TextWrapping.Wrap };
            var frame = new Border { Background = Field, BorderBrush = FieldEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
                                     Padding = new Thickness(8, 4, 8, 4), Child = box };
            box.GotKeyboardFocus += delegate { frame.BorderBrush = Accent; };
            box.LostKeyboardFocus += delegate { frame.BorderBrush = FieldEdge; };
            var remove = MakeButton(new TextBlock { Text = "×", FontSize = 16, Foreground = Danger }, Brushes.Transparent, Hover,
                                    new CornerRadius(12), new Thickness(9, 0, 9, 2));
            remove.ToolTip = Lang.T("Dimentica", "Forget");
            remove.Margin = new Thickness(6, 0, 0, 0);
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6), Tag = box };
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            row.Children.Add(frame);
            remove.Click += delegate { rows.Children.Remove(row); Count(); };
            rows.Children.Add(row);
            Count();
            return row;
        }

        private void Count()
        {
            if (count == null) return;
            count.Text = rows.Children.Count == 0 ? Lang.T("Nessun ricordo.", "Nothing remembered.")
                                                  : rows.Children.Count + Lang.T(" ricordi", " facts");
        }

        private void Save()
        {
            var list = new List<Fact>();
            var now = DateTime.Now;
            foreach (UIElement child in rows.Children)
            {
                var box = (TextBox)((DockPanel)child).Tag;
                string text = Facts.Clean(box.Text);
                if (text.Length == 0) continue;
                string refusal = Facts.Refusal(text);
                if (refusal != null) { result.Text = refusal; box.Focus(); box.SelectAll(); return; }
                var old = box.Tag as Fact;
                if (old != null && old.Text == text) { list.Add(old); continue; }
                list.Add(new Fact { Text = text, Created = old != null ? old.Created : now, Source = old != null ? old.Source : Facts.Chat, Category = Facts.Category(text) });
            }
            var handler = Saved;
            if (handler != null) handler(list);
            Close();
        }

        // --- look (as in BrainDialog) ---------------------------------------------------------------

        private static TextBlock Note(string text)
        {
            return new TextBlock { Text = text, Foreground = Dim, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 4, 0, 0) };
        }

        private static Button Action(string text, Brush background, Brush foreground)
        {
            var button = MakeButton(new TextBlock { Text = text, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = foreground },
                                    background, Hover, new CornerRadius(15), new Thickness(16, 7, 16, 7));
            button.Margin = new Thickness(8, 0, 0, 0);
            button.Focusable = true;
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
            return new Button { Template = template, Content = content, Background = background, BorderBrush = Brushes.Transparent,
                                BorderThickness = new Thickness(0), Padding = padding, Foreground = Ink, Cursor = Cursors.Hand, Focusable = false };
        }
    }
}
