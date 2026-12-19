using System;
using System.Collections.Generic;
using System.IO;

namespace LucyAI
{
    // 1.1 sensors: the Governor's rules, download filters and naming, the size-stable rule with a fake
    // clock, repeated errors, clipboard shapes and gates, settings and phrases. No watchers, no windows.
    internal static class SensorsTests
    {
        internal static void Run(Action<bool, string> check)
        {
            bool english = Lang.English;
            Lang.English = false;
            try
            {
                GovernorRules(check);
                Downloads(check);
                Settle(check);
                Errors(check);
                Clipboard(check);
                SettingsKeys(check);
                Phrases(check);
            }
            finally { Lang.English = english; }
        }

        private static Proposal Download() { return new Proposal { Sensor = Sensor.Downloads, Kind = Proposal.MoveDocument, Text = "x" }; }

        private static void GovernorRules(Action<bool, string> check)
        {
            var now = new DateTime(2026, 12, 19, 10, 0, 0);
            var governor = new Governor { Clock = delegate { return now; } };
            check(!governor.Any && !governor.Offer(Download()), "sensors: everything off by default");
            governor.Downloads = true;
            check(governor.Block(Sensor.Errors, false, false, false, false) == "off", "sensors: a sensor that is off stays quiet");
            check(governor.Block(Sensor.Downloads, true, false, false, false) == "paused", "sensors: none while paused");
            check(governor.Block(Sensor.Downloads, false, true, false, false) == "busy", "sensors: none while busy");
            check(governor.Block(Sensor.Downloads, false, false, true, false) == "typing", "sensors: none while typing");
            check(governor.Block(Sensor.Downloads, false, false, false, true) == "fullscreen", "sensors: none in full-screen apps");
            check(governor.Offer(Download()), "sensors: offer accepted");
            check(governor.Take(false, false, true, false) == null && governor.Waiting != null, "sensors: typing defers, keeps the candidate");
            check(governor.Take(false, true, false, false) == null && governor.Waiting != null, "sensors: busy defers");
            check(governor.Take(false, false, false, false) != null && governor.Waiting == null, "sensors: delivered when free");
            check(!governor.Offer(Download()), "sensors: rate limit refuses a second proposal");
            now = now.AddMinutes(Governor.GapMinutes - 1);
            check(governor.Block(Sensor.Downloads, false, false, false, false) == "rate", "sensors: still within the half hour");
            now = now.AddMinutes(1);
            check(governor.Offer(Download()) && governor.Take(false, false, false, false) != null, "sensors: one more after 30 minutes");
            now = now.AddMinutes(Governor.GapMinutes);
            governor.Offer(Download());
            now = now.AddMinutes(Governor.FreshMinutes + 1);
            check(governor.Take(false, false, false, false) == null && governor.Waiting == null, "sensors: a stale candidate is dropped");
            governor.Offer(Download());
            governor.Set(Sensor.Downloads, false);
            check(governor.Waiting == null && governor.Take(false, false, false, false) == null, "sensors: disabling drops its candidate");
            governor.Set(Sensor.Downloads, true);
            governor.Offer(Download());
            governor.MuteToday();
            check(governor.MutedToday && governor.Waiting == null && !governor.Offer(Download()), "sensors: muted for today");
            now = now.AddDays(1);
            check(!governor.MutedToday && governor.Offer(Download()), "sensors: mute ends tomorrow");
            governor.Errors = true;
            governor.Offer(new Proposal { Sensor = Sensor.Errors, Kind = Proposal.Error });
            check(governor.Waiting.Sensor == Sensor.Errors, "sensors: newest candidate wins, one at a time");
        }

        private static void Downloads(Action<bool, string> check)
        {
            check(DownloadRules.Kind(@"C:\u\Downloads\Fattura.PDF") == DownloadRules.Document, "downloads: pdf is a document");
            check(DownloadRules.Kind("tabella.xlsx") == DownloadRules.Document && DownloadRules.Kind("lettera.docx") == DownloadRules.Document, "downloads: office documents");
            check(DownloadRules.Kind("setup.exe") == DownloadRules.Installer && DownloadRules.Kind("tool.msi") == DownloadRules.Installer, "downloads: installers");
            check(DownloadRules.Kind("foto.JPG") == DownloadRules.Image && DownloadRules.Kind("x.webp") == DownloadRules.Image, "downloads: images");
            check(DownloadRules.Kind("archivio.zip") == null && DownloadRules.Kind("film.mp4") == null && DownloadRules.Kind("noext") == null, "downloads: other types ignored");
            foreach (string partial in new[] { "a.pdf.crdownload", "a.pdf.part", "a.tmp", "a.partial", "Unconfirmed 123.crdownload", "~$doc.docx", ".hidden.pdf", "desktop.ini", "x.opdownload" })
                check(DownloadRules.Partial(partial) && DownloadRules.Kind(partial) == null, "downloads: partial ignored " + partial);
            check(!DownloadRules.Partial("relazione.pdf"), "downloads: finished file is not partial");

            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.Combine("D", "a.pdf"), Path.Combine("D", "a (2).pdf") };
            check(DownloadRules.FreeName("D", "a.pdf", taken.Contains) == Path.Combine("D", "a (3).pdf"), "downloads: collision-safe name");
            check(DownloadRules.FreeName("D", "b.pdf", taken.Contains) == Path.Combine("D", "b.pdf"), "downloads: free name kept");
            check(DownloadRules.Numbered("noext", 2) == "noext (2)" && DownloadRules.Numbered("x.tar.gz", 4) == "x.tar (4).gz", "downloads: numbering");
            check(DownloadRules.FreeName("D", "c.pdf", delegate { return true; }) == null, "downloads: gives up after 999");

