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

        internal static RecognizerInfo Recognizer()
        {
            try
            {
                string language = Lang.T("it", "en");
                return SpeechRecognitionEngine.InstalledRecognizers()
                    .FirstOrDefault(r => r.Culture.TwoLetterISOLanguageName == language);
            }
            catch (Exception) { return null; }
        }

        private EarsClient ears;
        private long request; // The ticket the listening process is working for, 0 when none.
        internal Action<string> Woken; // «Ehi Lucy», with the request said in the same breath or "".

        internal event Action MicrophoneChanged;
        private bool microphone;
        internal bool Hearing { get { return request != 0 || recognizer != null; } } // A request is being recorded.
        internal bool MicrophoneOn { get { return microphone || recognizer != null; } }
        internal string Dictation { get; private set; } // The language of the Windows dictation, when it listened in place of Lucy's own ears.
        private void ShowMicrophone() { if (MicrophoneChanged != null) MicrophoneChanged(); }

        internal bool Ready { get { return Ears.Installed(Root) || Recognizer() != null; } }
        internal bool Wake
        {
            get { return ears != null && ears.Wake; }
            set { if ((value || ears != null) && !disposed) Listener.Wake = value; }
        }

        private EarsClient Listener
        {
            get { return ears ?? (ears = new EarsClient(line => ui.BeginInvoke(new Action(() => Heard(line))))); }
        }

        // One line from the listening process. Replies to a request that was cancelled meanwhile are ignored.
        private void Heard(string line)
        {
            if (disposed) return;
            string[] part = line.Split(' ');
            if (part[0] == "wake")
            {
                if (Wake && Woken != null) Woken(part.Length > 1 ? Ears.Decode(part[1]) : "");
                return;
            }
            long id = request;
            if (part[0] == "mic" || part[0] == "ended") { microphone = part[0] == "mic" && part[1] == "1"; ShowMicrophone(); }
            if (part[0] == "ended") { if (id != 0) CompleteNative(id, "error microphone"); return; }
            if (part.Length < 2 || id == 0 || part[1] != id.ToString(System.Globalization.CultureInfo.InvariantCulture) || !Active || id != ticket) return;
            if (part[0] == "listening") { ShowMicrophone(); receive("listening"); }
            else if (part[0] == "thinking")
            {
                // The first time the model is loaded from disk: on a slow PC it takes a while.
                watchdog.Stop();
                watchdog.Interval = TimeSpan.FromSeconds(60);
                watchdog.Start();
                receive("thinking");
            }
            else if (part[0] == "text" && part.Length > 2) CompleteNative(id, "text " + part[2]);
            else if (part[0] == "silence") CompleteNative(id, "silence");
            else if (part[0] == "error") CompleteNative(id, "error microphone");
        }
        internal bool Planner { get { return NativeDecision.Configured || NativeBrain.Configured; } }
        internal Func<bool> StartWords; // Starts the language model (desktop thread) when a step needs its words.

        private void CancelNative()
        {
            if (request != 0) { request = 0; ears.Send("stop"); ShowMicrophone(); }
            var old = recognizer;
            recognizer = null;
            if (old != null)
            {
                try { old.RecognizeAsyncCancel(); } catch (InvalidOperationException) { }
                old.Dispose();
                ShowMicrophone();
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

        // follow: right after «Ehi Lucy», when the user may already be saying the request.
        internal void Listen(bool follow = false)
        {
            Dictation = null;
            if (Ears.Installed(Root))
            {
                long mine = BeginNative(90); // Longer than the listening process's own limits.
                request = mine;
                WarmVoice();
                if (Listener.Send((follow ? "follow " : "listen ") + mine.ToString(System.Globalization.CultureInfo.InvariantCulture) + Lang.T(" it", " en"))) return;
                request = 0;
                if (Recognizer() == null) { CompleteNative(mine, "error microphone"); return; }
            }
            long id = BeginNative(20);
            try
            {
                var windows = Recognizer();
                recognizer = new SpeechRecognitionEngine(windows);
                Dictation = windows.Culture.Parent.NativeName;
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
                ShowMicrophone();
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
        internal void See(string png, string lang, string question)
        {
            long id = BeginNative(Sight.Seconds + 5);
            inference = new CancellationTokenSource();
            var token = inference.Token;
            Task.Run(() => Sight.See(png, question, lang == "en", NativeBrain.Load(), token)).ContinueWith(task =>
                ui.BeginInvoke(new Action(() => CompleteNative(id, task.Status == TaskStatus.RanToCompletion ? task.Result : "seen-none"))), TaskScheduler.Default);
        }
        internal void Probe(string url, string model, string key) { receive("probe-none invalid"); }
    }
}
