using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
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

    // Background-only, single-flight. The optional module has no executor or UI callbacks.
    // Missing or blocked libraries leave local commands and the desktop usable.
    internal sealed class OnnxDecisionEngine : IDecisionEngine
    {
        private readonly string root;
        private bool loaded;

        internal OnnxDecisionEngine(string root) { this.root = Path.GetFullPath(root); }

        [DllImport("lucy_decision", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
        private static extern UIntPtr lucy_rank(byte[] path, UIntPtr pathLength, byte[] input, UIntPtr length,
                                               [Out] byte[] output, UIntPtr capacity);

        [DllImport("lucy_decision", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
        private static extern void lucy_release();

        internal static bool Installed(string root)
        {
            string models = Path.Combine(root, "models", "decision");
            return Environment.Is64BitProcess &&
                   File.Exists(Path.Combine(root, "bin", "lucy_decision.dll")) &&
                   File.Exists(Path.Combine(root, "bin", "onnxruntime.dll")) &&
                   File.Exists(Path.Combine(models, "model_quantized.onnx")) &&
                   File.Exists(Path.Combine(models, "tokenizer.json"));
        }

        public DecisionResult Decide(string text, Capability[] allowed, CancellationToken cancel)
        {
            if (allowed.Length == 0 || !DecisionRouter.MaySample(text)) return new DecisionResult("skip");
            if (cancel.IsCancellationRequested) return new DecisionResult("stopped");
            if (!Installed(root)) return new DecisionResult("unavailable");
            try
            {
                var payload = MiniJson.Map("text", text, "options", allowed.Select(c => new[] { c.Id, c.It, c.En }));
                byte[] path = Encoding.UTF8.GetBytes(root);
                byte[] input = Encoding.UTF8.GetBytes(MiniJson.Write(payload));
                byte[] output = new byte[2048];
                var count = lucy_rank(path, (UIntPtr)path.Length, input, (UIntPtr)input.Length,
                                      output, (UIntPtr)output.Length).ToUInt64();
                loaded = true;
                // Cancellation discards the result. Never interrupt unmanaged code on the UI thread.
                if (cancel.IsCancellationRequested) return new DecisionResult("stopped");
                if (count == 0 || count > (ulong)output.Length) return new DecisionResult("unavailable");
                return DecisionResult.Read(Encoding.UTF8.GetString(output, 0, (int)count), allowed);
            }
            catch (Exception) { return new DecisionResult("unavailable"); }
        }

        public void Dispose()
        {
            if (!loaded) return;
            loaded = false;
            try { lucy_release(); }
            catch (Exception) { } // An outdated optional module may not export release.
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
