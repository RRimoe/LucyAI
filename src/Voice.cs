using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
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
        internal static string Command(string text)
        {
            string s = Regex.Replace(text.ToLowerInvariant(), @"[^a-zàèéìòù0-9]+", " ").Trim();
            s = Regex.Replace(s, @"^(?:ehi |ciao |hey |hello |hi )?(?:lucy|luci|lusi) ", "");
            switch (s)
            {
                case "what s this": case "what is this": case "what button is this":
                case "what am i pointing at": case "what am i pointing to":
                case "what s under the cursor": case "what number is this":
                case "inspect": case "read this": case "what key is this":
                case "che cos è": case "che cosa è": case "cos è": case "cos è questo":
                case "che cosa sto indicando": case "cosa sto indicando": case "cosa sto puntando":
                case "che tasto è": case "che pulsante è": case "cosa c è qui":
                case "ispeziona": case "leggi": case "che numero è": return "inspect";
                case "where am i": case "what app is this": case "which app am i in":
                case "what app am i in": case "what app am i using":
                case "dove sono": case "che app è": case "che programma è":
                case "che applicazione è": return "app";
                case "pause": case "pause lucy": case "pausa": case "vai in pausa": return "pause";
                case "quiet": case "stop talking": case "stop": case "ferma": case "basta": case "silenzio": return "stop";
                case "hello": case "hi": case "hello lucy": case "hi lucy": case "can you hear me":
                case "ciao": case "ciao lucy": case "ciao luci": case "ciao lusi":
                case "lucy": case "luci": case "mi senti": return "hello";
                case "help": case "what can you do": case "aiuto": case "cosa sai fare": case "cosa puoi fare": return "help";
                default: return "unknown";
            }
        }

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
        internal bool Ready { get { return File.Exists(Python) && File.Exists(Path.Combine(Root, "models", "ready")); } }
        internal bool Active { get; private set; }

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
                        result.StartsWith("error"))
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
