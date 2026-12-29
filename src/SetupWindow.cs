using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace LucyAI
{
    // The only window of the installer: install, update or remove, with the reason on screen when Windows says no.
    internal sealed class SetupWindow : Window
    {
        private static readonly Brush Mint = new SolidColorBrush(Color.FromRgb(74, 246, 214));
        private static readonly Brush White = new SolidColorBrush(Color.FromRgb(238, 242, 255));
        private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(184, 197, 224));
        private static readonly Brush Plain = new SolidColorBrush(Color.FromRgb(52, 59, 98));
        private readonly Func<Stream> package;
        private readonly StackPanel body = new StackPanel { Margin = new Thickness(32, 26, 32, 28) };
        private bool working, removed;

        // package is null in LucyAI.exe --uninstall, which can only remove.
        internal static int Show(Func<Stream> package)
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            return app.Run(new SetupWindow(package));
        }

        // Without a window, for IT and tests. 0 when done.
        internal static int Quiet(Func<Stream> package)
        {
            try
            {
                if (package == null) { Install.Remove(true); Install.RemoveRest(); }
                else using (var stream = package()) Install.Run(stream, null, delegate { });
                return 0;
            }
            catch (Exception e) { Install.Record(e); return 1; }
        }

        private SetupWindow(Func<Stream> source)
        {
            package = source;
            Title = "LucyAI";
            Width = Math.Min(520, SystemParameters.WorkArea.Width);
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.CanMinimize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush(Color.FromRgb(19, 23, 45));
            FontFamily = new FontFamily("Segoe UI");
            Content = body;
            Topmost = true; // Lucy's chat stays on top too, and may be open behind an update.
            Closing += (_, e) => e.Cancel = working;
            Closed += delegate { if (removed) Install.RemoveRest(); };
            if (package == null) AskRemove(); else Ask();
        }

        private void Page(string title, string text, params UIElement[] parts)
        {
            body.Children.Clear();
            body.Children.Add(Mascot());
            body.Children.Add(Text(title, 23, White));
            body.Children.Add(Text(text, 14, Muted));
            foreach (var part in parts) if (part != null) body.Children.Add(part);
        }

        private void Ask()
        {
            string old = Install.Installed();
            if (old == null)
            {
                var desktop = Check(Lang.T("Crea un’icona sul desktop", "Create a desktop icon"), true);
                Page(Lang.T("Installa Lucy", "Install Lucy"),
                    Lang.T("Versione " + Install.Version + ". Non servono permessi di amministratore. Poi la trovi nel menu Start.",
                        "Version " + Install.Version + ". No administrator rights needed. You will find her in the Start menu."),
                    desktop, Buttons(Action(Lang.T("Installa", "Install"), true, () => Begin(desktop.IsChecked == true))));
            }
            else if (Install.IsNewer(Install.Version, old))
                Page(Lang.T("Aggiorna Lucy", "Update Lucy"),
                    Lang.T("Dalla " + old + " alla " + Install.Version + ". Impostazioni, ricordi e modelli scaricati restano.",
                        "From " + old + " to " + Install.Version + ". Settings, memories and downloaded models stay."),
                    Buttons(Action(Lang.T("Aggiorna", "Update"), true, () => Begin(null)), Action(Lang.T("Non ora", "Not now"), false, Close)));
            else
                Page(Lang.T("Lucy è già installata", "Lucy is already installed"), Lang.T("Versione ", "Version ") + old + ".",
                    Buttons(Action(Lang.T("Apri Lucy", "Open Lucy"), true, Launch),
                        Install.IsNewer(old, Install.Version) ? null : Action(Lang.T("Reinstalla", "Reinstall"), false, () => Begin(null)),
                        Action(Lang.T("Rimuovi…", "Remove…"), false, AskRemove)));
        }

        private void Begin(bool? desktop)
        {
            var bar = new ProgressBar { Height = 6, Foreground = Mint, Margin = new Thickness(0, 20, 0, 6) };
            Page(Lang.T("Installazione in corso…", "Installing…"), Lang.T("Ci vuole meno di un minuto.", "This takes less than a minute."), bar);
            int last = 0;
            Work(delegate
            {
                using (var stream = package())
                    Install.Run(stream, desktop, n => { if (n != last) { last = n; Dispatcher.BeginInvoke(new Action(() => bar.Value = n)); } });
            }, Launch, () => Begin(desktop));
        }

        private void Launch()
        {
            Page(Lang.T("Apro Lucy…", "Opening Lucy…"), Lang.T("Il primo avvio può richiedere qualche secondo.", "The first start can take a few seconds."),
                new ProgressBar { Height = 6, Foreground = Mint, IsIndeterminate = true, Margin = new Thickness(0, 20, 0, 6) });
            Work(delegate { Install.Quit(); Install.Start(45); }, Close, Launch);
        }

        private void AskRemove()
        {
            var keep = Check(Lang.T("Conserva impostazioni e ricordi", "Keep settings and memories"), true);
            Page(Lang.T("Rimuovere Lucy?", "Remove Lucy?"),
                Lang.T("Verranno cancellati il programma e i modelli scaricati.", "The program and the downloaded models will be deleted."),
                keep, Buttons(Action(Lang.T("Rimuovi", "Remove"), true, () => Remove(keep.IsChecked == true)),
                    Action(Lang.T("Annulla", "Cancel"), false, Close)));
        }

        private void Remove(bool keep)
        {
            Page(Lang.T("Rimozione in corso…", "Removing…"), "");
            Work(() => Install.Remove(keep), delegate
            {
                removed = true;
                Page(Lang.T("Lucy è stata rimossa", "Lucy has been removed"), "", Buttons(Action(Lang.T("Chiudi", "Close"), true, Close)));
            }, () => Remove(keep));
        }

        private void Work(Action job, Action next, Action again)
        {
            working = true;
            Task.Run(job).ContinueWith(task => Dispatcher.BeginInvoke(new Action(delegate
            {
                working = false;
                if (task.Exception == null) next(); else Failed(task.Exception.GetBaseException(), again);
            })));
        }

        private void Failed(Exception error, Action again)
        {
            Install.Record(error);
            string details = Install.Details(error);
            var copy = Action(Lang.T("Copia i dettagli", "Copy details"), false, null);
            copy.Click += delegate
            {
                try { Clipboard.SetText(details); copy.Content = Lang.T("Copiati", "Copied"); }
                catch (Exception) { } // Another program holds the clipboard: the text is also on screen.
            };
            Page(Lang.T("Non ci sono riuscita", "That didn’t work"), Install.Explain(error),
                new TextBox { Text = details.Trim(), IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = Muted,
                    Background = Brushes.Transparent, BorderBrush = Plain, Padding = new Thickness(10), Margin = new Thickness(0, 16, 0, 0),
                    FontFamily = new FontFamily("Consolas") },
                Buttons(Action(Lang.T("Riprova", "Try again"), true, again), copy));
        }

        private static FrameworkElement Mascot()
        {
            using (Stream xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("Lucy.xaml"))
            {
                var mascot = (Canvas)((Grid)XamlReader.Load(xaml)).FindName("Mascot");
                ((Canvas)mascot.Parent).Children.Remove(mascot);
                return new Viewbox { Child = mascot, Height = 84, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-8, 0, 0, 10) };
            }
        }

        private static TextBlock Text(string text, int size, Brush color)
        {
            return new TextBlock { Text = text, FontSize = size, Foreground = color, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4),
                FontWeight = size > 14 ? FontWeights.SemiBold : FontWeights.Normal };
        }

        private static CheckBox Check(string text, bool on)
        {
            return new CheckBox { Content = text, IsChecked = on, Foreground = White, FontSize = 14, Margin = new Thickness(0, 16, 0, 0),
                VerticalContentAlignment = VerticalAlignment.Center };
        }

        private static Button Action(string caption, bool main, Action handler)
        {
            var button = new Button { Content = caption, Padding = new Thickness(20, 9, 20, 9), Margin = new Thickness(0, 0, 10, 0), FontSize = 14,
                Background = main ? Mint : Plain, Foreground = main ? Brushes.Black : White, BorderThickness = new Thickness(0),
                FontWeight = FontWeights.SemiBold, IsDefault = main };
            if (handler != null) button.Click += delegate { handler(); };
            return button;
        }

        private static WrapPanel Buttons(params Button[] buttons)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 24, 0, 0) };
            foreach (var button in buttons) if (button != null) row.Children.Add(button);
            return row;
        }
    }
}
