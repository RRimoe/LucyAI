using System;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LucyAI
{
    internal sealed class ModelsWindow : Window
    {
        private readonly TextBlock status, note;
        private readonly ProgressBar bar;
        private readonly Button verify, add, cancel;
        private CancellationTokenSource active;
        private readonly Action refresh;
        private bool closing;
        private static readonly Brush Mint = new SolidColorBrush(Color.FromRgb(74, 246, 214));
        private static readonly Brush White = new SolidColorBrush(Color.FromRgb(238, 242, 255));
        private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(184, 197, 224));
        private static readonly Brush Panel = new SolidColorBrush(Color.FromRgb(34, 39, 68));

        internal ModelsWindow(Action refreshMenu)
        {
            refresh = refreshMenu;
            Title = Lang.T("LucyAI · Modelli", "LucyAI · Models");
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.CanMinimize;
            Width = Math.Min(488, SystemParameters.WorkArea.Width);
            MaxHeight = SystemParameters.WorkArea.Height;
            Background = new SolidColorBrush(Color.FromRgb(19, 23, 45));
            FontFamily = new FontFamily("Segoe UI");
            var body = new StackPanel { Margin = new Thickness(24) };
            Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            body.Children.Add(Label(Lang.T("Modelli sul PC", "Models on this PC"), 23, White));
            body.Children.Add(Label(Lang.T("Chat e comandi di base restano disponibili durante i download.",
                "Chat and built-in commands stay available during downloads."), 13, Muted));
            var basic = Card(body);
            basic.Children.Add(Label(Lang.T("MiniLM   ·   Comandi", "MiniLM   ·   Commands"), 16, Mint));
            basic.Children.Add(status = Label("", 13, White));
            basic.Children.Add(verify = ButtonFor("", () => Begin(false)));
            var extra = Card(body);
            extra.Children.Add(Label(Lang.T("Conversazione locale", "Local conversation"), 16, Mint));
            extra.Children.Add(note = Label("", 13, White));
            extra.Children.Add(add = ButtonFor(Lang.T("Scarica Qwen 3.5 2B", "Download Qwen 3.5 2B"), () => Begin(true)));
            body.Children.Add(bar = new ProgressBar { Height = 6, Foreground = Mint, Margin = new Thickness(0, 16, 0, 0) });
            body.Children.Add(cancel = ButtonFor(Lang.T("Annulla download", "Cancel download"), () => active?.Cancel()));
            body.Children.Add(Label(Lang.T("Ctrl + Alt + C   apre la chat", "Ctrl + Alt + C   opens chat"), 12, Muted));
            Closed += delegate { closing = true; active?.Cancel(); };
            UpdateState();
        }

        private static TextBlock Label(string text, int size, Brush color)
        {
            return new TextBlock { Text = text, FontSize = size, Foreground = color, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 5, 0, 3), FontWeight = size > 14 ? FontWeights.SemiBold : FontWeights.Normal };
        }

        private static StackPanel Card(StackPanel parent)
        {
            var inner = new StackPanel { Margin = new Thickness(16, 10, 16, 16) };
            parent.Children.Add(new Border { Background = Panel, CornerRadius = new CornerRadius(10),
                Margin = new Thickness(0, 14, 0, 0), Child = inner });
            return inner;
        }

        private static Button ButtonFor(string caption, Action handler)
        {
            var button = new Button { Content = caption, Padding = new Thickness(13, 7, 13, 7), Background = Mint,
                BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left,
                Foreground = Brushes.Black, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 0) };
            button.Click += delegate { handler(); };
            return button;
        }

        private void UpdateState()
        {
            bool installed = OnnxDecisionEngine.Installed(Voice.Root);
            bool configured = File.Exists(Path.Combine(Voice.Root, "models", "llm.json"));
            status.Text = installed ? Lang.T("Installato. Le stime non eseguono azioni.", "Installed. Estimates cannot run actions.")
                : Lang.T("Da completare · 135 MB da Hugging Face", "Setup needed · 135 MB from Hugging Face");
            verify.Content = installed ? Lang.T("Verifica modello", "Check model") : Lang.T("Completa installazione", "Finish setup");
            note.Text = NativeBrain.Configured ? Lang.T("Modello locale configurato.", "Local model configured.") :
                configured ? Lang.T("Controlla il file models\\llm.json.", "Check models\\llm.json.") :
                Lang.T("Facoltativo · 1,31 GB da Hugging Face e GitHub. Include il server locale llama.cpp per le risposte e le bozze.",
                       "Optional · 1.31 GB from Hugging Face and GitHub. Includes the local llama.cpp server for answers and drafts.");
            add.Visibility = configured ? Visibility.Collapsed : Visibility.Visible;
            verify.IsEnabled = add.IsEnabled = active == null;
            cancel.Visibility = bar.Visibility = active == null ? Visibility.Collapsed : Visibility.Visible;
        }

        internal async void Begin(bool chat)
        {
            if (closing || active != null) return;
            var target = chat ? note : status;
            var operation = active = new CancellationTokenSource();
            UpdateState();
            bar.Value = 0;
            string message = Lang.T("Verifica dei file…", "Checking files…");
            target.Text = message;
            var progress = new Progress<int>(n => {
                if (active != operation || closing) return;
                bar.Value = n;
                target.Text = (chat ? "Qwen 3.5" : "MiniLM") + "   ·   " + n + "%";
            });
            try
            {
                await Task.Run(() => {
                    Action<int> report = ((IProgress<int>)progress).Report;
                    if (chat) ModelStore.AddChat(Voice.Root, operation.Token, report);
                    else ModelStore.Prepare(Voice.Root, operation.Token, report);
                });
                message = chat ? Lang.T("Qwen configurato. Scrivimi in chat.", "Qwen configured. Send me a message.")
                               : Lang.T("MiniLM verificato e pronto.", "MiniLM verified and ready.");
            }
            catch (Exception ex)
            {
                if (operation.IsCancellationRequested) message = Lang.T("Download annullato.", "Download cancelled.");
                else if (ex is WebException) message = Lang.T("Download interrotto. Verifica la rete e riprova.", "Download interrupted. Check the network and retry.");
                else if (ex is DllNotFoundException) message = Lang.T("Modulo non disponibile. Chiedi all’IT di verificare le DLL e Visual C++ x64.",
                    "Module unavailable. Ask IT to check DLL permissions and the x64 Visual C++ runtime.");
                else if (ex is InvalidDataException) message = Lang.T("File non valido. Riprova il download.", "Invalid file. Retry the download.");
                else message = Lang.T("Verifica spazio e permessi della cartella.", "Check folder permissions and free space.");
            }
            finally
            {
                operation.Dispose();
                active = null;
                if (!closing) { UpdateState(); target.Text = message; refresh(); }
            }
        }
    }
}
