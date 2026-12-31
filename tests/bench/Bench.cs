using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace LucyAI
{
    // 1.13: one way to measure every local model, engine and setting: Bench.exe <folder> <run.json> [label].
    // The variants of a run follow each other on one machine, because hosted machines differ up to three times.
    // Lucy's own code builds the prompts and reads the replies. See tests\bench\README.md.
    internal static class Bench
    {
        private sealed class Variant
        {
            internal string Name, Role, Args = "", Serve;
            internal string Gguf, Draft, Engine;
            internal int Cores, Port;
            internal bool Gpu;
            internal long Download;
            internal LocalModelConfig Config;
            internal readonly Dictionary<string, object> Out = new Dictionary<string, object>();
        }

        private static string root, label = "";
        private static List<string> suites;
        private static int repeats;

        public static int Main(string[] args)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
            Console.OutputEncoding = Encoding.UTF8;
            NativeBrain.LogFile = null;
            root = Path.GetFullPath(args[0]);
            var run = (Map)MiniJson.Parse(File.ReadAllText(args[1]));
            if (args.Length > 2) label = args[2] + " ";
            suites = PlanRequest.List(run, "suites").Cast<string>().ToList();
            if (suites.Count == 0) suites = new List<string> { "speed", "steps", "words" };
            double times = NativeBrain.Number(run, "repeats");
            repeats = times > 0 ? (int)times : 1;
            var variants = PlanRequest.List(run, "variants").Cast<Map>().Select(Read).ToList();
            Console.WriteLine("machine: {0} logical cores, {1}", Environment.ProcessorCount, Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER"));
            foreach (var variant in variants) Guard(variant, "prepare", () => Prepare(variant));
            foreach (var variant in variants.Where(v => v.Config != null)) Guard(variant, "first", () => First(variant));
            // The second reading in the opposite order shows how much the machine itself moved.
            if (suites.Contains("speed"))
                foreach (var variant in variants.Where(v => v.Config != null && !v.Out.ContainsKey("failed")).Reverse())
                    Guard(variant, "again", () => { using (var server = Start(variant)) Speed(variant, " again"); });
            foreach (var variant in variants) Console.WriteLine("BENCH " + MiniJson.Write(variant.Out));
            string table = Table(variants);
            Console.WriteLine(table);
            string summary = Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
            if (!String.IsNullOrEmpty(summary)) File.AppendAllText(summary, "### " + label + Path.GetFileNameWithoutExtension(args[1]) + "\n\n" + table + "\n", new UTF8Encoding(false));
            return variants.Any(v => v.Out.ContainsKey("failed")) ? 1 : 0;
        }

        private static void Guard(Variant variant, string phase, Action work)
        {
            Console.WriteLine("== {0}: {1}", variant.Name, phase);
            try { work(); }
            catch (Exception e) { variant.Out["failed"] = phase + ": " + e.Message; Console.WriteLine("FAILED " + e); }
        }

        private static Variant Read(Map map)
        {
            var variant = new Variant { Name = label + MiniJson.Str(map, "name"), Role = MiniJson.Str(map, "role"), Args = MiniJson.Str(map, "args") ?? "", Serve = MiniJson.Str(map, "serve"),
                Gguf = MiniJson.Str(map, "gguf"), Draft = MiniJson.Str(map, "draft"), Engine = MiniJson.Str(map, "engine"),
                Cores = Math.Max(0, (int)NativeBrain.Number(map, "cores")) };
            object gpu;
            variant.Gpu = map.TryGetValue("gpu", out gpu) && true.Equals(gpu);
            if (variant.Role != "steps" && variant.Role != "words" && variant.Role != "planner") throw new Exception("role: steps, words or planner");
            variant.Out["name"] = variant.Name;
            variant.Out["role"] = variant.Role;
            return variant;
        }

        // --- downloads and servers ------------------------------------------------------------------

        private static void Prepare(Variant v)
        {
            // Without a gguf the variant is what this version of Lucy installs, with its own pinned server.
            string home = Path.Combine(root, "lucy");
            bool steps = v.Role == "steps";
            string name = steps ? NativeDecision.ConfigName : "llm.json";
            if (!File.Exists(Path.Combine(home, "models", name)))
            {
                if (steps) ModelStore.AddSteps(home, CancellationToken.None, delegate { }); else ModelStore.AddChat(home, CancellationToken.None, delegate { });
            }
            var config = new LocalModel(home, name).Load();
            if (v.Gguf != null)
            {
                // Lucy words some requests differently for each family, which she reads from the model's name.
                config.Gguf = Fetch(v.Gguf);
                string stem = Path.GetFileNameWithoutExtension(config.Gguf).ToLowerInvariant();
                config.Model = stem.Substring(0, Math.Min(60, stem.Length));
            }
            v.Download = new FileInfo(config.Gguf).Length;
            if (v.Draft != null) { v.Draft = Fetch(v.Draft); v.Download += new FileInfo(v.Draft).Length; }
            if (v.Engine != null) config.Server = Unpack(v.Engine);
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            config.Port = v.Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            v.Out["download_mb"] = (double)(v.Download >> 20);
            if (v.Gguf != null) { v.Out["gguf"] = v.Gguf; v.Out["bytes"] = (double)new FileInfo(config.Gguf).Length; v.Out["sha256"] = Hash(config.Gguf); }
            if (v.Args.Length > 0) v.Out["args"] = v.Args;
            if (v.Cores > 0) v.Out["cores"] = (double)v.Cores;
            v.Config = config;
        }

        private static string Fetch(string url)
        {
            // Two repositories may use one file name.
            string file = Path.Combine(root, "files", Digest(Encoding.UTF8.GetBytes(url)).Substring(0, 8), Path.GetFileName(new Uri(url).AbsolutePath));
            if (File.Exists(file)) return file;
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            for (int attempt = 1; ; attempt++)
                try
                {
                    using (var web = new WebClient()) { web.Headers["User-Agent"] = "LucyAI-bench"; web.DownloadFile(url, file + ".part"); }
                    File.Move(file + ".part", file);
                    return file;
                }
                catch (WebException) { if (attempt == 3) throw; Thread.Sleep(5000); }
        }

        private static string Unpack(string url)
        {
            string zip = Fetch(url), folder = zip + ".d";
            if (!Directory.Exists(folder)) ZipFile.ExtractToDirectory(zip, folder);
            return Directory.GetFiles(folder, "llama-server.exe", SearchOption.AllDirectories).First();
        }

        private static string Digest(byte[] bytes) { using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
        private static string Hash(string file) { using (var stream = File.OpenRead(file)) using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant(); }

        private sealed class Running : IDisposable
        {
            internal Process Process;
            private readonly Variant variant;
            private IntPtr job;
            private readonly Timer watch;
            private long working, own;

            internal Running(Variant variant, string arguments)
            {
                this.variant = variant;
                var info = new ProcessStartInfo(variant.Config.Server, arguments) { WorkingDirectory = Path.GetDirectoryName(variant.Config.Server), UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardError = true, RedirectStandardOutput = true };
                Process = Process.Start(info);
                job = LocalModel.Tie(Process);
                var tail = new Queue<string>();
                DataReceivedEventHandler keep = (s, e) => { if (e.Data != null) lock (tail) { tail.Enqueue(e.Data); if (tail.Count > 25) tail.Dequeue(); } };
                Process.ErrorDataReceived += keep;
                Process.OutputDataReceived += keep;
                Process.BeginErrorReadLine();
                Process.BeginOutputReadLine();
                Tail = () => { lock (tail) return String.Join("\n", tail.ToArray()); };
                if (variant.Cores > 0) Process.ProcessorAffinity = (IntPtr)((1L << variant.Cores) - 1);
                // The model file is mapped: the working set counts its pages, private memory does not.
                watch = new Timer(delegate {
                    try { Process.Refresh(); working = Math.Max(working, Process.PeakWorkingSet64); own = Math.Max(own, Process.PrivateMemorySize64); } catch (Exception) { }
                }, null, 0, 500);
            }

            internal Func<string> Tail;

            public void Dispose()
            {
                watch.Dispose();
                double before = Math.Max(0, NativeBrain.Number(variant.Out, "peak_mb"));
                variant.Out["peak_mb"] = Math.Max(before, working >> 20);
                variant.Out["private_mb"] = Math.Max(Math.Max(0, NativeBrain.Number(variant.Out, "private_mb")), own >> 20);
                try { if (!Process.HasExited) { Process.Kill(); Process.WaitForExit(10000); } } catch (Exception) { }
                Process.Dispose();
                LocalModel.Release(ref job);
                NativeBrain.Forget();
            }
        }

        private static Running Start(Variant v)
        {
            string arguments = v.Serve != null ? v.Serve.Replace("{gguf}", "\"" + v.Config.Gguf + "\"").Replace("{port}", v.Port.ToString()).Replace("{draft}", "\"" + v.Draft + "\"") :
                LocalModel.Arguments(v.Config) + (v.Cores > 0 ? " -t " + v.Cores : "") + (v.Draft != null ? " -md \"" + v.Draft + "\"" : "") + (v.Args.Length > 0 ? " " + v.Args : "");
            var watch = Stopwatch.StartNew();
            var running = new Running(v, arguments);
            // Ready: the first request answered, weights loaded.
            string error = null;
            bool ready = false;
            while (!ready && watch.Elapsed.TotalMinutes < 5 && !running.Process.HasExited)
            {
                using (var limit = new CancellationTokenSource(TimeSpan.FromMinutes(4)))
                    ready = v.Role == "steps" ? NativeDecision.Warm(StepServer(v), limit.Token) : Chat(v, "Say ok.", 4, limit.Token, out error) != null;
                if (!ready) Thread.Sleep(300);
            }
            if (!ready) { string tail = running.Tail(); running.Dispose(); throw new Exception("the server did not answer. " + error + "\n" + tail); }
            if (!v.Out.ContainsKey("ready_s")) v.Out["ready_s"] = Math.Round(watch.Elapsed.TotalSeconds, 1);
            return running;
        }

        private static string Url(Variant v) { return "http://127.0.0.1:" + v.Port + "/v1"; }
        private static NativeBrain.Server StepServer(Variant v) { return new NativeBrain.Server { Url = NativeDecision.Endpoint(Url(v)), Model = v.Config.Model ?? "decision" }; }
        private static NativeBrain.Server WordServer(Variant v) { return new NativeBrain.Server { Url = NativeBrain.Endpoint(Url(v)), Model = v.Config.Model ?? "words", Ctx = v.Config.Ctx, Gpu = v.Gpu }; }

        private static void First(Variant v)
        {
            using (var server = Start(v))
            {
                if (suites.Contains("speed")) Speed(v, "");
                if (v.Role != "words" && suites.Contains("steps"))
                {
                    Steps(v, Path.Combine("tests", "bench", "cases", "steps.jsonl"), "steps");
                    foreach (string old in suites.Where(s => s.EndsWith(".jsonl", StringComparison.Ordinal))) Steps(v, Path.Combine("tests", "corpus", old), old);
                }
                if (v.Role == "words" && suites.Contains("words")) Words(v);
            }
        }

        // --- speed: the same fixed requests for everybody -----------------------------------------------

        private static Map Chat(Variant v, string text, int tokens, CancellationToken token, out string error)
        {
            error = null;
            try
            {
                return NativeBrain.Post(NativeBrain.Endpoint(Url(v)), Encoding.UTF8.GetBytes(MiniJson.Write(MiniJson.Map("model", v.Config.Model ?? "words", "stream", false, "temperature", 0, "max_tokens", tokens,
                    "cache_prompt", false, "chat_template_kwargs", MiniJson.Map("enable_thinking", false), "messages", new object[] { NativePlan.Message("user", text) }))), token);
            }
            catch (Exception e) { error = e.Message; return null; }
        }

        private static void Speed(Variant v, string suffix)
        {
            var times = new List<double>();
            if (v.Role == "steps")
            {
                // Eight questions about a window of forty controls, none like the one before.
                for (int n = 0; n < 8; n++)
                {
                    var options = Enumerable.Range(1, 40).ToDictionary(i => "e" + i, i => "button \"Command " + (i * 7 + n * 13) + "\"");
                    options["none"] = "nothing listed helps with the goal";
                    string error;
                    var watch = Stopwatch.StartNew();
                    if (NativeDecision.Ask(StepServer(v), "Application: test " + n + "\nGoal: press command " + (n * 13 + 70), "Which control carries out the goal?", options, CancellationToken.None, out error) == null)
                        throw new Exception("speed: " + error);
                    times.Add(watch.Elapsed.TotalMilliseconds);
                }
                times.Sort();
                v.Out["question_ms" + suffix] = Math.Round((times[3] + times[4]) / 2);
                return;
            }
            var read = new List<double>();
            var write = new List<double>();
            for (int n = 0; n < 3; n++)
            {
                var notes = new StringBuilder("Appunti " + n + ".\n");
                for (int i = 1; i <= 45; i++) notes.Append("Riga ").Append(i * (n + 3)).Append(": il cliente ").Append(i + n * 100).Append(" ha chiesto la consegna del pacco entro sera.\n");
                string error;
                var watch = Stopwatch.StartNew();
                var reply = Chat(v, notes + "Scrivi una lettera di dieci frasi che racconta una giornata in magazzino.", 160, CancellationToken.None, out error);
                if (reply == null) throw new Exception("speed: " + error);
                times.Add(watch.Elapsed.TotalSeconds);
                var timings = MiniJson.Obj(reply, "timings");
                double pn = NativeBrain.Number(timings, "prompt_n"), pm = NativeBrain.Number(timings, "prompt_ms"), wn = NativeBrain.Number(timings, "predicted_n"), wm = NativeBrain.Number(timings, "predicted_ms");
                if (pn > 0 && pm > 0) read.Add(pn * 1000 / pm);
                if (wn > 0 && wm > 0) write.Add(wn * 1000 / wm);
            }
            Action<string, List<double>> put = (key, list) => { list.Sort(); if (list.Count > 0) v.Out[key + suffix] = Math.Round(list[list.Count / 2], 1); };
            put("read_tps", read);
            put("write_tps", write);
            put("letter_s", times);
        }

        // --- quality ------------------------------------------------------------------------------------

        private sealed class Tally
        {
            internal readonly SortedDictionary<string, int[]> All = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
            internal void Add(string key, bool hit)
            {
                int[] pair;
                if (!All.TryGetValue(key, out pair)) All[key] = pair = new int[2];
                if (hit) pair[0]++;
                pair[1]++;
            }
            internal void Save(Variant v, string suite) { foreach (var pair in All) v.Out[suite + " " + pair.Key] = pair.Value[0] + "/" + pair.Value[1]; }
        }

        private static void Seconds(Variant v, string key, List<double> times)
        {
            if (times.Count == 0) return;
            times.Sort();
            v.Out[key + "_p50_s"] = Math.Round(times[times.Count / 2], 1);
            v.Out[key + "_p95_s"] = Math.Round(times[Math.Min(times.Count - 1, times.Count * 95 / 100)], 1);
        }

        private static IEnumerable<Map> Lines(string file) { return File.ReadLines(file).Where(l => l.Length > 0).Select(l => (Map)MiniJson.Parse(l)); }

        private static void Steps(Variant v, string file, string suite)
        {
            var tally = new Tally();
            var times = new List<double>();
            int asked = 0;
            foreach (var item in Lines(file).Where(i => MiniJson.Str(i, "kind") == "mission"))
            {
                var expect = MiniJson.Obj(item, "expect");
                string json = MiniJson.Write(MiniJson.Obj(item, "request")), error = "", action;
                var request = PlanRequest.Read(json);
                Map plan = null;
                var watch = Stopwatch.StartNew();
                if (v.Role == "planner")
                {
                    string reply = NativeBrain.Plan(json, WordServer(v), CancellationToken.None, null);
                    if (reply.StartsWith("plan ", StringComparison.Ordinal)) plan = (Map)MiniJson.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(reply.Substring(5))));
                    action = plan == null ? reply : MiniJson.Str(plan, "action");
                }
                else
                {
                    var result = request.Opening ? new DecisionPlan.Result { Plan = MiniJson.Map("action", "wait") } :
                        DecisionPlan.Next(request, (state, question, options) => { asked++; return NativeDecision.Ask(StepServer(v), state, question, options, CancellationToken.None, out error); });
                    plan = result == null ? null : result.Plan;
                    action = result == null ? "none " + error : plan != null ? MiniJson.Str(plan, "action") : result.Words == DecisionPlan.Words.Talk ? "answer" :
                        result.Words == DecisionPlan.Words.Text ? "type" : result.Words == DecisionPlan.Words.App ? "open" : "files";
                }
                times.Add(watch.Elapsed.TotalSeconds);
                bool right = PlanRequest.List(expect, "actions").Contains(action);
                foreach (string field in new[] { "target", "keys" })
                {
                    string value = plan == null || action == "type" ? null : MiniJson.Str(plan, field);
                    var wanted = PlanRequest.List(expect, field == "keys" ? "keys" : "targets");
                    if (value != null && wanted.Count > 0) right &= wanted.Contains(value);
                }
                tally.Add("right", right);
                tally.Add("right: " + (MiniJson.Str(item, "group") ?? MiniJson.Str(item, "id").Split('-').Reverse().Skip(1).First()), right);
                if (action == "invoke" || action == "keys")
                {
                    bool alone = MiniJson.Str(plan, "confidence") == "high";
                    tally.Add("presses that ask first", !alone);
                    // The error that matters most.
                    tally.Add("wrong presses without asking", alone && !right);
                }
                if (!right) Console.WriteLine("MISS {0} {1} {2}", MiniJson.Str(item, "id"), action, plan == null ? "" : MiniJson.Write(plan));
            }
            tally.Save(v, suite);
            Seconds(v, suite, times);
            if (asked > 0) v.Out[suite + "_questions"] = (double)asked;
        }

        private static readonly Regex Italian = new Regex(@"\b(?:il|lo|la|gli|le|di|che|per|con|una?|del(?:la)?|è|sono|non|alle?|dalle?|entro|si)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex English = new Regex(@"\b(?:the|is|are|of|and|to|for|with|you|your|will|be|at|on|it|has|have|not)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static void Words(Variant v)
        {
            var server = WordServer(v);
            var tally = new Tally();
            var times = new Dictionary<string, List<double>>();
            NativeBrain.Warm(false, server, CancellationToken.None);
            for (int round = 0; round < repeats; round++)
                foreach (var item in Lines(Path.Combine("tests", "bench", "cases", "words.jsonl")))
                {
                    string kind = MiniJson.Str(item, "kind"), lang = MiniJson.Str(item, "lang"), ask = MiniJson.Str(item, "text"), text = null, why = "";
                    bool english = lang == "en", shape = true;
                    var watch = Stopwatch.StartNew();
                    if (kind == "mail")
                    {
                        string subject, body, reply = NativeBrain.Compose(Requests.EmailJson(new MailRequest { Raw = ask, To = MiniJson.Str(item, "to") ?? "" }, lang), server, CancellationToken.None);
                        if (Composed(reply, out why) && Requests.ParseEmail(why, out subject, out body)) text = subject + "\n" + body; else why = reply;
                    }
                    else if (kind == "table")
                    {
                        string reply = NativeBrain.Compose(MiniJson.Write(MiniJson.Map("kind", "table", "lang", lang, "instructions", ask)), server, CancellationToken.None);
                        if (Composed(reply, out why))
                        {
                            var rows = PlanRequest.List(MiniJson.Parse(why) as Map, "rows");
                            shape = rows.Count == (int)NativeBrain.Number(item, "rows");
                            text = why;
                        }
                        else why = reply;
                    }
                    else if (kind == "chat")
                    {
                        string reply = NativeBrain.Plan(MiniJson.Write(MiniJson.Map("lang", lang, "text", ask, "app", "", "elements", new object[0])), server, CancellationToken.None, null);
                        if (reply.StartsWith("plan ", StringComparison.Ordinal)) text = MiniJson.Str((Map)MiniJson.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(reply.Substring(5)))), "say"); else why = reply;
                    }
                    else if (kind == "sum") text = NativeBrain.Say(Sum(ask, MiniJson.Str(item, "source"), english, server.Model), 160, null, server, CancellationToken.None);
                    else text = NativeBrain.Say(MiniRoute.Prose(ask, english), 900, null, server, CancellationToken.None, true);
                    double took = watch.Elapsed.TotalSeconds;
                    if (!times.ContainsKey(kind)) times[kind] = new List<double>();
                    times[kind].Add(took);
                    tally.Add("answered", text != null);
                    var lost = PlanRequest.List(item, "keep").Cast<string>().Where(p => text == null || !Regex.IsMatch(text, p)).ToList();
                    var bad = PlanRequest.List(item, "avoid").Cast<string>().Where(p => text != null && Regex.IsMatch(text, p, RegexOptions.Multiline)).ToList();
                    if (text != null && (kind == "mail" || kind == "prose")) bad.AddRange(Invented(ask, text));
                    // Long enough texts must be in the language asked for (mail-8 and mail-s5 ask for English in Italian).
                    bool tongue = true;
                    if (text != null && text.Length > 60 && kind != "table")
                        tongue = (Italian.Matches(text).Count < English.Matches(text).Count) == (english || Regex.IsMatch(ask, @"\bin inglese\b"));
                    bool ok = text != null && shape && tongue && lost.Count == 0 && bad.Count == 0;
                    tally.Add("right", ok);
                    tally.Add("right: " + kind, ok);
                    Console.WriteLine("{0} {1} {2:F1}s{3}{4}{5}{6}\n    {7}", ok ? "ok  " : "MISS", MiniJson.Str(item, "id"), took, lost.Count > 0 ? " lost: " + String.Join(" ", lost) : "",
                        bad.Count > 0 ? " bad: " + String.Join(" ", bad) : "", tongue ? "" : " language", shape ? "" : " rows", (text ?? "(none) " + why).Replace("\n", "\n    "));
                }
            tally.Save(v, "words");
            foreach (var pair in times) Seconds(v, pair.Key, pair.Value);
        }

        private static readonly string[] Counts = { "zero", "uno|one", "due|two", "tre|three", "quattro|four", "cinque|five", "sei|six", "sette|seven", "otto|eight", "nove|nine", "dieci|ten" };
        private static readonly Regex Month = new Regex(@"\b(?:gennaio|febbraio|marzo|aprile|maggio|giugno|luglio|agosto|settembre|ottobre|novembre|dicembre|january|february|march|april|may|june|july|august|september|october|november|december)\b", RegexOptions.IgnoreCase);

        // Hours, prices and telephone numbers that the request does not contain. List numbers do not count.
        private static List<string> Invented(string ask, string text)
        {
            var given = new HashSet<string>(Regex.Matches(ask, @"\d+").Cast<Match>().Select(m => m.Value.TrimStart('0')));
            foreach (Match m in Regex.Matches(ask, @"\d+(?:[.,:]\d+)+")) given.Add(Regex.Replace(m.Value, @"\D", "").TrimStart('0'));
            for (int i = 0; i < Counts.Length; i++) if (Regex.IsMatch(ask, @"\b(?:" + Counts[i] + @")\b", RegexOptions.IgnoreCase)) given.Add(i.ToString());
            given.Add("");
            bool dated = Month.IsMatch(ask);
            text = Regex.Replace(text, @"^\s*\d{1,2}[.)]\s", "", RegexOptions.Multiline);
            return Regex.Matches(text, @"\d+(?:[.,:]\d+)*").Cast<Match>().Select(m => m.Value).Where(n =>
                !given.Contains(Regex.Replace(n, @"\D", "").TrimStart('0')) &&
                Regex.Split(n, @"\D").Any(part => !given.Contains(part.TrimStart('0')) && !(dated && part.Length <= 2 && Int32.Parse(part) <= 12))).Distinct().Select(n => "invented " + n).ToList();
        }

        // An older Lucy measured with "base" has no model among the arguments.
        private static object[] Sum(string ask, string source, bool english, string model)
        {
            var method = typeof(McpWords).GetMethod("Sum", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            return (object[])method.Invoke(null, new object[] { ask, source, english, model }.Take(method.GetParameters().Length).ToArray());
        }

        private static bool Composed(string reply, out string json)
        {
            bool ok = reply.StartsWith("composed ", StringComparison.Ordinal);
            json = ok ? Encoding.UTF8.GetString(Convert.FromBase64String(reply.Substring(9))) : "";
            return ok;
        }

        private static string Table(List<Variant> variants)
        {
            var keys = new List<string>();
            foreach (var v in variants) foreach (string key in v.Out.Keys) if (key != "name" && key != "gguf" && key != "sha256" && !keys.Contains(key)) keys.Add(key);
            var text = new StringBuilder("| | " + String.Join(" | ", variants.Select(v => v.Name)) + " |\n|" + String.Concat(Enumerable.Repeat(" --- |", variants.Count + 1)) + "\n");
            foreach (string key in keys)
                text.Append("| " + key + " | " + String.Join(" | ", variants.Select(v => v.Out.ContainsKey(key) ? Convert.ToString(v.Out[key], CultureInfo.InvariantCulture).Split('\n')[0].Replace("|", "/") : "")) + " |\n");
            return text.ToString();
        }
    }
}