            string root = Path.Combine(Path.GetTempPath(), "lucy-sensors-" + Guid.NewGuid().ToString("N"));
            try
            {
                string from = Path.Combine(root, "Downloads"), to = Path.Combine(root, "Documents");
                Directory.CreateDirectory(from);
                Directory.CreateDirectory(to);
                File.WriteAllText(Path.Combine(to, "f.pdf"), "old");
                string source = Path.Combine(from, "f.pdf");
                File.WriteAllText(source, "new");
                string moved = DownloadRules.Move(source, to);
                check(moved == Path.Combine(to, "f (2).pdf") && File.ReadAllText(Path.Combine(to, "f.pdf")) == "old" &&
                      File.ReadAllText(moved) == "new" && !File.Exists(source), "downloads: move never overwrites");
                check(DownloadRules.Move(source, to) == null, "downloads: a vanished file is not moved");
                check(DownloadRules.Inside(moved, to) && !DownloadRules.Inside(moved, from), "downloads: folder check");
                string old = Path.Combine(from, "old.pdf");
                File.WriteAllText(old, "x");
                check(!DownloadWatch.Eligible(old, DateTime.UtcNow.AddMinutes(5)), "downloads: files older than the watcher are untouched");
                check(DownloadWatch.Eligible(old, DateTime.UtcNow.AddMinutes(-5)), "downloads: a new finished file is eligible");
                File.WriteAllText(old + ".part", "");
                check(!DownloadWatch.Eligible(old, DateTime.UtcNow.AddMinutes(-5)), "downloads: placeholder next to .part waits");
                string empty = Path.Combine(from, "empty.pdf");
                File.WriteAllText(empty, "");
                check(!DownloadWatch.Eligible(empty, DateTime.UtcNow.AddMinutes(-5)), "downloads: empty file waits");
            }
            finally { try { Directory.Delete(root, true); } catch (Exception) { } }
        }

        private static void Settle(Action<bool, string> check)
        {
            var now = new DateTime(2026, 12, 19, 10, 0, 0);
            var settle = new SizeSettle(delegate { return now; });
            var sizes = new Dictionary<string, long> { { "a", 100 }, { "b", 0 } };
            Func<string, long> size = delegate(string p) { long v; return sizes.TryGetValue(p, out v) ? v : -1; };
            settle.Seen("a"); settle.Seen("b"); settle.Seen("a");
            check(settle.Count == 2 && settle.Ready(size).Count == 0, "settle: first look only records the size");
            now = now.AddSeconds(2);
            sizes["a"] = 200;
            check(settle.Ready(size).Count == 0, "settle: growing file is not ready");
            now = now.AddSeconds(2);
            check(settle.Ready(size).Count == 0, "settle: 2 s stable is not enough");
            now = now.AddSeconds(1.5);
            var ready = settle.Ready(size);
            check(ready.Count == 1 && ready[0] == "a", "settle: 3 s stable is ready");
            check(settle.Ready(size).Count == 0 && settle.Count == 1, "settle: ready once, then forgotten");
            now = now.AddSeconds(10);
            check(settle.Ready(size).Count == 0, "settle: empty file never ready");
            sizes.Remove("b");
            settle.Ready(size);
            check(settle.Count == 0, "settle: a vanished file is forgotten");
        }

        private static MemoryEvent Dialog(DateTime utc, string app, string title)
        {
            return new MemoryEvent { Kind = MemoryEvent.Dialog, Utc = utc, App = app, Title = title, Message = "Impossibile salvare." };
        }

