using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace LucyAI
{
    internal interface IDecisionEngine : IDisposable
    {
        DecisionResult Decide(string text, Capability[] allowed, CancellationToken cancel);
    }

    // Only catalog objects can come back, never an Intent, arguments, or code.
    internal sealed class DecisionResult
    {
        internal readonly Capability[] Candidates;
        internal readonly double[] Scores;
        internal readonly string Reason;
        internal bool Abstained { get { return Reason != "match"; } }

        internal DecisionResult(string reason, Capability[] candidates = null, double[] scores = null)
        {
            Reason = reason;
            Candidates = candidates ?? new Capability[0];
            Scores = scores ?? new double[0];
        }

        internal static DecisionResult Read(string line, Capability[] allowed)
        {
            var invalid = new DecisionResult("invalid");
            if (line == null || line.Length > 2048 || allowed.Length < 1 || allowed.Length > 6) return invalid;
            var rows = MiniJson.Parse(line) as List<object>;
            if (rows == null || rows.Count != allowed.Length) return invalid;
            var choices = new List<Capability>();
            var scores = new List<double>();
            foreach (var row in rows)
            {
                var pair = row as List<object>;
                if (pair == null || pair.Count != 2 || !(pair[0] is string) || !(pair[1] is double)) return invalid;
                Capability c = Array.Find(allowed, x => x.Id == (string)pair[0]);
                double score = (double)pair[1];
                if (c == null || choices.Contains(c) || Double.IsNaN(score) || Math.Abs(score) > 1 ||
                    (scores.Count > 0 && score > scores.Last())) return invalid;
                choices.Add(c);
                scores.Add(score);
            }
            // Cosine similarities, not probabilities. Only for the shadow comparison.
            string reason = scores[0] < .73 ? "low" :
                scores.Count > 1 && scores[0] - scores[1] < .09 ? "ambiguous" :
                !choices[0].Accepts("") ? "target" : "match";
            return new DecisionResult(reason, choices.ToArray(), scores.ToArray());
        }
    }

    // Serial use only, on a background thread. One warm, CPU-only process. Unlike the
    // voice worker, a late reply has no path to Heard, the planner or an executor.
    internal sealed class OnnxDecisionEngine : IDecisionEngine
    {
        private readonly string root, executable;
        private Process worker;
        internal OnnxDecisionEngine(string root, string executable)
        {
            this.root = root;
            this.executable = executable;
        }

        internal static string Executable(string root)
        {
#if LUCY_NATIVE
            return Path.Combine(root, "bin", "lucy-decision.exe");
#else
            return Path.Combine(root, ".voice", "Scripts", "python.exe");
#endif
        }

        internal static bool Installed(string root)
        {
            string models = Path.Combine(root, "models", "decision");
            return File.Exists(Executable(root)) &&
#if LUCY_NATIVE
                   File.Exists(Path.Combine(root, "bin", "onnxruntime.dll")) &&
                   File.Exists(Path.Combine(models, "model_quantized.onnx")) &&
                   File.Exists(Path.Combine(models, "tokenizer.json"));
#else
                   File.Exists(Path.Combine(models, "ready"));
#endif
        }

#if LUCY_NATIVE
        private const string Arguments = "";
#else
        private const string Arguments = "-I -u voice/decision.py";
#endif

        public DecisionResult Decide(string text, Capability[] allowed, CancellationToken cancel)
        {
            if (allowed.Length == 0 || !DecisionRouter.MaySample(text)) return new DecisionResult("skip");
            try
            {
                cancel.ThrowIfCancellationRequested();
                if (worker == null || worker.HasExited)
                {
                    Dispose();
                    worker = Process.Start(new ProcessStartInfo(executable, Arguments) {
                        WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true,
                        RedirectStandardInput = true, RedirectStandardOutput = true
                    });
                }
                var process = worker;
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel))
                using (limit.Token.Register(() => Stop(process)))
                {
                    limit.CancelAfter(TimeSpan.FromSeconds(15));
                    var payload = MiniJson.Map("text", text, "options", allowed.Select(c => new[] { c.Id, c.It, c.En }));
                    process.StandardInput.WriteLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(MiniJson.Write(payload))));
                    string line = process.StandardOutput.ReadLine();
                    limit.Token.ThrowIfCancellationRequested();
                    if (line == null) throw new EndOfStreamException();
                    return DecisionResult.Read(line, allowed);
                }
            }
            catch (Exception)
            {
                Dispose();
                return new DecisionResult(cancel.IsCancellationRequested ? "stopped" : "unavailable");
            }
        }

        private static void Stop(Process p)
        {
            try { if (!p.HasExited) p.Kill(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }

        public void Dispose()
        {
            if (worker == null) return;
            Stop(worker);
            worker.Dispose();
            worker = null;
        }
    }

    // No queue, no persisted requests. Drop samples while busy. Release model RAM after idle.
    internal sealed class DecisionShadow
    {
        private readonly object sync = new object();
        private readonly IDecisionEngine engine;
        private CancellationTokenSource current;
        private Timer idle;
        internal volatile string Last = "—";

        internal DecisionShadow(IDecisionEngine engine) { this.engine = engine; }

        internal void Observe(string text, Capability[] available)
        {
            if (!DecisionRouter.MaySample(text)) return;
            var options = DecisionCatalog.Shortlist(text, available);
            lock (sync)
            {
                if (current != null) return;
                if (options.Length == 0) { Last = "—"; return; }
                if (idle != null) { idle.Dispose(); idle = null; }
                current = new CancellationTokenSource();
                var request = current;
                ThreadPool.QueueUserWorkItem(delegate {
                    string result = "unavailable";
                    try
                    {
                        var answer = engine.Decide(text, options, request.Token);
                        result = answer.Reason;
                        if (answer.Candidates.Length > 0)
                            result += " · " + answer.Candidates[0].Id + " " + answer.Scores[0].ToString("F2", CultureInfo.InvariantCulture);
                    }
                    catch (Exception) { } // An optional measurement cannot take down Lucy.
                    lock (sync)
                    {
                        if (request.IsCancellationRequested) engine.Dispose();
                        else
                        {
                            Last = result;
                            Timer timer = null;
                            timer = new Timer(delegate {
                                lock (sync)
                                {
                                    if (idle != timer) return;
                                    idle.Dispose();
                                    idle = null;
                                    engine.Dispose();
                                }
                            }, null, 60000, Timeout.Infinite);
                            idle = timer;
                        }
                        current = null;
                        request.Dispose();
                    }
                });
            }
        }

        internal void Stop()
        {
            lock (sync)
            {
                Last = "—";
                if (idle != null) { idle.Dispose(); idle = null; }
                if (current != null) current.Cancel();
                else engine.Dispose();
            }
        }
    }
}
