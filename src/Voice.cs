using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Threading;

namespace LucyAI
{
    internal static class Lang
    {
        internal static volatile bool English =
            System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "it";
        internal static string T(string it, string en) { return English ? en : it; }
        internal static string Primary { get { return T("if_sara", "af_heart"); } }
    }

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
    internal sealed class Voice : IDisposable
    {
        internal static readonly string Root = Directory.GetParent(
            AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar)).FullName;
        private static readonly string Python = Path.Combine(Root, @".voice\Scripts\python.exe");
        private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
        private readonly DispatcherTimer watchdog = new DispatcherTimer();
        private readonly Action<string> receive;
        private Process engine;
        private dynamic sapi;
        private long ticket;
        private bool disposed;
        internal string Speaker = Lang.Primary;
        internal bool Duplex;
        internal bool Ready { get { return File.Exists(Python) && File.Exists(Path.Combine(Root, "models", "ready")); } }
        internal bool Active { get; private set; }
        // Optional Level-1 planner: when the user created models\llm.json for a local server, or (1.0) turned on
        // an external brain (Program keeps ExternalBrain in step with %APPDATA%\LucyAI\brain.json).
        internal bool Planner { get { return Ready && (ExternalBrain || File.Exists(Path.Combine(Root, "models", "llm.json"))); } }
        internal bool ExternalBrain;
        // brain.py may take up to 80 s with an external brain (its timeout, then the local fallback).
        internal const int ThinkSeconds = 45, ExternalThinkSeconds = 90;

        internal Voice(Action<string> handler)
        {
            receive = handler;
            watchdog.Interval = TimeSpan.FromSeconds(45);
            watchdog.Tick += delegate {
                Stop();
                CloseProcess(ref engine);
                receive("error timeout");
            };
        }

        private static void CloseProcess(ref Process process)
        {
            if (process == null) return;
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            process.Dispose();
            process = null;
        }

        internal void ResetLanguage()
        {
            sapi = null;
        }

