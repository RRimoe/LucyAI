using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace LucyAI
{
    // 1.11: local speech recognition and «Ehi Lucy». They run in a second LucyAI.exe (--ears): its memory goes back to the
    // PC when it closes, and a fault there cannot take Lucy down. The two talk only through the process's own pipes.
    // Requests:  wake 1|0 · listen <n> it|en · follow <n> it|en · try <n> it|en · stop        Replies:  listening|thinking|silence|error <n> · text <n> <base64> · wake <base64> · mic 1|0 · level <n> <peak per mille>, only for try
    internal static class Ears
    {
        internal const string Option = "--ears";
        private static readonly int IdleSeconds = Hardware.Current.RamGb >= 15 ? 1800 : Hardware.Current.RamGb >= 11 ? 600 : 180; // How long the model waits in memory for another request.

        // The libraries of this version. Lucy writes their structures by hand: with those of another version she must not start.
        internal static bool Library(string root)
        {
            var speech = new FileInfo(Path.Combine(root, "bin", "sherpa-onnx-c-api.dll"));
            var runtime = new FileInfo(Path.Combine(root, "bin", "onnxruntime.dll"));
            return Environment.Is64BitProcess && speech.Exists && speech.Length == ModelStore.SherpaSize && runtime.Exists && runtime.Length == ModelStore.RuntimeSize;
        }

        internal static bool Small(string root)
        {
            return Library(root) &&
                SherpaEars.SmallFiles.All(f => File.Exists(Path.Combine(root, "models", SherpaEars.Folder, f)));
        }

        internal static bool Installed(string root)
        {
            return Small(root) && (Current(root) || SherpaEars.Complete(Path.Combine(root, "models"), SherpaEars.OldSpeech, SherpaEars.OldSpeechFiles));
        }

        // Installed with the model of this version, not the one downloaded by 1.11.
        internal static bool Current(string root) { return SherpaEars.Complete(Path.Combine(root, "models"), SherpaEars.Speech, SherpaEars.SpeechFiles); }

        // The listening process. Ends when Lucy closes its input, also if she crashes.
        internal static int Run(string root)
        {
            var queue = new BlockingCollection<object>();
            var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            string id = "0";
            bool trying = false;
            float peak = 0;
            Directory.SetCurrentDirectory(Path.Combine(root, "models"));
            using (var ears = new SherpaEars())
            {
                var session = new EarsSession(ears, (what, text) => {
                    if (trying && (what == "text" || what == "silence")) output.WriteLine("level " + id + " " + (int)(peak * 1000));
                    output.WriteLine(what == "wake" ? "wake " + Encode(text) : what == "text" ? "text " + id + " " + Encode(text) : what + " " + id);
                });
                new Thread(() => {
                    using (var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)))
                        for (string line; (line = input.ReadLine()) != null;) queue.Add(line);
                    queue.Add("quit");
                }) { IsBackground = true }.Start();
                Microphone microphone = null;
                var used = Stopwatch.StartNew();
                var retry = Stopwatch.StartNew();
                // Lucy shows on her icon whether the microphone is really on.
                Action close = () => { if (microphone == null) return; microphone.Dispose(); microphone = null; output.WriteLine("mic 0"); };
                Func<bool> open = () => {
                    if (microphone != null) return true;
                    try { microphone = new Microphone(queue.Add); }
                    catch (InvalidOperationException) { return false; }
                    output.WriteLine("mic 1");
                    return true;
                };
                try
                {
                    while (true)
                    {
                        object item;
                        queue.TryTake(out item, 1000);
                        var line = item as string;
                        if (line == "quit") return 0;
                        if (line != null)
                        {
                            string[] part = line.Split(' ');
                            if (part[0] == "wake") { session.SetWake(part[1] == "1"); retry.Restart(); }
                            else if (part[0] == "stop") session.Stop();
                            else
                            {
                                id = part[1];
                                Lang.English = part.Length > 2 && part[2] == "en"; // The user may have chosen another language than Windows.
                                used.Restart();
                                if (microphone != null && microphone.Dead) close();
                                if (!open()) { output.WriteLine("error " + id); continue; }
                                trying = part[0] == "try";
                                peak = 0;
                                session.Listen(part[0] != "follow");
                            }
                        }
                        else if (item != null && microphone != null)
                        {
                            if (trying) peak = Math.Max(peak, ((float[])item).Max(s => Math.Abs(s)));
                            session.Feed((float[])item);
                            if (session.Listening) used.Restart();
                        }
                        if (!session.Needed)
                        {
                            close();
                            if (used.Elapsed.TotalSeconds > IdleSeconds) return 0;
                            continue;
                        }
                        if (microphone != null && microphone.Dead)
                        {
                            close();
                            if (session.Listening) { session.Stop(); output.WriteLine("error " + id); }
                        }
                        // «Ehi Lucy» waits for a microphone to come back, without complaining.
                        if (microphone == null && (line != null || retry.Elapsed.TotalSeconds > 10))
                        {
                            retry.Restart();
                            open();
                        }
                        if (!session.Listening && used.Elapsed.TotalSeconds > IdleSeconds) { ears.Rest(); used.Restart(); }
                    }
                }
                finally { close(); }
            }
        }

        internal static string Encode(string text) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(text)); }
        internal static string Decode(string text)
        {
            try { return Encoding.UTF8.GetString(Convert.FromBase64String(text)); }
            catch (FormatException) { return ""; }
        }
    }

    // Lucy's side. reply runs on a background thread.
    internal sealed class EarsClient : IDisposable
    {
        private readonly object sync = new object();
        private readonly Action<string> reply;
        private Process process;
        private bool wake;
        private int failures;

        internal EarsClient(Action<string> reply) { this.reply = reply; }

        internal bool Wake
        {
            get { return wake; }
            set
            {
                lock (sync)
                {
                    if (wake == value) return;
                    wake = value;
                    failures = 0;
                    if (process != null) Write("wake " + (value ? "1" : "0"));
                    else if (value) Start();
                }
            }
        }

        internal bool Send(string line)
        {
            lock (sync)
            {
                if (process == null && (line == "stop" || !Start())) return false;
                return Write(line);
            }
        }

        private bool Write(string line)
        {
            try { process.StandardInput.WriteLine(line); process.StandardInput.Flush(); return true; }
            catch (Exception) { return false; } // Its Exited event cleans up.
        }

        private bool Start()
        {
            if (!Ears.Installed(Voice.Root)) return false;
            Process started = null;
            try
            {
                started = new Process { EnableRaisingEvents = true, StartInfo = new ProcessStartInfo(Path.Combine(Voice.Root, "bin", "LucyAI.exe"), Ears.Option) {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true } };
                started.OutputDataReceived += (sender, e) => { if (e.Data != null) reply(e.Data); };
                started.Exited += delegate { Ended(started); };
                started.Start();
                started.BeginOutputReadLine();
                process = started;
                if (wake) Write("wake 1");
                return true;
            }
            catch (Exception) { if (started != null) started.Dispose(); return false; }
        }

        private void Ended(Process old)
        {
            bool again;
            lock (sync)
            {
                if (process != old) return;
                bool failed = true;
                try { failed = old.ExitCode != 0; } catch (Exception) { }
                process = null;
                old.Dispose();
                again = wake && (!failed || ++failures < 3); // A broken installation must not restart for ever.
                if (failed && !again) wake = false;
            }
            reply("ended");
            if (!again) return;
            Thread.Sleep(2000);
            lock (sync) if (wake && process == null) Start();
        }

        public void Dispose()
        {
            lock (sync)
            {
                wake = false;
                var old = process;
                process = null;
                if (old == null) return;
                try { old.StandardInput.Close(); if (!old.WaitForExit(1500)) old.Kill(); } catch (Exception) { }
                old.Dispose();
            }
        }
    }
}
