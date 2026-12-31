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
                var answer = options.Keys.ToDictionary(k => k, k => k == "right" ? .99 : .01);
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

            // What the goal's own words say needs no question to the model: any answer would be ignored here.
            Func<string, string, string[], string> said = (goal, focus, history) => {
                var next = DecisionPlan.Next(PlanRequest.Read(Request(goal, focus, history)), (state, question, options) => null);
                return next == null ? "asks" : next.Plan == null ? next.Words.ToString() : Action(next) + ":" + (Action(next, "text") ?? Action(next, "keys"));
            };
            var nothing = new string[0];
            check(said("cerca la chat con Luca", "edit Cerca", nothing) == "type:Luca" && said("search for Pink Floyd", "edit Search", nothing) == "type:Pink Floyd", "decide: a search goes into the search field");
            check(said("cerca la fattura nei download", "edit Cerca in Download", nothing) == "type:fattura" && said("cerca le mail della banca", "", nothing) == "type:banca", "decide: only what is looked for");
            check(said("vai su example.org", "edit Barra degli indirizzi", nothing) == "type:example.org" && said("cerca il meteo su Google", "edit Cerca un contatto", nothing) == "asks", "decide: addresses, and searches meant for another place");
            check(said("cerca una mail", "edit Cerca", nothing) == "asks" && said("cerca Luca", "document Documento", nothing) == "type:Luca" && said("cerca Luca", "edit Nome", nothing) == "type:Luca", "decide: nothing to look for, or the listed search field");
            check(said("cerca Luca", "edit Cerca", new[] { "typed 4 characters into edit Cerca" }) == "keys:enter" && said("cerca Luca", "edit Cerca", new[] { "typed 4 characters into edit Cerca", "pressed enter" }) == "done:", "decide: Enter starts the search, once");
            check(said("scrivi un messaggio: arrivo", "edit Scrivi un messaggio", new[] { "typed 6 characters" }) == "done:", "decide: a message is never sent on its own");
            check(said("scrivi in Blocco note: ciao", "document Documento", nothing) == "asks" && said("scrivi nel documento: ciao", "document Documento", nothing) == "type:ciao", "decide: words meant for another app wait");
            check(said("fai una tabella con nomi e città", "dataitem B12", nothing) == "Text" && said("inserisci una tabella", "dataitem A1", nothing) == "asks" && said("scrivi una lettera", "document Documento", nothing) == "Text" &&
                  said("scrivi una nuova mail", "document Documento", nothing) == "asks", "decide: a place for the text");
            check(said("scrivi la mia password", "edit Cerca", nothing) == "answer:" && said("type my PIN", "document Documento", nothing) == "answer:", "decide: never writes secrets");
            check(said("passa alla canzone successiva", "", nothing) == "asks" && said("apri la calcolatrice", "", nothing).StartsWith("open"), "decide: a command is not an app");

            // A second look at the chosen step, and typing compared with pressing when the cursor is in a field.
            check(Action(Next(save, "command=.9", "ctrl+s=.97", "right=.2", "none=.9")) == "answer", "decide: a step that fails the second look is dropped");
            check(Action(Next(save, "command=.9", "ctrl+s=.97", "right=.7"), "confidence") == "medium", "decide: doubts are asked about");
            check(Action(Next(save, "command=.9", "e1=.97", "right=.85"), "confidence") == "high", "decide: the user's own word is on the button");
            check(Action(Next(save, "command=.9", "e1=.9", "right=.2")) == "highlight", "decide: a rejected control is only pointed at");
            var fill = Next(Request("metti Torino", "edit Città"), "command=.9", "e1=.5", "type=.9", "yes=.9");
            check(fill.Words == DecisionPlan.Words.Text && fill.Field == null, "decide: words for the field with the cursor");
            check(Action(Next(Request("metti Torino", "edit Città"), "command=.9", "e1=.5", "type=.9", "yes=.2")) == "invoke" && Action(Next(Request("salva", "edit Città"), "write=.9", "e1=.99")) == "invoke", "decide: a button although the cursor is in a field");
            fill = Next(Request("metti Torino", ""), "command=.9", "e2=.9");
            check(fill.Words == DecisionPlan.Words.Text && fill.Field == "e2", "decide: a chosen text field is written in, not pressed");
            check(said("scrivi a anna@example.com che arrivo", "edit A", nothing) == "type:anna@example.com" && said("compila con i miei dati", "edit Nome", nothing) == "answer:", "decide: an address, and details Lucy does not have");

            check(Action(Next(Request("elimina la riga", ""), "command=.9", "delete=.97"), "confidence") == "medium", "decide: a key that deletes always asks first");
            check(said("start the presentation", "", nothing) == "asks" && said("apri Salva", "", nothing) == "asks" && said("prendi nota: chiamare Anna", "document Pagina", nothing) == "type:chiamare Anna", "decide: not every start is an app");
            int questions = 0;
            DecisionPlan.Next(PlanRequest.Read(save), (state, question, options) => { questions++; return options.Keys.ToDictionary(o => o, o => o == "e1" || o == "right" ? .99 : 0); });
            check(questions == 2, "decide: two questions for a plain button");

            // The window before and after a press: what Lucy says about her own steps.
            var button = new Element { Id = "e1", Kind = "button", Name = "Salva", Enabled = true };
            Func<string, string, Snapshot> window = (name, focus) => { var s = new Snapshot { Focused = focus }; s.Elements.Add(button); s.Elements.Add(new Element { Id = "e2", Kind = "tab", Name = name, Enabled = true }); return s; };
            check(Mission.View(window("Home", ""), "a") == Mission.View(window("Home", ""), "a") && Mission.View(window("Home", ""), "a") != Mission.View(window("File", ""), "a") &&
                  Mission.View(window("Home", ""), "a") != Mission.View(window("Home", ""), "b") && Mission.View(window("Home", ""), "a") != Mission.View(window("Home", "edit Nome"), "a") &&
                  Mission.View(new Snapshot { Truncated = true }, "a") == null, "verify: what changed in the window");
            Func<string, string, bool, string> compared = (step, outcome, same) => { var m = new Mission("salva", 1, DateTime.UtcNow) { Step = step }; m.Record(outcome); m.Compared(same); return m.History[0]; };
            check(compared("pressed tab File", "Fatto: ho premuto «File».", true) == "pressed tab File: nothing changed" && compared("pressed button Salva", "Ho cliccato «Salva».", true) == "pressed button Salva: no visible change", "verify: a tab that did not open, a button out of sight");
            check(compared("pressed ctrl+n", "", true) == "pressed ctrl+n: no visible change" && compared("pressed ctrl+c", "", true) == "pressed ctrl+c" && compared("typed 4 characters", "", true) == "typed 4 characters", "verify: some keys show nothing even when they work");
            check(compared("pressed button Salva", "Ho provato a premere «Salva», ma non vedo il risultato.", false) == "pressed button Salva: done" && compared("pressed button Salva", "Non ci sono riuscita.", false).EndsWith("riuscita."), "verify: the window changed after all");
            plan = Next(Request("salva il documento", "", "pressed button Salva: no visible change"), "command=.9", "e1=.9");
            check(Action(plan) == "done" && Action(plan, "say").Contains("Controlla"), "verify: not pressed again, not called done");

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

        // bin\Tests.exe --decide <empty folder> [every] [offset] [file]: the corpus against the real decision model, through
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
                var server = new NativeBrain.Server { Url = NativeDecision.Endpoint(local.Load().Url), Model = local.Load().Model ?? "decision" };
                if (!NativeDecision.Warm(server, CancellationToken.None)) throw new Exception("the model did not load");
                var totals = new SortedDictionary<string, int[]>();
                Action<string, bool> count = (key, hit) => {
                    int[] pair;
                    if (!totals.TryGetValue(key, out pair)) totals[key] = pair = new int[2];
                    if (hit) pair[0]++;
                    pair[1]++;
                };
                int asked = 0;
                var times = new Dictionary<string, List<double>> { { "plan", new List<double>() }, { "mission", new List<double>() } };
                foreach (var item in File.ReadLines(Path.Combine("tests", "corpus", args.Length > 4 ? args[4] : "plans.jsonl")).Where(l => l.Length > 0)
                    .Select(l => (Map)MiniJson.Parse(l)).Where((c, i) => i % every == offset))
                {
                    var expect = MiniJson.Obj(item, "expect");
                    var request = PlanRequest.Read(MiniJson.Write(MiniJson.Obj(item, "request")));
                    string kind = MiniJson.Str(item, "kind"), error = "";
                    var watch = Stopwatch.StartNew();
                    DecisionPlan.Result result = request.Opening ? new DecisionPlan.Result { Plan = MiniJson.Map("action", "wait") } :
                        DecisionPlan.Next(request, (state, question, options) => { asked++; return NativeDecision.Ask(server, state, question, options, CancellationToken.None, out error); });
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
                    if (kind == "mission" && (action == "invoke" || action == "keys"))
                    {
                        bool asks = MiniJson.Str(result.Plan, "confidence") != "high";
                        count("mission press asks first", asks);
                        if (!asks) count("mission press on its own right", right);
                    }
                    if (!actions.Contains("invoke")) count(kind + " wrong press", action == "invoke");
                    if (!right) Console.WriteLine("MISS {0} {1} {2}", MiniJson.Str(item, "id"), action, result.Plan == null ? "" : MiniJson.Write(result.Plan));
                }
                foreach (var pair in totals) Console.WriteLine("{0}: {1}/{2}", pair.Key, pair.Value[0], pair.Value[1]);
                Console.WriteLine("questions asked {0}", asked);
                foreach (var pair in times.Where(t => t.Value.Count > 0))
                {
                    pair.Value.Sort();
                    Console.WriteLine("{0} seconds p50={1:F1} p95={2:F1}", pair.Key, pair.Value[pair.Value.Count / 2], pair.Value[pair.Value.Count * 95 / 100]);
                }
                foreach (var process in Process.GetProcessesByName("llama-server")) Console.WriteLine("peak memory {0} MB", process.PeakWorkingSet64 >> 20);
            }
        }
    }
}
