using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace LucyAI
{
    // 1.7: a small decision model chooses every step. It writes nothing: it reads short typed questions and
    // returns a probability for each option Lucy offers. Lucy keeps the history, compares it with the choice and
    // words the reply herself. The language model is called only for what must be written (Words).
    // Pure logic: no network, screen or actions. The plan passes the same gates as before in Program.
    internal static class DecisionPlan
    {
        // Probabilities for the options of one question, in the same order; null when the model did not answer.
        internal delegate Dictionary<string, double> Judge(string state, string question, Dictionary<string, string> options);

        internal const int MaxControls = 40;
        // Below Weak Lucy only points (the plan says "low"). A shortcut this clear needs no look at the controls.
        internal const double Weak = .35, Clear = .7, SureKey = .85, SameStep = .5, OpenAgain = .8;
        internal const string None = "none";

        // What the language model still has to write for this step.
        internal enum Words { Nothing, Talk, Text, App, File }

        internal sealed class Result
        {
            internal Dictionary<string, object> Plan;
            internal Words Words;
            internal string Goal; // The part of the goal the words are for.
        }

        // English and Italian words both reach the model as the user said them; the questions stay in English.
        internal static readonly Dictionary<string, string> Shortcuts = new Dictionary<string, string> {
            { "ctrl+n", "new file or document" }, { "ctrl+o", "open an existing file" }, { "ctrl+s", "save the document" },
            { "ctrl+a", "select everything" }, { "ctrl+c", "copy the selection" }, { "ctrl+v", "paste" }, { "ctrl+x", "cut the selection" },
            { "ctrl+z", "undo" }, { "ctrl+y", "redo" }, { "ctrl+b", "bold" }, { "ctrl+i", "italic" }, { "ctrl+u", "underline" },
            { "ctrl+f", "find text in the page" }, { "ctrl+t", "new browser tab" }, { "ctrl+home", "go to the start" },
            { "ctrl+end", "go to the end" }, { "enter", "confirm or new line" }, { "escape", "cancel or close" }, { "f2", "rename" },
            { "delete", "delete the selection" }
        };

        private static readonly Regex Joint = new Regex(@"[\s,;]+(?:e poi|e dopo|poi|dopo|e quindi|quindi|and then|then|e|ed|and)[\s,]+",
                                                        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Literal = new Regex(@"^(?:scrivi|digita|aggiungi|write|type|add)\b[^:«""“]*(?::\s*(?<t>.+)|[«""“](?<t>[^»""”]+)[»""”]\s*)\z",
                                                          RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex Writes = new Regex(@"^(?:scrivi|digita|write|type)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // "apri Excel, crea una tabella e salva" -> three goals. What follows a colon or a quote is text, never split.
        internal static List<string> Parts(string goal)
        {
            var parts = new List<string>();
            int start = 0;
            var lead = Intent.Lead(goal, null);
            foreach (Match joint in Regex.Matches(goal, Joint + @"|\s*[,;]\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                if (joint.Index < start) continue;
                string before = goal.Substring(start, joint.Index - start), after = goal.Substring(joint.Index + joint.Length);
                if (before.IndexOfAny(new[] { ':', '«', '"', '“' }) >= 0) break;
                if (before.Trim().Length == 0 || !(ModelRoute.StartsWithAction(after) || (parts.Count == 0 && lead != null && Opens(before) != null))) continue;
                parts.Add(before.Trim());
                start = joint.Index + joint.Length;
            }
            parts.Add(goal.Substring(start).Trim());
            return parts;
        }

        private static readonly Regex NotApp = new Regex(
            @"^(?:(?:il|la|lo|un|una|the|a|an) )?(?:nuov|new |menu|scheda|tab\b|file\b|cartell|folder|finestr|window|document|pagin|page\b|link\b|allegat|attachment)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // The app named by "apri Excel" alone, or null.
        private static string Opens(string part)
        {
            var intent = Intent.Parse(part);
            string name = (intent.Kind == "open" || intent.Kind == "switch") && intent.Argument != null ? intent.Argument.Trim() : "";
            return name.Length > 0 && name.Length <= Typing.MaxApp && !NotApp.IsMatch(name) ? Written(part, name) : null;
        }

        // The name with the user's own capitals: "Paint", not "paint".
        private static string Written(string part, string name)
        {
            int at = part.IndexOf(name, StringComparison.OrdinalIgnoreCase);
            return at < 0 ? name : part.Substring(at, name.Length);
        }

        private static readonly string[] Did = { "pressed ", "highlighted ", "asked the user to press " };

        // "pressed button Salva: Fatto: ho premuto «Salva»." -> the control or key, and whether it did something.
        private static string Pressed(string line, out bool worked)
        {
            worked = false;
            string lead = Did.FirstOrDefault(d => line.StartsWith(d, StringComparison.Ordinal));
            if (lead == null) return null;
            int colon = line.IndexOf(": ", StringComparison.Ordinal);
            string outcome = colon < 0 ? "" : line.Substring(colon + 2);
            worked = outcome.Length == 0 || new[] { "done", "user ", "Fatto", "Done" }.Any(w => outcome.StartsWith(w, StringComparison.Ordinal));
            return colon < 0 ? line.Substring(lead.Length) : line.Substring(lead.Length, colon - lead.Length);
        }

        private static bool Typed(string line) { return line.StartsWith("typed ", StringComparison.Ordinal) || line.StartsWith("asked the user to type ", StringComparison.Ordinal); }
        private static bool Opened(string line) { return line.StartsWith("opened ", StringComparison.Ordinal) || line.StartsWith("switched ", StringComparison.Ordinal); }

        private static string Label(PlanRequest.Item item) { return item.Role + " \"" + item.Name + "\""; }

        private static Dictionary<string, string> Controls(IEnumerable<PlanRequest.Item> items, string none)
        {
            var options = items.ToDictionary(i => i.Id, Label);
            options[None] = none;
            return options;
        }

        private static KeyValuePair<string, double> Top(Dictionary<string, double> answer)
        {
            var best = new KeyValuePair<string, double>(None, 0);
            foreach (var pair in answer) if (pair.Value > best.Value) best = pair;
            return best;
        }

        // Null when the model did not answer.
        internal static Result Next(PlanRequest request, Judge ask)
        {
            return request.Task ? Step(request, ask) : Point(request, ask);
        }

        private static Result Point(PlanRequest request, Judge ask)
        {
            var items = request.Items.Where(i => i.Enabled).Take(MaxControls).ToList();
            if (items.Count == 0) return new Result { Words = Words.Talk };
            var answer = ask("Application: " + request.App + "\nUser request: " + request.Text,
                "Which control does this directly? If none does it directly, which menu, tab or section leads to it?",
                Controls(items, "nothing listed is related to the request"));
            if (answer == null) return null;
            var best = Top(answer);
            if (best.Key == None) return new Result { Words = Words.Talk };
            return Pick("highlight", items.First(i => i.Id == best.Key), best.Value, request.English);
        }

        private static Result Step(PlanRequest request, Judge ask)
        {
            bool en = request.English;
            var history = request.History.ToList();
            bool opened = history.Any(Opened);
            var last = new Result { Plan = Say("done", en ? "Done. If something is missing, tell me." : "Fatto. Se manca qualcosa, dimmelo.") };
            foreach (string part in Parts(request.Goal))
            {
                string app = Opens(part);
                if (app != null)
                {
                    int at = history.FindIndex(Opened);
                    if (at >= 0) { history.RemoveRange(0, at + 1); continue; }
                    if (Typing.SameApp(app, request.App, "")) continue;
                    return Open(app, en);
                }
                var result = One(request, part, history, opened, ask);
                if (result == null || result.Plan == null || (string)result.Plan["action"] != "done") return result;
                last = result;
            }
            return last;
        }

        // One goal: what does it need, and has it already happened? The model never judges its own progress.
        private static Result One(PlanRequest request, string goal, List<string> history, bool opened, Judge ask)
        {
            bool en = request.English;
            var items = request.Items.Where(i => i.Enabled).Take(MaxControls).ToList();
            string state = "Application: " + request.App + "\nGoal: " + goal;
            var needs = new Dictionary<string, string>();
            if (request.MayType) needs["write"] = "write words, numbers or a search in the document or field";
            needs["command"] = "use a command of the application: a button, a menu, a section or a shortcut";
            needs["ask"] = "it cannot be done here: a password, a private detail or a decision of the user is missing";
            needs["open"] = "first open another application, because the goal names or needs one that is not this one";
            if (request.Files) needs["files"] = "find, open, move, copy or rename a file or a folder of the user";
            var answer = ask(state + "\nFocused control: " + (request.Focused.Length > 0 ? request.Focused : "(none)") + "\nControls in the window:\n" +
                (items.Count == 0 ? "(none, the window is empty)" : String.Join("\n", items.Select(i => "- " + Label(i)))), "What does the goal need first?", needs);
            if (answer == null) return null;
            double again;
            // Once an app was opened for this task, another one needs a clear reason.
            if (opened && answer.TryGetValue("open", out again) && again < OpenAgain) answer.Remove("open");
            string need = Top(answer).Key;
            if (need == "open") return Opens(goal) != null ? Open(Opens(goal), en) : new Result { Words = Words.App, Goal = goal };
            if (need == "files")
            {
                if (history.Any(h => h.EndsWith("nothing found", StringComparison.Ordinal))) return Stop(en);
                bool handled;
                int filed = history.FindIndex(h => Pressed(h, out handled) == null && !Typed(h) && h.EndsWith(": done", StringComparison.Ordinal));
                if (filed < 0) return new Result { Words = Words.File, Goal = goal };
                history.RemoveRange(0, filed + 1);
                return Finished(en);
            }
            if (need == "ask") return Stop(en);
            int typed = history.FindIndex(Typed);
            if (typed >= 0 && (need == "write" || Writes.IsMatch(goal))) { history.RemoveRange(0, typed + 1); return Finished(en); }
            if (need == "write")
            {
                var literal = Literal.Match(goal);
                string text = literal.Success ? literal.Groups["t"].Value.Trim() : "";
                if (text.Length == 0 || text.Length > Typing.MaxText) return new Result { Words = Words.Text, Goal = goal };
                var plan = Say("type", en ? "Writing it." : "Scrivo.");
                plan["text"] = text;
                if (request.Focused.Length == 0) plan["target"] = items.Where(i => i.Role == "edit").Select(i => i.Id).FirstOrDefault() ?? request.Items.First(i => i.Role == "edit").Id;
                return new Result { Plan = plan };
            }
            // Each part of a goal is one action, and the button or shortcut was chosen because it carries it out: once it
            // worked the part is finished. Menus, tabs and lists only lead there.
            int acted = history.FindIndex(Completes);
            if (acted >= 0)
            {
                history.RemoveRange(0, acted + 1);
                return Repeated(request);
            }
            return Command(request, state, items, history, ask);
        }

        private static bool Completes(string line)
        {
            bool worked;
            string what = Pressed(line, out worked);
            return worked && (what.StartsWith("button ", StringComparison.Ordinal) || what.StartsWith("checkbox ", StringComparison.Ordinal) ||
                what.StartsWith("radio ", StringComparison.Ordinal) || Shortcuts.ContainsKey(what));
        }

        private static Result Command(PlanRequest request, string state, List<PlanRequest.Item> items, List<string> history, Judge ask)
        {
            bool en = request.English;
            var keys = new Dictionary<string, double>();
            if (!request.Blank)
            {
                var options = new Dictionary<string, string>(Shortcuts);
                options[None] = "no shortcut does this";
                keys = ask(state, "Which keyboard shortcut carries out the goal?", options);
                if (keys == null) return null;
            }
            // Steps that changed nothing are not proposed twice.
            Func<Dictionary<string, double>, Func<string, string>, bool> done = (answer, name) => {
                for (int i = 0; i < history.Count; i++)
                {
                    bool worked;
                    string what = Pressed(history[i], out worked);
                    if (what == null) continue;
                    foreach (string id in answer.Keys.Where(k => k != None && name(k) == what).ToList())
                    {
                        if (!worked) answer.Remove(id);
                        else if (answer[id] >= SameStep) { history.RemoveRange(0, i + 1); return true; }
                    }
                }
                return false;
            };
            if (done(keys, k => k)) return Repeated(request);
            var key = Top(keys);
            var control = new KeyValuePair<string, double>(None, 0);
            if ((key.Key == None || key.Value < SureKey) && items.Count > 0)
            {
                var listed = ask(state, "Which control carries out the goal? If none does it directly, which menu, tab or section leads to it?",
                                 Controls(items, "nothing listed helps with the goal"));
                if (listed == null) return null;
                if (done(listed, k => { var item = items.First(i => i.Id == k); return item.Role + " " + item.Name; })) return Repeated(request);
                control = Top(listed);
            }
            if (key.Key != None && (control.Key == None || key.Value >= control.Value))
            {
                var plan = Say("keys", (en ? "I use the shortcut " : "Uso la scorciatoia ") + key.Key + ".");
                plan["keys"] = key.Key;
                plan["confidence"] = Sure(key.Value);
                return new Result { Plan = plan };
            }
            return control.Key == None ? Stop(en) : Pick("invoke", items.First(i => i.Id == control.Key), control.Value, en);
        }

        // The step already happened. A text field that now has the focus is a question for the user, like a file name.
        private static Result Repeated(PlanRequest request)
        {
            if (!request.Focused.StartsWith("edit ", StringComparison.Ordinal)) return Finished(request.English);
            string field = PlanRequest.Line(request.Focused.Substring(5), PlanRequest.MaxName);
            return new Result { Plan = Say("answer", (request.English ? "What should I write in “" : "Cosa scrivo in «") + field + (request.English ? "”?" : "»?")) };
        }

        private static string Sure(double value) { return value >= Clear ? "high" : value >= Weak ? "medium" : "low"; }

        // Lucy's own words: they say what she is about to do and never claim more than she knows.
        private static Dictionary<string, object> Say(string action, string say) { return MiniJson.Map("action", action, "say", say); }
        private static Result Finished(bool en) { return new Result { Plan = Say("done", en ? "Done. If something is missing, tell me." : "Fatto. Se manca qualcosa, dimmelo.") }; }
        private static Result Stop(bool en)
        {
            return new Result { Plan = Say("answer", en ? "I can’t find the next step here. Show me where to click, or tell me more." :
                "Qui non trovo il prossimo passo. Mostrami dove cliccare o dammi qualche dettaglio in più.") };
        }

        private static Result Open(string app, bool en)
        {
            var plan = Say("open", (en ? "Opening " : "Apro ") + PlanRequest.Line(app, Typing.MaxApp) + ".");
            plan["app"] = app;
            return new Result { Plan = plan };
        }

        private static Result Pick(string action, PlanRequest.Item item, double value, bool en)
        {
            string sure = Sure(value);
            if (sure == "low") action = "highlight"; // Unsure: point, never press.
            string name = (en ? "“" : "«") + item.Name + (en ? "”" : "»");
            var plan = Say(action, action == "invoke" ? (en ? "I press " : "Premo ") + name + "." :
                sure == "high" ? (en ? "Here it is: " : "Eccolo: ") + name + "." : (en ? "I would try " : "Proverei con ") + name + ".");
            plan["target"] = item.Id;
            plan["confidence"] = sure;
            return new Result { Plan = plan };
        }
    }
}
