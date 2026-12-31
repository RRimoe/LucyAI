using System;
using System.IO;
using System.Windows.Threading;

namespace LucyAI
{
    internal static class SpeechText
    {
        // Kept for callers and tests that only need the intent kind.
        internal static string Command(string text) { return Intent.Parse(text).Kind; }

        internal static string Describe(Target target)
        {
            if (target == null || String.IsNullOrWhiteSpace(target.Role))
                return Lang.T("Non riconosco questo controllo.", "I can’t identify this control.");
            string label = Target.Clean(target.Label);
            if (label.Length == 1 && label[0] >= '0' && label[0] <= '9')
                label = Lang.English ?
                    new[] { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine" }[label[0] - '0'] :
                    new[] { "zero", "uno", "due", "tre", "quattro", "cinque", "sei",
                                "sette", "otto", "nove" }[label[0] - '0'];
            if (label.Length > 70) label = label.Substring(0, 70);
            return target.Role + (label.Length == 0 ? "" : " " + label) + ".";
        }
    }

    // Only the dispatcher can issue commands. A cancelled worker's late output is ignored.
    internal sealed partial class Voice : IDisposable
    {
        internal static readonly string Root = Directory.GetParent(
            AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar)).FullName;
        private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
        private readonly DispatcherTimer watchdog = new DispatcherTimer();
        private readonly Action<string> receive;
        private dynamic sapi;
        private long ticket;
        private bool disposed;
        internal string Speaker = Lang.Primary;
        internal bool Duplex;
        internal bool Active { get; private set; }
        internal bool ExternalBrain;
        // the model may take up to 80 s with an external brain (its timeout, then the local fallback).
        // 1.0.1: these are only the first wait: the model reports its own budget ("brain eta"), and the
        // watchdog is then set to that plus EtaMargin, so it never fires before the model gives up.
        internal const int ThinkSeconds = 45, ExternalThinkSeconds = 90, EtaMargin = 10, MaxEta = 600;

        // %LOCALAPPDATA%\LucyAI\brain.log, written by the model: sizes, timings and outcomes only.
        internal static string ModelLog
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"LucyAI\brain.log"); }
        }

        // Seconds of a "brain eta <seconds>" line, or 0 for any other line.
        internal static int Eta(string line)
        {
            int seconds;
            if (line == null || !line.StartsWith("brain eta ", StringComparison.Ordinal) ||
                !Int32.TryParse(line.Substring(10), System.Globalization.NumberStyles.None,
                                System.Globalization.CultureInfo.InvariantCulture, out seconds)) return 0;
            return Math.Min(MaxEta, seconds);
        }

        // The watchdog for a plan the model says may take eta seconds: never shorter than that.
        internal static int Watchdog(int eta) { return Math.Max(ThinkSeconds, eta + EtaMargin); }

        internal Voice(Action<string> handler)
        {
            receive = handler;
            watchdog.Interval = TimeSpan.FromSeconds(45);
            watchdog.Tick += delegate {
                Stop();
                receive("error timeout");
            };
        }

        internal void ResetLanguage()
        {
            sapi = null;
        }

        internal void Stop()
        {
            ticket++;
            Active = false;
            watchdog.Stop();
            CancelNative();
            try { if (sapi != null) sapi.Speak("", 3); }
            catch (Exception) { sapi = null; }
            if (talker != null) talker.Stop();
        }

        // Background writing (the model compose): request is the JSON {"kind":"email"|"table"|"text",...}.
        // Runs in its own short-lived worker, so it never stops listening or speaking. done gets exactly once
        // "composed <base64 json>" or "compose-none <no-model|invalid|timeout|refused>", on the caller's
        // SynchronizationContext when it has one (the UI thread), otherwise on a pool thread.
        internal static void Compose(string request, Action<string> done)
        {
            var context = System.Threading.SynchronizationContext.Current;
            ComposeAsync(request).ContinueWith(task => {
                string reply = task.Status == System.Threading.Tasks.TaskStatus.RanToCompletion ?
                    task.Result : "compose-none invalid";
                if (context == null) done(reply); else context.Post(delegate { done(reply); }, null);
            }, System.Threading.Tasks.TaskScheduler.Default);
        }

        // 1.13: Lucy's own voice when it is installed, otherwise the one of Windows.
        internal const int Timbre = 1; // Which of the women's voices of Supertonic.
        private SpeakingClient talker;
        private string saying = "";

        private SpeakingClient Talker
        {
            get
            {
                return talker ?? (talker = new SpeakingClient(() => ui.BeginInvoke(new Action(() => {
                    if (disposed || saying.Length == 0) return;
                    string lost = saying;
                    saying = "";
                    SpeakWindows(lost); // Better another voice than silence.
                }))));
            }
        }

        internal void Speak(string sentence, bool conversation)
        {
            if (Speaker == "mute") return;
            if (Speaking.Installed(Root) && Talker.Say(sentence, Lang.English, Timbre)) { saying = sentence; return; }
            SpeakWindows(sentence);
        }

        // She starts to answer sooner if the voice is loaded while the user is still talking.
        private void WarmVoice() { if (Speaker != "mute" && Speaking.Installed(Root)) Talker.Warm(); }

        private void SpeakWindows(string sentence)
        {
            // Optional local Windows voice. SVSFIsNotXML keeps UI labels plain text.
            try
            {
                if (sapi == null)
                {
                    dynamic voice = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpVoice"));
                    // Lucy is a woman: the first English voice of Windows is a man's.
                    dynamic voices = voice.GetVoices(Lang.T("Language=410;Gender=Female", "Language=409;Gender=Female"), "");
                    if (Lang.English && voices.Count == 0) voices = voice.GetVoices("Language=809;Gender=Female", "");
                    if (voices.Count == 0) { receive("no-voice"); return; }
                    voice.Voice = voices.Item(0);
                    sapi = voice;
                }
                sapi.Speak(sentence, 1 | 2 | 16);
            }
            catch (Exception) { sapi = null; receive("no-voice"); }
        }

        public void Dispose()
        {
            Stop();
            disposed = true;
            if (ears != null) ears.Dispose();
            if (talker != null) talker.Dispose();
        }
    }
}
