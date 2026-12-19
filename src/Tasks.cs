using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace LucyAI
{
    // 1.0 scheduled tasks and reminders: "ricordami alle 15 di chiamare Marco", "ogni giorno alle 9
    // esegui la procedura posta", "alle 9 apri Outlook". Due times are local wall-clock times; a
    // repeating task keeps its clock time (Hour:Minute) across daylight-saving changes.
    // Lucy never acts unattended: procedures and requests are only proposed when due (Program asks
    // "vuoi che…?" and waits for a yes). Stored in %APPDATA%\LucyAI\tasks.json.
    internal sealed class ScheduledTask
    {
        internal int Id;
        internal DateTime Due;                  // Local wall-clock time of the next occurrence.
        internal string Repeat = Tasks.Once;    // once | daily | weekdays | weekly
        internal DayOfWeek Day = DayOfWeek.Monday; // For weekly.
        internal int Hour, Minute;              // Clock time for repeats.
        internal string Kind = Tasks.Remind;    // remind | procedure | request
        internal string Text = "";              // Reminder words, procedure name or the request to hand to Heard().
        internal DateTime Created;

        internal ScheduledTask Clone() { return (ScheduledTask)MemberwiseClone(); }
    }

    internal static class Tasks
    {
        internal const string Once = "once", Daily = "daily", Weekdays = "weekdays", Weekly = "weekly";
        internal const string Remind = "remind", Procedure = "procedure", Request = "request";
        internal const int MaxTasks = 50, MaxText = 200, MaxBytes = 256 * 1024;
        internal const double MissedHours = 12;
        private const string Stamp = "yyyy-MM-dd'T'HH:mm:ss";

        internal static string FilePath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"LucyAI\tasks.json"); }
        }

        // ---- Store ------------------------------------------------------------------------------

        internal static string CleanText(string value)
        {
            if (value == null) return "";
            var builder = new StringBuilder(value.Length);
            bool space = false;
            foreach (char c in value)
            {
                if (Char.IsWhiteSpace(c) || Char.IsControl(c)) { space = builder.Length > 0; continue; }
                if (space) { builder.Append(' '); space = false; }
                builder.Append(c);
            }
            string text = builder.ToString();
            return text.Length <= MaxText ? text : text.Substring(0, MaxText).Trim();
        }

        // Never throws: a missing, damaged or oversized file gives an empty list.
        internal static List<ScheduledTask> Load(string path = null)
        {
            try
            {
                var file = new FileInfo(path ?? FilePath);
                if (!file.Exists || file.Length > MaxBytes) return new List<ScheduledTask>();
                return FromJson(File.ReadAllText(file.FullName, Encoding.UTF8));
            }
            catch (Exception) { return new List<ScheduledTask>(); }
        }

        internal static List<ScheduledTask> FromJson(string json)
        {
            var result = new List<ScheduledTask>();
            object root;
            if (!MiniJson.TryParse(json ?? "", out root)) return result;
            var map = root as Dictionary<string, object>;
            object items;
            if (map == null || !map.TryGetValue("tasks", out items) || !(items is List<object>)) return result;
            foreach (object item in (List<object>)items)
            {
                var entry = item as Dictionary<string, object>;
                if (entry == null || result.Count >= MaxTasks) continue;
                var task = new ScheduledTask {
                    Kind = MiniJson.Str(entry, "kind") ?? "",
                    Repeat = MiniJson.Str(entry, "repeat") ?? Once,
                    Text = CleanText(MiniJson.Str(entry, "text"))
                };
                DateTime due, created;
                if (!ReadStamp(MiniJson.Str(entry, "due"), out due)) continue;
                task.Due = due;
                task.Created = ReadStamp(MiniJson.Str(entry, "created"), out created) ? created : due;
                var at = Regex.Match(MiniJson.Str(entry, "at") ?? "", @"^(\d{1,2}):(\d{2})$");
                task.Hour = at.Success ? Int32.Parse(at.Groups[1].Value, CultureInfo.InvariantCulture) : due.Hour;
                task.Minute = at.Success ? Int32.Parse(at.Groups[2].Value, CultureInfo.InvariantCulture) : due.Minute;
                DayOfWeek day;
                if (Enum.TryParse(MiniJson.Str(entry, "day") ?? "", true, out day) && Enum.IsDefined(typeof(DayOfWeek), day)) task.Day = day;
                int id;
                task.Id = Int32.TryParse(MiniJson.Str(entry, "id") ?? "", NumberStyles.None, CultureInfo.InvariantCulture, out id) ? id : 0;
                bool kindOk = task.Kind == Remind || ((task.Kind == Procedure || task.Kind == Request) && task.Text.Length > 0);
                bool repeatOk = task.Repeat == Once || task.Repeat == Daily || task.Repeat == Weekdays || task.Repeat == Weekly;
                if (!kindOk || !repeatOk || task.Hour > 23 || task.Minute > 59) continue;
                result.Add(task);
            }
            // Ids are unique and positive.
            var used = new HashSet<int>();
            foreach (var task in result)
                if (task.Id <= 0 || !used.Add(task.Id)) task.Id = 0;
            foreach (var task in result)
                if (task.Id == 0) { task.Id = NextId(result); used.Add(task.Id); }
            Sort(result);
            return result;
        }

        private static bool ReadStamp(string text, out DateTime value)
        {
            return DateTime.TryParseExact(text ?? "", Stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
        }

        internal static string ToJson(List<ScheduledTask> list)
        {
            var items = new List<object>();
            foreach (var task in list)
                items.Add(MiniJson.Map(
                    "id", task.Id.ToString(CultureInfo.InvariantCulture),
                    "due", task.Due.ToString(Stamp, CultureInfo.InvariantCulture),
                    "repeat", task.Repeat,
                    "day", task.Day.ToString(),
                    "at", task.Hour.ToString("00", CultureInfo.InvariantCulture) + ":" + task.Minute.ToString("00", CultureInfo.InvariantCulture),
                    "kind", task.Kind,
                    "text", task.Text,
                    "created", task.Created.ToString(Stamp, CultureInfo.InvariantCulture)));
            return MiniJson.Write(MiniJson.Map("tasks", items)) + "\n";
        }

        // Atomic like Procedures.Save: a crash leaves the old or the new file. False on I/O errors.
        internal static bool Save(List<ScheduledTask> list, string path = null)
        {
            try
            {
                path = path ?? FilePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string temp = path + ".tmp";
                File.WriteAllText(temp, ToJson(list), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
                return true;
            }
            catch (Exception) { return false; }
        }

        private static int NextId(List<ScheduledTask> list)
        {
            int max = 0;
            foreach (var task in list) max = Math.Max(max, task.Id);
            return max + 1;
        }

        internal static void Sort(List<ScheduledTask> list)
        {
            var sorted = list.OrderBy(t => t.Due).ThenBy(t => t.Id).ToList();
            list.Clear();
            list.AddRange(sorted);
        }

        // Refuses beyond MaxTasks. The list stays ordered by due time, so numbers match Describe.
        internal static bool Add(List<ScheduledTask> list, ScheduledTask task)
        {
            if (task == null || list.Count >= MaxTasks) return false;
            task.Id = NextId(list);
            list.Add(task);
            Sort(list);
            return true;
        }

        private static readonly string[] OrdinalWords = {
            "primo", "secondo", "terzo", "quarto", "quinto", "sesto", "settimo", "ottavo", "nono", "decimo",
            "first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "ninth", "tenth"
        };

        // "2", "due", "secondo", "the second" -> position (1-based) in the list; otherwise words of the text.
        // Returns the index, -1 when nothing matches, -2 when several tasks match the words.
        internal static int Find(List<ScheduledTask> list, string spec)
        {
            string wanted = Intent.Normalize(spec);
            wanted = Regex.Replace(wanted, @"^(?:il |lo |la |l |the |numero |number |n |nr |di |about |for |per )+", "");
            if (wanted.Length == 0) return -1;
            if (wanted == "ultimo" || wanted == "last") return list.Count - 1;
            int number = TimePhrase.Number(wanted);
            int ordinal = Array.IndexOf(OrdinalWords, wanted);
            if (ordinal >= 0) number = ordinal % 10 + 1;
            if (number > 0 && wanted != "a" && wanted != "an" && wanted != "un" && wanted != "una")
                return number <= list.Count ? number - 1 : -1;
            int found = -1;
            for (int i = 0; i < list.Count; i++)
                if (Intent.Normalize(list[i].Text) == wanted) return i;
            for (int i = 0; i < list.Count; i++)
                if ((" " + Intent.Normalize(list[i].Text) + " ").Contains(" " + wanted + " ") || Intent.Normalize(list[i].Text).Contains(wanted))
                {
                    if (found >= 0) return -2;
                    found = i;
                }
            return found;
        }

        // ---- Time math ---------------------------------------------------------------------------

        private static bool Runs(ScheduledTask task, DayOfWeek day)
        {
            switch (task.Repeat)
            {
                case Weekdays: return day != DayOfWeek.Saturday && day != DayOfWeek.Sunday;
                case Weekly: return day == task.Day;
                default: return true;
            }
        }

        // A wall-clock time that exists: inside the spring-forward gap, the first minute after it.
        internal static DateTime Valid(DateTime local, TimeZoneInfo zone)
        {
            local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
            if (zone == null) return local;
            for (int i = 0; i < 16 && zone.IsInvalidTime(local); i++) local = local.AddMinutes(15);
            return local;
        }

        // Next occurrence strictly after 'after', at the task's clock time, on a day it runs.
        internal static DateTime Next(ScheduledTask task, DateTime after, TimeZoneInfo zone)
        {
            after = DateTime.SpecifyKind(after, DateTimeKind.Unspecified);
            for (int d = 0; d <= 8; d++)
            {
                var date = after.Date.AddDays(d);
                if (!Runs(task, date.DayOfWeek)) continue;
                var at = Valid(date.AddHours(task.Hour).AddMinutes(task.Minute), zone);
                if (at > after) return at;
            }
            return after.AddDays(1); // Unreachable for valid tasks.
        }

        // Real time elapsed from 'from' to 'to' (local wall-clock times), across DST changes.
        internal static TimeSpan Elapsed(DateTime from, DateTime to, TimeZoneInfo zone)
        {
            from = DateTime.SpecifyKind(from, DateTimeKind.Unspecified);
            to = DateTime.SpecifyKind(to, DateTimeKind.Unspecified);
            try
            {
                if (zone != null) return TimeZoneInfo.ConvertTimeToUtc(to, zone) - TimeZoneInfo.ConvertTimeToUtc(from, zone);
            }
            catch (ArgumentException) { }
            return to - from;
        }

        // The tasks due at 'now'. Returns copies with their original due time, to announce, and
        // updates the list: one-off tasks go away, repeating ones move to their next occurrence.
        // Missed tasks (PC off, Lucy paused): fired once if less than 12 h late, otherwise only
        // rescheduled (repeating) or dropped into 'expired' (one-off), never acted on.
        internal static List<ScheduledTask> Check(List<ScheduledTask> list, DateTime now, TimeZoneInfo zone, List<ScheduledTask> expired = null)
        {
            var fire = new List<ScheduledTask>();
            bool changed = false;
            foreach (var task in list.ToArray())
            {
                double late = Elapsed(task.Due, now, zone).TotalHours;
                if (late < 0) continue;
                changed = true;
                if (late <= MissedHours) fire.Add(task.Clone());
                else if (task.Repeat == Once && expired != null) expired.Add(task.Clone());
                if (task.Repeat == Once) list.Remove(task);
                else task.Due = Next(task, now, zone);
            }
            if (changed) Sort(list);
            return fire;
        }

        // ---- Words -------------------------------------------------------------------------------

        private static readonly string[] DaysIt = { "domenica", "lunedi", "martedi", "mercoledi", "giovedi", "venerdi", "sabato" };
        private static readonly string[] DaysEn = { "sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday" };
        private static readonly string[] DaysItShown = { "domenica", "lunedì", "martedì", "mercoledì", "giovedì", "venerdì", "sabato" };
        private static readonly string[] DaysEnShown = { "Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday" };

        internal static string Clock(int hour, int minute)
        {
            if (!Lang.English) return hour.ToString(CultureInfo.InvariantCulture) + ":" + minute.ToString("00", CultureInfo.InvariantCulture);
            int h = hour % 12 == 0 ? 12 : hour % 12;
            return h.ToString(CultureInfo.InvariantCulture) + ":" + minute.ToString("00", CultureInfo.InvariantCulture) + (hour < 12 ? " am" : " pm");
        }

        private static string At(int hour, int minute)
        {
            return Lang.T(hour == 1 ? "all’" : "alle ", "at ") + Clock(hour, minute);
        }

        // "oggi alle 15:00", "ogni lunedì alle 10:00", "on weekdays at 6:00 pm".
        internal static string When(ScheduledTask task, DateTime now)
        {
            switch (task.Repeat)
            {
                case Daily: return Lang.T("ogni giorno ", "every day ") + At(task.Hour, task.Minute);
                case Weekdays: return Lang.T("nei giorni feriali ", "on weekdays ") + At(task.Hour, task.Minute);
                case Weekly:
                    return Lang.T("ogni " + DaysItShown[(int)task.Day] + " ", "every " + DaysEnShown[(int)task.Day] + " ") + At(task.Hour, task.Minute);
            }
            int days = (int)(task.Due.Date - now.Date).TotalDays;
            string at = At(task.Due.Hour, task.Due.Minute);
            if (days <= 0) return Lang.T("oggi ", "today ") + at;
            if (days == 1) return Lang.T("domani ", "tomorrow ") + at;
            if (days < 7) return Lang.T(DaysItShown[(int)task.Due.DayOfWeek] + " ", "on " + DaysEnShown[(int)task.Due.DayOfWeek] + " ") + at;
            return Lang.T("il " + task.Due.ToString("d/M", CultureInfo.InvariantCulture) + " ", "on " + task.Due.ToString("d/M", CultureInfo.InvariantCulture) + " ") + at;
        }

        internal static string What(ScheduledTask task)
        {
            switch (task.Kind)
            {
                case Procedure: return Lang.T("procedura «", "procedure “") + task.Text + Lang.T("»", "”");
                case Request: return Lang.T("«", "“") + task.Text + Lang.T("»", "”");
                default: return task.Text.Length > 0 ? Lang.T("promemoria «", "reminder “") + task.Text + Lang.T("»", "”") : Lang.T("promemoria", "reminder");
            }
        }

        // The answer to "quali promemoria ho?".
        internal static string Describe(List<ScheduledTask> list, DateTime now)
        {
            if (list.Count == 0)
                return Lang.T("Non hai promemoria. Prova «ricordami alle 15 di chiamare Marco».", "You have no reminders. Try “remind me at 3 pm to call Marco”.");
            var parts = new List<string>();
            for (int i = 0; i < list.Count && i < 10; i++)
                parts.Add((i + 1).ToString(CultureInfo.InvariantCulture) + ") " + When(list[i], now) + ", " + What(list[i]));
            string text = (list.Count == 1 ? Lang.T("Hai un compito in programma: ", "You have one scheduled task: ")
                                           : Lang.T("Hai " + list.Count + " compiti in programma: ", "You have " + list.Count + " scheduled tasks: "))
                          + String.Join("; ", parts.ToArray());
            if (list.Count > 10) text += Lang.T("; e altri " + (list.Count - 10), "; and " + (list.Count - 10) + " more");
            return text + ".";
        }

        // What Lucy says when a task is set.
        internal static string Confirmation(ScheduledTask task, DateTime now)
        {
            string lower = When(task, now);
            string when = Char.ToUpper(lower[0], CultureInfo.InvariantCulture) + lower.Substring(1);
            switch (task.Kind)
            {
                case Procedure: return Lang.T("Va bene. " + when + " ti propongo la procedura «" + task.Text + "».", "Okay. " + when + " I’ll offer to run the procedure “" + task.Text + "”.");
                case Request: return Lang.T("Va bene. " + when + " ti chiedo se fare «" + task.Text + "».", "Okay. " + when + " I’ll ask whether to do “" + task.Text + "”.");
                default:
                    return task.Text.Length > 0 ? Lang.T("Va bene, " + lower + " ti ricordo: " + task.Text + ".", "Okay, " + lower + " I’ll remind you: " + task.Text + ".")
                                                : Lang.T("Va bene, " + lower + " ti avviso.", "Okay, " + lower + " I’ll let you know.");
            }
        }

        // When a reminder is due.
        internal static string Reminder(ScheduledTask task)
        {
            return task.Text.Length > 0 ? Lang.T("Promemoria: ", "Reminder: ") + task.Text : Lang.T("È l’ora del tuo promemoria.", "It’s time for your reminder.");
        }

        // When a procedure or request is due: a question, never an action.
        internal static string Question(ScheduledTask task, DateTime now, TimeZoneInfo zone)
        {
            string what = task.Kind == Procedure ? Lang.T("esegua la procedura «" + task.Text + "»", "run the procedure “" + task.Text + "”")
                                                 : Lang.T("faccia «" + task.Text + "»", "do “" + task.Text + "”");
            string clock = Clock(task.Due.Hour, task.Due.Minute);
            if (Elapsed(task.Due, now, zone).TotalMinutes > 3)
                return Lang.T("Era in programma alle " + clock + ": vuoi che " + what + " adesso? Rispondi sì entro un minuto.",
                              "This was scheduled for " + clock + ": shall I " + what + " now? Say yes within a minute.");
            return Lang.T("Sono le " + clock + ": vuoi che " + what + "? Rispondi sì entro un minuto.",
                          "It’s " + clock + ": shall I " + what + "? Say yes within a minute.");
        }

        // ---- Phrases -----------------------------------------------------------------------------

        private sealed class Spec
        {
            internal string Repeat;            // null: once
            internal DayOfWeek Day;
            internal int Offset = -1;          // Days from today for a one-off ("domani" = 1).
            internal DayOfWeek? Weekday;       // One-off on the next such day.
            internal int Hour = -1, Minute;
            internal bool Noon;
            internal int Part;                 // 0 none, 1 morning, 2 afternoon, 3 evening, 4 night
            internal int Relative = -1;        // Minutes from now.
            internal bool Any { get { return Repeat != null || Offset >= 0 || Weekday != null || Hour >= 0 || Relative >= 0; } }
            internal bool Clock { get { return Hour >= 0 || Relative >= 0; } }
            internal Spec Copy() { return (Spec)MemberwiseClone(); }
        }

        private static string Alternation(IEnumerable<string> words)
        {
            return "(?:" + String.Join("|", words.OrderByDescending(w => w.Length).Select(Regex.Escape).ToArray()) + ")";
        }

        private static readonly string HourWords = Alternation(TimePhrase.NumberWords.Where(w => {
            int n = TimePhrase.Number(w);
            return n >= 1 && n <= 24 && w != "a" && w != "an" && w != "un" && w != "uno" && w != "paio" && w != "couple";
        }));
        private static readonly string MinuteWords = Alternation(TimePhrase.NumberWords.Where(w => {
            int n = TimePhrase.Number(w);
            return n >= 1 && n <= 59 && w != "a" && w != "an" && w != "un" && w != "uno" && w != "una" && w != "paio" && w != "couple";
        }));
        private static readonly string H = @"(?:\d{1,2}|" + HourWords + ")";
        private static readonly string M = @"(?:\d{1,2}|" + MinuteWords + ")";
        private static readonly string Wd = Alternation(DaysIt.Concat(DaysEn));
        private static readonly string WdPlural = Alternation(DaysEn.Select(d => d + "s"));
        private const string End = @"(?= |$)";
        private const string PartWords = @"(?<p>di mattina|del mattino|di mattino|della mattina|al mattino|di pomeriggio|del pomeriggio|di sera|della sera|di notte|della notte|am|a m|pm|p m|in the morning|in the afternoon|in the evening|at night|tonight)";

        private static readonly Regex RepeatRx = new Regex(@"^(?:" +
            @"(?<daily>ogni giorno|tutti i giorni|ogni di|quotidianamente|every day|everyday|each day|daily)|" +
            @"(?<am>ogni mattina|ogni mattino|tutte le mattine|every morning|each morning)|" +
            @"(?<pm>ogni pomeriggio|tutti i pomeriggi|every afternoon)|" +
            @"(?<eve>ogni sera|tutte le sere|every evening|each evening|every night)|" +
            @"(?<wk>nei giorni feriali|nei giorni lavorativi|(?:ogni|tutti i) giorn[oi] (?:feriali|feriale|lavorativi|lavorativo)|i giorni feriali|(?:dal|da) lunedi (?:al|a) venerdi|on weekdays|every weekday|weekdays|on workdays|every workday|(?:from )?monday (?:to|through) friday)|" +
            @"(?:ogni|tutti i|tutte le|il|la|every|each) (?<wd>" + Wd + ")|(?:on )?(?<wdp>" + WdPlural + "))" + End);
        private static readonly Regex DayRx = new Regex(@"^(?<d>oggi pomeriggio|oggi|today|dopodomani|the day after tomorrow|domani|tomorrow|stasera|stanotte|stamattina|stamani|domattina|tonight|this morning|this afternoon|this evening)" +
            @"(?: (?<p>mattina|pomeriggio|sera|notte|morning|afternoon|evening|night))?" + End);
        private static readonly Regex WeekdayRx = new Regex(@"^(?:(?:questo|prossimo|this|next|on|per) )?(?<wd>" + Wd + @")(?: (?:prossimo|next|della prossima settimana))?" + End);
        private static readonly Regex ItTimeRx = new Regex(@"^(?:(?:alle|all|alla|verso le|per le|entro le|dalle)(?: ore)? (?<h>" + H + @")|(?:a )?(?<noon>mezzogiorno|mezzanotte))" +
            @"(?: (?:e )?(?<m>" + M + @")(?: minuti)?)?(?: e (?<q>mezza|mezzo|un quarto|quarto|tre quarti))?(?: meno (?:(?<lq>un quarto|quarto)|(?<lm>" + M + @")))?(?: in punto)?" +
            @"(?: " + PartWords + ")?" + End);
        private static readonly Regex EnTimeRx = new Regex(@"^(?:(?:at|by|around)(?: about| around)? (?:(?<fq>half|quarter|a quarter|" + M + @")(?: minutes)? (?<dir>past|after|to) (?<h2>" + H + @")|(?<h>" + H + @")(?: (?<m>" + M + @"))?(?: o clock)?)|(?:at )?(?<noon>noon|midday|midnight))" +
            @"(?: " + PartWords + ")?" + End);
        private static readonly Regex PartRx = new Regex(@"^(?:(?:di|del|della|in the|alla|la|al) )?(?<p>mattina|mattino|pomeriggio|sera|notte|morning|afternoon|evening)" + End + "|^at night" + End);
        private static readonly Regex RelativeRx = new Regex(@"^(?:tra|fra|in|entro) ");
        private static readonly Regex RemindRx = new Regex(@"^(?:ricordami|ricordarmi|ricordamelo|ricordatemi|mi ricordi|puoi ricordarmi|ricordati di|avvisami|avvertimi|remind me|please remind me|set a reminder|metti un promemoria|crea un promemoria|imposta un promemoria|aggiungi un promemoria)(?: (?:per|for))?" + End);
        private static readonly Regex Connector = new Regex(@"^(?:di|che|to|that|about|of)$");

        private static int PartOf(string word)
        {
            switch (word)
            {
                case "": return 0;
                case "mattina": case "mattino": case "morning": case "stamattina": case "stamani": case "domattina": case "this morning":
                case "di mattina": case "del mattino": case "di mattino": case "della mattina": case "al mattino": case "am": case "a m": case "in the morning":
                    return 1;
                case "pomeriggio": case "afternoon": case "oggi pomeriggio": case "this afternoon": case "di pomeriggio": case "del pomeriggio":
                case "pm": case "p m": case "in the afternoon":
                    return 2;
                case "sera": case "evening": case "stasera": case "this evening": case "tonight": case "di sera": case "della sera": case "in the evening":
                    return 3;
                case "notte": case "night": case "stanotte": case "di notte": case "della notte": case "at night":
                    return 4;
                default: return 0;
            }
        }

        private static int WordCount(string text) { return text.Length == 0 ? 0 : text.Split(' ').Length; }

        private static DayOfWeek DayNamed(string word)
        {
            int i = Array.IndexOf(DaysIt, word);
            if (i < 0) i = Array.IndexOf(DaysEn, word.EndsWith("s") ? word.Substring(0, word.Length - 1) : word);
            return (DayOfWeek)Math.Max(0, i);
        }

        private static int Value(string word)
        {
            return TimePhrase.Number(word);
        }

        // One time clause at words[i]: returns the words it used (0 = none) and fills the spec.
        private static int Clause(string[] words, int i, int end, Spec spec, HashSet<string> seen)
        {
            if (i >= end) return 0;
            string rest = String.Join(" ", words, i, end - i);
            Match match;
            if (!seen.Contains("repeat") && !seen.Contains("day") && (match = RepeatRx.Match(rest)).Success)
            {
                seen.Add("repeat");
                if (match.Groups["wk"].Success) spec.Repeat = Weekdays;
                else if (match.Groups["wd"].Success || match.Groups["wdp"].Success)
                {
                    spec.Repeat = Weekly;
                    spec.Day = DayNamed(match.Groups["wd"].Success ? match.Groups["wd"].Value : match.Groups["wdp"].Value);
                }
                else spec.Repeat = Daily;
                if (match.Groups["am"].Success) spec.Part = 1;
                if (match.Groups["pm"].Success) spec.Part = 2;
                if (match.Groups["eve"].Success) spec.Part = match.Value == "every night" ? 4 : 3;
                return WordCount(match.Value);
            }
            if (!seen.Contains("repeat") && !seen.Contains("day"))
            {
                if ((match = DayRx.Match(rest)).Success)
                {
                    seen.Add("day");
                    string d = match.Groups["d"].Value;
                    spec.Offset = d == "dopodomani" || d == "the day after tomorrow" ? 2 : d == "domani" || d == "tomorrow" || d == "domattina" ? 1 : 0;
                    int part = PartOf(match.Groups["p"].Value);
                    if (part == 0) part = PartOf(d);
                    if (part != 0) spec.Part = part;
                    return WordCount(match.Value);
                }
                if ((match = WeekdayRx.Match(rest)).Success)
                {
                    seen.Add("day");
                    spec.Weekday = DayNamed(match.Groups["wd"].Value);
                    return WordCount(match.Value);
                }
            }
            if (!seen.Contains("time") && ((match = ItTimeRx.Match(rest)).Success || (match = EnTimeRx.Match(rest)).Success))
            {
                int hour, minute = 0;
                if (match.Groups["noon"].Success)
                {
                    hour = match.Groups["noon"].Value == "mezzanotte" || match.Groups["noon"].Value == "midnight" ? 0 : 12;
                    spec.Noon = true;
                }
                else if (match.Groups["h2"].Success)
                {
                    hour = Value(match.Groups["h2"].Value);
                    string fq = match.Groups["fq"].Value;
                    int amount = fq == "half" ? 30 : fq == "quarter" || fq == "a quarter" ? 15 : Value(fq);
                    if (amount < 1 || amount > 59) return 0;
                    if (match.Groups["dir"].Value == "to") { hour -= 1; minute = 60 - amount; }
                    else minute = amount;
                    if (hour < 0) hour = 23;
                }
                else hour = Value(match.Groups["h"].Value);
                if (match.Groups["m"].Success) minute = Value(match.Groups["m"].Value);
                switch (match.Groups["q"].Value)
                {
                    case "mezza": case "mezzo": minute += 30; break;
                    case "un quarto": case "quarto": minute += 15; break;
                    case "tre quarti": minute += 45; break;
                }
                if (match.Groups["lq"].Success || match.Groups["lm"].Success)
                {
                    int less = match.Groups["lq"].Success ? 15 : Value(match.Groups["lm"].Value);
                    hour -= 1;
                    minute = 60 - less;
                    if (hour < 0) hour = 23;
                }
                if (hour < 0 || hour > 24 || minute < 0 || minute > 59) return 0;
                if (hour == 24) hour = 0;
                seen.Add("time");
                spec.Hour = hour;
                spec.Minute = minute;
                int part = PartOf(match.Groups["p"].Value);
                if (part != 0) spec.Part = part;
                return WordCount(match.Value);
            }
            if (!seen.Contains("part") && (match = PartRx.Match(rest)).Success && (spec.Hour >= 0 || spec.Offset >= 0 || spec.Weekday != null || seen.Contains("time")))
            {
                seen.Add("part");
                spec.Part = PartOf(match.Groups["p"].Success && match.Groups["p"].Value.Length > 0 ? match.Groups["p"].Value : "at night");
                return WordCount(match.Value);
            }
            if (!seen.Contains("relative") && RelativeRx.IsMatch(rest))
            {
                // The longest span TimePhrase understands: "tra un ora e mezza", "in 20 minutes".
                for (int n = Math.Min(6, end - i - 1); n >= 1; n--)
                {
                    int minutes = TimePhrase.Span(String.Join(" ", words, i + 1, n));
                    if (minutes > 0)
                    {
                        seen.Add("relative");
                        spec.Relative = minutes;
                        return n + 1;
                    }
                }
            }
            return 0;
        }

        // Consumes clauses from words[i] on. True when it used at least one.
        private static bool Clauses(string[] words, ref int i, int end, Spec spec, HashSet<string> seen)
        {
            bool any = false;
            while (i < end)
            {
                int used = Clause(words, i, end, spec, seen);
                if (used == 0)
                {
                    // "domani e alle 9", "every day, at 9".
                    if (any && i + 1 < end && (words[i] == "e" || words[i] == "and") && Clause(words, i + 1, end, spec.Copy(), new HashSet<string>(seen)) > 0) { i++; continue; }
                    break;
                }
                i += used;
                any = true;
            }
            return any;
        }

        private sealed class Token { internal string Word; internal int Start, End; }

        private static List<Token> Tokens(string text)
        {
            var tokens = new List<Token>();
            int i = 0;
            while (i < text.Length)
            {
                if (!Char.IsLetterOrDigit(text[i]) && CharUnicodeInfo.GetUnicodeCategory(text[i]) != UnicodeCategory.NonSpacingMark) { i++; continue; }
                int start = i;
                while (i < text.Length && (Char.IsLetterOrDigit(text[i]) || CharUnicodeInfo.GetUnicodeCategory(text[i]) == UnicodeCategory.NonSpacingMark)) i++;
                string word = Intent.Normalize(text.Substring(start, i - start));
                if (word.Length == 0) continue;
                foreach (string part in word.Split(' ')) tokens.Add(new Token { Word = part, Start = start, End = i });
            }
            return tokens;
        }

        private static readonly Regex Lead = new Regex(@"^(?:(?:(?:ehi|ciao|hey|hello|hi|ok|okay) )?(?:lucy|luci|lusi)|per favore|please|scusa|scusami|excuse me|puoi|potresti|can you|could you|would you)(?= |$)");
        private static readonly Regex Tail = new Regex(@"(?:^| )(?:per favore|please|lucy|luci|lusi|grazie|thanks|thank you)$");

        // "ricordami di…" / "remind me to…" with no time: Lucy asks when.
        internal static bool Incomplete(string normalized)
        {
            return Regex.IsMatch(Lead.Replace(normalized ?? "", "").Trim(), @"^(?:ricordami|remind me|ricordati) (?:di|che|to|that|about) ");
        }

        // A spoken or typed scheduling request, or null. 'now' is local time.
        internal static ScheduledTask Parse(string text, DateTime now, TimeZoneInfo zone = null)
        {
            if (String.IsNullOrWhiteSpace(text)) return null;
            if (zone == null) zone = TimeZoneInfo.Local;
            now = DateTime.SpecifyKind(now, DateTimeKind.Unspecified);
            var tokens = Tokens(text);
            var words = tokens.Select(t => t.Word).ToArray();
            int i = 0, end = words.Length;
            for (int guard = 0; guard < 3; guard++)
            {
                var lead = Lead.Match(String.Join(" ", words, i, end - i));
                if (!lead.Success) break;
                i += WordCount(lead.Value);
            }
            while (end > i && Tail.IsMatch(String.Join(" ", words, i, end - i)))
                end -= WordCount(Tail.Match(String.Join(" ", words, i, end - i)).Value.Trim());
            if (i >= end) return null;

            var spec = new Spec();
            var seen = new HashSet<string>();
            bool remind = false;
            var verb = RemindRx.Match(String.Join(" ", words, i, end - i));
            if (verb.Success) { remind = true; i += WordCount(verb.Value); }
            Clauses(words, ref i, end, spec, seen);
            if (!remind && i < end && (verb = RemindRx.Match(String.Join(" ", words, i, end - i))).Success)
            {
                remind = true;
                i += WordCount(verb.Value);
                Clauses(words, ref i, end, spec, seen);
            }
            if (remind && i < end && Connector.IsMatch(words[i])) i++;
            // The time may also come last: "ricordami di chiamare Marco alle 15", "apri Outlook alle 9".
            if (!spec.Clock)
            {
                for (int j = i + 1; j < end; j++)
                {
                    var tail = spec.Copy();
                    var tailSeen = new HashSet<string>(seen);
                    int k = j;
                    if (!Clauses(words, ref k, end, tail, tailSeen) || k != end) continue;
                    if (!remind && !tail.Clock) continue;
                    spec = tail;
                    end = j;
                    break;
                }
            }
            if (!spec.Any) return null;
            if (remind && i < end && Connector.IsMatch(words[i])) i++;
            string body = "";
            if (i < end)
            {
                int stop = tokens[end - 1].End;
                while (stop < text.Length && "\"”»)]'’".IndexOf(text[stop]) >= 0) stop++; // Keep closing quotes.
                int start = tokens[i].Start;
                while (start > 0 && "\"“«([‘".IndexOf(text[start - 1]) >= 0) start--;
                body = text.Substring(start, stop - start);
            }
            body = CleanText(body.Trim(' ', ',', ';', ':', '.', '!', '?'));
            var quoted = Regex.Match(body, "^[\"“«‘'](?<t>[^\"“”«»]+)[\"”»’']$");
            if (quoted.Success) body = quoted.Groups["t"].Value.Trim();

            string kind = Remind;
            if (!remind)
            {
                if (body.Length == 0 || !spec.Clock) return null;
                var intent = Intent.Parse(body);
                if (intent.Kind == "run-procedure") { kind = Procedure; body = CleanText(intent.Argument); }
                else if (intent.Kind == "open" || intent.Kind == "switch" || intent.Kind == "do" || Intent.Split(body) != null) kind = Request;
                else return null;
            }
            var task = Resolve(spec, now, zone);
            if (task == null) return null;
            task.Kind = kind;
            task.Text = body;
            task.Created = now;
            return task;
        }

        private static int ApplyPart(int hour, int part)
        {
            switch (part)
            {
                case 1: return hour == 12 ? 0 : hour;
                case 2: case 3: return hour < 12 ? hour + 12 : hour;
                case 4: return hour == 12 ? 0 : hour >= 6 && hour < 12 ? hour + 12 : hour;
                default: return hour;
            }
        }

        private static ScheduledTask Resolve(Spec spec, DateTime now, TimeZoneInfo zone)
        {
            var task = new ScheduledTask();
            if (spec.Relative >= 0)
            {
                if (spec.Repeat != null || spec.Hour >= 0 || spec.Offset >= 0 || spec.Weekday != null || spec.Relative > 60 * 24 * 30) return null;
                // Real minutes, also across a daylight-saving change.
                try { task.Due = TimeZoneInfo.ConvertTimeFromUtc(TimeZoneInfo.ConvertTimeToUtc(now, zone).AddMinutes(spec.Relative), zone); }
                catch (ArgumentException) { task.Due = now.AddMinutes(spec.Relative); }
                task.Due = task.Due.AddTicks(-(task.Due.Ticks % TimeSpan.TicksPerSecond));
                task.Hour = task.Due.Hour;
                task.Minute = task.Due.Minute;
                return task;
            }
            int hour = spec.Hour, minute = spec.Minute;
            if (hour < 0)
            {
                // A day with no time: "ricordami domani di…" at 9, "domani sera" at 18.
                if (spec.Repeat != null || (spec.Offset < 0 && spec.Weekday == null)) return null;
                hour = spec.Part == 2 ? 15 : spec.Part == 3 ? 18 : spec.Part == 4 ? 21 : 9;
                minute = 0;
            }
            else hour = ApplyPart(hour, spec.Part);
            // "alle 3" with no morning or evening: 15 for a later day or a repeat; today, the next one.
            bool ambiguous = spec.Hour >= 1 && spec.Hour <= 11 && spec.Part == 0 && !spec.Noon;
            bool today = spec.Repeat == null && spec.Offset < 0 && spec.Weekday == null;
            if (ambiguous && !today && hour <= 6) hour += 12;
            task.Hour = hour;
            task.Minute = minute;
            if (spec.Repeat != null)
            {
                task.Repeat = spec.Repeat;
                task.Day = spec.Day;
                task.Due = Next(task, now, zone);
                return task;
            }
            if (today)
            {
                var candidates = new List<DateTime> { now.Date.AddHours(hour).AddMinutes(minute) };
                if (ambiguous) candidates.Add(now.Date.AddHours(hour + 12).AddMinutes(minute));
                candidates.Add(now.Date.AddDays(1).AddHours(hour).AddMinutes(minute));
                foreach (var at in candidates)
                {
                    var valid = Valid(at, zone);
                    if (valid > now) { task.Due = valid; break; }
                }
                task.Hour = task.Due.Hour;
                return task;
            }
            DateTime date = spec.Weekday != null ? now.Date.AddDays(((int)spec.Weekday.Value - (int)now.DayOfWeek + 7) % 7) : now.Date.AddDays(spec.Offset);
            var due = Valid(date.AddHours(hour).AddMinutes(minute), zone);
            if (due <= now) due = Valid(date.AddDays(spec.Weekday != null ? 7 : 1).AddHours(hour).AddMinutes(minute), zone);
            task.Due = due;
            return task;
        }
    }
}
