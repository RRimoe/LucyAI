using System;
using System.IO;
using System.Linq;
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
        private readonly TextBlock status, note, stepsNote, speechNote, voiceNote, engineNote;
        private readonly ProgressBar bar;
        private readonly Button verify, add, addSteps, addSpeech, addVoice, addEngine, copyEngine, addSight, cancel, tryMicrophone;
        private EarsClient trial;
        private CancellationTokenSource active;
        private readonly Action refresh;
        private bool closing;
        internal static readonly Brush Mint = new SolidColorBrush(Color.FromRgb(74, 246, 214));
        internal static readonly Brush White = new SolidColorBrush(Color.FromRgb(238, 242, 255));
        internal static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(184, 197, 224));
        private static readonly Brush Panel = new SolidColorBrush(Color.FromRgb(34, 39, 68));

        internal const int Commands = 0, Talk = 1, Steps = 2, Speech = 3, Speak = 4, Motor = 5, See = 6;
        internal Action Sees = delegate { }, Chooses = delegate { }; // The model that talks, or the one that chooses, has to start again from its new file.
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
            basic.Children.Add(Label(Lang.T("Comandi e lettura dello schermo", "Commands and screen reading"), 16, Mint));
            basic.Children.Add(status = Label("", 13, White));
            basic.Children.Add(verify = ButtonFor("", () => Begin(Commands)));
            var speech = Card(body);
            speech.Children.Add(Label(Lang.T("Ascolto", "Listening"), 16, Mint));
            speech.Children.Add(speechNote = Label("", 13, White));
            speech.Children.Add(addSpeech = ButtonFor(Lang.T("Scarica Parakeet", "Download Parakeet"), () => Begin(Speech)));
            speech.Children.Add(tryMicrophone = ButtonFor(Lang.T("Prova microfono", "Test microphone"), Try));
            var spoken = Card(body);
            spoken.Children.Add(Label(Lang.T("La voce di Lucy", "Lucy’s voice"), 16, Mint));
            spoken.Children.Add(voiceNote = Label("", 13, White));
            spoken.Children.Add(addVoice = ButtonFor(Lang.T("Scarica Supertonic", "Download Supertonic"), () => Begin(Speak)));
            var steps = Card(body);
            steps.Children.Add(Label(Lang.T("Modello decisionale", "Decision model"), 16, Mint));
            steps.Children.Add(stepsNote = Label("", 13, White));
            steps.Children.Add(addSteps = ButtonFor(Lang.T("Scarica d3-lite", "Download d3-lite"), () => Begin(Steps)));
            var extra = Card(body);
            extra.Children.Add(Label(Lang.T("Conversazione locale", "Local conversation"), 16, Mint));
            extra.Children.Add(note = Label("", 13, White));
            extra.Children.Add(add = ButtonFor("", () => Begin(Talk)));
            extra.Children.Add(addSight = ButtonFor(Lang.T("Aggiungi la vista", "Add sight"), () => Begin(See)));
            // 1.13: which part of the PC each model uses, and why.
            engine = Card(body);
            engine.Children.Add(Label(Lang.T("Velocità", "Speed"), 16, Mint));
            engine.Children.Add(engineNote = Label("", 13, White));
            engine.Children.Add(addEngine = ButtonFor(Lang.T("Ottimizza per questo PC", "Tune for this PC"), () => Begin(Motor)));
            engine.Children.Add(copyEngine = ButtonFor(Lang.T("Copia i dettagli", "Copy details"), CopyEngine));
            body.Children.Add(bar = new ProgressBar { Height = 6, Foreground = Mint, Margin = new Thickness(0, 16, 0, 0) });
            body.Children.Add(cancel = ButtonFor(Lang.T("Annulla download", "Cancel download"), () => active?.Cancel()));
            body.Children.Add(Label(Lang.T("Ctrl + Alt + C   apre la chat", "Ctrl + Alt + C   opens chat"), 12, Muted));
            Closed += delegate { closing = true; active?.Cancel(); EndTrial(); };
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

        private ModelChoice.Model wordsPick, stepsPick;

        private static string Offer(ModelChoice.Model model)
        {
            return model == null ? "" : " " + Lang.T("Per questo PC ce n’è uno migliore: " + model.Name + ", " + model.Download + ". Prende il posto di quello attuale.",
                "There is a better one for this PC: " + model.Name + ", " + model.Download + ". It takes the place of the current one.");
        }

        // The file of a model that Lucy installed and has just replaced.
        private static void Discard(string old, ModelChoice.Model[] table, string name)
        {
            var now = new LocalModel(Voice.Root, name).Load();
            if (old == null || now == null || String.Equals(old, now.Gguf, StringComparison.OrdinalIgnoreCase) || ModelChoice.Known(table, old) == null) return;
            try { File.Delete(old); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private void UpdateState()
        {
            bool installed = OnnxDecisionEngine.Installed(Voice.Root);
            bool configured = File.Exists(Path.Combine(Voice.Root, "models", "llm.json"));
            bool chooses = File.Exists(Path.Combine(Voice.Root, "models", NativeDecision.ConfigName));
            bool hears = Ears.Installed(Voice.Root);
            bool latest = Ears.Current(Voice.Root), speaks = Speaking.Installed(Voice.Root);
            speechNote.Text = hears && !latest ? Lang.T("Attivo, con il modello della versione precedente. Quello nuovo capisce meglio l’italiano e le parole corte · 670 MB.",
                    "On, with the model of the previous version. The new one understands short words better · 670 MB.") : hears ? Lang.T("Attivo: capisce la tua voce sul PC. Non invia l’audio.", "On: it understands your voice on this PC. No audio is sent.") :
                Lang.T("Consigliato · 670 MB da Hugging Face. Riconosce la voce sul PC, molto meglio della dettatura di Windows. Serve anche per «Ehi Lucy».",
                       "Recommended · 670 MB from Hugging Face. Recognizes speech on this PC, much better than Windows dictation. Also needed for “Hey Lucy”.");
            if (!hears && Dictation() != null) speechNote.Text += " " + Lang.T("Ora ascolta la dettatura di Windows (" + Dictation() + ").", "Windows dictation is listening now (" + Dictation() + ").");
            tryMicrophone.Visibility = hears ? Visibility.Visible : Visibility.Collapsed;
            tryMicrophone.IsEnabled = active == null && trial == null;
            addSpeech.Content = hears ? Lang.T("Aggiorna Parakeet", "Update Parakeet") : Lang.T("Scarica Parakeet", "Download Parakeet");
            addSpeech.Visibility = latest ? Visibility.Collapsed : Visibility.Visible;
            voiceNote.Text = speaks ? Lang.T("Attiva: Lucy parla con la sua voce, creata sul PC.", "On: Lucy speaks with her own voice, made on this PC.") :
                Lang.T("Consigliata · 145 MB da Hugging Face. Una voce naturale al posto di quella di Windows, in italiano e in inglese.",
                       "Recommended · 145 MB from Hugging Face. A natural voice instead of the one in Windows, in Italian and English.");
            addVoice.Visibility = speaks ? Visibility.Collapsed : Visibility.Visible;
            status.Text = installed && !ScreenReader.Installed(Voice.Root) ? Lang.T("Installato. Con «Verifica modello» aggiungi la lettura precisa dello schermo · 31 MB.", "Installed. “Check model” adds accurate screen reading · 31 MB.")
                : installed ? Lang.T("Installato. Le stime non eseguono azioni.", "Installed. Estimates cannot run actions.")
                : Lang.T("Da completare · 165 MB da Hugging Face", "Setup needed · 165 MB from Hugging Face");
            verify.Content = installed ? Lang.T("Verifica modello", "Check model") : Lang.T("Completa installazione", "Finish setup");
            // 1.13: the best models for this PC, also in place of a lighter one that Lucy installed before.
            wordsPick = configured ? ModelChoice.Upgrade(Voice.Root, "llm.json", ModelChoice.Words, Hardware.Current) : ModelChoice.Best(ModelChoice.Words, Hardware.Current);
            stepsPick = chooses ? ModelChoice.Upgrade(Voice.Root, NativeDecision.ConfigName, ModelChoice.Steps, Hardware.Current) : ModelChoice.Best(ModelChoice.Steps, Hardware.Current);
            stepsNote.Text = NativeDecision.Configured ? Lang.T("Attivo: sceglie i passi e i comandi da usare.", "On: it chooses the steps and the commands to use.") + Offer(stepsPick) :
                chooses ? Lang.T("Controlla il file models\\steps.json.", "Check models\\steps.json.") :
                Lang.T("Consigliato · " + stepsPick.Download + " da Hugging Face e GitHub. Capisce cosa serve per una richiesta e quale comando usare.",
                       "Recommended · " + stepsPick.Download + " from Hugging Face and GitHub. It works out what a request needs and which command to use.");
            addSteps.Content = stepsPick == null ? "" : (chooses ? Lang.T("Passa a ", "Switch to ") : Lang.T("Scarica ", "Download ")) + stepsPick.Name;
            addSteps.Visibility = stepsPick == null ? Visibility.Collapsed : Visibility.Visible;
            add.Content = wordsPick == null ? "" : (configured ? Lang.T("Passa a ", "Switch to ") : Lang.T("Scarica ", "Download ")) + wordsPick.Name;
            var eye = configured ? Sight.Missing(Voice.Root) : null;
            addSight.Visibility = eye == null ? Visibility.Collapsed : Visibility.Visible;
            note.Text = NativeBrain.Configured ? Lang.T("Modello locale configurato.", "Local model configured.") + (eye == null ? "" : " " + Lang.T("Con altri ", "With another ") + eye.Size / 1000000 +
                    Lang.T(" MB può anche guardare le immagini: punta il mouse e chiedi «cosa vedi?».", " MB it can also look at pictures: point the mouse and ask “what do you see?”.")) + Offer(wordsPick) :
                configured ? Lang.T("Controlla il file models\\llm.json.", "Check models\\llm.json.") :
                Lang.T("Facoltativo · " + wordsPick.Download + " da Hugging Face e GitHub. Serve quando Lucy deve conversare o scrivere un testo.",
                       "Optional · " + wordsPick.Download + " from Hugging Face and GitHub. Used when Lucy has to talk or write a text.");
            add.Visibility = wordsPick == null ? Visibility.Collapsed : Visibility.Visible;
            bool old = ModelStore.EngineOld(Voice.Root, NativeDecision.ConfigName) || ModelStore.EngineOld(Voice.Root, "llm.json");
            bool managed = new LocalModel(Voice.Root, NativeDecision.ConfigName).Load() != null || new LocalModel(Voice.Root).Load() != null;
            bool untuned = old || Engine.Pending(Voice.Root, NativeDecision.ConfigName) || Engine.Pending(Voice.Root, "llm.json");
            engineNote.Text = old ? Lang.T("È pronto un motore più recente (31 MB da GitHub). Lucy prova la scheda grafica e il processore e usa il più veloce. Serve qualche minuto.",
                                           "A newer engine is ready (31 MB from GitHub). Lucy tries the graphics card and the processor and uses the faster one. It takes a few minutes.") :
                untuned ? Lang.T("Lucy prova la scheda grafica e il processore e usa il più veloce. Serve qualche minuto.",
                       "Lucy tries the graphics card and the processor and uses the faster one. It takes a few minutes.") :
                String.Join("\n", new[] { Engine.Explain(Voice.Root, NativeDecision.ConfigName), Engine.Explain(Voice.Root, "llm.json") }.Where(t => t != null));
            addEngine.Content = untuned ? Lang.T("Ottimizza per questo PC", "Tune for this PC") : Lang.T("Prova di nuovo", "Try again");
            copyEngine.Visibility = untuned ? Visibility.Collapsed : Visibility.Visible;
            ((FrameworkElement)engine.Parent).Visibility = managed ? Visibility.Visible : Visibility.Collapsed;
            verify.IsEnabled = add.IsEnabled = addSteps.IsEnabled = addSpeech.IsEnabled = addVoice.IsEnabled = addSight.IsEnabled = addEngine.IsEnabled = active == null;
            cancel.Visibility = bar.Visibility = active == null ? Visibility.Collapsed : Visibility.Visible;
        }

        private async void CopyEngine()
        {
            copyEngine.IsEnabled = false;
            try
            {
                string text = await Task.Run(() => Engine.Report(Voice.Root));
                Clipboard.SetText(text);
                copyEngine.Content = Lang.T("Copiato", "Copied");
            }
            catch (Exception) { copyEngine.Content = Lang.T("Appunti occupati: riprova", "Clipboard busy: try again"); }
            copyEngine.IsEnabled = true;
        }

        private static string Dictation()
        {
            var windows = Voice.Recognizer();
            return windows == null ? null : windows.Culture.Parent.NativeName;
        }

        // A listening process of its own: what is said here is shown and never carried out. Nothing is saved or sent.
        private void Try()
        {
            if (trial != null || active != null || closing) return;
            int peak = 0;
            var said = System.Diagnostics.Stopwatch.StartNew();
            speechNote.Text = Lang.T("Un attimo…", "Just a moment…");
            EarsClient mine = null;
            trial = mine = new EarsClient(line => Dispatcher.BeginInvoke(new Action(() => {
                if (trial != mine || closing) return;
                string[] part = line.Split(' ');
                if (part[0] == "listening") speechNote.Text = Lang.T("Parla ora, per esempio «Apri Excel e crea un foglio nuovo».", "Speak now, for example “Open Excel and create a new sheet”.");
                else if (part[0] == "thinking") { said.Restart(); speechNote.Text = Lang.T("Sto riconoscendo la frase…", "Recognizing your words…"); }
                else if (part[0] == "level" && part.Length > 2) int.TryParse(part[2], out peak);
                else if (part[0] == "text" && part.Length > 2) Tried(Lang.T("Ho capito: «", "I heard: “") + Ears.Decode(part[2]) + Lang.T("», in ", "”, in ") + said.Elapsed.TotalSeconds.ToString("0.0") + " s. " + Volume(peak));
                else if (part[0] == "silence") Tried(Lang.T("Non ho sentito parole. ", "I heard no words. ") + Volume(peak));
                else if (part[0] == "error") Tried(Lang.T("Il microfono non risponde: controlla che sia collegato e che Windows lo permetta alle app desktop.", "The microphone does not answer: check that it is connected and that Windows allows desktop apps to use it."));
                else if (part[0] == "ended") Tried(Lang.T("L’ascolto si è chiuso da solo. Riprova; se succede ancora, scarica di nuovo Parakeet.", "Listening stopped by itself. Try again; if it happens again, download Parakeet again."));
            })));
            tryMicrophone.IsEnabled = false;
            if (!mine.Send("try 1 " + Lang.T("it", "en"))) Tried(Lang.T("L’ascolto non parte. Un antivirus o l’IT potrebbe bloccarlo.", "Listening does not start. An antivirus or IT may be blocking it."));
        }

        internal static string Volume(int peak)
        {
            return peak < 2 ? Lang.T("Dal microfono arriva solo silenzio: forse è spento, o Windows ne usa un altro.", "Only silence comes from the microphone: it may be muted, or Windows is using another one.") :
                peak < 30 ? Lang.T("Il volume del microfono è molto basso: alzalo nelle impostazioni audio di Windows.", "The microphone volume is very low: raise it in the Windows sound settings.") :
                peak >= 990 ? Lang.T("Il volume del microfono è troppo alto e la voce si distorce.", "The microphone volume is too high and the voice is distorted.") :
                Lang.T("Il volume del microfono va bene.", "The microphone volume is fine.");
        }

        private void EndTrial()
        {
            var old = trial;
            trial = null;
            if (old != null) Task.Run(() => old.Dispose());
        }

        private void Tried(string result) { EndTrial(); UpdateState(); speechNote.Text = result; }

        // The last download stopped by itself, not because the user cancelled it.
        internal bool Failed { get; private set; }
        internal bool Busy { get { return active != null; } }

        // done hears whether everything was installed, also when the window was closed meanwhile.
        internal async void Begin(int kind, Action<bool> done = null)
        {
            if (closing || active != null) return;
            bool ready = Failed = false;
            // Whoever asks for a download gets the best model for this PC, also with nothing better to offer.
            var words = wordsPick ?? ModelChoice.Best(ModelChoice.Words, Hardware.Current);
            var steps = stepsPick ?? ModelChoice.Best(ModelChoice.Steps, Hardware.Current);
            string file = kind == Talk ? "llm.json" : kind == Steps ? NativeDecision.ConfigName : null;
            var before = file == null ? null : new LocalModel(Voice.Root, file).Load();
            var target = kind == Talk || kind == See ? note : kind == Steps ? stepsNote : kind == Speech ? speechNote : kind == Speak ? voiceNote : kind == Motor ? engineNote : status;
            bool again = kind == Motor && (string)addEngine.Content == Lang.T("Prova di nuovo", "Try again");
            if (kind == Motor) { Sees(); Chooses(); } // A running model would hold the card during the test.
            var operation = active = new CancellationTokenSource();
            UpdateState();
            bar.Value = 0;
            string message = Lang.T("Verifica dei file…", "Checking files…");
            target.Text = message;
            var progress = new Progress<int>(n => {
                if (active != operation || closing) return;
                bar.Value = n;
                target.Text = (kind == Talk ? words.Name : kind == See ? Lang.T("Vista", "Sight") : kind == Steps ? steps.Name : kind == Speech ? "Parakeet" : kind == Speak ? "Supertonic" : kind == Motor ? Lang.T("Motore", "Engine") : "MiniLM") + "   ·   " + n + "%";
            });
            try
            {
                await Task.Run(() => {
                    Action<int> report = ((IProgress<int>)progress).Report;
                    if (kind == Talk) ModelStore.AddChat(Voice.Root, operation.Token, report, words, before != null);
                    else if (kind == Steps) ModelStore.AddSteps(Voice.Root, operation.Token, report, steps, before != null);
                    else if (kind == Speech) ModelStore.AddSpeech(Voice.Root, operation.Token, report);
                    else if (kind == Speak) ModelStore.AddVoice(Voice.Root, operation.Token, report);
                    else if (kind == Motor) ModelStore.UpdateEngine(Voice.Root, operation.Token, report, again);
                    else if (kind == See) ModelStore.AddSight(Voice.Root, operation.Token, report);
                    else ModelStore.Prepare(Voice.Root, operation.Token, report);
                });
                ready = true;
                if (kind == See || kind == Talk || kind == Motor) Sees();
                if (kind == Steps || kind == Motor) Chooses();
                if (before != null) Discard(before.Gguf, kind == Talk ? ModelChoice.Words : ModelChoice.Steps, file);
                message = kind == Talk ? Lang.T(words.Name + " è pronto. Scrivimi in chat.", words.Name + " is ready. Send me a message.")
                    : kind == Steps ? Lang.T("Modello decisionale pronto. Chiedimi un’attività.", "Decision model ready. Give me a task.")
                    : kind == Speech ? Lang.T("Voce pronta. Premi Ctrl + Alt + V e parla.", "Voice ready. Press Ctrl + Alt + V and speak.")
                    : kind == Speak ? Lang.T("Ora parlo con la mia voce.", "Now I speak with my own voice.")
                    : kind == See ? Lang.T("Ora vedo. Punta il mouse su un’immagine e chiedi «cosa vedi?».", "Now I can see. Point at a picture and ask “what do you see?”.")
                    : kind == Motor ? null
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
                if (!closing) { UpdateState(); if (message != null) target.Text = message; refresh(); }
            }
            if (done != null) done(ready);
        }
    }
}
