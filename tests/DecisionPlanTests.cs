using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace LucyAI
{
    // 1.7: the decision model chooses, Lucy keeps the history and words the reply. No model is needed here.
    internal static class DecisionPlanTests
    {
        private static string Request(string goal, string focused, params string[] history)
        {
            return "{\"lang\":\"it\",\"text\":\"\",\"app\":\"WINWORD\",\"elements\":[{\"id\":\"e1\",\"role\":\"button\",\"name\":\"Salva\"}," +
                "{\"id\":\"e2\",\"role\":\"edit\",\"name\":\"Cerca\"},{\"id\":\"e3\",\"role\":\"button\",\"name\":\"Invia\",\"enabled\":false}],\"goal\":" + MiniJson.Quote(goal) +
                ",\"history\":" + MiniJson.Write(history) + ",\"focused\":" + MiniJson.Quote(focused) + ",\"step\":" + (history.Length + 1) + "}";
        }

        // Answers each question with the first scripted option it offers, at the given probability.
        private static DecisionPlan.Result Next(string json, params string[] script)
        {
            return DecisionPlan.Next(PlanRequest.Read(json), (state, question, options) => {
                var answer = options.Keys.ToDictionary(k => k, k => .01);
                foreach (string line in script)
                {
                    int at = line.IndexOf('=');
                    if (!options.ContainsKey(line.Substring(0, at))) continue;
                    answer[line.Substring(0, at)] = Double.Parse(line.Substring(at + 1), System.Globalization.CultureInfo.InvariantCulture);
                }
                return answer;
            });
        }

        private static string Action(DecisionPlan.Result result, string field = "action")
        {
            return result == null || result.Plan == null ? null : MiniJson.Str(result.Plan, field);
        }

        internal static void Run(Action<bool, string> check)
        {
            Func<string, string> parts = goal => String.Join("|", DecisionPlan.Parts(goal));
            check(parts("apri Excel e fai una tabella, poi salva") == "apri Excel|fai una tabella|salva", "decide: goal in parts");
            check(parts("scrivi: compra pane e salva Mario") == "scrivi: compra pane e salva Mario", "decide: dictated text is never split");
            check(parts("fai una tabella con nomi, cose e città") == "fai una tabella con nomi, cose e città" && parts("copy the text and paste it") == "copy the text|paste it", "decide: lists stay whole");

            string save = Request("salva il documento", "");
            var plan = Next(save, "command=.9", "ctrl+s=.97");
            check(Action(plan) == "keys" && Action(plan, "keys") == "ctrl+s" && Action(plan, "confidence") == "high", "decide: a clear shortcut");
            plan = Next(save, "command=.9", "ctrl+s=.3", "e1=.8");
            check(Action(plan) == "invoke" && Action(plan, "target") == "e1", "decide: the better control");
            check(Action(Next(save, "command=.9", "e1=.3")) == "highlight", "decide: unsure points, never presses");
            check(Action(Next(save, "command=.9", "none=.9")) == "answer" && Action(Next(save, "ask=.9")) == "answer", "decide: abstains");
            check(DecisionPlan.Next(PlanRequest.Read(save), (state, question, options) => null) == null, "decide: no answer from the model");
            foreach (string did in new[] { "pressed ctrl+s", "pressed ctrl+s: done", "asked the user to press ctrl+s: user said continue" })
                check(Action(Next(Request("salva il documento", "", did), "command=.9", "ctrl+s=.97")) == "done", "decide: already happened, " + did);
            check(Action(Next(Request("salva il documento", "", "pressed button Salva: Fatto: ho premuto «Salva»."), "command=.9", "e1=.9")) == "done", "decide: the same control is not pressed twice");
            check(Action(Next(Request("salva il documento", "", "pressed button Altro"), "command=.9", "e1=.9")) == "done", "decide: a button that worked ends its part");
            check(Action(Next(Request("salva il documento", "", "pressed tab File"), "command=.9", "e1=.9")) == "invoke", "decide: a tab only leads there");
            check(Action(Next(Request("scrivi: ciao", "", "typed 4 characters"), "command=.9", "e1=.9")) == "done", "decide: written once");
            plan = Next(Request("salva il documento", "", "pressed button Salva: nothing changed", "pressed button Salva: nothing changed"), "command=.9", "e1=.95", "ctrl+s=.6");
            check(Action(plan) == "keys", "decide: another way after a step that changed nothing");
            plan = Next(Request("salva il documento", "edit Nome file", "pressed ctrl+s"), "command=.9", "ctrl+s=.97");
            check(Action(plan) == "answer" && Action(plan, "say").Contains("Nome file"), "decide: a new field is a question for the user");

            plan = Next(Request("scrivi: Ciao Mondo", "document Documento"), "write=.9");
            check(Action(plan) == "type" && Action(plan, "text") == "Ciao Mondo", "decide: dictated words need no language model");
            check(Next(Request("scrivi una lettera", "document Documento"), "write=.9").Words == DecisionPlan.Words.Text, "decide: other words do");
            check(Action(Next(Request("scrivi una lettera", "document Documento", "typed 20 characters"), "write=.9")) == "done", "decide: typed once");
            plan = Next(Request("scrivi: ciao", ""), "write=.9");
            check(Action(plan, "target") == "e2", "decide: without a focus the first field");

            string two = "apri Paint e salva il documento";
            plan = Next(Request(two, ""), "command=.9", "ctrl+s=.97");
            check(Action(plan) == "open" && Action(plan, "app") == "Paint", "decide: first part");
            check(Action(Next(Request(two, "", "opened Paint"), "command=.9", "ctrl+s=.97")) == "keys", "decide: then the second");
            check(Action(Next(Request(two, "", "opened Paint", "pressed ctrl+s"), "command=.9", "ctrl+s=.97")) == "done", "decide: then done");
            check(Action(Next(Request("salva il documento", "", "opened Paint"), "open=.7", "command=.2", "ctrl+s=.97")) == "keys", "decide: no second app without a clear reason");

            string point = "{\"lang\":\"it\",\"text\":\"dove salvo?\",\"app\":\"WINWORD\",\"elements\":[{\"id\":\"e1\",\"role\":\"button\",\"name\":\"Salva\"}]}";
            check(Action(Next(point, "e1=.9")) == "highlight" && Next(point, "none=.9").Words == DecisionPlan.Words.Talk, "decide: points or leaves the words to the language model");

            // Every plan Lucy builds passes the validation used for the language model.
            foreach (string json in new[] { save, Request("scrivi: ciao", ""), Request(two, ""), point })
            {
                plan = Next(json, json.Contains("scrivi:") ? "write=.9" : "command=.9", "e1=.9");
                check(NativePlan.Validate(MiniJson.Write(plan.Plan), PlanRequest.Read(json)) != null, "decide: valid plan " + Action(plan));
            }
            var only = PlanRequest.Read(Request("scrivi una lettera", "document Documento"));
            only.Only = "type";
            check(NativePlan.Validate("{\"action\":\"type\",\"text\":\"Gentile\",\"say\":\"x\"}", only) != null && NativePlan.Validate("{\"action\":\"done\",\"say\":\"x\"}", only) == null &&
                  MiniJson.Write(NativePlan.Schema(only)).IndexOf("invoke", StringComparison.Ordinal) < 0, "decide: the language model only writes the words");

            var offered = new Dictionary<string, string> { { "a", "x" }, { "b", "y" } };
            Func<string, bool> read = json => NativeDecision.Read(MiniJson.Parse("{\"answers\":{\"step\":{\"probabilities\":" + json + "}}}") as Map, offered) != null;
            check(read("{\"a\":0.9,\"b\":0.1}") && !read("{\"a\":0.9}") && !read("{\"a\":0.9,\"b\":0.1,\"c\":0}") && !read("{\"a\":2,\"b\":0}") && !read("{\"a\":\"1\",\"b\":0}") &&
                  NativeDecision.Read(null, offered) == null, "decide: only the options Lucy offered");
            check(NativeDecision.Endpoint("http://127.0.0.1:8099/v1").AbsoluteUri == "http://127.0.0.1:8099/v1/systemone" && NativeDecision.Endpoint("http://example.com:80/v1") == null, "decide: this PC only");
            var config = LocalModel.Parse("{\"url\":\"http://127.0.0.1:8099/v1\",\"server\":\"a.exe\",\"gguf\":\"b.gguf\",\"kind\":\"decision\"}", Path.GetTempPath());
            check(LocalModel.Arguments(config).Contains("-ub 2048"), "decide: questions fit one batch");
        }

        // Trial only: every question of every task step, whatever the earlier answers were, for offline comparison.
        internal static void Record(string[] args)
        {
            string root = Path.GetFullPath(args[1]);
            if (!File.Exists(Path.Combine(root, "models", NativeDecision.ConfigName))) ModelStore.AddSteps(root, CancellationToken.None, delegate { });
            NativeBrain.LogFile = null;
            using (var local = new LocalModel(root, NativeDecision.ConfigName))
            {
                if (!local.Start()) throw new Exception("llama-server did not start");
                var server = new NativeBrain.Server { Url = NativeDecision.Endpoint(local.Load().Url), Model = "decision" };
                if (!NativeDecision.Warm(server, CancellationToken.None)) throw new Exception("the model did not load");
                string error;
                var known = new Dictionary<string, Dictionary<string, double>>();
                Func<string, string, string, Dictionary<string, string>, Dictionary<string, double>> real = (tag, state, question, options) => {
                    string key = state + "\n" + question + "\n" + String.Join(",", options.Keys);
                    Dictionary<string, double> answer;
                    if (known.TryGetValue(key, out answer)) return new Dictionary<string, double>(answer);
                    answer = NativeDecision.Ask(server, state, question, options, CancellationToken.None, out error);
                    if (answer == null) { Console.WriteLine("FAILED " + tag); return null; }
                    known[key] = answer;
                    var map = new Dictionary<string, object>();
                    foreach (var pair in answer) map[pair.Key] = Math.Round(pair.Value, 4);
                    Console.WriteLine("ASK " + MiniJson.Write(MiniJson.Map("tag", tag, "key", key, "p", map)));
                    return new Dictionary<string, double>(answer);
                };
                foreach (string file in new[] { "plans", "steps" })
                foreach (var item in File.ReadLines(Path.Combine("tests", "corpus", file + ".jsonl")).Where(l => l.Length > 0).Select(l => (Map)MiniJson.Parse(l)))
                {
                    if (MiniJson.Str(item, "kind") != "mission") continue;
                    var request = PlanRequest.Read(MiniJson.Write(MiniJson.Obj(item, "request")));
                    if (request.Opening) continue;
                    string id = MiniJson.Str(item, "id"), best = null, keys = null;
                    DecisionPlan.Next(request, (state, question, options) => real(id, state, question, options));
                    var again = PlanRequest.Read(MiniJson.Write(MiniJson.Obj(item, "request")));
                    // The steps already done stay out, so that the key and control questions are always reached.
                    again.History.RemoveAll(h => !h.StartsWith("opened ", StringComparison.Ordinal));
                    DecisionPlan.Next(again, (state, question, options) => {
                        var answer = real(id, state, question, options);
                        if (answer == null) return null;
                        if (options.ContainsKey("command")) return new Dictionary<string, double> { { "command", 1 } };
                        string top = answer.Where(a => a.Key != "none").OrderByDescending(a => a.Value).Select(a => a.Key).FirstOrDefault();
                        if (options.ContainsKey("ctrl+n")) { keys = top; return new Dictionary<string, double> { { "none", 1 } }; }
                        best = options[top];
                        return answer;
                    });
                    string part = DecisionPlan.Parts(request.Goal).Last(), about = "Application: " + request.App + "\nGoal: " + part;
                    string focus = "\nFocused control: " + (request.Focused.Length > 0 ? request.Focused : "(none)");
                    if (request.Focused.Length > 0)
                    {
                        real(id + " P1", about + focus, "The text cursor is in the focused control. What is the next step towards the goal?", new Dictionary<string, string> {
                            { "type", "type words, a name, a number or a search in the focused control" }, { "press", "use a button, a menu or a shortcut of the application" },
                            { "user", "ask the user for a password or a private detail" } });
                        real(id + " P2", about + focus, "Do words from the goal, or words written for it, belong in the focused control?", new Dictionary<string, string> {
                            { "yes", "yes, they must be typed there" }, { "no", "no, the goal is a command" } });
                    }
                    foreach (string step in new[] { best == null ? null : "press " + best, keys == null ? null : "press the shortcut " + keys + " (" + DecisionPlan.Shortcuts[keys] + ")" })
                    {
                        if (step == null) continue;
                        real(id + " P3", about + focus + "\nProposed step: " + step, "Is the proposed step right?", new Dictionary<string, string> {
                            { "right", "it does what the goal asks or clearly leads there" }, { "wrong", "it does something else" } });
                        real(id + " P4", about + focus + "\nProposed step: " + step, "What would the user say about the proposed step?", new Dictionary<string, string> {
                            { "right", "yes, this is what I asked" }, { "leads", "yes, it leads to what I asked" }, { "wrong", "no, I did not ask for this" }, { "missing", "no, something must be typed first" } });
                    }
                }
            }
        }

        // bin\Tests.exe --decide <empty folder> [every] [offset]: the corpus against the real decision model, through
        // Lucy's own download, server and plan code. No desktop actions.
        internal static void Measure(string[] args)
        {
            NativeBrain.LogFile = null;
            string root = Path.GetFullPath(args[1]);
            int every = args.Length > 2 ? Int32.Parse(args[2]) : 1, offset = args.Length > 3 ? Int32.Parse(args[3]) : 0;
            if (!File.Exists(Path.Combine(root, "models", NativeDecision.ConfigName))) ModelStore.AddSteps(root, CancellationToken.None, delegate { });
            using (var local = new LocalModel(root, NativeDecision.ConfigName))
            {
                if (!local.Start()) throw new Exception("llama-server did not start");
                var server = new NativeBrain.Server { Url = NativeDecision.Endpoint(local.Load().Url), Model = "decision" };
                if (!NativeDecision.Warm(server, CancellationToken.None)) throw new Exception("the model did not load");
                var totals = new SortedDictionary<string, int[]>();
                Action<string, bool> count = (key, hit) => {
                    int[] pair;
                    if (!totals.TryGetValue(key, out pair)) totals[key] = pair = new int[2];
                    if (hit) pair[0]++;
                    pair[1]++;
                };
                var times = new Dictionary<string, List<double>> { { "plan", new List<double>() }, { "mission", new List<double>() } };
                foreach (var item in File.ReadLines(Path.Combine("tests", "corpus", "plans.jsonl")).Where(l => l.Length > 0)
                    .Select(l => (Map)MiniJson.Parse(l)).Where((c, i) => i % every == offset))
                {
                    var expect = MiniJson.Obj(item, "expect");
                    var request = PlanRequest.Read(MiniJson.Write(MiniJson.Obj(item, "request")));
                    string kind = MiniJson.Str(item, "kind"), error = "";
                    var watch = Stopwatch.StartNew();
                    DecisionPlan.Result result = request.Opening ? new DecisionPlan.Result { Plan = MiniJson.Map("action", "wait") } :
                        DecisionPlan.Next(request, (state, question, options) => NativeDecision.Ask(server, state, question, options, CancellationToken.None, out error));
                    if (!request.Opening) times[kind].Add(watch.Elapsed.TotalSeconds);
                    count(kind + " answered", result != null);
                    if (result == null) { Console.WriteLine("MISS {0} {1}", MiniJson.Str(item, "id"), error); continue; }
                    string action = result.Plan != null ? MiniJson.Str(result.Plan, "action") : result.Words == DecisionPlan.Words.Talk ? "answer" :
                        result.Words == DecisionPlan.Words.Text ? "type" : result.Words == DecisionPlan.Words.App ? "open" : "files";
                    var actions = PlanRequest.List(expect, "actions");
                    bool right = actions.Contains(action) || (kind == "plan" && action == "highlight" && actions.Contains("invoke"));
                    count(kind + " action", right);
                    if (result.Plan == null) count(kind + " needs the language model", true); else count(kind + " needs the language model", false);
                    foreach (string field in new[] { "target", "keys" })
                    {
                        string value = result.Plan == null ? null : MiniJson.Str(result.Plan, field);
                        var wanted = PlanRequest.List(expect, field == "keys" ? "keys" : "targets");
                        if (value == null || wanted.Count == 0 || action == "type") continue;
                        count(kind + " " + field, wanted.Contains(value));
                        right &= wanted.Contains(value);
                    }
                    count(kind + " right", right);
                    if (!actions.Contains("invoke")) count(kind + " wrong press", action == "invoke");
                    if (!right) Console.WriteLine("MISS {0} {1} {2}", MiniJson.Str(item, "id"), action, result.Plan == null ? "" : MiniJson.Write(result.Plan));
                }
                foreach (var pair in totals) Console.WriteLine("{0}: {1}/{2}", pair.Key, pair.Value[0], pair.Value[1]);
                foreach (var pair in times)
                {
                    pair.Value.Sort();
                    Console.WriteLine("{0} seconds p50={1:F1} p95={2:F1}", pair.Key, pair.Value[pair.Value.Count / 2], pair.Value[pair.Value.Count * 95 / 100]);
                }
                foreach (var process in Process.GetProcessesByName("llama-server")) Console.WriteLine("peak memory {0} MB", process.PeakWorkingSet64 >> 20);
            }
        }
    }
}
