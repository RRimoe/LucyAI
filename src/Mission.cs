using System;
using System.Collections.Generic;
using System.Text;

namespace LucyAI
{
    // 0.6 multi-step tasks. A mission is one goal pursued step by step in the active app:
    //  - Level 0 (no model): a compound command, "apri Blocco note e ingrandisci", run as a queue;
    //  - Level 1 (local model): after every step Lucy reads the window again and asks the model for the
    //    single next step, with the goal and what was already done ("closed loop").
    // Every step goes through the same mode gate and safety checks as a single spoken command.
    internal sealed class Mission
    {
        internal const int MaxSteps = 20;
        internal const int MaxHistory = 120;
        internal static readonly TimeSpan Limit = TimeSpan.FromMinutes(10);

        internal string Goal = "";
        internal readonly List<string> History = new List<string>();
        internal Queue<Intent> Queue;   // Level 0 only: the remaining parts of a compound command.
        internal bool MayAct;           // The request asked for an action, so "invoke" plans may act (Act mode).
        internal bool Hands;            // The user said "fallo tu": Lucy presses the remaining steps herself.
        internal uint Pid;              // The app the mission belongs to: its dialogs keep it alive.
        internal DateTime Started;
        internal string Step = "";      // The step in progress, recorded when it ends.
        internal string StepControl = ""; // Its control name, kept for a saved procedure (0.7).
        internal readonly List<string> Controls = new List<string>();
        internal string App = "";
        // 1.0: after "apri Excel" (or a switch) the task follows the app it opened, until Until.
        internal string ExpectApp;      // The name that was opened; null when no app change is expected.
        internal uint ExpectPid;        // A switch knows the exact process.
        internal DateTime ExpectUntil;

        internal Mission(string goal, uint pid, DateTime now)
        {
            Goal = Clip(Target.Clean(goal), 300);
            Pid = pid;
            Started = now;
        }

        internal static Mission Compound(List<Intent> parts, string heard, uint pid, DateTime now)
        {
            var mission = new Mission(heard, pid, now);
            mission.Queue = new Queue<Intent>(parts);
            mission.MayAct = true;
            return mission;
        }

        internal int Number { get { return History.Count + 1; } }

        // 1.1 brain: the last two steps were the same (same step, same outcome): the planner is going in
        // circles. the model then asks the external brain, when the user allowed it, and says so.
        internal bool Stuck
        {
            get { return History.Count >= 2 && History[History.Count - 1] == History[History.Count - 2]; }
        }

        internal bool Expired(DateTime now)
        {
            return History.Count >= MaxSteps || now - Started > Limit;
        }

        // A correction while the task runs: "aspetta, lo preferisco a torta" refines the goal.
        internal void Refine(string words)
        {
            string extra = Target.Clean(words);
            string plain = Intent.Normalize(extra);
            foreach (string lead in new[] { "aspetta ", "anzi ", "no ", "wait ", "actually ", "no wait " })
                if (plain.StartsWith(lead, StringComparison.Ordinal) && extra.Length > lead.Length)
                {
                    extra = extra.Substring(extra.IndexOf(' ') + 1).TrimStart(',', ' ');
                    plain = plain.Substring(lead.Length);
                }
            Step = ""; // The step in progress is dropped: the plan changes.
            StepControl = "";
            if (extra.Length == 0) return;
            Goal = Clip(Goal + " — " + extra, 300);
        }

        internal void Record(string outcome)
        {
            outcome = outcome ?? "";
            string line = Target.Clean(Step.Length > 0 && outcome.Length > 0 ? Step + ": " + outcome : Step + outcome);
            Step = "";
            if (StepControl.Length > 0 && Controls.Count < Procedures.MaxSteps) Controls.Add(StepControl);
            StepControl = "";
            if (line.Length == 0) return;
            History.Add(Clip(line, MaxHistory));
            while (History.Count > MaxSteps) History.RemoveAt(0);
        }

        internal void Expect(string app, uint pid, DateTime until)
        {
            ExpectApp = app ?? "";
            ExpectPid = pid;
            ExpectUntil = until;
        }

        // Still waiting for the app it opened to come to the front.
        internal bool Waiting(DateTime now)
        {
            return ExpectApp != null && now <= ExpectUntil;
        }

        // The app never showed up in time.
        internal bool Missed(DateTime now)
        {
            return ExpectApp != null && now > ExpectUntil;
        }

        // Whether a new foreground window is the app the task opened or switched to.
        internal bool Accepts(uint pid, string process, string title, DateTime now)
        {
            if (!Waiting(now) || pid == 0) return false;
            if (ExpectPid != 0) return pid == ExpectPid;
            return Typing.SameApp(ExpectApp, process, title);
        }

        // The task now belongs to the new app: its dialogs and windows keep it alive.
        internal void Rebind(uint pid, string app)
        {
            Pid = pid;
            App = app ?? "";
            ExpectApp = null;
            ExpectPid = 0;
        }

        // The step about to happen: what the model is told afterwards, and the control a procedure keeps.
        internal void Begin(string verb, Element element)
        {
            Step = Describe(verb, element);
            StepControl = element == null ? "" : Procedures.CleanName(element.Name, Procedures.MaxStep);
        }

        // Describes a step for the model in plain English, like "highlighted tab Inserisci".
        internal static string Describe(string verb, Element element)
        {
            return element == null ? verb : verb + " " + (element.Kind ?? "control") + " " + element.Name;
        }

        // The request for the model: the usual payload plus goal, history and step (mission mode).
        internal string Payload(string words, string app, Snapshot snapshot, int budget)
        {
            var extra = new StringBuilder();
            extra.Append(",\"goal\":").Append(Json.Quote(Goal)).Append(",\"history\":[");
            for (int i = 0; i < History.Count; i++)
            {
                if (i > 0) extra.Append(',');
                extra.Append(Json.Quote(History[i]));
            }
            extra.Append(']');
            // 1.0: which control has the keyboard focus, so the model knows where typing goes.
            if (snapshot != null && !String.IsNullOrEmpty(snapshot.Focused))
                extra.Append(",\"focused\":").Append(Json.Quote(snapshot.Focused));
            if (Stuck) extra.Append(",\"stuck\":true"); // 1.1 brain
            extra.Append(",\"step\":").Append(Math.Min(Number, MaxSteps)).Append('}');
            // 1.0.1 speed: the controls that matter for the goal first, at most MissionElements of them.
            var context = new StringBuilder(Goal).Append(' ').Append(words ?? "");
            foreach (string step in History) context.Append(' ').Append(step);
            string body = Perception.Payload(words, app, snapshot, Math.Max(1000, budget - extra.Length),
                                             context.ToString(), Perception.MissionElements);
            return body.Substring(0, body.Length - 1) + extra;
        }

        private static string Clip(string text, int limit)
        {
            return text.Length <= limit ? text : text.Substring(0, limit);
        }
    }
}
