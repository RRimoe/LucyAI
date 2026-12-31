using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace LucyAI
{
    // 1.13: graphics card or processor? Names and gigabytes do not tell: some drivers give wrong answers, some small
    // cards are slower than the processor. So Lucy tries, with fixed questions whose answers are known, and writes the
    // winner in the model's own file. The card is used whenever it answers like the processor and is not slower, also
    // for a small gain, because it leaves the processor to the user. A card too small for the model can still help:
    // the weights stay in the PC's memory and it only reads the long texts ("helper").
    // Nothing the user wrote is part of the test.
    internal static class Engine
    {
        internal const double Drift = 0.15; // Largest accepted change of a probability.
        internal const double Close = 0.15; // Nearer than this, one timing says little: both are timed again, in the opposite order.
        private const int StartLimit = 180, AskLimit = 90;

        internal sealed class Reading
        {
            internal double Seconds; // Of the timed questions, after a first one that warms the card up.
            internal string Error; // Null when every answer came back.
            internal List<Dictionary<string, double>> Choices = new List<Dictionary<string, double>>();
            internal bool Right = true; // Text answers held what they had to.
            internal string Layers; // "18/25" on the card, when the engine says so.
        }

        // What the choice depends on: another card, another engine or a projector for images means another test.
        internal static string Signature(string server, IEnumerable<string> cards)
        {
            return Path.GetFileName(Path.GetDirectoryName(server) ?? "") + "|" + String.Join("|", cards);
        }

        private static string Signature(string root, LocalModelConfig config)
        {
            return Signature(config.Server, Hardware.Current.Adapters.Select(a => a.Name)) + (config.Mmproj == null ? "" : "|vision") +
                (!config.Decision && OnCard(root) != null ? "|shared" : "");
        }

        // The decision model, when it was measured to be better on the card.
        internal static LocalModelConfig OnCard(string root)
        {
            var steps = new LocalModel(root, NativeDecision.ConfigName).Load();
            return steps != null && steps.Gpu == true && !steps.Helper && File.Exists(steps.Server) && File.Exists(steps.Gguf) ? steps : null;
        }

        // MB for its weights and buffers.
        internal static int Room(LocalModelConfig model) { return (int)(new FileInfo(model.Gguf).Length / 1048576 * 13 / 10); }

        // Only for a model Lucy installed, when this engine and these cards were never compared.
        internal static bool Pending(string root, string name)
        {
            if (!ModelStore.Managed(root, name)) return false;
            var local = new LocalModel(root, name);
            var config = local.Load();
            if (config == null || !File.Exists(config.Server) || !File.Exists(config.Gguf)) return false;
            return MiniJson.Str(Read(local.ConfigPath), "tuned") != Signature(root, config);
        }

        // The card may be used only if it answers like the processor.
        internal static bool Same(Reading cpu, Reading gpu)
        {
            if (gpu == null || gpu.Error != null || !gpu.Right || cpu == null || cpu.Error != null || cpu.Choices.Count != gpu.Choices.Count) return false;
            for (int i = 0; i < cpu.Choices.Count; i++)
                if (cpu.Choices[i].Any(o => !gpu.Choices[i].ContainsKey(o.Key) || !(Math.Abs(gpu.Choices[i][o.Key] - o.Value) <= Drift))) return false;
            return true;
        }

        internal enum Use { Processor, Card, Helper }

        internal sealed class Outcome
        {
            internal Use Use;
            internal string Why; // ok, slower, wrong, failed, cpu (no answer to compare with), none (no card), driver (a card the engine cannot use).
            internal Reading Cpu, Card, Helper;
            internal bool Fast; // At most half of the processor's time: Lucy may also give the model more to read.
        }

        // ask(use) runs the test once. A clear difference needs one timing each; a close one is timed again as A B B A.
        internal static Outcome Choose(Func<Use, Reading> ask)
        {
            var result = new Outcome { Cpu = ask(Use.Processor), Why = "failed" };
            if (result.Cpu.Error != null) { result.Why = "cpu"; return result; } // Nothing to compare the answers with.
            result.Card = ask(Use.Card);
            // A card that takes the whole model easily needs no second way.
            if (!Same(result.Cpu, result.Card) || result.Card.Seconds > result.Cpu.Seconds * .5) result.Helper = ask(Use.Helper);
            bool card = Same(result.Cpu, result.Card), helper = Same(result.Cpu, result.Helper);
            if (!card && !helper)
            {
                result.Why = result.Card.Error == "timeout" ? "slower" : result.Card.Error != null ? "failed" : "wrong";
                return result;
            }
            var use = card && (!helper || result.Card.Seconds <= result.Helper.Seconds * 1.05) ? Use.Card : Use.Helper;
            var best = use == Use.Card ? result.Card : result.Helper;
            if (Math.Abs(best.Seconds / result.Cpu.Seconds - 1) <= Close)
            {
                var again = ask(use);
                var cpu = ask(Use.Processor);
                if (cpu.Error != null) { result.Why = "cpu"; return result; }
                if (!Same(result.Cpu, again)) { result.Why = again.Error != null ? "failed" : "wrong"; return result; }
                best.Seconds = (best.Seconds + again.Seconds) / 2;
                result.Cpu.Seconds = (result.Cpu.Seconds + cpu.Seconds) / 2;
            }
            result.Why = best.Seconds <= result.Cpu.Seconds ? "ok" : "slower";
            if (result.Why == "ok") result.Use = use;
            result.Fast = result.Why == "ok" && best.Seconds <= result.Cpu.Seconds * .5;
            return result;
        }

        // Compares and saves the choice. Null when there was nothing to compare or the test was interrupted.
        internal static bool? Tune(string root, string name, CancellationToken token)
        {
            var local = new LocalModel(root, name);
            var config = local.Load();
            if (config == null || !File.Exists(config.Server) || !File.Exists(config.Gguf)) return null;
            var cards = Devices(config.Server);
            var result = new Outcome { Why = Hardware.Current.Adapters.Count > 0 ? "driver" : "none" };
            if (cards.Count > 0)
            {
                // The writing model is tried with the decision model already on the card, as in real use.
                using (config.Decision ? null : Resident.Start(OnCard(root), token)) result = Choose(use => Try(config, use, token));
                if (token.IsCancellationRequested) return null;
            }
            bool gpu = result.Use != Use.Processor;
            return Set(local.ConfigPath, "gpu", gpu, "helper", result.Use == Use.Helper, "fast", result.Fast, "why", result.Why, "tried", Tried(result),
                "tuned", Signature(root, config)) ? gpu : (bool?)null;
        }

        private static string Tried(Outcome o)
        {
            return String.Join(", ", new[] { Tell("cpu", o.Cpu), Tell("card", o.Card), Tell("helper", o.Helper) }.Where(t => t != null));
        }

        private static string Tell(string name, Reading r)
        {
            return r == null ? null : FormattableString.Invariant($"{name} {r.Seconds:F1}s") + (r.Error != null ? " " + r.Error : r.Right ? "" : " wrong") + (r.Layers == null ? "" : " layers " + r.Layers);
        }

        // The server died on the card: back to the processor until the engine or the card changes.
        internal static bool Distrust(string path)
        {
            return Set(path, "gpu", false, "helper", false, "fast", false, "why", "crash");
        }

        // The cards the engine itself can drive: "Vulkan0: NVIDIA GeForce MX150 (2048 MiB, 1720 MiB free)".
        internal static List<string> Devices(string server)
        {
            try
            {
                var info = new ProcessStartInfo(server, "--list-devices") { WorkingDirectory = Path.GetDirectoryName(server), UseShellExecute = false,
                    CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var process = Process.Start(info))
                {
                    var text = new StringBuilder();
                    DataReceivedEventHandler keep = (s, e) => { lock (text) text.AppendLine(e.Data); };
                    process.OutputDataReceived += keep;
                    process.ErrorDataReceived += keep;
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    if (!process.WaitForExit(30000)) { try { process.Kill(); } catch (Exception) { } return new List<string>(); }
                    process.WaitForExit(); // Until the last line is read.
                    lock (text) return Listed(text.ToString());
                }
            }
            catch (Exception) { return new List<string>(); }
        }

        internal static List<string> Listed(string text)
        {
            return Regex.Matches(text, @"^\s*(Vulkan\d+: .{1,200}?)\s*$", RegexOptions.Multiline).Cast<Match>().Select(m => PlanRequest.Line(m.Groups[1].Value, 200)).Distinct().ToList();
        }

        // What one model uses, and why, in plain words. Null when Lucy does not manage it or never tried.
        internal static string Explain(string root, string name)
        {
            var map = Read(Path.Combine(root, "models", name));
            if (MiniJson.Str(map, "tuned") == null) return null;
            string who = name == NativeDecision.ConfigName ? Lang.T("Scelta dei passi", "Choosing the steps") : Lang.T("Scrittura e conversazione", "Writing and talking");
            object gpu, helper;
            bool on = map.TryGetValue("gpu", out gpu) && true.Equals(gpu), helps = map.TryGetValue("helper", out helper) && true.Equals(helper);
            string where = !on ? Lang.T("processore", "processor") : helps ? Lang.T("processore, con la scheda grafica che legge i testi lunghi", "processor, with the graphics card reading the long texts") : Lang.T("scheda grafica", "graphics card");
            return who + ": " + where + ". " + Reason(MiniJson.Str(map, "why"));
        }

        private static string Reason(string why)
        {
            switch (why)
            {
                case "ok": return Lang.T("Dà le stesse risposte, non è più lenta e lascia libero il processore.", "It gives the same answers, is not slower and leaves the processor free.");
                case "slower": return Lang.T("Su questo PC la scheda grafica è più lenta.", "On this PC the graphics card is slower.");
                case "wrong": return Lang.T("La scheda grafica dava risposte diverse: di solito dipende dal driver.", "The graphics card gave different answers: usually it is the driver.");
                case "failed": return Lang.T("La prova sulla scheda grafica non è riuscita: forse la memoria non basta.", "The test on the graphics card failed: its memory may not be enough.");
                case "cpu": return Lang.T("La prova si è interrotta prima del confronto: chiudi qualche programma e riprova.", "The test stopped before the comparison: close some programs and try again.");
                case "crash": return Lang.T("Il motore si è chiuso mentre usava la scheda grafica.", "The engine closed while it was using the graphics card.");
                case "driver": return Lang.T("Windows vede una scheda grafica, ma il motore non riesce a usarla. Un driver più recente può bastare.", "Windows sees a graphics card, but the engine cannot use it. A newer driver may be enough.");
                default: return Lang.T("Non c’è una scheda grafica utilizzabile.", "There is no graphics card to use.");
            }
        }

        // For the user to copy and send: hardware, engine and timings. No names, folders or requests.
        internal static string Report(string root)
        {
            var text = new StringBuilder("LucyAI " + Install.Version + ", Windows " + Environment.OSVersion.Version + "\r\n" + Hardware.Current + "\r\n");
            var servers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in new[] { NativeDecision.ConfigName, "llm.json" })
            {
                var config = new LocalModel(root, name).Load();
                if (config == null) continue;
                var map = Read(Path.Combine(root, "models", name));
                if (servers.Add(config.Server))
                    text.Append(Path.GetFileName(Path.GetDirectoryName(config.Server))).Append(": ").Append(String.Join("; ", Devices(config.Server).DefaultIfEmpty("no card"))).Append("\r\n");
                text.Append(Path.GetFileName(config.Gguf)).Append(": ").Append(config.Gpu != true ? "cpu" : config.Helper ? "helper" : "card").Append(", ")
                    .Append(MiniJson.Str(map, "why") ?? "never tried").Append(", ").Append(MiniJson.Str(map, "tried") ?? "").Append("\r\n");
            }
            return text.ToString();
        }

        internal static Map Read(string path)
        {
            try { return new FileInfo(path).Length > Settings.MaxBytes ? null : MiniJson.Parse(File.ReadAllText(path)) as Map; }
            catch (Exception) { return null; }
        }

        // Changes some fields of a model's file and keeps the others.
        internal static bool Set(string path, params object[] pairs)
        {
            var map = Read(path);
            if (map == null) return false;
            for (int i = 0; i < pairs.Length; i += 2) map[(string)pairs[i]] = pairs[i + 1];
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                File.WriteAllText(temp, MiniJson.Write(map), new UTF8Encoding(false));
                File.Replace(temp, path, null);
                return true;
            }
            catch (Exception) { return false; }
            finally { try { File.Delete(temp); } catch (Exception) { } }
        }

        // --- the test itself ------------------------------------------------------------------------

        // Same arguments as in real use: some drivers fail only with certain batch sizes.
        internal static Reading Try(LocalModelConfig model, Use use, CancellationToken token)
        {
            var reading = new Reading();
            var config = model.Copy();
            config.Gpu = use != Use.Processor;
            config.Helper = use == Use.Helper;
            config.Port = FreePort();
            IntPtr job = IntPtr.Zero;
            Process process = null;
            try
            {
                var info = LocalModel.Launch(config);
                info.Arguments += " -lv 4"; // Also says how many layers went to the card.
                info.RedirectStandardOutput = info.RedirectStandardError = true;
                process = new Process { StartInfo = info };
                DataReceivedEventHandler hear = (s, e) => {
                    var layers = e.Data == null || use == Use.Processor ? null : Regex.Match(e.Data, @"offloaded (\d+/\d+) layers");
                    if (layers != null && layers.Success) reading.Layers = layers.Groups[1].Value;
                };
                process.OutputDataReceived += hear;
                process.ErrorDataReceived += hear;
                process.Start();
                job = LocalModel.Tie(process);
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                var url = new Uri("http://127.0.0.1:" + config.Port + (config.Decision ? "/v1/systemone" : "/v1/chat/completions"));
                Ready(process, config.Port, token);
                if (config.Decision)
                {
                    var server = new NativeBrain.Server { Url = url, Model = config.Model ?? "decision" };
                    var watch = new Stopwatch();
                    for (int i = 0; i < 4; i++)
                    {
                        var options = Options(i);
                        if (i == 1) watch.Start();
                        using (var limit = Limit(token))
                        {
                            string error;
                            var answer = NativeDecision.Ask(server, Room(i), "Which control carries out the goal?", options, limit.Token, out error);
                            if (answer == null) { reading.Error = error; return reading; }
                            reading.Choices.Add(answer);
                        }
                    }
                    reading.Seconds = watch.Elapsed.TotalSeconds;
                }
                else
                {
                    Write(url, config.Model, "Reply with the word ok.", 4, token);
                    var watch = Stopwatch.StartNew();
                    string colour = Write(url, config.Model, Rooms() + "\nWhat colour is room 27? Reply with the colour only.", 8, token);
                    string count = Write(url, config.Model, "Write the numbers from 1 to 30 in digits, separated by a comma and a space. Nothing else.", 130, token);
                    reading.Seconds = watch.Elapsed.TotalSeconds;
                    reading.Right = Holds(colour, count);
                }
            }
            catch (Exception e) { reading.Error = e is TimeoutException ? "timeout" : e.GetType().Name; }
            finally
            {
                if (process != null)
                {
                    try { if (!process.HasExited) { process.Kill(); process.WaitForExit(5000); } } catch (Exception) { }
                    process.Dispose();
                }
                LocalModel.Release(ref job);
            }
            return reading;
        }

        // A server that only keeps its place in memory.
        private sealed class Resident : IDisposable
        {
            private Process process;
            private IntPtr job;

            internal static Resident Start(LocalModelConfig model, CancellationToken token)
            {
                if (model == null) return null;
                var config = model.Copy();
                config.Port = FreePort();
                var resident = new Resident();
                try
                {
                    resident.process = Process.Start(LocalModel.Launch(config));
                    resident.job = LocalModel.Tie(resident.process);
                    Ready(resident.process, config.Port, token);
                }
                catch (Exception) { } // Without it the test is only less strict.
                return resident;
            }

            public void Dispose()
            {
                if (process != null)
                {
                    try { if (!process.HasExited) { process.Kill(); process.WaitForExit(5000); } } catch (Exception) { }
                    process.Dispose();
                }
                LocalModel.Release(ref job);
            }
        }

        internal static bool Holds(string colour, string count)
        {
            return colour.IndexOf("purple", StringComparison.OrdinalIgnoreCase) >= 0 && count.Replace(" ", "").Contains("8,9,10,11,12,13,14,15,16,17,18,19,20");
        }

        private static readonly string[] Colours = { "red", "blue", "green", "white", "yellow", "black", "orange", "brown" };
        internal static string Rooms()
        {
            return String.Join("\n", Enumerable.Range(1, 60).Select(i => "Room " + i + ": the walls are " + (i == 27 ? "purple" : Colours[i * 5 % 8]) + "."));
        }

        private static readonly string[] Goals = { "save the file", "print the page", "make the text bold", "insert a table" };
        private static readonly string[] Controls = { "Save", "Print", "Bold", "Table", "Open", "Close", "Undo", "Redo", "Cut", "Copy", "Paste", "Find", "Replace", "Zoom in", "Zoom out",
            "Header", "Footer", "Italic", "Underline", "Align left", "Align right", "Picture", "Chart", "Link", "Comment", "Spelling", "Language", "Margins", "Columns", "Help" };
        internal static string Room(int i)
        {
            return "Application: Editor\nGoal: " + Goals[i] + "\nControls in the window:\n" + String.Join("\n", Controls.Select(c => "button " + c));
        }
        internal static Dictionary<string, string> Options(int i)
        {
            return Controls.ToDictionary(c => c.Replace(' ', '_').ToLowerInvariant(), c => "button " + c);
        }

        private static CancellationTokenSource Limit(CancellationToken token)
        {
            var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(TimeSpan.FromSeconds(AskLimit));
            return limit;
        }

        private static string Write(Uri url, string model, string text, int tokens, CancellationToken token)
        {
            var body = MiniJson.Map("model", model ?? "local", "stream", false, "temperature", 0, "max_tokens", tokens, "cache_prompt", false,
                "chat_template_kwargs", MiniJson.Map("enable_thinking", false), "messages", new object[] { NativePlan.Message("user", text) });
            using (var limit = Limit(token))
            {
                Map answer;
                try { answer = NativeBrain.Post(url, Encoding.UTF8.GetBytes(MiniJson.Write(body)), limit.Token); }
                catch (Exception) when (limit.IsCancellationRequested) { throw new TimeoutException(); }
                var choices = PlanRequest.List(answer, "choices");
                string content = choices.Count == 0 ? null : MiniJson.Str(MiniJson.Obj(choices[0] as Map, "message"), "content");
                if (content == null) throw new InvalidDataException();
                return content;
            }
        }

        private static void Ready(Process process, int port, CancellationToken token)
        {
            var watch = Stopwatch.StartNew();
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (process.HasExited) throw new InvalidOperationException();
                if (watch.Elapsed.TotalSeconds > StartLimit) throw new TimeoutException();
                try
                {
                    var request = WebRequest.CreateHttp("http://127.0.0.1:" + port + "/health");
                    request.Proxy = null;
                    request.Timeout = 5000;
                    using (request.GetResponse()) return;
                }
                catch (WebException) { token.WaitHandle.WaitOne(200); }
            }
        }

        internal static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            try { listener.Start(); return ((IPEndPoint)listener.LocalEndpoint).Port; }
            finally { listener.Stop(); }
        }
    }
}
