using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace LucyAI
{
    // 1.13: graphics card or processor? Names and gigabytes do not tell: some drivers give wrong answers, some
    // integrated graphics are slower than the processor. So Lucy tries both once, with fixed questions whose answers
    // are known, and writes the winner in the model's own file ("gpu": true or false). The card is used only if it
    // answers like the processor and is clearly faster. Nothing the user wrote is part of the test.
    internal static class Engine
    {
        internal const double Gain = 0.8; // The card must need at most 80% of the processor's time.
        internal const double Drift = 0.15; // Largest accepted change of a probability.
        private const int StartLimit = 180, AskLimit = 90;

        internal sealed class Reading
        {
            internal double Seconds; // Of the timed questions, after a first one that warms the card up.
            internal string Error; // Null when every answer came back.
            internal List<Dictionary<string, double>> Choices = new List<Dictionary<string, double>>();
            internal bool Right = true; // Text answers held what they had to.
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
            return steps != null && steps.Gpu == true && File.Exists(steps.Server) && File.Exists(steps.Gguf) ? steps : null;
        }

        // MB for its weights and buffers.
        internal static int Room(LocalModelConfig model) { return (int)(new FileInfo(model.Gguf).Length / 1048576 * 13 / 10); }

        // Only for a model Lucy installed, when this engine and these cards were never compared.
        internal static bool Pending(string root, string name)
        {
            var local = new LocalModel(root, name);
            var config = local.Load();
            if (config == null || !File.Exists(config.Server) || !File.Exists(config.Gguf)) return false;
            return MiniJson.Str(Read(local.ConfigPath), "tuned") != Signature(root, config);
        }

        // The card wins only when it is right and faster; any doubt leaves the processor.
        internal static bool Prefer(Reading cpu, Reading gpu)
        {
            if (gpu == null || gpu.Error != null || !gpu.Right) return false;
            if (cpu == null || cpu.Error != null) return false; // Nothing to compare the answers with.
            if (cpu.Choices.Count != gpu.Choices.Count) return false;
            for (int i = 0; i < cpu.Choices.Count; i++)
                if (cpu.Choices[i].Any(o => !gpu.Choices[i].ContainsKey(o.Key) || !(Math.Abs(gpu.Choices[i][o.Key] - o.Value) <= Drift))) return false;
            return gpu.Seconds <= cpu.Seconds * Gain;
        }

        // Compares and saves the choice. Null when there was nothing to compare or the test was interrupted.
        internal static bool? Tune(string root, string name, CancellationToken token, Action<string> log = null)
        {
            var local = new LocalModel(root, name);
            var config = local.Load();
            if (config == null || !File.Exists(config.Server) || !File.Exists(config.Gguf)) return null;
            bool gpu = false;
            if (Hardware.Current.Adapters.Count > 0 && File.Exists(Path.Combine(Path.GetDirectoryName(config.Server), "ggml-vulkan.dll")))
            {
                // The writing model is tried with the decision model already on the card, as in real use: with little
                // memory left only some layers fit there, and that may be slower than the processor alone.
                Reading cpu, card;
                using (config.Decision ? null : Resident.Start(OnCard(root), token))
                {
                    cpu = Try(config, false, token);
                    card = cpu.Error == null ? Try(config, true, token) : null;
                }
                if (token.IsCancellationRequested) return null;
                gpu = Prefer(cpu, card);
                if (log != null) log(FormattableString.Invariant($"processor {cpu.Seconds:F1}s {cpu.Error}, card {(card == null ? 0 : card.Seconds):F1}s {(card == null ? "" : card.Error)}, right {card != null && card.Right}: {(gpu ? "card" : "processor")}"));
            }
            return Save(local.ConfigPath, gpu, Signature(root, config)) ? gpu : (bool?)null;
        }

        // The server died on the card: back to the processor until the engine or the card changes.
        internal static bool Distrust(string path)
        {
            var map = Read(path);
            return map != null && Save(path, false, MiniJson.Str(map, "tuned"));
        }

        internal static Map Read(string path)
        {
            try { return new FileInfo(path).Length > Settings.MaxBytes ? null : MiniJson.Parse(File.ReadAllText(path)) as Map; }
            catch (Exception) { return null; }
        }

        internal static bool Save(string path, bool gpu, string signature)
        {
            return signature == null ? Set(path, "gpu", gpu) : Set(path, "gpu", gpu, "tuned", signature);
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
        internal static Reading Try(LocalModelConfig model, bool gpu, CancellationToken token)
        {
            var reading = new Reading();
            var config = model.Copy();
            config.Gpu = gpu;
            config.Port = FreePort();
            IntPtr job = IntPtr.Zero;
            Process process = null;
            try
            {
                process = Process.Start(LocalModel.Launch(config));
                job = LocalModel.Tie(process);
                var url = new Uri("http://127.0.0.1:" + config.Port + (config.Decision ? "/v1/systemone" : "/v1/chat/completions"));
                Ready(process, config.Port, token);
                if (config.Decision)
                {
                    var server = new NativeBrain.Server { Url = url, Model = "decision" };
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
            catch (Exception e) { reading.Error = e.GetType().Name; }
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
                var choices = PlanRequest.List(NativeBrain.Post(url, Encoding.UTF8.GetBytes(MiniJson.Write(body)), limit.Token), "choices");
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
