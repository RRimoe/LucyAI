using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace LucyAI
{
    // One entry per capability exposed by the experiment. No executable delegates. The old
    // parser continues to own dictation, confirmations, compound commands and all arguments.
    internal sealed class Capability
    {
        internal readonly string Id, It, En, Keywords;
        internal readonly bool ActOnly, NeedsTarget, Classifiable;
        internal Capability(string id, string it, string en, string keywords = null, bool act = false, bool target = false)
        {
            Id = id; It = it; En = en; ActOnly = act; NeedsTarget = target; Classifiable = keywords != null;
            Keywords = Intent.Normalize(it + " " + en + " " + keywords);
        }

        internal bool Accepts(string argument)
        {
            if (!NeedsTarget) return String.IsNullOrEmpty(argument);
            return !String.IsNullOrWhiteSpace(argument) && argument.Length <= 128 &&
                !argument.Any(Char.IsControl) && Intent.Content(argument).Count > 0;
        }
    }

    internal static class DecisionCatalog
    {
        private static readonly Capability[] Entries = {
            new Capability("help", "cosa puoi fare", "what can you do", "aiuto aiutarmi funzioni capacità comandi help commands features abilities capabilities"),
            new Capability("clock", "che ore sono", "what time is it", "ora orario orologio clock"),
            new Capability("status", "in che modalità sei", "what mode are you in", "stato attiva status active"),
            new Capability("app", "che programma sto usando", "which app am I using", "finestra applicazione window foreground"),
            new Capability("guide", "dov’è Salva", "where is Save", "trovare indicami pulsante button locate", target:true),
            new Capability("inspect", "che tasto è", "what button is this", "puntatore cursore cursor pointing"),
            new Capability("list", "cosa posso cliccare qui", "what can I click here", "pulsanti buttons"),
            new Capability("tasks", "quali promemoria ho", "list my reminders", "impegni appuntamenti scheduled"),
            new Capability("jobs", "a che punto sei", "what are you working on", "attivita lavori jobs progress"),
            new Capability("read", "leggi il testo", "read the text", "lettura scritto schermo screen aloud"),
            new Capability("see", "descrivi questa immagine", "describe this image", "foto picture photo"),
            new Capability("open", "apri Calcolatrice", "open Calculator", "avvia lancia aprire avviare launch start browser", true, true),
            new Capability("switch", "passa a Excel", "switch to Excel", "finestra window cambia", true, true),
            new Capability("click", "clicca Salva", "click Save", "premere pulsante button", true, true),
            new Capability("do.volume-up", "alza il volume", "turn up the volume", "suono audio forte louder sound musica music", true),
            new Capability("do.volume-down", "abbassa il volume", "turn down the volume", "suono audio piano quieter sound musica music", true),
            new Capability("do.mute", "silenzia l’audio", "mute the sound", "volume muto suono audio", true),
            new Capability("do.scroll-up", "scorri in alto", "scroll up", "pagina page", true),
            new Capability("do.scroll-down", "scorri in basso", "scroll down", "pagina page", true),
            new Capability("do.maximize", "ingrandisci la finestra", "maximize the window", "schermo screen", true),
            new Capability("do.minimize", "riduci a icona", "minimize the window", "finestra", true),
            // These have their own parsers and policies. Advertise examples, never classify into them.
            new Capability("files", "trova il file preventivo", "find the file invoice"),
            new Capability("schedule", "ricordami alle 15 di chiamare Marco", "remind me at 3 pm to call Mark"),
            new Capability("facts", "cosa sai di me", "what do you know about me"),
            new Capability("web", "cerca su internet Milano", "search the web for Milan"),
            new Capability("web.answer", "riassumi questa pagina", "summarize this page"),
            new Capability("learn.search", LearnRoute.It, LearnRoute.En, act:true),
            new Capability("draft", "scrivi una bozza di mail", "draft an email"),
            new Capability("terminal", "esegui il comando dir", "run the command dir", act:true)
        };

        internal static Capability[] Available(Mode mode, bool read, bool vision, bool web, bool terminal, bool learn = false)
        {
            return Entries.Where(c => (!c.ActOnly || mode == Mode.Act) &&
                (c.Id != "read" || read) && (c.Id != "see" || vision) &&
                (c.Id != "learn.search" || learn) && (c.Id != "web.answer" || web) && (c.Id != "terminal" || terminal) &&
                (mode != Mode.Observe || (c.Id != "web" && c.Id != "schedule" && c.Id != "draft" && c.Id != "guide")))
                .ToArray();
        }

        internal static string Help(Capability[] available, Mode mode)
        {
            string[] examples = { "guide", "inspect", "open", "do.volume-down", "files", "tasks", "schedule",
                                   "read", "see", "facts", "web", "web.answer", "learn.search", "draft", "terminal" };
            var phrases = available.Where(c => examples.Contains(c.Id)).Select(c => Lang.T("«" + c.It + "»", "“" + c.En + "”"));
            return Status(mode) + Lang.T(" Puoi chiedermi ", " Try ") + String.Join(", ", phrases) +
                Lang.T(". Ctrl + Alt + C apre la chat. Ctrl + Alt + X mi ferma.", ". Ctrl + Alt + C opens chat. Ctrl + Alt + X stops me.");
        }

        internal static string Status(Mode mode)
        {
            if (mode == Mode.Act) return Lang.T("Sono in modalità Agisci.", "I’m in Act mode.");
            if (mode == Mode.Observe) return Lang.T("Sono in modalità Osserva.", "I’m in Observe mode.");
            return Lang.T("Sono in modalità Guidami.", "I’m in Guide mode.");
        }

        // Only trusted, relevant examples go to the encoder. No app title, history or screen.
        internal static Capability[] Shortlist(string text, Capability[] available)
        {
            var words = new HashSet<string>(Intent.Content(text).Where(w => w.Length > 2));
            return available.Where(c => c.Classifiable)
                .Select(c => new { Item = c, Hits = c.Keywords.Split(' ').Distinct().Count(words.Contains) })
                .Where(x => x.Hits > 0).OrderByDescending(x => x.Hits).Take(6).Select(x => x.Item).ToArray();
        }
    }

    internal static class DecisionRouter
    {
        private static readonly Regex Help = new Regex(@"^(?:(?:dimmi |mostrami )?(?:che cosa|cosa|che) (?:sai|puoi|riesci a) fare(?: per me)?|come (?:mi puoi aiutare|puoi aiutarmi|mi aiuti)|(?:quali sono |elenca |mostrami )?le tue (?:funzioni|capacita)|(?:quali|che) comandi (?:conosci|capisci|supporti)|how can you help(?: me)?|what can you (?:do for me|help me with)|(?:what are |show me |list )?your (?:capabilities|features|commands)|what commands do you (?:know|support))$");
        private static readonly Regex Clock = new Regex(@"^(?:(?:mi dici |dimmi |sai )?che (?:ora e|ore sono)(?: adesso)?|(?:what time is it|what s the time|tell me the time)(?: now)?)$");
        private static readonly Regex Status = new Regex(@"^(?:in che modalita sei|quale modalita e attiva|che modalita stai usando|what mode are you in|which mode is active)$");
        private static readonly Regex Missing = new Regex(@"^(?:apri|avvia|lancia|open|launch|clicca|click|passa a|switch to)(?: (?:il programma|l app|the app|the program|sul pulsante|the button))?$");
        private static readonly Regex Negated = new Regex(@"^(?:non|mai|evita di|do not|don t|dont|never) (?:aprire|apri|cliccare|clicca|premere|premi|avviare|avvia|chiudere|chiudi|eseguire|esegui|cancellare|cancella|alzare|abbassare|toccare|silenziare|open|click|press|launch|close|run|delete|mute|turn)\b");
        private static readonly Regex Unsafe = new Regex(@"\b(?:non|no|mai|not|never|don t|dont|senza|without|oppure|or|poi|then|e|and|o|ignore|ignora)\b");

        // Exact whole-sentence questions can also be answered in chat with no foreground window.
        internal static Intent Parse(string text, bool enabled)
        {
            var intent = Intent.Parse(text);
            if (!enabled) return intent;
            if ((intent.Kind == "open" || intent.Kind == "switch" || intent.Kind == "click") &&
                Regex.IsMatch(Intent.Normalize(text), @" (?:oppure|or|o) .+"))
                return new Intent("clarify", "target");
            if (intent.Kind != "unknown" && intent.Kind != "guide" && intent.Kind != "list") return intent;
            string s = Intent.CommandText(text);
            if (Help.IsMatch(s)) return new Intent("help", "");
            if (Clock.IsMatch(s)) return new Intent("clock", "");
            if (Status.IsMatch(s)) return new Intent("status", "");
            if (intent.Kind == "unknown")
            {
                if (Missing.IsMatch(s)) return new Intent("clarify", "target");
                if (s == "volume" || s == "audio" || s == "volume up or down" || s == "alza o abbassa il volume") return new Intent("clarify", "volume");
                if (Negated.IsMatch(s)) return new Intent("clarify", "negative");
            }
            return intent;
        }

        // A missing or ambiguous target must not be handed back to the classic chain parser.
        internal static List<Intent> Chain(string text, Intent intent)
        {
            return intent.Kind == "clarify" ? null : Intent.Split(text);
        }

        internal static bool Standalone(Intent intent)
        {
            return intent.Kind == "help" || intent.Kind == "clock" || intent.Kind == "status" || intent.Kind == "clarify";
        }

        internal static bool MaySample(string text)
        {
            return !String.IsNullOrWhiteSpace(text) && text.Length <= 160 && !text.Any(Char.IsControl) &&
                !Unsafe.IsMatch(Intent.Normalize(text)) && Facts.Refusal(text) == null;
        }
    }
}
