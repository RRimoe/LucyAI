using System;
using System.Linq;
using System.Speech.Recognition;
using System.Threading;
using System.Threading.Tasks;

namespace LucyAI
{
    internal sealed partial class Voice
    {
        private SpeechRecognitionEngine recognizer;
        private CancellationTokenSource inference;

        private static RecognizerInfo Recognizer()
        {
            try
            {
                string language = Lang.T("it", "en");
                return SpeechRecognitionEngine.InstalledRecognizers()
                    .FirstOrDefault(r => r.Culture.TwoLetterISOLanguageName == language);
            }
            catch (Exception) { return null; }
        }

        internal bool Ready { get { return Recognizer() != null; } }
        internal bool Planner { get { return NativeDecision.Configured || NativeBrain.Configured; } }
        internal Func<bool> StartWords; // Starts the language model (desktop thread) when a step needs its words.

        private void CancelNative()
        {
            var old = recognizer;
            recognizer = null;
            if (old != null)
            {
                try { old.RecognizeAsyncCancel(); } catch (InvalidOperationException) { }
                old.Dispose();
            }
            if (inference != null)
            {
                inference.Cancel();
                inference.Dispose();
                inference = null;
            }
        }

        private long BeginNative(int seconds)
        {
            Stop();
            Active = true;
            watchdog.Interval = TimeSpan.FromSeconds(seconds);
            watchdog.Start();
            return ticket;
        }

        private void CompleteNative(long id, string message)
        {
            if (disposed || !Active || id != ticket) return;
            Stop();
            receive(message);
        }

        internal void Listen()
        {
            long id = BeginNative(20);
            try
            {
                recognizer = new SpeechRecognitionEngine(Recognizer());
                recognizer.LoadGrammar(new DictationGrammar());
                recognizer.InitialSilenceTimeout = TimeSpan.FromSeconds(8);
                recognizer.SetInputToDefaultAudioDevice();
                recognizer.RecognizeCompleted += (sender, e) => {
                    string result = e.Error != null ? "error microphone" :
                        e.Cancelled || e.Result == null || !(e.Result.Confidence >= 0.75f) ? "silence" :
                        "text " + NativeBrain.Encode(e.Result.Text);
                    ui.BeginInvoke(new Action(() => CompleteNative(id, result)));
                };
                recognizer.RecognizeAsync(RecognizeMode.Single);
                receive("listening");
            }
            catch (Exception) { CompleteNative(id, "error microphone"); }
        }

        // The first wait covers reading the request; the model then says how long the reply may take.
        internal void Think(string request)
        {
            long id = BeginNative(ThinkSeconds);
            inference = new CancellationTokenSource();
            var token = inference.Token;
            Action<int> eta = seconds => ui.BeginInvoke(new Action(() => {
                if (disposed || !Active || id != ticket) return;
                watchdog.Interval = TimeSpan.FromSeconds(Watchdog(seconds));
                receive("brain eta " + seconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }));
            Func<NativeBrain.Server> words = () => {
                var server = NativeBrain.Load();
                if (server != null && StartWords != null) ui.Invoke(new Action(() => { if (!token.IsCancellationRequested) StartWords(); }));
                return server;
            };
            Task.Run(() => NativeDecision.Plan(request, NativeDecision.Load(), words, token, eta)).ContinueWith(task =>
                ui.BeginInvoke(new Action(() => CompleteNative(id, task.Status == TaskStatus.RanToCompletion ?
                    task.Result : "plan-none invalid"))), TaskScheduler.Default);
        }

        internal static Task<string> ComposeAsync(string request)
        {
            return Task.Run(() => NativeBrain.Compose(request, NativeBrain.Load(), CancellationToken.None));
        }

        internal static void Warm(string lang)
        {
            Task.Run(() => NativeDecision.Configured ? NativeDecision.Warm(NativeDecision.Load(), CancellationToken.None) :
                NativeBrain.Warm(lang == "en", NativeBrain.Load(), CancellationToken.None));
        }

        // Native preview uses Windows OCR and a text-only local model. No external providers.
        internal void Read(string png, string lang) { receive("ocr-none"); }
        internal void See(string png, string lang, string question) { receive("seen-none"); }
        internal void Probe(string url, string model, string key) { receive("probe-none invalid"); }
    }
}
