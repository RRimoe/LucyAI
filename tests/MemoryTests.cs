using System;
using System.Collections.Generic;
using System.IO;

namespace LucyAI
{
    // 0.5 screen memory: ring buffer, debounce, privacy, time phrases, answers and the disk format.
    // No windows and no DPAPI: events are fake and the protector is a reversible stand-in.
    internal static class MemoryTests
    {
        private sealed class FakeProtector : IProtector
        {
            public byte[] Protect(byte[] data) { return Flip(data); }
            public byte[] Unprotect(byte[] data) { return data.Length > 0 && data[0] == 0x4C ? Flip(data) : null; }
            private static byte[] Flip(byte[] data)
            {
                var result = new byte[data.Length];
                for (int i = 0; i < data.Length; i++) result[i] = (byte)(data[i] ^ 0x37);
                return result;
            }
        }

        private static MemoryEvent Switch(int window, string app, string title)
        {
            return new MemoryEvent { Kind = MemoryEvent.Switch, Window = new IntPtr(window), Pid = (uint)window, App = app, Title = title };
        }

        private static bool Is(string text, string kind, string argument)
        {
            var intent = Intent.Parse(text);
            return intent.Kind == kind && intent.Argument == argument;
        }

        internal static void Run(Action<bool, string> check)
        {
            var now = new DateTime(2026, 12, 18, 10, 0, 0, DateTimeKind.Utc);
            var memory = new Memory();
            memory.Clock = delegate { return now; };
            check(memory.Mode == Memory.Ram && memory.Recording, "memory: RAM by default");

            // Ring buffer: count limit, then age limit.
            for (int i = 0; i < Memory.RamEvents + 30; i++)
            {
                now = now.AddSeconds(5);
                memory.Record(Switch(1 + i % 2, "app" + (i % 2), "Window " + i));
            }
            check(memory.Count == Memory.RamEvents, "memory: at most 200 events in RAM");
            now = now.AddMinutes(61);
            check(memory.Count == 0, "memory: events older than an hour expire");

            // Debounce: passing through a window, the same window twice, flapping dialogs.
            memory.Record(Switch(1, "WINWORD", "Report - Word")); now = now.AddSeconds(30);
            memory.Record(Switch(2, "explorer", "Downloads")); now = now.AddMilliseconds(300);
            memory.Record(Switch(1, "WINWORD", "Report - Word"));
            check(memory.Count == 1, "memory: Alt+Tab passing through is not a visit");
            now = now.AddSeconds(10);
            check(!memory.Record(Switch(1, "WINWORD", "Report - Word")), "memory: same window again ignored");
            var dialog = new MemoryEvent { Kind = MemoryEvent.Dialog, Window = new IntPtr(9), Pid = 1, App = "WINWORD", Title = "Microsoft Word", Message = "Il file è bloccato." };
            check(memory.Record(dialog), "memory: dialog recorded");
            now = now.AddMilliseconds(500);
            check(!memory.Record(new MemoryEvent { Kind = MemoryEvent.Dialog, Window = new IntPtr(9), Pid = 1, App = "WINWORD", Title = "Microsoft Word", Message = "Il file è bloccato." }),
                  "memory: same dialog twice is one event");
            memory.Record(new MemoryEvent { Kind = MemoryEvent.Open, Window = new IntPtr(5), Pid = 5, App = "notepad", Title = "a - Blocco note" });
            now = now.AddMilliseconds(400);
            check(!memory.Record(new MemoryEvent { Kind = MemoryEvent.Close, Window = new IntPtr(5), Pid = 5, App = "notepad", Title = "a - Blocco note" }) &&
                  memory.Count == 2, "memory: open and close at once cancel out");

            // Privacy: blocklist, private titles, user list, off mode.
            check(Memory.Private("KeePassXC", "x", null) && Memory.Private("1Password.exe", "", null), "memory: password managers are private");
            check(Memory.Private("chrome", "Gmail - Navigazione in incognito - Google Chrome", null) &&
                  Memory.Private("msedge", "Nuova scheda - [InPrivate] - Microsoft Edge", null) &&
                  Memory.Private("chrome", "Intesa Sanpaolo | Banca online", null) &&
                  Memory.Private("firefox", "Change password", null), "memory: private titles");
            check(Memory.Private("signal", "Signal", new[] { "Signal" }) && !Memory.Private("notepad", "Lista spesa - Blocco note", new[] { "Signal" }),
                  "memory: user's private apps");
            int before = memory.Count;
            now = now.AddSeconds(5);
            check(!memory.Record(Switch(7, "chrome", "Private Browsing - Mozilla Firefox")) && memory.Count == before, "memory: private window not recorded");
            check(Memory.Field("a\r\nb\t c", 10) == "a b c" && Memory.Field(new string('x', 200), 120).Length == 121, "memory: fields are one short line");
            check(Memory.Sentences("Uno. Due! Tre? Quattro.", 2) == "Uno. Due!" && Memory.Sentences("Senza punto", 2) == "Senza punto",
                  "memory: at most two sentences");

            // Time phrases, Italian and English, digits and words.
            check(TimePhrase.Ago("prima") == 0 && TimePhrase.Ago("before") == 0 && TimePhrase.Ago("poco fa") == 0, "time: before");
            check(TimePhrase.Ago("5 minuti fa") == 5 && TimePhrase.Ago("cinque minuti fa") == 5 && TimePhrase.Ago("five minutes ago") == 5, "time: five minutes ago");
            check(TimePhrase.Ago("venticinque minuti fa") == 25 && TimePhrase.Ago("ventuno minuti fa") == 21 &&
                  TimePhrase.Ago("twenty five minutes ago") == 25, "time: compound numbers");
            check(TimePhrase.Ago("mezz ora fa") == 30 && TimePhrase.Ago("half an hour ago") == 30 && TimePhrase.Ago("un ora fa") == 60 &&
                  TimePhrase.Ago("an hour ago") == 60 && TimePhrase.Ago("un quarto d ora fa") == 15 && TimePhrase.Ago("2 ore fa") == 120,
                  "time: half hour, hour, quarter");
            check(TimePhrase.Ago("un paio di minuti fa") == 2 && TimePhrase.Ago("a couple of minutes ago") == 2 &&
                  TimePhrase.Ago("circa dieci minuti fa") == 10, "time: couple and about");
            check(TimePhrase.Ago("ieri") == -1 && TimePhrase.Ago("banana minuti fa") == -1 && TimePhrase.Span("10 minuti") == 10 &&
                  TimePhrase.Span("ten minutes") == 10 && TimePhrase.Span("ora") == 60 && TimePhrase.Span("un ora e mezza") == 90 && TimePhrase.Span("ieri") == -1,
                  "time: spans and rejects");

            // Intents (new kinds only; everything else keeps its old meaning).
            check(Is("Lucy, torna alla finestra di prima", "previous", "") && Is("torna a quella di prima", "previous", "") &&
                  Is("torna al programma precedente", "previous", "") && Is("finestra precedente", "previous", ""), "intent: previous (it)");
            check(Is("Go back to the previous window", "previous", "") && Is("switch back", "previous", "") &&
                  Is("switch to the last app", "previous", "") && Is("previous window", "previous", ""), "intent: previous (en)");
            check(Is("torna indietro", "do", "back") && Is("go back", "do", "back") && Is("torna a Chrome", "switch", "chrome"),
                  "intent: back and switch unchanged");
            check(Is("cosa diceva l'errore?", "error", "") && Is("Cosa c'era scritto nell'errore di prima?", "error", "") &&
                  Is("rileggimi il messaggio", "error", "") && Is("what did the error say?", "error", "") &&
                  Is("read me the error again", "error", ""), "intent: error");
            check(Is("che programma avevo aperto prima?", "earlier", "0") &&
                  Is("Come si chiamava il programma che avevo aperto cinque minuti fa?", "earlier", "5") &&
                  Is("che app usavo mezz'ora fa", "earlier", "30") && Is("What app did I have open 5 minutes ago?", "earlier", "5") &&
                  Is("which window was I using an hour ago", "earlier", "60") && Is("dov'ero dieci minuti fa?", "earlier", "10"), "intent: earlier");
            check(Is("cosa ho fatto negli ultimi 10 minuti?", "recap", "10") && Is("cosa ho fatto nell'ultima ora", "recap", "60") &&
                  Is("cosa ho fatto?", "recap", "0") && Is("What did I do in the last 10 minutes?", "recap", "10") &&
                  Is("what have I been doing", "recap", "0") && Is("riassunto dell'ultima mezz'ora", "recap", "30"), "intent: recap");
            check(Is("dov'è salva", "guide", "salva") && Is("cosa posso cliccare qui", "list", "") && Is("che app è", "app", ""),
                  "intent: older phrases unchanged");

            // Answers from fake events.
            Lang.English = false;
            var timeline = new Memory();
            var clock = new DateTime(2026, 12, 18, 9, 0, 0, DateTimeKind.Utc);
            timeline.Clock = delegate { return clock; };
            timeline.Record(Switch(1, "chrome", "Meteo - Google Chrome")); clock = clock.AddMinutes(3);
            timeline.Record(Switch(2, "EXCEL", "Budget.xlsx - Excel")); clock = clock.AddMinutes(4);
            timeline.Record(new MemoryEvent { Kind = MemoryEvent.Dialog, Window = new IntPtr(20), Pid = 2, App = "EXCEL", Title = "Microsoft Excel",
                Message = "Impossibile salvare il file. Il disco è pieno. Liberare spazio e riprovare." }); clock = clock.AddMinutes(1);
            timeline.Record(Switch(3, "WINWORD", "Lettera - Word")); clock = clock.AddMinutes(2);
            check(timeline.Previous(new IntPtr(3), null).App == "EXCEL", "memory: previous window");
            check(timeline.Previous(new IntPtr(3), delegate(MemoryEvent e) { return e.App != "EXCEL"; }).App == "chrome", "memory: previous skips closed windows");
            check(timeline.AnswerError() == "L’ultimo avviso, «Microsoft Excel» di EXCEL, diceva: «Impossibile salvare il file. Il disco è pieno.»",
                  "memory: error answer " + timeline.AnswerError());
            check(timeline.AnswerEarlier(6, new IntPtr(3)) == "6 minuti fa eri in Excel: «Budget.xlsx - Excel».", "memory: earlier answer " + timeline.AnswerEarlier(6, new IntPtr(3)));
            check(timeline.AnswerEarlier(0, new IntPtr(3)).StartsWith("Prima eri in Excel"), "memory: just before");
            check(timeline.AnswerEarlier(45, new IntPtr(3)) == "Non ho ricordi di quel momento." &&
                  timeline.AnswerEarlier(90, new IntPtr(3)) == "Non ricordo così indietro: tengo solo l’ultima ora.", "memory: too far back");
            check(timeline.AnswerRecap(10) == "Negli ultimi 10 minuti hai usato: Google Chrome, Excel, Word.", "memory: recap " + timeline.AnswerRecap(10));
            check(timeline.AnswerRecap(5) == "Negli ultimi 5 minuti hai usato: Excel, Word.", "memory: recap includes the window already open " + timeline.AnswerRecap(5));
            Lang.English = true;
            check(timeline.AnswerPrevious(timeline.Previous(new IntPtr(3), null)).StartsWith("Before this you were in Excel: “Budget.xlsx - Excel”. To go back press Alt + Tab"),
                  "memory: previous answer in English");
            check(timeline.AnswerRecap(0).StartsWith("In the last hour you used: Google Chrome"), "memory: recap of everything");
            timeline.Apply(Memory.Off, null);
            check(timeline.Count == 0 && !timeline.Record(Switch(4, "x", "y")) && timeline.AnswerError() == Memory.Disabled(),
                  "memory: off forgets and records nothing");
            Lang.English = false;

            // Disk format: encrypted lines, 24 h, damaged lines skipped, mode changes delete the file.
            string folder = Path.Combine(Path.GetTempPath(), "lucy-memory-" + Guid.NewGuid().ToString("N"));
            try
            {
                string path = Path.Combine(folder, @"LucyAI\memory.jsonl");
                var protector = new FakeProtector();
                var store = new MemoryStore(path, protector);
                var sample = new MemoryEvent { Utc = clock, Kind = MemoryEvent.Dialog, App = "EXCEL", Title = "Errore \"grave\"", Message = "Riga 1\nRiga 2" };
                var back = MemoryStore.Deserialize(MemoryStore.Serialize(sample));
                check(back != null && back.Utc == clock && back.Kind == MemoryEvent.Dialog && back.Title == "Errore \"grave\"" &&
                      back.Message == "Riga 1 Riga 2" && back.Window == IntPtr.Zero, "memory disk: JSON round trip");
                check(MemoryStore.Deserialize("{\"t\":\"x\",\"k\":\"switch\",\"app\":\"a\",\"title\":\"b\"}") == null &&
                      MemoryStore.Deserialize("{\"t\":\"2026-12-18T09:00:00.000Z\",\"k\":\"keys\",\"app\":\"a\",\"title\":\"b\"}") == null,
                      "memory disk: bad time or kind rejected");
                check(!store.Line(sample).Contains("EXCEL"), "memory disk: lines are not plain text");

                var saving = new Memory();
                var t = clock;
                saving.Clock = delegate { return t; };
                saving.Apply(Memory.Disk, store);
                check(saving.MaxEvents == Memory.DiskEvents && saving.MaxAge == Memory.DiskAge, "memory disk: keeps a day");
                saving.Record(Switch(1, "chrome", "Meteo - Google Chrome")); t = t.AddMinutes(2);
                saving.Record(Switch(2, "EXCEL", "Budget.xlsx - Excel")); t = t.AddMinutes(2);
                File.AppendAllText(path, "not base64!\n" + Convert.ToBase64String(new byte[] { 1, 2, 3 }) + "\n");
                var loaded = store.Load(t.AddHours(-24));
                check(loaded.Count == 2 && loaded[0].App == "chrome" && loaded[1].Title == "Budget.xlsx - Excel", "memory disk: load skips damaged lines");
                check(store.Load(t.AddMinutes(-3)).Count == 1, "memory disk: older than the limit is dropped");

                var restarted = new Memory();
                var later = t.AddHours(3);
                restarted.Clock = delegate { return later; };
                restarted.Apply(Memory.Disk, new MemoryStore(path, protector));
                check(restarted.Count == 2 && restarted.AnswerRecap(0).Contains("Excel"), "memory disk: restored after a restart");
                restarted.Forget();
                check(restarted.Count == 0 && !File.Exists(path), "memory disk: forget everything deletes the file");
                restarted.Record(Switch(5, "notepad", "a - Blocco note"));
                check(File.Exists(path), "memory disk: recreated by the next event");
                restarted.Apply(Memory.Ram, null);
                check(!File.Exists(path) && restarted.Count == 1, "memory disk: back to RAM deletes the file, keeps RAM");
                check(new MemoryStore(path, new FakeProtector()).Load(DateTime.MinValue).Count == 0, "memory disk: missing file is empty");
            }
            finally
            {
                try { Directory.Delete(folder, true); } catch (Exception) { }
            }
        }
    }
}
