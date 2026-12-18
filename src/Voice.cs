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
        internal static string Secondary { get { return T("im_nicola", "am_michael"); } }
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
        private Process engine, panel;
        private dynamic sapi;
        private long ticket;
        private bool disposed;
        internal string Speaker = Lang.Primary;
        internal bool Duplex;
        internal string Mode = "guide";
        internal bool Ready { get { return File.Exists(Python) && File.Exists(Path.Combine(Root, "models", "ready")); } }
        internal bool Active { get; private set; }
        // Optional Level-1 planner: only when the user created models\llm.json for a local server.
        internal bool Planner { get { return Ready && File.Exists(Path.Combine(Root, "models", "llm.json")); } }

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
            CloseProcess(ref panel);
        }

        internal void OpenPanel(Action<string> action)
        {
            if (panel != null && !panel.HasExited) return;
            CloseProcess(ref panel);
            var info = new ProcessStartInfo(Path.Combine(Root, @"bin\lucy-panel.exe")) {
                WorkingDirectory = Root, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true
            };
            info.EnvironmentVariables["LUCY_LANG"] = Lang.T("it", "en");
            info.EnvironmentVariables["LUCY_VOICE"] = Speaker;
            info.EnvironmentVariables["LUCY_DUPLEX"] = Duplex ? "1" : "0";
            info.EnvironmentVariables["LUCY_MODE"] = Mode;
            panel = new Process { StartInfo = info };
            panel.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e) {
                if (e.Data == null || !e.Data.StartsWith("lucy:", StringComparison.Ordinal)) return;
                ui.BeginInvoke(new Action(delegate {
                    if (!disposed && sender == panel) action(e.Data.Substring(5));
                }));
            };
            try { panel.Start(); panel.BeginOutputReadLine(); }
            catch (Exception) { CloseProcess(ref panel); receive("panel-error"); }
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
                        result == "ocr-none" || result.StartsWith("ocr ") || result == "seen-none" || result.StartsWith("seen "))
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
            Send("think " + Convert.ToBase64String(Encoding.UTF8.GetBytes(request)));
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
            Send("see " + Capture64(png, lang, question));
        }

        private static string Capture64(string png, string lang, string question)
        {
            string json = "{\"png\":" + Json.Quote(png) + ",\"lang\":" + Json.Quote(lang == "en" ? "en" : "it") +
                (question == null ? "" : ",\"question\":" + Json.Quote(question)) + "}";
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
        }

        private void Send(string command)
        {
            Stop();
            try
            {
                StartEngine();
                Active = true;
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
            CloseProcess(ref panel);
        }
    }
}
