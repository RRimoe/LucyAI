using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;

namespace LucyAI
{
    // 0.6 multi-step tasks: compound commands, hand-over words and the mission request for the model.
    internal static class MissionTests
    {
        private static string Kinds(List<Intent> parts)
        {
            if (parts == null) return "null";
            var kinds = new List<string>();
            foreach (var part in parts) kinds.Add(part.Kind + ":" + part.Argument);
            return String.Join("|", kinds.ToArray());
        }

        internal static void Run(Action<bool, string> check)
        {
            check(Intent.Parse("Vabbè, fallo tu").Kind == "takeover", "takeover: vabbè fallo tu");
            check(Intent.Parse("You do it").Kind == "takeover", "takeover: you do it");
            check(Intent.Parse("Fallo").Kind == "yes", "fallo alone still confirms");
            check(Intent.Parse("Aspetta").Kind == "wait", "wait");
            check(Intent.Parse("Hold on").Kind == "wait", "wait: hold on");
            check(Intent.Parse("Vai avanti").Kind == "continue", "continue: vai avanti");
            check(Intent.Parse("Keep going").Kind == "continue", "continue: keep going");
            check(Intent.Parse("Aspetta, lo preferisco a torta").Kind == "unknown", "a correction is not a command");

            check(Intent.IsHowTo("Come faccio a creare un grafico?"), "how-to: come faccio");
            check(Intent.IsHowTo("Lucy, how do I add a chart?"), "how-to: how do I");
            check(!Intent.IsHowTo("Dov'è il pulsante Salva?"), "where is: not a how-to");

            check(Kinds(Intent.Split("Apri Blocco note e ingrandisci")) == "open:blocco note|do:maximize", "compound: open and maximize");
            check(Kinds(Intent.Split("Scorri giù e poi copia")) == "do:scroll-down|do:copy", "compound: e poi");
            check(Kinds(Intent.Split("Clicca Inserisci, poi clicca Grafico")) == "click:inserisci|click:grafico", "compound: two clicks");
            check(Kinds(Intent.Split("Open Notepad and then maximize")) == "open:notepad|do:maximize", "compound in English");
            check(Intent.Split("Apri Bianco e nero") == null, "a name with e stays whole");
            check(Intent.Split("Dov'è Salva e Stampa?") == null, "questions are not chained");
            check(Intent.Split("Ingrandisci") == null, "single command is not a chain");
            check(Intent.Split("chiudi e chiudi e chiudi e chiudi e chiudi") == null, "at most four parts");

            var mission = new Mission("Come faccio a creare un grafico?", 42, new DateTime(2026, 12, 19, 6, 0, 0, DateTimeKind.Utc));
            check(mission.Number == 1 && !mission.Expired(new DateTime(2026, 12, 19, 6, 4, 0, DateTimeKind.Utc)), "new mission");
            check(!mission.Expired(new DateTime(2026, 12, 19, 6, 9, 0, DateTimeKind.Utc)) &&
                  mission.Expired(new DateTime(2026, 12, 19, 6, 11, 0, DateTimeKind.Utc)), "mission expires after ten minutes");
            var tab = new Element { Id = "e3", Kind = "tab", Name = "Inserisci", Type = ControlType.TabItem, Enabled = true, Bounds = new Rect(1, 1, 5, 5) };
            mission.Step = Mission.Describe("highlighted", tab);
            mission.Record("user clicked it");
            check(mission.History.Count == 1 && mission.History[0] == "highlighted tab Inserisci: user clicked it" && mission.Step == "", "step recorded");
            mission.Step = "pressed button X";
            mission.Refine("Aspetta, lo preferisco a torta");
            check(mission.Goal == "Come faccio a creare un grafico? — lo preferisco a torta" && mission.Step == "", "correction refines the goal");
            string payload = mission.Payload("", "Excel", null, 12000);
            check(payload.StartsWith("{\"lang\":", StringComparison.Ordinal) && payload.EndsWith(",\"step\":2}", StringComparison.Ordinal), "payload shape");
            check(payload.Contains("\"history\":[\"highlighted tab Inserisci: user clicked it\"]"), "payload history");
            check(payload.Contains("\"goal\":\"Come faccio a creare un grafico? — lo preferisco a torta\""), "payload goal");
            check(!mission.Stuck && !payload.Contains("stuck"), "1.1 brain: not stuck after one step");
            var circle = new Mission("salva il file", 1, DateTime.UtcNow);
            circle.Step = "pressed button Salva"; circle.Record("failed");
            circle.Step = "pressed button Salva"; circle.Record("failed");
            check(circle.Stuck && circle.Payload("", "Excel", null, 12000).EndsWith(",\"stuck\":true,\"step\":3}", StringComparison.Ordinal),
                  "1.1 brain: the same step and outcome twice is stuck");
            circle.Step = "pressed ctrl+s"; circle.Record("");
            check(!circle.Stuck, "1.1 brain: a different step is not stuck");
            for (int i = 0; i < 25; i++) { mission.Step = "pressed button " + i; mission.Record("ok"); }
            check(mission.History.Count == Mission.MaxSteps && Mission.MaxSteps == 20 && mission.Expired(DateTime.UtcNow), "at most twenty steps");
            mission.Record(new string('x', 500));
            check(mission.History[mission.History.Count - 1].Length == Mission.MaxHistory, "history entries are bounded");
        }
    }
}