        private static void Errors(Action<bool, string> check)
        {
            var now = new DateTime(2026, 12, 19, 10, 0, 0, DateTimeKind.Utc);
            var repeat = new ErrorRepeat();
            int count;
            var events = new List<MemoryEvent> {
                Dialog(now.AddMinutes(-9), "WINWORD", "Errore"), Dialog(now.AddMinutes(-5), "WINWORD", "Errore"),
                new MemoryEvent { Kind = MemoryEvent.Switch, Utc = now.AddMinutes(-4), App = "WINWORD", Title = "Errore" },
                Dialog(now.AddMinutes(-3), "EXCEL", "Errore")
            };
            check(repeat.Find(events, now, null, out count) == null, "errors: two of the same is not a repeat");
            events.Add(Dialog(now.AddMinutes(-1), "WINWORD", "Errore"));
            var found = repeat.Find(events, now, null, out count);
            check(found != null && found.App == "WINWORD" && count == 3, "errors: three in ten minutes");
            check(repeat.Find(events, now, null, out count) == null, "errors: not offered twice");
            var late = new ErrorRepeat();
            check(late.Find(events, now.AddMinutes(9.5), null, out count) == null, "errors: older ones fall out of the window");
            var hidden = new ErrorRepeat();
            var bank = new List<MemoryEvent> { Dialog(now, "mybank", "Avviso"), Dialog(now, "mybank", "Avviso"), Dialog(now, "mybank", "Avviso") };
            check(hidden.Find(bank, now, new[] { "MyBank" }, out count) == null, "errors: private apps respected");
            var keepass = new List<MemoryEvent> { Dialog(now, "KeePassXC", "Error"), Dialog(now, "KeePassXC", "Error"), Dialog(now, "KeePassXC", "Error") };
            check(hidden.Find(keepass, now, null, out count) == null, "errors: password managers never");
            check(ErrorRepeat.Key(Dialog(now, "A", "")) == "a|impossibile salvare", "errors: untitled dialog keyed by its message");
        }

        private static void Clipboard(Action<bool, string> check)
        {
            var now = new DateTime(2026, 12, 19, 10, 0, 0);
            DateTime when;
            string address;
            Func<string, bool, DateTime?> date = delegate(string text, bool us) {
                DateTime at;
                string a;
                return ClipboardShape.Kind(text, now, us, out at, out a) == ClipboardShape.Date ? at : (DateTime?)null;
            };
            check(date("12/03/2027", false) == new DateTime(2027, 3, 12, 9, 0, 0), "clipboard: Italian numeric date, 9:00");
            check(date("12/03/2027", true) == new DateTime(2027, 12, 3, 9, 0, 0), "clipboard: US numeric date");
            check(date("25/12/2026 ore 15:30", true) == new DateTime(2026, 12, 25, 15, 30, 0), "clipboard: day > 12 wins, with time");
            check(date("2027-01-05T14:00:00Z", false) == new DateTime(2027, 1, 5, 14, 0, 0), "clipboard: ISO date time");
            check(date("lunedì 4 gennaio 2027", false) == new DateTime(2027, 1, 4, 9, 0, 0), "clipboard: Italian words");
            check(date("4 gennaio, alle 10", false) == new DateTime(2027, 1, 4, 10, 0, 0), "clipboard: no year means the next one");
            check(date("21 dicembre", false) == new DateTime(2026, 12, 21, 9, 0, 0), "clipboard: this year when still ahead");
            check(date("March 3, 2027 at 3:30 pm", false) == new DateTime(2027, 3, 3, 15, 30, 0), "clipboard: English words and pm");
            check(date("Mon, Jan 4 2027 9am", false) == new DateTime(2027, 1, 4, 9, 0, 0), "clipboard: short English");
            check(date("3rd March 2027", false) == new DateTime(2027, 3, 3, 9, 0, 0), "clipboard: ordinal day");
            check(date("12/03/2020", false) == null, "clipboard: past dates ignored");
            check(date("31/02/2027", false) == null && date("12/3", false) == null && date("10:30", false) == null, "clipboard: invalid or bare shapes ignored");
            check(date("Il pagamento scade il 12/03/2027", false) == null, "clipboard: only a whole date, not a sentence");
            check(date("12/03/2030", false) == null, "clipboard: more than two years ahead ignored");
            check(ClipboardShape.Kind("mario.rossi@example.it", now, false, out when, out address) == ClipboardShape.Email && address == "mario.rossi@example.it", "clipboard: email");
            check(ClipboardShape.Kind(" mailto:a@b.co ", now, false, out when, out address) == ClipboardShape.Email && address == "a@b.co", "clipboard: mailto");
            check(ClipboardShape.Kind("Mario Rossi <mario@example.com>", now, false, out when, out address) == ClipboardShape.Email && address == "mario@example.com", "clipboard: display name");
            check(ClipboardShape.Kind("scrivi a mario@example.com domani per la riunione di lunedì", now, false, out when, out address) == null, "clipboard: email inside text ignored");
            check(ClipboardShape.Kind("a@b", now, false, out when, out address) == null && ClipboardShape.Kind("x..y@b.com", now, false, out when, out address) == null, "clipboard: not an address");
            check(ClipboardShape.Kind(new string('a', 490) + "@example.com", now, false, out when, out address) == null, "clipboard: longer than 500 ignored");
            check(ClipboardShape.Kind(null, now, false, out when, out address) == null && ClipboardShape.Kind("   ", now, false, out when, out address) == null, "clipboard: empty");
            check(!ClipboardShape.MayLook("KeePassXC", "Database", null, false, false), "clipboard: password manager in front");
            check(!ClipboardShape.MayLook("chrome", "La mia banca - Chrome", null, false, false), "clipboard: private title in front");
            check(!ClipboardShape.MayLook("signal", "Signal", new[] { "Signal" }, false, false), "clipboard: user's private apps");
            check(!ClipboardShape.MayLook("notepad", "Note", null, true, false), "clipboard: copy marked as secret");
            check(!ClipboardShape.MayLook("notepad", "Note", null, false, true), "clipboard: Lucy's own copy");
            check(ClipboardShape.MayLook("notepad", "Note", null, false, false), "clipboard: ordinary app allowed");
        }

