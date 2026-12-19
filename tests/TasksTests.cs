using System;
using System.Collections.Generic;
using System.IO;

namespace LucyAI
{
    // 1.0 scheduled tasks: phrases (Italian and English, with a fixed "now"), next occurrences across
    // weekdays and daylight saving, the missed-task rule, the store and removal. No timers, no windows.
    internal static class TasksTests
    {
        // Central European rules, built in so the tests do not depend on the machine's time zones.
        internal static TimeZoneInfo Rome()
        {
            var start = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 5, DayOfWeek.Sunday);
            var end = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 5, DayOfWeek.Sunday);
            var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2000, 1, 1), new DateTime(9998, 12, 31), TimeSpan.FromHours(1), start, end);
            return TimeZoneInfo.CreateCustomTimeZone("Lucy Test Rome", TimeSpan.FromHours(1), "Lucy Test Rome", "CET", "CEST", new[] { rule });
        }

        private static DateTime At(int month, int day, int hour, int minute = 0, int year = 2026)
        {
            return new DateTime(year, month, day, hour, minute, 0);
        }

        internal static void Run(Action<bool, string> check)
        {
            bool english = Lang.English;
            Lang.English = false;
            var zone = Rome();
            var now = At(12, 16, 10); // Wednesday 16 December 2026, 10:00.
            Func<string, ScheduledTask> parse = delegate(string text) { return Tasks.Parse(text, now, zone); };
            Func<ScheduledTask, string, string, DateTime, string, bool> is_ = delegate(ScheduledTask t, string kind, string text, DateTime due, string repeat) {
                return t != null && t.Kind == kind && t.Text == text && t.Due == due && t.Repeat == repeat;
            };

            // One-off reminders.
            check(is_(parse("Ricordami alle 15 di chiamare Marco"), Tasks.Remind, "chiamare Marco", At(12, 16, 15), Tasks.Once), "tasks: ricordami alle 15");
            check(is_(parse("ricordami tra 10 minuti di togliere la pasta"), Tasks.Remind, "togliere la pasta", At(12, 16, 10, 10), Tasks.Once), "tasks: tra 10 minuti");
            check(is_(parse("tra dieci minuti ricordami di girare il sugo"), Tasks.Remind, "girare il sugo", At(12, 16, 10, 10), Tasks.Once), "tasks: tra dieci minuti, spoken");
            check(is_(parse("Lucy, ricordami tra un’ora e mezza di uscire"), Tasks.Remind, "uscire", At(12, 16, 11, 30), Tasks.Once), "tasks: tra un'ora e mezza");
            check(is_(parse("ricordami domani alle 9 la riunione"), Tasks.Remind, "la riunione", At(12, 17, 9), Tasks.Once), "tasks: domani alle 9");
            check(is_(parse("remind me at 3 pm to call Marco"), Tasks.Remind, "call Marco", At(12, 16, 15), Tasks.Once), "tasks: remind me at 3 pm");
            check(is_(parse("Remind me in 20 minutes to stretch."), Tasks.Remind, "stretch", At(12, 16, 10, 20), Tasks.Once), "tasks: remind me in 20 minutes");
            check(is_(parse("ricordami alle tre e mezza di prendere il caffè"), Tasks.Remind, "prendere il caffè", At(12, 16, 15, 30), Tasks.Once), "tasks: alle tre e mezza (afternoon)");
            check(is_(parse("ricordami alle 15 e 30 di scrivere a Anna"), Tasks.Remind, "scrivere a Anna", At(12, 16, 15, 30), Tasks.Once), "tasks: alle 15 e 30");
            check(is_(parse("ricordami alle 15:45 la telefonata"), Tasks.Remind, "la telefonata", At(12, 16, 15, 45), Tasks.Once), "tasks: alle 15:45");
            check(is_(parse("ricordami alle 9 di sera di chiudere il gas"), Tasks.Remind, "chiudere il gas", At(12, 16, 21), Tasks.Once), "tasks: alle 9 di sera");
            check(is_(parse("ricordami di chiamare Marco alle 15"), Tasks.Remind, "chiamare Marco", At(12, 16, 15), Tasks.Once), "tasks: time at the end");
            check(is_(parse("remind me to call Marco tomorrow"), Tasks.Remind, "call Marco", At(12, 17, 9), Tasks.Once), "tasks: tomorrow, default 9");
            check(is_(parse("remind me at half past three to leave"), Tasks.Remind, "leave", At(12, 16, 15, 30), Tasks.Once), "tasks: half past three");
            check(is_(parse("ricordami lunedì alle 10 di pagare l'affitto"), Tasks.Remind, "pagare l'affitto", At(12, 21, 10), Tasks.Once), "tasks: next Monday");
            check(is_(parse("ricordami a mezzogiorno di pranzare"), Tasks.Remind, "pranzare", At(12, 16, 12), Tasks.Once), "tasks: mezzogiorno");
            check(is_(Tasks.Parse("ricordami alle nove meno un quarto di uscire", At(12, 16, 8), zone), Tasks.Remind, "uscire", At(12, 16, 8, 45), Tasks.Once), "tasks: nove meno un quarto");
            check(is_(parse("ricordami alle 8 di comprare il pane"), Tasks.Remind, "comprare il pane", At(12, 16, 20), Tasks.Once), "tasks: 8 already past today means 20");
            check(is_(parse("ricordami alle 7 di mattina di correre"), Tasks.Remind, "correre", At(12, 17, 7), Tasks.Once), "tasks: 7 di mattina already past means tomorrow");

            check(is_(parse("Ehi Lucy, ogni giorno alle 13 ricordami «pranzo»"), Tasks.Remind, "pranzo", At(12, 16, 13), Tasks.Daily), "tasks: quotes around the words dropped");
            check(Tasks.Confirmation(parse("ricordami stasera di chiamare la mamma"), now) == "Va bene, oggi alle 18:00 ti ricordo: chiamare la mamma.", "tasks: stasera, default 18");

            // Repeats.
            check(is_(parse("ogni giorno alle 9 esegui la procedura posta"), Tasks.Procedure, "posta", At(12, 17, 9), Tasks.Daily), "tasks: daily procedure");
            check(is_(parse("ogni mattina alle 8:30 ricordami di prendere le medicine"), Tasks.Remind, "prendere le medicine", At(12, 17, 8, 30), Tasks.Daily), "tasks: ogni mattina alle 8:30");
            check(is_(parse("nei giorni feriali alle 18 ricordami di staccare"), Tasks.Remind, "staccare", At(12, 16, 18), Tasks.Weekdays), "tasks: giorni feriali");
            check(is_(parse("every day at 9 run the procedure mail"), Tasks.Procedure, "mail", At(12, 17, 9), Tasks.Daily), "tasks: every day run procedure");
            var monday = parse("every Monday at 10 remind me to send the report");
            check(is_(monday, Tasks.Remind, "send the report", At(12, 21, 10), Tasks.Weekly) && monday.Day == DayOfWeek.Monday, "tasks: every Monday");
            check(is_(parse("ogni giorno alle 9 apri Outlook"), Tasks.Request, "apri Outlook", At(12, 17, 9), Tasks.Daily), "tasks: daily request");
            check(is_(parse("esegui la procedura posta ogni giorno alle 9"), Tasks.Procedure, "posta", At(12, 17, 9), Tasks.Daily), "tasks: schedule at the end");
            check(is_(parse("ogni sera alle 10 ricordami di spegnere il PC"), Tasks.Remind, "spegnere il PC", At(12, 16, 22), Tasks.Daily), "tasks: ogni sera alle 10");

            // Requests: handed to Heard() later, only when the user says yes.
            check(is_(Tasks.Parse("alle 9 apri Outlook", At(12, 16, 8), zone), Tasks.Request, "apri Outlook", At(12, 16, 9), Tasks.Once), "tasks: alle 9 apri Outlook");
            check(is_(parse("open Notepad in 5 minutes"), Tasks.Request, "open Notepad", At(12, 16, 10, 5), Tasks.Once), "tasks: request with the time last");
            check(parse("alle 9 clicca Salva") == null, "tasks: clicks are not scheduled");
            check(parse("apri Outlook domani") == null, "tasks: a request needs a clock time");
            check(parse("ogni giorno esegui la procedura posta") == null, "tasks: a repeat needs a time");
            check(parse("ricordami di chiamare Marco") == null && Intent.Parse("ricordami di chiamare Marco").Kind == "schedule", "tasks: no time, Lucy asks when");
            check(parse("apri Outlook") == null && parse("") == null && parse(null) == null, "tasks: plain words are not tasks");

            // Intents, and no clash with older phrases.
            Func<string, string, string, bool> intent = delegate(string text, string kind, string argument) {
                var parsed = Intent.Parse(text);
                return parsed.Kind == kind && (argument == null || parsed.Argument == argument);
            };
            check(intent("ricordami alle 15 di chiamare Marco", "schedule", "ricordami alle 15 di chiamare Marco"), "tasks: intent schedule");
            check(intent("alle 9 apri Outlook", "schedule", null) && intent("every day at 9 run the procedure mail", "schedule", null), "tasks: intent schedule for actions");
            check(intent("quali promemoria ho?", "tasks", null) && intent("che compiti hai in programma?", "tasks", null) &&
                  intent("What reminders do I have?", "tasks", null) && intent("i miei promemoria", "tasks", null), "tasks: intent list");
            check(intent("cancella il promemoria 2", "forget-task", "2") && intent("cancella il promemoria Marco", "forget-task", "marco") &&
                  intent("delete reminder 2", "forget-task", "2") && intent("cancella il secondo promemoria", "forget-task", "secondo"), "tasks: intent forget one");
            check(intent("cancella tutti i promemoria", "forget-tasks", null) && intent("delete all reminders", "forget-tasks", null), "tasks: intent forget all");
            check(intent("ricorda la procedura come posta", "save-procedure", "posta") && intent("esegui la procedura posta", "run-procedure", "posta") &&
                  intent("cancella la procedura posta", "forget-procedure", "posta"), "tasks: procedure phrases unchanged");
            check(intent("apri Outlook", "open", "outlook") && intent("cosa ho fatto negli ultimi 10 minuti", "recap", "10") &&
                  intent("come faccio a salvare", "guide", null) && intent("sì", "yes", null), "tasks: other phrases unchanged");

            // Next occurrence.
            var daily = new ScheduledTask { Repeat = Tasks.Daily, Hour = 9 };
            check(Tasks.Next(daily, At(12, 16, 9), zone) == At(12, 17, 9) && Tasks.Next(daily, At(12, 16, 8, 59), zone) == At(12, 16, 9), "tasks: daily next");
            var weekdays = new ScheduledTask { Repeat = Tasks.Weekdays, Hour = 18 };
            check(Tasks.Next(weekdays, At(12, 18, 18), zone) == At(12, 21, 18) && Tasks.Next(weekdays, At(12, 19, 7), zone) == At(12, 21, 18), "tasks: weekdays skip the weekend");
            var weekly = new ScheduledTask { Repeat = Tasks.Weekly, Day = DayOfWeek.Monday, Hour = 10 };
            check(Tasks.Next(weekly, At(12, 21, 11), zone) == At(12, 28, 10) && Tasks.Next(weekly, At(12, 21, 9), zone) == At(12, 21, 10), "tasks: weekly next");
            // Daylight saving: 28 March 2027 has no 2:30; 31 October 2027 has two 2:30s.
            var night = new ScheduledTask { Repeat = Tasks.Daily, Hour = 2, Minute = 30 };
            check(Tasks.Next(night, At(3, 27, 3, 0, 2027), zone) == At(3, 28, 3, 0, 2027), "tasks: DST gap moves to the first valid minute");
            check(Tasks.Next(night, At(3, 28, 3, 0, 2027), zone) == At(3, 29, 2, 30, 2027), "tasks: back to 2:30 the day after");
            check(Tasks.Next(daily, At(3, 27, 9, 0, 2027), zone) == At(3, 28, 9, 0, 2027) && Tasks.Next(daily, At(10, 30, 9, 0, 2027), zone) == At(10, 31, 9, 0, 2027),
                  "tasks: wall-clock time kept across DST");
            check(Tasks.Elapsed(At(3, 28, 1, 30, 2027), At(3, 28, 3, 30, 2027), zone) == TimeSpan.FromHours(1) &&
                  Tasks.Elapsed(At(10, 31, 1, 30, 2027), At(10, 31, 3, 30, 2027), zone) == TimeSpan.FromHours(3), "tasks: elapsed real time across DST");
            check(is_(Tasks.Parse("ricordami tra 60 minuti di dormire", At(3, 28, 1, 30, 2027), zone), Tasks.Remind, "dormire", At(3, 28, 3, 30, 2027), Tasks.Once),
                  "tasks: relative time counts real minutes across DST");
            check(Tasks.Parse("ricordami domani alle 2:30 di notte di guardare il cielo", At(3, 27, 12, 0, 2027), zone).Due == At(3, 28, 3, 0, 2027), "tasks: one-off in the DST gap");

            // Due and missed tasks.
            var list = new List<ScheduledTask> {
                new ScheduledTask { Id = 1, Due = At(12, 16, 9, 59), Kind = Tasks.Remind, Text = "a" },
                new ScheduledTask { Id = 2, Due = At(12, 16, 8), Repeat = Tasks.Daily, Hour = 8, Kind = Tasks.Request, Text = "apri Outlook" },
                new ScheduledTask { Id = 3, Due = At(12, 15, 20), Kind = Tasks.Remind, Text = "old" },
                new ScheduledTask { Id = 4, Due = At(12, 15, 21), Repeat = Tasks.Daily, Hour = 21, Kind = Tasks.Remind, Text = "evening" },
                new ScheduledTask { Id = 5, Due = At(12, 16, 10, 1), Kind = Tasks.Remind, Text = "later" }
            };
            var expired = new List<ScheduledTask>();
            var fired = Tasks.Check(list, now, zone, expired);
            check(fired.Count == 2 && fired[0].Text == "a" && fired[1].Text == "apri Outlook" && fired[1].Due == At(12, 16, 8), "tasks: due and missed under 12 h fire once");
            check(expired.Count == 1 && expired[0].Text == "old", "tasks: a one-off missed by more than 12 h expires");
            check(list.Count == 3 && list[0].Text == "later" && list.Find(t => t.Id == 2).Due == At(12, 17, 8) && list.Find(t => t.Id == 4).Due == At(12, 16, 21),
                  "tasks: repeats rescheduled, one-offs removed");
            check(Tasks.Check(list, now, zone).Count == 0, "tasks: nothing fires twice");

            // Store.
            string folder = Path.Combine(Path.GetTempPath(), "LucyTasks" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(folder, "tasks.json");
            try
            {
                var saved = new List<ScheduledTask>();
                check(Tasks.Add(saved, parse("ogni lunedì alle 10 ricordami di fare la spesa \"bio\"")) &&
                      Tasks.Add(saved, parse("ricordami alle 15 di chiamare Marco")) && Tasks.Save(saved, path), "tasks: save");
                var back = Tasks.Load(path);
                check(back.Count == 2 && back[0].Text == "chiamare Marco" && back[1].Text == "fare la spesa \"bio\"" && back[1].Repeat == Tasks.Weekly &&
                      back[1].Day == DayOfWeek.Monday && back[1].Hour == 10 && back[1].Due == saved[1].Due && back[0].Id != back[1].Id, "tasks: round trip");
                File.WriteAllText(path, "{\"tasks\": [ {\"due\": ");
                check(Tasks.Load(path).Count == 0, "tasks: damaged file gives an empty list");
                File.WriteAllText(path, "\u0000\u00ff not json");
                check(Tasks.Load(path).Count == 0 && Tasks.Load(Path.Combine(folder, "missing.json")).Count == 0, "tasks: garbage and missing files");
                File.WriteAllText(path, new string(' ', Tasks.MaxBytes + 1));
                check(Tasks.Load(path).Count == 0, "tasks: oversized file ignored");
            }
            finally { try { Directory.Delete(folder, true); } catch (Exception) { } }
            var many = new List<object>();
            for (int i = 0; i < 70; i++)
                many.Add(MiniJson.Map("id", "1", "due", "2026-12-16T15:00:00", "repeat", "once", "kind", "remind", "text", new string('x', 500)));
            many.Add(MiniJson.Map("due", "2026-12-16T15:00:00", "kind", "explode", "text", "x"));
            var limited = Tasks.FromJson(MiniJson.Write(MiniJson.Map("tasks", many)));
            var ids = new HashSet<int>();
            foreach (var task in limited) ids.Add(task.Id);
            check(limited.Count == Tasks.MaxTasks && limited[0].Text.Length == Tasks.MaxText && ids.Count == Tasks.MaxTasks, "tasks: at most 50, text cut, ids unique");
            check(!Tasks.Add(limited, parse("ricordami alle 15 di chiamare Marco")), "tasks: the 51st is refused");
            check(Tasks.FromJson("{\"tasks\":[{\"due\":\"2026-12-16T15:00:00\",\"kind\":\"procedure\",\"text\":\"\"},{\"due\":\"x\",\"kind\":\"remind\"}]}").Count == 0,
                  "tasks: invalid entries skipped");

            // Removal by number, ordinal or words.
            var named = new List<ScheduledTask>();
            Tasks.Add(named, parse("ricordami alle 15 di chiamare Marco"));
            Tasks.Add(named, parse("ricordami alle 16 di chiamare Luca"));
            Tasks.Add(named, parse("ricordami alle 17 di scrivere a Marco Rossi"));
            check(Tasks.Find(named, "2") == 1 && Tasks.Find(named, "due") == 1 && Tasks.Find(named, "secondo") == 1 && Tasks.Find(named, "the third") == 2 &&
                  Tasks.Find(named, "ultimo") == 2, "tasks: find by number");
            check(Tasks.Find(named, "Luca") == 1 && Tasks.Find(named, "marco") == -2 && Tasks.Find(named, "rossi") == 2 && Tasks.Find(named, "9") == -1 &&
                  Tasks.Find(named, "pizza") == -1, "tasks: find by words");

            // Words.
            check(Tasks.Describe(new List<ScheduledTask>(), now).StartsWith("Non hai promemoria") &&
                  Tasks.Describe(named, now).Contains("2) oggi alle 16:00, promemoria «chiamare Luca»"), "tasks: list described");
            check(Tasks.Confirmation(parse("ogni giorno alle 9 apri Outlook"), now) == "Va bene. Ogni giorno alle 9:00 ti chiedo se fare «apri Outlook».", "tasks: confirmation");
            var outlook = Tasks.Parse("alle 9 apri Outlook", At(12, 16, 8), zone);
            check(Tasks.Question(outlook, At(12, 16, 9), zone).StartsWith("Sono le 9:00: vuoi che faccia «apri Outlook»?") &&
                  Tasks.Question(outlook, At(12, 16, 11), zone).StartsWith("Era in programma alle 9:00"), "tasks: question when due or late");
            Lang.English = true;
            check(Tasks.Reminder(named[0]) == "Reminder: chiamare Marco" && Tasks.When(monday, now) == "every Monday at 10:00 am", "tasks: English words");
            Lang.English = english;
        }
    }
}
