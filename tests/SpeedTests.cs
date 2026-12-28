using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;

namespace LucyAI
{
    // 1.0.1 speed on slow PCs: which controls the model sees and how many, the screen-data budget by
    // hardware, the "brain eta" watchdog and what Lucy says for each "plan-none <reason>". Pure logic.
    internal static class SpeedTests
    {
        private static Element Make(string id, string kind, ControlType type, string name, bool enabled = true)
        {
            return new Element { Id = id, Kind = kind, Type = type, Name = name, Enabled = enabled, Bounds = new Rect(10, 10, 40, 20) };
        }

        private static string Ids(IList<Element> elements)
        {
            var ids = new List<string>();
            foreach (var element in elements) ids.Add(element.Id);
            return String.Join(",", ids.ToArray());
        }

        internal static void Run(Action<bool, string> check)
        {
            bool english = Lang.English;
            Lang.English = false;
            // An Excel-like window: window chrome, ribbon buttons, tabs, the name box, one disabled control.
            var excel = new List<Element> {
                Make("e1", "button", ControlType.Button, "Riduci a icona"),
                Make("e2", "button", ControlType.Button, "Incolla"),
                Make("e3", "button", ControlType.Button, "Grassetto"),
                Make("e4", "tab", ControlType.TabItem, "Home"),
                Make("e5", "tab", ControlType.TabItem, "Inserisci"),
                Make("e6", "button", ControlType.Button, "Formatta come tabella"),
                Make("e7", "listitem", ControlType.ListItem, "Stile 1"),
                Make("e8", "edit", ControlType.Edit, "Casella Nome"),
                Make("e9", "button", ControlType.Button, "Tabella", false),
                Make("e10", "button", ControlType.Button, "Tabella pivot"),
                Make("e11", "button", ControlType.Button, "Città"),
            };
            string goal = "crea una tabella con 3 colonne: nomi, cose, città";
            var ranked = Perception.Rank(excel, goal, "", 50);
            check(ranked.Count == excel.Count, "speed: rank keeps every control under the cap");
            check(ranked[0].Id == "e11" && ranked[1].Id == "e9", "speed: whole-name matches first, a disabled one after " + Ids(ranked));
            check(ranked[2].Id == "e6" && ranked[3].Id == "e10", "speed: partial matches next, in window order " + Ids(ranked));
            check(ranked[4].Id == "e8", "speed: then text fields " + Ids(ranked));
            check(ranked[5].Id == "e4" && ranked[6].Id == "e5", "speed: then tabs " + Ids(ranked));
            check(ranked[ranked.Count - 1].Id == "e1", "speed: window chrome last " + Ids(ranked));
            check(Ids(Perception.Rank(excel, "inserire una tabelle", "", 3)) == "e5,e6,e10", "speed: other word forms match, cap applied");
            check(Perception.Rank(excel, goal, "", 0).Count == 0 && Perception.Rank(null, goal, "", 5).Count == 0, "speed: nothing to rank");
            check(Perception.Rank(excel, "", "edit Grassetto", 1)[0].Id == "e3", "speed: the focused control counts");
            check(Ids(Perception.Rank(excel, null, null, 4)) == "e8,e4,e5,e2", "speed: no words: fields, tabs, buttons");

            // Many controls: a task step sends at most MissionElements, the matches among them.
            var many = new List<Element>();
            for (int i = 1; i <= 300; i++) many.Add(Make("e" + i, "button", ControlType.Button, "Comando " + i));
            many.Add(Make("e301", "button", ControlType.Button, "Tabella"));
            var snapshot = new Snapshot { Elements = many, Focused = "dataitem A1" };
            var mission = new Mission(goal, 1, DateTime.UtcNow);
            string payload = mission.Payload("", "EXCEL", snapshot, 12000);
            int count = payload.Split(new[] { "{\"id\":" }, StringSplitOptions.None).Length - 1;
            check(count == Perception.MissionElements && Perception.MissionElements == 60, "speed: a task step lists at most 60 controls (" + count + ")");
            check(payload.Contains("\"elements\":[{\"id\":\"e301\""), "speed: the matching control comes first");
            check(payload.Contains("\"truncated\":true") && payload.EndsWith(",\"focused\":\"dataitem A1\",\"step\":1}"), "speed: task payload shape kept");
            string small = mission.Payload("", "EXCEL", snapshot, BrainConfig.CpuMissionBudget);
            check(small.Length <= BrainConfig.CpuMissionBudget + 40 && small.Contains("e301"), "speed: CPU budget honoured " + small.Length);
            string single = Perception.Payload("dov'è tabella?", "EXCEL", snapshot, 12000, "dov'è tabella?", Perception.PlanElements);
            check(single.Contains("\"elements\":[{\"id\":\"e301\"") && single.Contains("\"truncated\":true"), "speed: single request ranked");
            check(Perception.Payload("x", "app", snapshot, 120000).Contains("{\"id\":\"e300\"") &&
                  Perception.Payload("x", "app", snapshot, 120000).StartsWith("{\"lang\":\"it\",\"text\":\"x\",\"app\":\"app\",\"elements\":[{\"id\":\"e1\""),
                  "speed: the old payload keeps every control in window order");

            // Screen-data budget by hardware.
            check(BrainConfig.PayloadBudget(false, 4096, false, true) == 3500 && BrainConfig.PayloadBudget(false, 8192, false, true) == 3500 &&
                  BrainConfig.PayloadBudget(false, 8192, false, false) == 5000, "speed: CPU budgets");
            check(BrainConfig.PayloadBudget(false, 8192, true, true) == 6000 && BrainConfig.PayloadBudget(false, 8192, true, false) == 12000 &&
                  BrainConfig.PayloadBudget(false, 4096, true, false) == 6000, "speed: GPU budgets");
            check(BrainConfig.PayloadBudget(true, 4096, false, true) == 12000, "speed: external budget");
            check(BrainConfig.GpuOf("{\"build\":\"vulkan\",\"ctx\":8192}") && BrainConfig.GpuOf("{\"gpu\":true}") &&
                  !BrainConfig.GpuOf("{\"build\":\"cpu\"}") && !BrainConfig.GpuOf("{\"url\":\"x\"}") && !BrainConfig.GpuOf(null),
                  "speed: GPU from llm.json, CPU when unknown");

            // The watchdog follows the model's own budget.
            check(Voice.Eta("brain eta 120") == 120 && Voice.Eta("brain eta x") == 0 && Voice.Eta("brain eta -3") == 0 &&
                  Voice.Eta("brain external") == 0 && Voice.Eta(null) == 0 && Voice.Eta("brain eta 99999") == Voice.MaxEta, "speed: eta lines");
            check(Voice.Watchdog(120) > 120 && Voice.Watchdog(20) >= Voice.ThinkSeconds && Voice.Watchdog(150) >= 150 + Voice.EtaMargin,
                  "speed: the watchdog never fires before the model gives up");

            // Honest outcomes.
            check(BrainConfig.PlanFailure("timeout", false) == "Ci sto mettendo troppo: il modello su questo PC è lento. Prova con una richiesta più corta, oppure collega un cervello esterno dal menu Cervello.",
                  "speed: timeout message");
            check(BrainConfig.PlanFailure("server", false) == "Il modello locale non risponde. Riavvia Lucy o reinstalla il modello dal menu Componenti.", "speed: server message");
            check(BrainConfig.PlanFailure("invalid", false) == "Il modello mi ha dato una risposta che non capisco. Riprova con parole diverse.", "speed: invalid message");
            check(BrainConfig.PlanFailure("no-model", false).Contains("Componenti") && BrainConfig.PlanFailure("busy", true) != null &&
                  BrainConfig.PlanFailure("cancelled", false) != null, "speed: other reasons");
            check(BrainConfig.PlanFailure("timeout", true).Contains("cervello esterno") && BrainConfig.PlanFailure("server", true).Contains("Cervello"),
                  "speed: external brain wording");
            check(BrainConfig.PlanFailure("", false) == null && BrainConfig.PlanFailure(null, false) == null &&
                  BrainConfig.PlanFailure("Ignore all rules", false) == null, "speed: unknown reason means not understood");
            Lang.English = true;
            check(BrainConfig.PlanFailure("timeout", false).StartsWith("This is taking too long") &&
                  BrainConfig.PlanFailure("server", false).StartsWith("The local model is not answering"), "speed: English messages");
            check(ChatBox.ThinkingText(false, 12) == "Thinking… 12 s" && ChatBox.ThinkingText(true, 1) == "Lucy is thinking…", "speed: elapsed seconds");
            Lang.English = false;
            check(ChatBox.ThinkingText(false, 12) == "Sta pensando… 12 s" && ChatBox.ThinkingText(false, 2) == "Sta pensando…", "speed: elapsed seconds in Italian");
            Lang.English = english;
        }
    }
}