        private static void SettingsKeys(Action<bool, string> check)
        {
            var old = Settings.Parse("{\"language\":\"it\",\"mode\":\"act\",\"mcp\":true}");
            check(!old.SuggestDownloads && !old.SuggestErrors && !old.SuggestClipboard && old.SuggestMutedOn == "", "sensors settings: old file means all off");
            var on = Settings.Defaults("it");
            on.SuggestDownloads = true; on.SuggestClipboard = true; on.SuggestMutedOn = "2026-12-19";
            var again = Settings.Parse(on.ToJson());
            check(again.SuggestDownloads && !again.SuggestErrors && again.SuggestClipboard && again.SuggestMutedOn == "2026-12-19" && again.Mode == Settings.Guide,
                  "sensors settings: round trip");
            var bad = Settings.Parse("{\"suggestDownloads\":\"yes\",\"suggestErrors\":1,\"suggestMutedOn\":\"tomorrow\"}");
            check(!bad.SuggestDownloads && !bad.SuggestErrors && bad.SuggestMutedOn == "", "sensors settings: invalid values stay off");
            check(Settings.Parse("{\"suggestMutedOn\":\"2026-02-30\"}").SuggestMutedOn == "", "sensors settings: impossible day");
        }

        private static void Phrases(Action<bool, string> check)
        {
            Func<string, string> parse = delegate(string text) { var i = Intent.Parse(text); return i.Kind + ":" + i.Argument; };
            check(parse("smetti di darmi suggerimenti") == "suggest:off", "sensors phrases: stop all (it)");
            check(parse("Lucy, stop suggestions") == "suggest:off", "sensors phrases: stop all (en)");
            check(parse("attiva i suggerimenti sui download") == "suggest:on:downloads", "sensors phrases: downloads on (it)");
            check(parse("turn on download suggestions") == "suggest:on:downloads", "sensors phrases: downloads on (en)");
            check(parse("attiva i suggerimenti") == "suggest:on", "sensors phrases: on");
            check(parse("disattiva i suggerimenti sugli appunti") == "suggest:off:clipboard", "sensors phrases: clipboard off");
            check(parse("turn off error suggestions") == "suggest:off:errors", "sensors phrases: errors off (en)");
            check(parse("attiva i suggerimenti sugli errori ripetuti") == "suggest:on:errors", "sensors phrases: errors on (it)");
            check(parse("non chiedermelo più") == "suggest:never" && parse("don't ask me again") == "suggest:never", "sensors phrases: never");
            check(parse("niente suggerimenti per oggi") == "suggest:today", "sensors phrases: today");
            // No clash with reminders, procedures, background jobs and ordinary answers.
            check(Intent.Parse("ricordami alle 15 di chiamare Marco").Kind == "schedule", "sensors phrases: reminders unchanged");
            check(Intent.Parse("ricordami domani di attivare i suggerimenti").Kind == "schedule", "sensors phrases: reminder about suggestions is a reminder");
            check(Intent.Parse("esegui la procedura posta").Kind == "run-procedure", "sensors phrases: procedures unchanged");
            check(Intent.Parse("scrivi una mail a Mario per dirgli che arrivo").Kind == "draft", "sensors phrases: drafts unchanged");
            check(Intent.Parse("annulla il lavoro in background").Kind == "cancel-jobs", "sensors phrases: background unchanged");
            check(Intent.Parse("sì").Kind == "yes" && Intent.Parse("no").Kind == "no" && Intent.Parse("stop").Kind == "stop", "sensors phrases: yes, no, stop unchanged");
            check(Intent.Parse("attiva").Kind != "suggest" && Intent.Parse("non chiedermi niente").Kind != "suggest", "sensors phrases: no partial matches");
        }
    }
}
