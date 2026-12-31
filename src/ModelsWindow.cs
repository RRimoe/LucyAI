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
        private readonly TextBlock status, note, stepsNote, speechNote, engineNote;
        private readonly ProgressBar bar;
        private readonly Button verify, add, addSteps, addSpeech, addEngine, cancel;
        private CancellationTokenSource active;
        private readonly Action refresh;
        private bool closing;
        internal static readonly Brush Mint = new SolidColorBrush(Color.FromRgb(74, 246, 214));
        internal static readonly Brush White = new SolidColorBrush(Color.FromRgb(238, 242, 255));
        internal static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(184, 197, 224));
        private static readonly Brush Panel = new SolidColorBrush(Color.FromRgb(34, 39, 68));

        internal const int Commands = 0, Talk = 1, Steps = 2, Speech = 3, Motor = 4;
        private readonly StackPanel engine;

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
            basic.Children.Add(verify = ButtonFor("", () => Begin(Commands)));
            var speech = Card(body);
            speech.Children.Add(Label(Lang.T("Voce", "Voice"), 16, Mint));
            speech.Children.Add(speechNote = Label("", 13, White));
            speech.Children.Add(addSpeech = ButtonFor(Lang.T("Scarica Parakeet", "Download Parakeet"), () => Begin(Speech)));
            var steps = Card(body);
            steps.Children.Add(Label(Lang.T("Modello decisionale", "Decision model"), 16, Mint));
            steps.Children.Add(stepsNote = Label("", 13, White));
            steps.Children.Add(addSteps = ButtonFor(Lang.T("Scarica d3-lite", "Download d3-lite"), () => Begin(Steps)));
            var extra = Card(body);
            extra.Children.Add(Label(Lang.T("Conversazione locale", "Local conversation"), 16, Mint));
            extra.Children.Add(note = Label("", 13, White));
            extra.Children.Add(add = ButtonFor(Lang.T("Scarica Qwen 3.5 2B", "Download Qwen 3.5 2B"), () => Begin(Talk)));
            // 1.13: only for models installed by an older Lucy, or after a new graphics card.
            engine = Card(body);
            engine.Children.Add(Label(Lang.T("Velocità", "Speed"), 16, Mint));
            engine.Children.Add(engineNote = Label("", 13, White));
            engine.Children.Add(addEngine = ButtonFor(Lang.T("Ottimizza per questo PC", "Tune for this PC"), () => Begin(Motor)));
            body.Children.Add(bar = new ProgressBar { Height = 6, Foreground = Mint, Margin = new Thickness(0, 16, 0, 0) });
            body.Children.Add(cancel = ButtonFor(Lang.T("Annulla download", "Cancel download"), () => active?.Cancel()));
            body.Children.Add(Label(Lang.T("Ctrl + Alt + C   apre la chat", "Ctrl + Alt + C   opens chat"), 12, Muted));
            Closed += delegate { closing = true; active?.Cancel(); };
            UpdateState();
        }

        internal static TextBlock Label(string text, int size, Brush color)
        {
            return new TextBlock { Text = text, FontSize = size, Foreground = color, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 5, 0, 3), FontWeight = size > 14 ? FontWeights.SemiBold : FontWeights.Normal };
        }

        internal static StackPanel Card(StackPanel parent)
        {
            var inner = new StackPanel { Margin = new Thickness(16, 10, 16, 16) };
            parent.Children.Add(new Border { Background = Panel, CornerRadius = new CornerRadius(10),
                Margin = new Thickness(0, 14, 0, 0), Child = inner });
            return inner;
        }

        internal static Button ButtonFor(string caption, Action handler)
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
            bool chooses = File.Exists(Path.Combine(Voice.Root, "models", NativeDecision.ConfigName));
            bool hears = Ears.Installed(Voice.Root);
            speechNote.Text = hears ? Lang.T("Attivo: capisce la tua voce sul PC. Non invia l’audio.", "On: it understands your voice on this PC. No audio is sent.") :
                Lang.T("Consigliato · 670 MB da Hugging Face. Riconosce la voce sul PC, molto meglio della dettatura di Windows. Serve anche per «Ehi Lucy».",
                       "Recommended · 670 MB from Hugging Face. Recognizes speech on this PC, much better than Windows dictation. Also needed for “Hey Lucy”.");
            addSpeech.Visibility = hears ? Visibility.Collapsed : Visibility.Visible;
            stepsNote.Text = NativeDecision.Configured ? Lang.T("Attivo: sceglie i passi e i comandi da usare.", "On: it chooses the steps and the commands to use.") :
                chooses ? Lang.T("Controlla il file models\\steps.json.", "Check models\\steps.json.") :
                Lang.T("Consigliato · 1,11 GB da Hugging Face e GitHub. Capisce cosa serve per una richiesta e quale comando usare.",
                       "Recommended · 1.11 GB from Hugging Face and GitHub. It works out what a request needs and which command to use.");
            addSteps.Visibility = chooses ? Visibility.Collapsed : Visibility.Visible;
            status.Text = installed ? Lang.T("Installato. Le stime non eseguono azioni.", "Installed. Estimates cannot run actions.")
                : Lang.T("Da completare · 135 MB da Hugging Face", "Setup needed · 135 MB from Hugging Face");
            verify.Content = installed ? Lang.T("Verifica modello", "Check model") : Lang.T("Completa installazione", "Finish setup");
            note.Text = NativeBrain.Configured ? Lang.T("Modello locale configurato.", "Local model configured.") :
                configured ? Lang.T("Controlla il file models\\llm.json.", "Check models\\llm.json.") :
                Lang.T("Facoltativo · 1,31 GB da Hugging Face e GitHub. Serve quando Lucy deve conversare o scrivere un testo.",
                       "Optional · 1.31 GB from Hugging Face and GitHub. Used when Lucy has to talk or write a text.");
            add.Visibility = configured ? Visibility.Collapsed : Visibility.Visible;
            bool old = ModelStore.EngineOld(Voice.Root, NativeDecision.ConfigName) || ModelStore.EngineOld(Voice.Root, "llm.json");
            bool untuned = old || Engine.Pending(Voice.Root, NativeDecision.ConfigName) || Engine.Pending(Voice.Root, "llm.json");
            engineNote.Text = old ? Lang.T("È pronto un motore più recente (31 MB da GitHub). Lucy prova la scheda grafica e il processore e usa il più veloce. Serve qualche minuto.",
                                           "A newer engine is ready (31 MB from GitHub). Lucy tries the graphics card and the processor and uses the faster one. It takes a few minutes.") :
                Lang.T("Lucy prova la scheda grafica e il processore e usa il più veloce. Serve qualche minuto.",
                       "Lucy tries the graphics card and the processor and uses the faster one. It takes a few minutes.");
            ((FrameworkElement)engine.Parent).Visibility = untuned ? Visibility.Visible : Visibility.Collapsed;
            verify.IsEnabled = add.IsEnabled = addSteps.IsEnabled = addSpeech.IsEnabled = addEngine.IsEnabled = active == null;
            cancel.Visibility = bar.Visibility = active == null ? Visibility.Collapsed : Visibility.Visible;
        }

        // The last download stopped by itself, not because the user cancelled it.
        internal bool Failed { get; private set; }
        internal bool Busy { get { return active != null; } }

        // done hears whether everything was installed, also when the window was closed meanwhile.
        internal async void Begin(int kind, Action<bool> done = null)
        {
            if (closing || active != null) return;
            bool ready = Failed = false;
            var target = kind == Talk ? note : kind == Steps ? stepsNote : kind == Speech ? speechNote : kind == Motor ? engineNote : status;
            var operation = active = new CancellationTokenSource();
            UpdateState();
            bar.Value = 0;
            string message = Lang.T("Verifica dei file…", "Checking files…");
            target.Text = message;
            var progress = new Progress<int>(n => {
                if (active != operation || closing) return;
                bar.Value = n;
                target.Text = (kind == Talk ? "Qwen 3.5" : kind == Steps ? "d3-lite" : kind == Speech ? "Parakeet" : kind == Motor ? Lang.T("Motore", "Engine") : "MiniLM") + "   ·   " + n + "%";
            });
            try
            {
                await Task.Run(() => {
                    Action<int> report = ((IProgress<int>)progress).Report;
                    if (kind == Talk) ModelStore.AddChat(Voice.Root, operation.Token, report);
                    else if (kind == Steps) ModelStore.AddSteps(Voice.Root, operation.Token, report);
                    else if (kind == Speech) ModelStore.AddSpeech(Voice.Root, operation.Token, report);
                    else if (kind == Motor) ModelStore.UpdateEngine(Voice.Root, operation.Token, report);
                    else ModelStore.Prepare(Voice.Root, operation.Token, report);
                });
                ready = true;
                message = kind == Talk ? Lang.T("Qwen configurato. Scrivimi in chat.", "Qwen configured. Send me a message.")
                    : kind == Steps ? Lang.T("Modello decisionale pronto. Chiedimi un’attività.", "Decision model ready. Give me a task.")
                    : kind == Speech ? Lang.T("Voce pronta. Premi Ctrl + Alt + V e parla.", "Voice ready. Press Ctrl + Alt + V and speak.")
                    : kind == Motor ? Lang.T("Fatto: vale dal prossimo avvio dei modelli.", "Done: it applies the next time the models start.")
                               : Lang.T("MiniLM verificato e pronto.", "MiniLM verified and ready.");
            }
            catch (Exception ex)
            {
                Failed = !operation.IsCancellationRequested;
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
            if (done != null) done(ready);
        }
    }
}
