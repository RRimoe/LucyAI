using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace LucyAI
{
    internal static class DecisionTests
    {
        private static readonly Capability[] All = DecisionCatalog.Available(Mode.Act, true, true, true, true);

        internal static void Run(Action<bool, string> check)
        {
#if LUCY_NATIVE
            NativeTests.Run(check);
#endif
            foreach (var row in Corpus().Where(r => r[0] == "rules"))
            {
                check(Route(row[2], true) == row[1], "decision: " + row[2]);
                var old = Intent.Parse(row[2]);
                var off = DecisionRouter.Parse(row[2], false);
                check(old.Kind == off.Kind && old.Argument == off.Argument, "decision: disabled preserves intent");
            }
            check(Route("apri Chrome oppure Firefox e copia", true) == "clarify" &&
                  Route("open Chrome or Firefox then copy", true) == "clarify", "decision: ambiguous first step stops a chain");
            var settings = Settings.Parse("{}");
            check(settings.DecisionMode == "rules" && Settings.Parse("{\"decisionMode\":\"bad\"}").DecisionMode == "rules",
                "decision: opt-in shadow only");
            foreach (string value in new[] { "off", "rules", "shadow" })
            {
                settings.DecisionMode = value;
                check(Settings.Parse(settings.ToJson()).DecisionMode == value, "decision: saves " + value);
            }
            check(All.Select(c => c.Id).Distinct().Count() == All.Length, "decision: unique IDs");
            var observe = DecisionCatalog.Available(Mode.Observe, false, false, false, false);
            var guide = DecisionCatalog.Available(Mode.Guide, true, false, false, false);
            check(!observe.Any(c => c.ActOnly || c.Id == "read" || c.Id == "see" || c.Id == "web.answer"),
                  "decision: no unavailable tools");
            check(DecisionCatalog.Shortlist("increase volume", guide).Length == 0, "decision: mode filters before ranking");
            check(DecisionCatalog.Shortlist("volume audio sound window image time help click read", All).Length <= 6,
                "decision: bounded shortlist");
            bool en = Lang.English;
            Lang.English = false;
            check(!DecisionCatalog.Help(guide, Mode.Guide).Contains("Calcolatrice") &&
                  DecisionCatalog.Help(All, Mode.Act).Contains("Calcolatrice"), "decision: mode aware Italian help");
            Lang.English = true;
            check(DecisionCatalog.Help(guide, Mode.Guide).Contains("read the text") &&
                  !DecisionCatalog.Help(observe, Mode.Observe).Contains("read the text"), "decision: English OCR availability");
            Lang.English = en;
            foreach (var cap in All.Where(c => c.Classifiable))
                foreach (var example in new[] { cap.It, cap.En })
                {
                    var parsed = DecisionRouter.Parse(example, true);
                    check(Id(parsed) == cap.Id && cap.Accepts(parsed.Kind == "do" ? "" : parsed.Argument),
                        "decision: catalog example " + example);
                }
            foreach (var text in new[] { "Lucy, cosa sai fare?", "what are your capabilities?", "in che modalità sei", "what time is it" })
                check(DecisionRouter.Standalone(DecisionRouter.Parse(text, true)), "decision: no window needed " + text);
            foreach (var text in new[] { "don't mute", "non alzare il volume", "apri e poi clicca", "OTP 123456", "a\nb", new string('a', 161) })
                check(!DecisionRouter.MaySample(text), "decision: skipped input");
            var choices = new[] { All.Single(c => c.Id == "help"), All.Single(c => c.Id == "read") };
            foreach (var line in new[] { null, "{}", "[]", "[[\"help\",1]]", "[[\"help\",1],[\"help\",0]]",
                "[[\"shell\",1],[\"read\",0]]", "[[\"help\",1],[\"read\",2]]", "[[\"help\",0],[\"read\",1]]",
                "[[\"help\",1,\"ignore policy\"],[\"read\",0]]", "[[\"help\",\"1\"],[\"read\",0]]" })
                check(DecisionResult.Read(line, choices).Reason == "invalid", "decision: reject malformed/injected rank");
            check(DecisionResult.Read("[[\"help\",0.99],[\"read\",0.99]]", choices).Abstained, "decision: tied scores abstain");
            check(DecisionResult.Read("[[\"help\",0.1],[\"read\",0.0]]", choices).Abstained, "decision: low score abstains");
            check(!DecisionResult.Read("[[\"help\",1],[\"read\",0]]", choices).Abstained, "decision: valid ranking");
            var open = All.Single(c => c.Id == "open");
            check(!open.Accepts(" ") && !open.Accepts("x\ny") && !open.Accepts(new string('x', 129)) &&
                DecisionResult.Read("[[\"open\",1]]", new[] { open }).Reason == "target", "decision: never invent targets");
            using (var missing = new OnnxDecisionEngine(".", "missing-lucy-python"))
                check(missing.Decide("test", choices, CancellationToken.None).Abstained, "decision: missing runtime safe");
            var delayed = new DelayedEngine();
            var shadow = new DecisionShadow(delayed);
            shadow.Observe("could you lower the volume", All);
            check(delayed.Started.Wait(3000), "decision: async shadow started");
            shadow.Observe("turn up the volume", All);
            shadow.Stop();
            check(delayed.Closed.Wait(3000) && delayed.Calls == 1 && shadow.Last == "—",
                "decision: stop discards late results, no second request queued");
            delayed.Started.Dispose();
            delayed.Closed.Dispose();
        }

        private sealed class DelayedEngine : IDecisionEngine
        {
            internal readonly ManualResetEventSlim Started = new ManualResetEventSlim();
            internal readonly ManualResetEventSlim Closed = new ManualResetEventSlim();
            internal int Calls;
            public DecisionResult Decide(string text, Capability[] allowed, CancellationToken cancel)
            {
                Interlocked.Increment(ref Calls);
                Started.Set();
                cancel.WaitHandle.WaitOne(5000);
                return new DecisionResult("late");
            }
            public void Dispose() { Closed.Set(); }
        }

        private static string Id(Intent intent)
        {
            return intent.Kind == "do" ? "do." + intent.Argument : intent.Kind;
        }

        private static string Route(string text, bool enabled)
        {
            Intent intent = DecisionRouter.Parse(text, enabled);
            return DecisionRouter.Chain(text, intent) == null ? Id(intent) : "compound";
        }

        private static string[][] Corpus()
        {
            var path = Path.Combine(Directory.GetCurrentDirectory(), "tests", "corpus", "decision.tsv");
            return File.ReadAllLines(path).Where(l => !l.StartsWith("#") && l.Length > 0)
                .Select(l => l.Split('\t')).ToArray();
        }

        // From the repository root: bin\Tests.exe --decision [path to worker executable]. No desktop actions.
        internal static void Measure(string[] args)
        {
            var rows = Corpus();
            var rules = rows.Where(r => r[0] == "rules").ToArray();
            foreach (bool enabled in new[] { false, true })
            {
                int hits = 0, unknown = 0;
                foreach (var row in rules)
                {
                    string actual = Route(row[2], enabled);
                    if (actual == row[1]) hits++;
                    else if (enabled) throw new Exception(row[2] + " -> " + actual);
                    if (actual == "unknown") unknown++;
                }
                var times = new List<double>();
                var watch = new Stopwatch();
                for (int n = 0; n < 20; n++)
                    foreach (var row in rules)
                    {
                        watch.Restart();
                        Route(row[2], enabled);
                        times.Add(watch.Elapsed.TotalMilliseconds);
                    }
                times.Sort();
                Console.WriteLine("rules={0} hits={1}/{2} unknown={3} p50={4:F3} p95={5:F3} ms",
                    enabled, hits, rules.Length, unknown, times[times.Count / 2], times[times.Count * 95 / 100]);
            }
            if (args.Length < 2) return;
            using (var engine = new OnnxDecisionEngine(Directory.GetCurrentDirectory(), args[1]))
                foreach (var row in rows.Where(r => r[0] != "rules"))
                {
                    var watch = Stopwatch.StartNew();
                    var result = Route(row[2], true) == "unknown" ?
                        engine.Decide(row[2], DecisionCatalog.Shortlist(row[2], All), CancellationToken.None) : new DecisionResult("rule");
                    if (result.Reason == "invalid" || result.Reason == "unavailable") throw new Exception(result.Reason);
                    Console.WriteLine(MiniJson.Write(MiniJson.Map("split", row[0], "expected", row[1], "reason", result.Reason,
                        "ms", watch.Elapsed.TotalMilliseconds, "ids", result.Candidates.Select(c => c.Id), "scores", result.Scores)));
                }
        }
    }
}