        private void StartEngine()
        {
            if (engine != null && !engine.HasExited) return;
            CloseProcess(ref engine);
            var info = new ProcessStartInfo(Python, @"-I -u voice\worker.py") {
                WorkingDirectory = Root, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true
            };
            engine = new Process { StartInfo = info };
            engine.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e) {
                ui.BeginInvoke(new Action(delegate {
                    if (disposed || sender != engine || !Active) return;
                    string prefix = ticket + " ";
                    if (e.Data != null && !e.Data.StartsWith(prefix, StringComparison.Ordinal)) return;
                    string result = e.Data == null ? "error process" : e.Data.Substring(prefix.Length);
                    if (result == "done" || result == "silence" || result.StartsWith("text ") ||
                        result.StartsWith("error") || result == "plan-none" || result.StartsWith("plan ") ||
                        result == "ocr-none" || result.StartsWith("ocr ") || result == "seen-none" || result.StartsWith("seen ") ||
                        result == "probe ok" || result.StartsWith("probe-none"))
                    {
                        Active = false;
                        watchdog.Stop();
                    }
                    receive(result);
                }));
            };
            engine.Start();
            engine.BeginOutputReadLine();
        }

        internal void Stop()
        {
            ticket++;
            Active = false;
            watchdog.Stop();
            try { if (engine != null && !engine.HasExited) engine.StandardInput.WriteLine("stop"); }
            catch (Exception) { CloseProcess(ref engine); }
            try { if (sapi != null) sapi.Speak("", 3); }
            catch (Exception) { sapi = null; }
        }

        internal void Listen() { Send("listen"); }

        // Replies with "plan <base64 json>" or "plan-none"; the worker never acts on the PC.
        internal void Think(string request)
        {
            Send("think " + Convert.ToBase64String(Encoding.UTF8.GetBytes(request)), ExternalBrain ? ExternalThinkSeconds : ThinkSeconds);
        }

        // 1.0: the external brain dialog's Test. Replies "probe ok" or "probe-none <code>". The key travels only over the worker's stdin pipe and is never echoed.
        internal void Probe(string url, string model, string key)
        {
            string json = "{\"url\":" + Json.Quote(url ?? "") + ",\"model\":" + Json.Quote(model ?? "") +
                (String.IsNullOrEmpty(key) ? "" : ",\"key\":" + Json.Quote(key)) + "}";
            Send("probe " + Convert.ToBase64String(Encoding.UTF8.GetBytes(json)));
        }

        // OCR fallback (voice\ocr.py): replies "ocr <base64 json {"lines":[...]}>" or "ocr-none".
        // The worker deletes the capture as soon as it has read it; Program deletes it too.
        internal void Read(string png, string lang)
        {
            Send("read " + Capture64(png, lang, null));
        }

        // Optional vision (voice\brain.py describe): replies "seen <base64 json {"say":...}>" or "seen-none".
        internal void See(string png, string lang, string question)
        {
            Send("see " + Capture64(png, lang, question), ExternalBrain ? ExternalThinkSeconds : ThinkSeconds);
        }

        // Background writing (voice\brain.py compose): request is the JSON {"kind":"email"|"table"|"text",...}.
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

        internal static System.Threading.Tasks.Task<string> ComposeAsync(string request)
        {
            return System.Threading.Tasks.Task.Run(delegate {
                if (!File.Exists(Python) || !File.Exists(Path.Combine(Root, "models", "llm.json")))
                    return "compose-none no-model";
                var info = new ProcessStartInfo(Python, @"-I -u voice\worker.py --compose") {
                    WorkingDirectory = Root, UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardInput = true, RedirectStandardOutput = true
                };
                Process process = null;
                try
                {
                    process = Process.Start(info);
                    process.StandardInput.WriteLine("1 compose " + Convert.ToBase64String(Encoding.UTF8.GetBytes(request ?? "")));
                    process.StandardInput.Close();
                    var line = process.StandardOutput.ReadLineAsync();
                    // The worker's own budget is 150 s; this is the last resort.
                    if (!line.Wait(TimeSpan.FromSeconds(170))) return "compose-none timeout";
                    string result = line.Result;
                    return result != null && (result.StartsWith("1 composed ", StringComparison.Ordinal) ||
                        result.StartsWith("1 compose-none ", StringComparison.Ordinal)) ?
                        result.Substring(2) : "compose-none invalid";
                }
                catch (Exception) { return "compose-none no-model"; }
                finally { CloseProcess(ref process); }
            });
        }

        private static string Capture64(string png, string lang, string question)
        {
            string json = "{\"png\":" + Json.Quote(png) + ",\"lang\":" + Json.Quote(lang == "en" ? "en" : "it") +
                (question == null ? "" : ",\"question\":" + Json.Quote(question)) + "}";
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
        }

        private void Send(string command, int seconds = ThinkSeconds)
        {
            Stop();
            try
            {
                StartEngine();
                Active = true;
                watchdog.Interval = TimeSpan.FromSeconds(seconds);
                watchdog.Start();
                engine.StandardInput.WriteLine(ticket + " " + command);
            }
            catch (Exception) { CloseProcess(ref engine); Stop(); receive("error process"); }
        }

        internal void Speak(string sentence, bool conversation)
        {
            if (Speaker == "mute") return;
            if (Ready)
            {
                string mode = conversation && Duplex ? "duplex" : "speak";
                Send(mode + " " + Speaker + " " + Convert.ToBase64String(Encoding.UTF8.GetBytes(sentence)));
                return;
            }
            // Optional local Windows voice. SVSFIsNotXML keeps UI labels plain text.
            try
            {
                if (sapi == null)
                {
                    dynamic voice = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpVoice"));
                    dynamic voices = voice.GetVoices(Lang.T("Language=410", "Language=409"), "");
                    if (Lang.English && voices.Count == 0) voices = voice.GetVoices("Language=809", "");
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
            disposed = true;
            Stop();
            CloseProcess(ref engine);
        }
    }
}
