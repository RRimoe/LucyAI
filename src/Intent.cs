using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LucyAI
{
    // Level 0: deterministic Italian + English parsing. Parsing never acts: action kinds (click, open,
    // switch, do) only become actions through Program's mode gate and the Executor's safety checks.
    internal sealed class Intent
    {
        internal readonly string Kind;
        internal readonly string Argument;

        internal Intent(string kind, string argument)
        {
            Kind = kind;
            Argument = argument ?? "";
        }

        // Ordered: the first pattern that matches wins. Group "t" is the spoken target.
        private static readonly Regex[] Guides = {
            new Regex(@"^dove (?:(?:devo|posso|si) )?(?:clicc|clic|prem|tocc)\w* (?:per |a |ad |su |sul |sulla )?(?<t>.+)$"),
            new Regex(@"^come (?:faccio|posso|devo|si fa|si puo|potrei) (?:a |ad |per )?(?<t>.+)$"),
            new Regex(@"^come si (?<t>.+)$"),
            new Regex(@"^(?:dov e|dove e|dove sta|dove stanno|dove si trova|dove si trovano|dove trovo|dove posso trovare|dove sono|trovami|trova|cercami|cerca|mostrami|fammi vedere|indicami|evidenzia) (?<t>.+)$"),
            new Regex(@"^where (?:do|can|should) i (?:click|press|tap|go) (?:to |for |on )?(?<t>.+)$"),
            new Regex(@"^how (?:do|can|should|would) (?:i|you|we|one) (?<t>.+)$"),
            new Regex(@"^(?:where s|where is|where are|where can i find|where do i find|where would i find|find|show me|point to|point me to|highlight|locate) (?<t>.+)$"),
            // Speech recognizers often drop the apostrophe: "dovè il pulsante", "wheres save".
            new Regex(@"^(?:dove|dov|wheres|where) (?<t>.+)$")
        };

        private static readonly Regex[] Lists = {
            new Regex(@"^(?:cosa|che cosa|che) (?:posso|si puo) (?:cliccare|premere|fare|usare|toccare)(?: qui| qua| in questa finestra)?$"),
            new Regex(@"^(?:quali|che) (?:pulsanti|comandi|tasti|bottoni) (?:ci sono|posso usare|vedi|ho)(?: qui| qua)?$"),
            new Regex(@"^(?:mostrami|dimmi) (?:i )?(?:pulsanti|comandi)(?: qui| qua)?$"),
            new Regex(@"^what can i (?:click|press|do|use|tap)(?: here| on this screen| in this window)?$"),
            new Regex(@"^what (?:buttons|commands|options) (?:are there|can i use|do you see|do i have)(?: here)?$"),
            new Regex(@"^(?:show me|list|tell me) (?:the )?(?:buttons|commands)(?: here)?$")
        };

        // Whole-sentence commands with a fixed argument ("kind:argument", pattern).
        private const string WindowTail = @"(?: (?:la|questa) finestra| finestra| (?:this|the) window| window| (?:questa|la|l) app| (?:questo|il) programma| (?:this|the) app)?";
        private const string PageTail = @"(?: la pagina| nella pagina| the page| un po| a bit)?";
        private static readonly string[] CommandSpec = {
            "do:minimize", @"(?:riduci(?: a icona)?|minimizza|minimize|minimise)" + WindowTail,
            "do:maximize", @"(?:ingrandisci|massimizza|maximize|maximise)" + WindowTail,
            "do:restore", @"(?:ripristina(?: giu)?|restore(?: down)?)" + WindowTail,
            "do:close", @"(?:chiudi|close)" + WindowTail,
            "do:scroll-down", @"(?:scorri(?: in| verso il)? (?:giu|basso)|scendi|vai giu|scroll down|page down)" + PageTail,
            "do:scroll-up", @"(?:scorri(?: in| verso l)? (?:su|alto)|sali|vai su|scroll up|page up)" + PageTail,
            "do:back", @"(?:torna indietro|vai indietro|indietro|pagina precedente|go back|back|previous page)",
            "do:copy", @"(?:copia|copy)(?: (?:questo|questa|quello|il testo|la selezione|this|that|it|the text|the selection))?",
            "do:volume-up", @"(?:alza(?: il)? volume|alza l audio|aumenta(?: il)? volume|volume su|piu volume|volume up|turn (?:the )?volume up|turn up(?: the)? volume|louder)",
            "do:volume-down", @"(?:abbassa(?: il)? volume|abbassa l audio|diminuisci(?: il)? volume|volume giu|meno volume|volume down|turn (?:the )?volume down|turn down(?: the)? volume|quieter)",
            "do:mute", @"(?:muto|metti(?: in| il)? muto|togli(?: l)? audio|togli il muto|silenzia(?: l audio| il volume)?|disattiva(?: l)? audio|riattiva(?: l)? audio|mute|unmute|mute (?:the )?(?:sound|audio|volume))",
            "mode:observe", @"(?:(?:modalita|modo) osserva|solo osserva|osserva(?: soltanto| e basta| solo)?|observe(?: mode| only)?|just observe|watch only|only watch)",
            "mode:guide", @"(?:(?:modalita|modo) guid(?:ami|a)|guidami|guide(?: me)?(?: mode)?)",
            "mode:act", @"(?:(?:modalita|modo) (?:agisci|azione)|agisci|act(?: mode)?|action mode|act for me)",
            // 0.6 multi-step tasks: hand the rest over, hold on, carry on.
            "takeover:", @"(?:(?:vabbe|va be|va bene|ok|okay|dai|allora) )?(?:fallo tu|fai tu|fallo te|fai te|pensaci tu|continua tu|finisci tu|fallo per me|do it for me|you do it|you do the rest|do the rest|take over|you take over|finish it|finish it for me)",
            "wait:", @"(?:aspetta|aspetta un attimo|un attimo|un momento|fermati un attimo|wait|wait a moment|wait a second|hold on|one moment|just a moment)",
            "continue:", @"(?:continua|continuiamo|vai avanti|andiamo avanti|prosegui|proseguiamo|e poi|poi|continue|go on|keep going|carry on|next|next step|what next|e adesso|e ora)",
            "yes:", @"(?:si|si grazie|si procedi|si conferma|si vai|conferma|confermo|procedi|vai pure|fallo|fallo pure|yes|yes please|yeah|confirm|go ahead|yes go ahead|do it)",
            "no:", @"(?:no|no grazie|non farlo|non lo fare|no thanks|no thank you|don t|dont|do not|don t do it)"
        };
        private static readonly Regex[] Commands = BuildCommands();

        private static Regex[] BuildCommands()
        {
            var commands = new Regex[CommandSpec.Length / 2];
            for (int i = 0; i < commands.Length; i++) commands[i] = new Regex("^" + CommandSpec[2 * i + 1] + "$");
            return commands;
        }

        // Actions with a spoken target. Group "t" is the control, app or window name.
        private static readonly Regex Click = new Regex(@"^(?:clicca|clicchi|clic|cliccami|fai clic|fai click|premi|premimi|schiaccia|tocca|click|press|tap|hit)(?: (?:su|sul|sulla|sullo|sui|sugli|on))? (?<t>.+)$");
        private static readonly Regex Press = new Regex(@"^(?:premi|premimi|schiaccia|pigia|usa|press|hit|push|tap|use)(?: (?:su|sul|on))? (?<t>.+)$");
        private static readonly Regex Open = new Regex(@"^(?:apri|aprimi|avvia|lancia|open|launch|start)(?: (?:l app|l applicazione|il programma|the app|the program|app))? (?<t>.+)$");
        private static readonly Regex Switch = new Regex(@"^(?:passa a|passa ad|passa al|passa alla|vai a|vai ad|vai al|vai alla|vai su|torna a|torna su|switch to|switch over to|go to|change to|bring up) (?<t>.+)$");
        // Words that mean "a control inside this window", so "apri il menu File" clicks rather than launches.
        private static readonly Regex InWindow = new Regex(@"\b(?:menu|scheda|tab|pulsante|bottone|button)\b");
        private static readonly HashSet<string> AppWords = new HashSet<string>(StringComparer.Ordinal) {
            "finestra", "window", "app", "applicazione", "programma", "program", "application"
        };

        // Words that frame a request but never name a control.
        private static readonly HashSet<string> Filler = new HashSet<string>(StringComparer.Ordinal) {
            "il", "lo", "la", "l", "i", "gli", "le", "un", "una", "uno", "del", "della", "dello", "dei", "degli",
            "delle", "di", "da", "per", "a", "ad", "su", "sul", "sulla", "al", "alla", "allo", "in", "nel", "nella",
            "con", "questo", "questa", "quello", "quella", "qui", "qua", "mi", "ti", "si", "ci", "e", "o",
            "pulsante", "pulsanti", "tasto", "tasti", "bottone", "menu", "voce", "scheda", "comando", "comandi",
            "icona", "opzione", "link", "collegamento", "casella", "the", "an", "to", "for", "of", "on", "at",
            "this", "that", "it", "my", "me", "here", "there", "button", "buttons", "key", "tab", "item",
            "option", "icon", "command", "commands", "please", "favore"
        };

        // Generic verbs weigh less when a more specific word follows ("open settings" -> Settings).
        private static readonly HashSet<string> Light = new HashSet<string>(StringComparer.Ordinal) {
            "apri", "aprire", "open", "vai", "andare", "go", "usa", "usare", "use", "trova", "find", "cambia",
            "cambiare", "change", "metti", "mettere", "put", "fai", "fare", "make", "do", "clicca", "cliccare",
            "click", "premi", "premere", "press", "seleziona", "selezionare", "select", "attiva", "attivare", "enable"
        };

        private static readonly string[][] Groups = {
            new[] { "salva", "salvare", "save", "saving", "salvataggio" },
            new[] { "stampa", "stampare", "print", "printing" },
            new[] { "apri", "aprire", "open" },
            new[] { "chiudi", "chiudere", "close" },
            new[] { "nuovo", "nuova", "new", "crea", "creare", "create" },
            new[] { "esporta", "esportare", "export" },
            new[] { "importa", "importare", "import" },
            new[] { "inserisci", "inserire", "insert" },
            new[] { "impostazioni", "settings", "opzioni", "options", "preferenze", "preferences" },
            new[] { "cerca", "cercare", "search", "trova", "trovare", "find" },
            new[] { "annulla", "annullare", "undo" },
            new[] { "ripeti", "ripetere", "ripristina", "redo" },
            new[] { "condividi", "condividere", "share" },
            new[] { "copia", "copiare", "copy" },
            new[] { "incolla", "incollare", "paste" },
            new[] { "taglia", "tagliare", "cut" },
            new[] { "elimina", "eliminare", "cancella", "cancellare", "delete", "remove" },
            new[] { "modifica", "modificare", "edit" },
            new[] { "visualizza", "visualizzare", "view" },
            new[] { "aiuto", "guida", "help" },
            new[] { "indietro", "back" },
            new[] { "avanti", "forward" },
            new[] { "aggiorna", "aggiornare", "refresh", "reload" },
            new[] { "invia", "inviare", "send" },
            new[] { "file" }
        };

        private static readonly Dictionary<string, string[]> Synonyms = BuildSynonyms();

        private static Dictionary<string, string[]> BuildSynonyms()
        {
            var table = new Dictionary<string, string[]>(StringComparer.Ordinal);
            foreach (var group in Groups)
                foreach (var word in group) table[word] = group;
            return table;
        }

        // Lowercase, accents stripped, punctuation (including ’ and ') turned into single spaces.
        internal static string Normalize(string text)
        {
            if (String.IsNullOrEmpty(text)) return "";
            string decomposed = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
            var plain = new StringBuilder(decomposed.Length);
            foreach (char c in decomposed)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                plain.Append(Char.IsLetterOrDigit(c) ? c : ' ');
            }
            return Regex.Replace(plain.ToString(), @"\s+", " ").Trim();
        }

        internal static string CommandText(string text)
        {
            string s = Normalize(text);
            s = Regex.Replace(s, @"^(?:(?:ehi|ciao|hey|hello|hi|ok|okay) )?(?:lucy|luci|lusi) ", "");
            s = Regex.Replace(s, @"^(?:per favore|please|scusa|scusami|excuse me) ", "");
            s = Regex.Replace(s, @"^(.+?) (?:per favore|please|lucy|luci|lusi)$", "$1");
            return s;
        }

        internal static Intent Parse(string text)
        {
            string s = CommandText(text);
            string kind = Exact(s);
            if (kind != null) return new Intent(kind, "");
            Intent asked = Explaining(s); // 1.1 why
            if (asked != null) return asked;
            if (WhichApp.IsMatch(s)) return new Intent("app", "");
            Intent suggest = Suggestions(s); // 1.1 sensors: before reminders, so no phrase about them is scheduled.
            if (suggest != null) return suggest;
            Intent scheduled = Scheduling(s, text);
            if (scheduled != null) return scheduled;
            Intent taught = Procedural(s);
            if (taught != null) return taught;
            if (FileWords.Parse(text) != null) return new Intent("files", text); // 1.2 files: before background jobs and actions.
            Intent job = Background(s, text);
            if (job != null) return job;
            Intent recall = Recall(s);
            if (recall != null) return recall;
            foreach (var list in Lists)
                if (list.IsMatch(s)) return new Intent("list", "");
            Intent typed = Dictation(text, s);
            if (typed != null) return typed;
            Intent action = Act(s);
            if (action != null) return action;
            foreach (var guide in Guides)
            {
                var match = guide.Match(s);
                if (!match.Success) continue;
                string target = String.Join(" ", Content(match.Groups["t"].Value).ToArray());
                return target.Length == 0 ? new Intent("unknown", "") : new Intent("guide", target);
            }
            return new Intent("unknown", "");
        }

        // "che programma ho aperto in questo momento?", "what app am I using right now?"
        private static readonly Regex WhichApp = new Regex(
            @"^(?:(?:in )?(?:che|quale|cosa) (?:programma|app|applicazione|finestra) (?:ho aperto|ho davanti|sto usando|uso|e aperta|e aperto|c e aperto|c e aperta|e attiva|e attivo|e questo|e questa|sono)|" +
            @"(?:what|which) (?:program|app|application|window) (?:is (?:this|open|active)|am i (?:using|in)|do i have open|have i got open))" +
            @"(?: (?:in questo momento|adesso|ora|qui|right now|now|here))?$");

        // 1.1 why: "perché hai cliccato Salva?", "chi ti ha detto di farlo?", "cosa hai fatto?". Kinds: "why" and
        // "did", Argument "hint:target" (hint: any, press, open, close, type, switch, minimize, maximize,
        // scroll, copy, background; "did" also "before"). The answer comes from actions.log (Why.cs).
        private static readonly Regex WhyAsk = new Regex(
            @"^(?:perche|come mai|per quale (?:motivo|ragione)) (?:mi |me )?(?:hai|l hai|lo hai|la hai|le hai|li hai|sei|te ne sei) (?:appena |gia |poco fa |prima )?(?<v>\w+)(?: (?<t>.+))?$");
        private static readonly Regex WhoAsk = new Regex(
            @"^chi (?:ti ha|te l ha|te lo ha|ti aveva|te l aveva) (?:detto|chiesto|ordinato)(?: (?:di|de) (?<v>\w+))?(?: (?<t>.+))?$");
        private static readonly Regex WhyAskEn = new Regex(
            @"^(?:why|how come)(?: did| have| would)? you (?:just |already )?(?<v>\w+)(?: (?<t>.+))?$");
        private static readonly Regex WhoAskEn = new Regex(
            @"^who (?:asked|told|wanted|made) you(?: to (?<v>\w+))?(?: (?<t>.+))?$");
        private static readonly Regex DidAsk = new Regex(
            @"^(?:cosa|che cosa|che|cos) (?:hai|mi hai) (?:appena |gia )?fatto(?: (?<w>adesso|ora|poco fa|ultimamente|prima|finora|oggi|prima di questo|per me|di recente))?$|" +
            @"^what (?:did you|have you) (?:just |already )?(?:do|done)(?: (?<w>now|just now|recently|before|before that|earlier|so far|today|for me|last))?$|^what was your last action$|^(?:qual e )?l ultima (?:cosa|azione) che hai fatto$");
        private static readonly Dictionary<string, string> WhyVerbs = BuildWhyVerbs();

        private static Dictionary<string, string> BuildWhyVerbs()
        {
            var table = new Dictionary<string, string>(StringComparer.Ordinal);
            string[] spec = {
                "any", "fatto fare farlo farla farle farli do done did that this it",
                "press", "cliccato cliccare clicca premuto premere premerlo schiacciato schiacciare toccato toccare selezionato selezionare click clicked press pressed hit tap tapped push pushed select selected",
                "open", "aperto aprire aprirlo aprirla avviato avviare lanciato lanciare open opened launch launched start started",
                "close", "chiuso chiudere chiuderlo chiuderla close closed",
                "type", "scritto scrivere scriverlo digitato digitare type typed write wrote written",
                "switch", "passata passato passare cambiato cambiare andata andato switch switched went",
                "minimize", "ridotto ridurre minimizzato minimizzare minimize minimized minimise minimised",
                "maximize", "ingrandito ingrandire massimizzato massimizzare ripristinato maximize maximized maximise maximised restore restored",
                "scroll", "scorso scorrere scrollato scroll scrolled",
                "copy", "copiato copiare copy copied"
            };
            for (int i = 0; i < spec.Length; i += 2)
                foreach (string word in spec[i + 1].Split(' ')) table[word] = spec[i];
            return table;
        }

        // Words that point at "that action" rather than name one.
        private static readonly HashSet<string> Deictic = new HashSet<string>(StringComparer.Ordinal) {
            "cosi", "questo", "questa", "quello", "quella", "cio", "questa cosa", "quella cosa", "that", "this", "it", "so",
            "adesso", "ora", "poco", "fa", "prima", "now", "just", "then", "earlier", "before", "there", "like", "su", "sul",
            "sulla", "on", "the", "il", "la", "lo", "l", "tasto", "key", "pulsante", "button", "cosa", "thing", "for", "me", "mi",
            "of", "to", "a", "in", "di", "per", "finestra", "window", "app", "programma", "program", "campo", "field", "nel", "into"
        };

        private static Intent Explaining(string s)
        {
            var did = DidAsk.Match(s);
            if (did.Success)
            {
                string when = did.Groups["w"].Value;
                bool before = when == "prima" || when == "before" || when == "before that" || when == "earlier" || when == "finora" ||
                              when == "so far" || when == "oggi" || when == "today" || when == "ultimamente" || when == "di recente" ||
                              when == "recently" || when == "prima di questo";
                return new Intent("did", before ? "before:" : "any:");
            }
            foreach (var regex in new[] { WhyAsk, WhoAsk, WhyAskEn, WhoAskEn })
            {
                var match = regex.Match(s);
                if (!match.Success) continue;
                string verb = match.Groups["v"].Value, hint;
                if (verb.Length == 0) hint = "any";
                else if (!WhyVerbs.TryGetValue(verb, out hint)) return null; // "perché sei triste?" is not about an action.
                var words = new List<string>();
                foreach (string word in match.Groups["t"].Value.Split(' '))
                    if (word.Length > 0 && !Deictic.Contains(word)) words.Add(word);
                return new Intent("why", hint + ":" + String.Join(" ", words.ToArray()));
            }
            return null;
        }

        // 1.1 sensors ("Suggerimenti"): kind "suggest", Argument "on", "off", "on:<sensor>", "off:<sensor>",
        // "today" (quiet for the rest of the day) or "never" (the sensor that just asked goes off). Every
        // phrase names suggestions, except "non chiedermelo più", so none can clash with other requests.
        private const string SuggestNoun = @"(?:(?:i|dei|le|gli|altri|the|any|your|more) )?(?:suggerimenti|suggerimento|consigli|suggestions|suggestion|tips)";
        private const string SensorWord = @"(?<s>download|downloads|file scaricati|scaricati|errori ripetuti|errori|repeated errors|errors|error|appunti|clipboard)";
        private const string SensorLink = @"(?: (?:sui|sugli|sulle|sul|per i|per gli|per le|dei|degli|delle|on|about|for)(?: the)? " + SensorWord + ")";
        private static readonly Regex SuggestOff = new Regex(
            @"^(?:(?:smetti|smettila|basta|finiscila)(?: di)? (?:darmi|dare|farmi|fare|propormi|mandarmi) " + SuggestNoun + SensorLink + "?|" +
            @"(?:disattiva|spegni|togli|disabilita|ferma) " + SuggestNoun + SensorLink + "?|" +
            @"(?:niente|basta|no) (?:piu )?(?:suggerimenti|consigli)|" +
            @"(?:stop|disable|turn off|switch off)(?: giving me| making| sending me)? " + SuggestNoun + SensorLink + "?|" +
            @"no more suggestions|(?:turn off|disable|switch off|stop)(?: the)? " + SensorWord + " suggestions)$");
        private static readonly Regex SuggestOn = new Regex(
            @"^(?:(?:attiva|riattiva|accendi|abilita|turn on|enable|switch on)(?: di nuovo| again)? " + SuggestNoun + SensorLink + "?|" +
            @"(?:turn on|enable|switch on)(?: the)? " + SensorWord + " suggestions)$");
        private static readonly Regex SuggestToday = new Regex(
            @"^(?:(?:niente|nessun|basta|no) (?:suggerimenti|suggerimento|consigli)(?: per)? oggi|(?:silenzia|zittisci)(?: i)? suggerimenti(?: per)? oggi|" +
            @"no (?:more )?suggestions(?: for)? today|(?:mute|silence|pause) suggestions(?: for)? today)$");
        private static readonly Regex SuggestNever = new Regex(
            @"^(?:non (?:me lo |mi )?(?:chiedermelo|chiedermi|chiedere|chiederlo)(?: mai)? piu|non me lo chiedere(?: mai)? piu|" +
            @"don t ask(?: me)?(?: that)? again|dont ask(?: me)?(?: that)? again|never ask(?: me)?(?: that)? again|stop asking(?: me)?(?: that)?)$");

        private static Intent Suggestions(string s)
        {
            if (SuggestNever.IsMatch(s)) return new Intent("suggest", "never");
            if (SuggestToday.IsMatch(s)) return new Intent("suggest", "today");
            var match = SuggestOff.Match(s);
            if (match.Success) return new Intent("suggest", match.Groups["s"].Success ? "off:" + SensorKey(match.Groups["s"].Value) : "off");
            match = SuggestOn.Match(s);
            if (match.Success) return new Intent("suggest", match.Groups["s"].Success ? "on:" + SensorKey(match.Groups["s"].Value) : "on");
            return null;
        }

        private static string SensorKey(string word)
        {
            if (word.Contains("scaricat") || word.StartsWith("download", StringComparison.Ordinal)) return Sensor.Downloads;
            if (word.StartsWith("error", StringComparison.Ordinal) || word.Contains("errors")) return Sensor.Errors;
            return Sensor.Clipboard;
        }

        // 0.7 saved procedures: record, save, run, list, forget. Checked before actions, so
        // "avvia la procedura…" runs a procedure instead of opening an app.
        private const string ProcNoun = @"(?:la |una |questa |il |the |a |this |my )?(?:procedura|sequenza|routine|procedure|macro)";
        private static readonly Regex Record = new Regex(@"^(?:registra|impara|osservami|guardami|record|learn|watch me)(?: " + ProcNoun + @")?(?: (?:nuova|new))?$");
        private static readonly Regex Save = new Regex(@"^(?:salva|memorizza|ricorda|save|store|remember)(?: " + ProcNoun + @")? (?:come|con il nome|chiamandola|as|called|named) (?<t>.+)$");
        private static readonly Regex Run = new Regex(@"^(?:esegui|fai|ripeti|avvia|lancia|run|do|play|start|repeat) " + ProcNoun + @" (?<t>.+)$");
        private static readonly Regex Forget = new Regex(@"^(?:dimentica|cancella|elimina|forget|delete|remove) " + ProcNoun + @" (?<t>.+)$");
        private static readonly Regex Known = new Regex(@"^(?:quali|che|elenca|elencami|mostrami|dimmi|what|which|list|show me)(?: (?:le|i|the|my))? (?:procedure|sequenze|routine|procedures|routines|macros)(?: (?:conosci|hai|sai|salvate|registrate|do you know|have you got|you know|saved))?(?: fare)?$");
        private static readonly Regex EndRecord = new Regex(@"^(?:fine registrazione|ferma la registrazione|stop recording|end recording|ho finito|finito|i m done|done)$");

        private static Intent Procedural(string s)
        {
            if (Record.IsMatch(s)) return new Intent("record", "");
            if (EndRecord.IsMatch(s)) return new Intent("record-end", "");
            if (Known.IsMatch(s)) return new Intent("procedures", "");
            foreach (var pair in new[] { new KeyValuePair<string, Regex>("save-procedure", Save), new KeyValuePair<string, Regex>("run-procedure", Run),
                                         new KeyValuePair<string, Regex>("forget-procedure", Forget) })
            {
                var match = pair.Value.Match(s);
                if (match.Success && match.Groups["t"].Value.Trim().Length > 0) return new Intent(pair.Key, match.Groups["t"].Value.Trim());
            }
            return null;
        }

        // 1.0 scheduled tasks and reminders (Tasks.cs). Checked before procedures, so "ogni giorno alle 9
        // esegui la procedura posta" schedules it; "ricorda la procedura come…" has no time and still saves.
        // Kinds: "schedule" (Argument = the original words, parsed again with the current time),
        // "tasks" (list), "forget-task" (Argument = number or words), "forget-tasks" (all, asks first).
        private const string TaskNoun = @"(?:promemoria|compito|compiti|impegno|impegni|avviso|avvisi|attivita|reminder|reminders|task|tasks|scheduled task|scheduled tasks|alarm|alarms)";
        private static readonly Regex[] TaskList = {
            new Regex(@"^(?:quali|che|elenca|elencami|mostrami|dimmi|leggimi|fammi vedere)(?: sono)?(?: (?:i|le|gli|tutti i|tutte le))?(?: (?:miei|mie|tuoi))? " + TaskNoun +
                      @"(?: (?:programmati|pianificati|attivi|salvati))?(?: (?:ho|hai|ci sono|abbiamo))?(?: (?:in programma|programmati|impostati|salvati|per oggi|oggi))?$"),
            new Regex(@"^(?:i miei|my) " + TaskNoun + "$"),
            new Regex(@"^(?:what|which|list|show|show me|tell me|read|read me)(?: (?:are|is))?(?: (?:my|the|all|all my|all the))? " + TaskNoun +
                      @"(?: (?:do i have|have i got|are there|are set|are scheduled|you have|do you have|have you got))?(?: (?:set|scheduled|today|for today))?$"),
            new Regex(@"^(?:what s|what is) (?:scheduled|planned|on my schedule|on the schedule)(?: (?:today|for today))?$"),
            new Regex(@"^(?:cosa|che cosa) (?:c e|hai|ho) in programma(?: oggi)?$")
        };
        private const string Delete = @"(?:cancella|elimina|rimuovi|togli|annulla|delete|remove|cancel|clear)";
        private static readonly Regex TaskClear = new Regex("^" + Delete + @"(?: (?:tutti|tutte|all))?(?: (?:i|gli|le|all|the|my|all my|all the|i miei|le mie))? " +
            @"(?:promemoria|compiti|impegni|avvisi|reminders|tasks|scheduled tasks|alarms)$");
        private static readonly Regex TaskForget = new Regex("^" + Delete + @"(?: (?:il|lo|la|l|the|my))? " + TaskNoun + @" (?<t>.+)$");
        private static readonly Regex TaskForgetNth = new Regex("^" + Delete + @"(?: (?:il|lo|la|l|the|my))? (?<t>primo|secondo|terzo|quarto|quinto|sesto|settimo|ottavo|nono|decimo|first|second|third|fourth|fifth|sixth|seventh|eighth|ninth|tenth|last|ultimo) " + TaskNoun + "$");

        private static Intent Scheduling(string s, string text)
        {
            foreach (var regex in TaskList)
                if (regex.IsMatch(s)) return new Intent("tasks", "");
            // "cancella i promemoria" is every one; "cancella il promemoria Marco" is one.
            if (TaskClear.IsMatch(s) && !Regex.IsMatch(s, @"^\S+(?: (?:il|lo|la|l|the|my))? (?:promemoria|reminder|task|compito|impegno|avviso)$")) return new Intent("forget-tasks", "");
            var match = TaskForgetNth.Match(s);
            if (match.Success) return new Intent("forget-task", match.Groups["t"].Value);
            match = TaskForget.Match(s);
            if (match.Success) return new Intent("forget-task", match.Groups["t"].Value);
            if (Tasks.Incomplete(s) || Tasks.Parse(text, DateTime.Now) != null) return new Intent("schedule", text);
            return null;
        }

        // 1.0 background jobs (Background.cs): a mail draft or a table in a file, made while the user keeps
        // working. They need a document noun, so "scrivi Ciao" still types and "scrivi: una mail" (colon or
        // quotes) is dictation. Kinds: "draft" and "sheet" (Argument = the original words), "jobs" (what
        // is running), "cancel-jobs".
        private static readonly Regex JobStatus = new Regex(
            @"^(?:(?:cosa|che cosa|che) stai facendo|a che punto sei|a che punto (?:e|sei con) (?:il|la|lo) (?:lavoro|bozza|mail|email|tabella|file)|" +
            @"(?:quali|che) lavori (?:hai|stai facendo|ci sono)(?: in corso| in background)?|(?:hai|ci sono) lavori in (?:corso|background)|" +
            @"lavori in (?:corso|background)|stato (?:dei|del) lavor[io](?: in background)?|" +
            @"what are you (?:doing|working on)|how far (?:along )?are you|are you done(?: yet)?|(?:background )?(?:job|jobs) status|" +
            @"status of (?:the |my )?(?:background )?(?:job|jobs|work)|what (?:jobs|background jobs) are running)$");
        private static readonly Regex JobCancel = new Regex(
            @"^(?:annulla|ferma|interrompi|cancella|smetti|stop|cancel|abort)(?: (?:il|i|la|le|tutti i|the|all|all the|my))? " +
            @"(?:lavoro|lavori|compito in background|lavoro in background|lavori in background|bozza|tabella|job|jobs|background job|background jobs|background work|background task|background tasks)" +
            @"(?: (?:in background|in corso|in the background))?$");

        private static Intent Background(string s, string text)
        {
            if (JobStatus.IsMatch(s)) return new Intent("jobs", "");
            if (JobCancel.IsMatch(s)) return new Intent("cancel-jobs", "");
            string kind = Requests.Kind(s);
            if (kind == null) return null;
            // The dictation rule: "scrivi mail…", "scrivi ciao nel file…" (no article) or "scrivi: una mail…" type the words.
            if (Regex.IsMatch(text ?? "", @"^\W*(?:(?:ehi |ciao |hey |ok )?(?:lucy|luci)\W+)?(?:scrivi|digita|type|write)\s*[:«""“‘']", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
                Regex.IsMatch(s, @"^(?:scrivi|digita|type|write) (?!(?:una|un|uno|la|le|a|an|the|me|mi) )")) return null;
            return new Intent(kind, text);
        }

        // 0.6: "come faccio a…" / "how do I…" asks for a procedure, possibly in several steps.
        private static readonly Regex HowTo = new Regex(@"^(?:come (?:faccio|posso|devo|si fa|si puo|potrei|si)|how (?:do|can|should|would) (?:i|you|we|one)) ");

        internal static bool IsHowTo(string text)
        {
            string s = Normalize(text);
            s = Regex.Replace(s, @"^(?:(?:ehi|ciao|hey|hello|hi|ok|okay) )?(?:lucy|luci|lusi) ", "");
            return HowTo.IsMatch(s);
        }

        // 0.6, Level 0: "apri Blocco note e ingrandisci" or "scorri giù e poi copia" in one breath.
        // Split only when every part is on its own an action Lucy knows (open, switch, click, window
        // and system commands), so names such as "Bianco e nero" stay whole. At most four parts.
        private static readonly Regex Joint = new Regex(@" (?:e poi|e dopo|poi|dopo|e quindi|quindi|and then|then|e|ed|and) ");
        private static readonly HashSet<string> Chainable = new HashSet<string>(StringComparer.Ordinal) { "open", "switch", "click", "do", "type", "keys" };
        // The same joints on the words as written, so typed text keeps its case: "scrivi Ciao e premi invio".
        private static readonly Regex RawJoint = new Regex(@"[\s,;]+(?:e poi|e dopo|poi|dopo|e quindi|quindi|and then|then|e|ed|and)[\s,]+",
                                                           RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static List<Intent> Split(string text)
        {
            string s = Normalize(text);
            s = Regex.Replace(s, @"^(?:(?:ehi|ciao|hey|hello|hi|ok|okay) )?(?:lucy|luci|lusi) ", "");
            var parts = Joint.Split(s);
            if (parts.Length < 2 || parts.Length > 4) return null;
            var intents = new List<Intent>();
            string[] raw = null;
            for (int i = 0; i < parts.Length; i++)
            {
                var intent = Parse(parts[i]);
                if (!Chainable.Contains(intent.Kind)) return null;
                if (intent.Kind == "type")
                {
                    if (raw == null) raw = RawJoint.Split(text.Trim());
                    if (raw.Length != parts.Length) return null;
                    intent = Parse(raw[i]);
                    if (intent.Kind != "type") return null;
                }
                intents.Add(intent);
            }
            return intents;
        }

        // 1.0: "apri Excel e crea una tabella…": the request starts by opening (or switching to) an app
        // and goes on with something only the model can plan. Returns that first step, or null.
        // names: apps the user may mean, so "apri Bianco e nero" stays one name.
        internal static Intent Lead(string text, IList<string> names)
        {
            string rest;
            return Lead(text, names, out rest);
        }

        // rest: what follows the joint, as written.
        internal static Intent Lead(string text, IList<string> names, out string rest)
        {
            rest = "";
            if (String.IsNullOrEmpty(text)) return null;
            // "Lucy, apri…" or "apri Bianco e nero, poi…": try each joint until the words before it open an app.
            foreach (Match joint in LeadJoint.Matches(text))
            {
                string tail = Normalize(text.Substring(joint.Index + joint.Length));
                if (tail.Length == 0) return null;
                var intent = Parse(text.Substring(0, joint.Index));
                if (intent.Kind != "open" && intent.Kind != "switch") continue;
                string word = Normalize(joint.Value);
                string phrase = " " + intent.Argument + (word.Length > 0 ? " " + word : "") + " " + tail.Split(' ')[0] + " ";
                bool named = false;
                if (names != null)
                    foreach (string name in names)
                        if ((" " + Normalize(name) + " ").Contains(phrase)) named = true;
                if (!named) { rest = text.Substring(joint.Index + joint.Length).Trim(); return intent; }
            }
            return null;
        }

        // The first comma or joint word: "apri Excel, crea…", "apri Excel e crea…".
        private static readonly Regex LeadJoint = new Regex(@"\s*[,;:]\s*(?:(?:e poi|e dopo|poi|dopo|e quindi|quindi|and then|then|e|ed|and)\s+)?|\s+(?:e poi|e dopo|poi|dopo|e quindi|quindi|and then|then|e|ed|and)\s+",
                                                            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // 1.0 typing: "scrivi Ciao Mondo", "digita: 12,50", "type «Hello»". The text keeps its case, so it
        // comes from the words as written. "scrivi una mail a Mario" is a task, not dictation: an article
        // right after the verb (unless the text is quoted or follows a colon) leaves it to the model.
        private static readonly Regex Dictate = new Regex(@"^(?:scrivi|digita|type|write) (?<t>.+)$");
        private static readonly Regex RawDictate = new Regex(@"\b(?:scrivi|digita|type|write)\b(?<colon>\s*:)?\s*(?<t>.*)$",
                                                             RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
        private static readonly HashSet<string> Articles = new HashSet<string>(StringComparer.Ordinal) {
            "un", "una", "uno", "il", "lo", "la", "i", "gli", "le", "l", "del", "della", "dello", "dei", "degli", "delle",
            "a", "an", "the", "some", "me", "mi", "ci", "al", "alla", "ai", "allo", "agli", "alle", "to", "qualcosa", "something"
        };

        private static Intent Dictation(string raw, string s)
        {
            var match = Dictate.Match(s);
            if (!match.Success || raw == null) return null;
            var written = RawDictate.Match(raw);
            if (!written.Success) return null;
            string text = written.Groups["t"].Value.Trim();
            text = Regex.Replace(text, @"[\s,]+(?:per favore|please|lucy)[\s.!]*$", "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            bool quoted = false;
            foreach (string pair in new[] { "«»", "\"\"", "“”", "''", "‘’" })
                if (text.Length >= 2 && text[0] == pair[0] && text[text.Length - 1] == pair[1])
                {
                    text = text.Substring(1, text.Length - 2);
                    quoted = true;
                    break;
                }
            // Speech recognizers end every sentence with a full stop.
            if (!quoted && text.EndsWith(".", StringComparison.Ordinal) && !text.EndsWith("..", StringComparison.Ordinal))
                text = text.Substring(0, text.Length - 1).TrimEnd();
            if (text.Length == 0 || text.Length > Typing.MaxText) return null;
            if (!quoted && !written.Groups["colon"].Success && Articles.Contains(match.Groups["t"].Value.Split(' ')[0])) return null;
            return new Intent("type", text);
        }

        private static Intent Act(string s)
        {
            for (int i = 0; i < Commands.Length; i++)
                if (Commands[i].IsMatch(s))
                {
                    string[] spec = CommandSpec[2 * i].Split(':');
                    return new Intent(spec[0], spec[1]);
                }
            // 1.0: "premi invio", "press ctrl+s". Only a combination of the allowlist; "premi OK" still clicks.
            var press = Press.Match(s);
            if (press.Success)
            {
                string combo = Keys.Spoken(press.Groups["t"].Value);
                if (combo != null) return new Intent("keys", combo);
            }
            var match = Click.Match(s);
            string kind = "click";
            if (!match.Success) { match = Open.Match(s); kind = "open"; }
            if (!match.Success) { match = Switch.Match(s); kind = "switch"; }
            if (!match.Success) return null;
            string spoken = match.Groups["t"].Value;
            if (kind == "open" && InWindow.IsMatch(spoken)) kind = "click";
            var words = Content(spoken);
            if (kind != "click") words.RemoveAll(delegate(string word) { return AppWords.Contains(word); });
            string target = String.Join(" ", words.ToArray());
            return target.Length == 0 ? new Intent("unknown", "") : new Intent(kind, target);
        }

        // 0.5 screen memory. Kinds: "previous" (back to the window before), "error" (what the last dialog
        // said), "earlier" (Argument = minutes ago, "0" = just before), "recap" (Argument = minutes, "0" = all).
        private const string Back = @"(?:torna|ritorna|tornare|vai|passa|riportami|portami|rimettimi)(?: indietro)?(?: (?:a|ad|al|alla|all|allo|su|sul|sulla|nella|nel|in))?";
        private static readonly Regex[] Previous = {
            new Regex("^" + Back + @"(?: (?:la|il|l|quella|quello))?(?: (?:finestra|app|applicazione|programma))? (?:di prima|precedente|prima)$"),
            new Regex(@"^(?:la |il )?(?:finestra|app|programma) (?:di prima|precedente)$"),
            new Regex(@"^(?:(?:go|switch|get|take me|bring me|jump|flip)(?: back)?|back|return)(?: to)?(?: (?:the|my))? (?:previous|last|other|earlier|prior)(?: (?:window|app|application|program|one))?$"),
            new Regex(@"^(?:switch back|go back to where i was|take me back to where i was|(?:the )?(?:previous|last) window)$")
        };
        private const string DialogNoun = @"(?: (?:l|il|lo|la|quel|quell|quello|quella|the|that))? (?:errore|messaggio|messaggio di errore|avviso|avvertimento|popup|pop up|finestra|finestrella|finestra di errore|dialogo|error|error message|message|warning|alert|dialog|dialog box)(?: (?:di prima|precedente|appena comparso|che e comparso|di poco fa|before|earlier|just now|again))?";
        private static readonly Regex[] Error = {
            new Regex(@"^(?:cosa|che cosa|che) (?:diceva|dicevano|dice|c era scritto|era scritto|c e scritto)(?: (?:in|nel|nell|nella|sul|sull|sulla))?" + DialogNoun + "$"),
            new Regex(@"^(?:rileggi|rileggimi|leggimi|ripeti|ripetimi|ridimmi|dimmi)" + DialogNoun + "$"),
            new Regex(@"^what (?:did|does|was) (?:the |that )?(?:last |previous )?(?:error|error message|message|warning|alert|popup|pop up|dialog|dialog box) (?:say|saying|said)(?: before| earlier| just now)?$"),
            new Regex(@"^(?:read|repeat|tell) (?:me )?(?:the |that )?(?:last |previous )?(?:error|error message|warning|alert|dialog)(?: message)?(?: again)?$"),
            new Regex(@"^what was (?:the |that )?(?:last |previous )?(?:error|error message|warning)(?: before| earlier)?$")
        };
        private static readonly Regex[] Earlier = {
            new Regex(@"^(?:che|quale|qual era il|qual era la|qual era l|come si chiamava(?: il| l| la| quel| quella)?|cosa)(?: (?:programma|app|applicazione|finestra))?(?: che)? (?:avevo aperto|avevo aperta|avevo davanti|avevo|usavo|stavo usando|ho usato|ho aperto|era aperto|era aperta|c era)(?: aperto| aperta)? (?<w>.+)$"),
            new Regex(@"^(?:dove ero|dov ero|dove stavo|in che (?:app|programma|finestra) ero) (?<w>.+)$"),
            new Regex(@"^(?:what|which) (?:app|application|program|window)(?: was it)?(?: that)? (?:did i have open|did i have|was i using|was i in|did i use|was open|had i open|i had open|i was using|was i on)(?: open)? (?<w>.+)$"),
            new Regex(@"^what was (?:the )?(?:name of the )?(?:app|application|program|window)(?: called)?(?: that)? (?:i had open|i was using|i used|i had|open)(?: open)? (?<w>.+)$"),
            new Regex(@"^(?:where was i|what was i using|what was i doing|what did i have open) (?<w>.+)$")
        };
        private static readonly Regex[] Recap = {
            new Regex(@"^(?:cosa|che cosa) (?:ho fatto|ho usato|ho aperto)(?: (?:negli|nei|nell|nel|nelle|nella|in questi|in quest|in questa|in questo))?(?: (?:ultimi|ultima|ultimo|ultime))?(?: (?<w>.+))?$"),
            new Regex(@"^(?:riassunto|riassumi|riepilogo)(?: (?:degli|dei|dell|del|delle|della))?(?: (?:ultimi|ultima|ultimo|ultime))?(?: (?<w>.+))?$"),
            new Regex(@"^what (?:did i do|have i done|did i use|apps did i use|have i been doing|have i used)(?: (?:in|during|over|for))?(?: the)?(?: (?:last|past))?(?: (?<w>.+))?$"),
            new Regex(@"^(?:summary|summarize|recap)(?: of)?(?: (?:what i did|my activity))?(?: (?:in|over|for))?(?: the)?(?: (?:last|past))?(?: (?<w>.+))?$")
        };

        private static Intent Recall(string s)
        {
            foreach (var regex in Previous)
                if (regex.IsMatch(s)) return new Intent("previous", "");
            foreach (var regex in Error)
                if (regex.IsMatch(s)) return new Intent("error", "");
            foreach (var regex in Earlier)
            {
                var match = regex.Match(s);
                if (!match.Success) continue;
                int minutes = TimePhrase.Ago(match.Groups["w"].Value);
                if (minutes >= 0) return new Intent("earlier", minutes.ToString(CultureInfo.InvariantCulture));
            }
            foreach (var regex in Recap)
            {
                var match = regex.Match(s);
                if (!match.Success) continue;
                string span = match.Groups["w"].Value;
                if (span.Length == 0 || span == "oggi" || span == "today" || span == "finora" || span == "so far")
                    return new Intent("recap", "0");
                int minutes = TimePhrase.Span(span);
                if (minutes > 0) return new Intent("recap", minutes.ToString(CultureInfo.InvariantCulture));
            }
            return null;
        }

        // Whole-sentence commands only: "non andare in pausa" must not pause.
        private static string Exact(string s)
        {
            switch (s)
            {
                case "what s this": case "what is this": case "what button is this":
                case "what am i pointing at": case "what am i pointing to":
                case "what s under the cursor": case "what number is this":
                case "inspect": case "read this": case "what key is this":
                case "che cos e": case "che cosa e": case "cos e": case "cos e questo":
                case "che cosa sto indicando": case "cosa sto indicando": case "cosa sto puntando":
                case "che tasto e": case "che pulsante e": case "cosa c e qui":
                case "ispeziona": case "leggi": case "che numero e": return "inspect";
                case "where am i": case "what app is this": case "which app am i in":
                case "what app am i in": case "what app am i using":
                case "dove sono": case "che app e": case "che programma e":
                case "che applicazione e": return "app";
                case "pause": case "pause lucy": case "pausa": case "vai in pausa": return "pause";
                case "quiet": case "stop talking": case "stop": case "ferma": case "basta": case "silenzio": return "stop";
                case "annulla": case "lascia stare": case "lascia perdere": case "non importa": case "niente":
                case "cancel": case "never mind": case "nevermind": case "forget it": return "cancel";
                case "hello": case "hi": case "hello lucy": case "hi lucy": case "can you hear me":
                case "ciao": case "ciao lucy": case "ciao luci": case "ciao lusi":
                case "lucy": case "luci": case "mi senti": return "hello";
                case "help": case "what can you do": case "aiuto": case "cosa sai fare": case "cosa puoi fare": return "help";
                // 0.5, reading (OCR) and looking (optional vision). "read this" and "leggi" stay inspection.
                case "leggi qui": case "leggi qua": case "leggimi qui": case "leggimi qua": case "leggi il testo":
                case "leggi questo testo": case "leggimi il testo": case "leggimi questo": case "leggimi questo testo":
                case "cosa c e scritto": case "cosa c e scritto qui": case "cosa c e scritto qua":
                case "che cosa c e scritto": case "che cosa c e scritto qui": case "che c e scritto": case "che c e scritto qui":
                case "cosa dice qui": case "cosa dice questo": case "che cosa dice qui": case "cosa dice questo testo":
                case "read this text": case "read the text": case "read here": case "read it out": case "read this out":
                case "read me this": case "read me the text": case "what does this say": case "what does it say":
                case "what does this text say": case "what s written here": case "what is written here": return "read";
                case "leggi l errore": case "leggimi l errore": case "leggi questo errore": case "leggi il messaggio":
                case "leggimi il messaggio": case "leggi il messaggio di errore": case "leggi l avviso":
                case "cosa dice l errore": case "che cosa dice l errore": case "cosa dice il messaggio":
                case "cosa dice questo errore": case "cosa dice l avviso":
                case "read the error": case "read the error message": case "read the message": case "read me the error":
                case "read this error": case "read the warning": case "what does the error say": case "what does the message say":
                case "what does this error say": return "read-error";
                case "cosa vedi": case "che cosa vedi": case "cosa vedi qui": case "che cosa vedi qui": case "cosa vedi qua":
                case "descrivi questa immagine": case "descrivi l immagine": case "descrivimi questa immagine":
                case "descrivimi l immagine": case "cosa c e in questa immagine": case "cosa mostra questa immagine":
                case "what do you see": case "what can you see": case "what do you see here": case "describe this image":
                case "describe the image": case "describe this picture": case "describe the picture":
                case "what s in this image": case "what is in this image": case "what s in this picture":
                case "what is in this picture": return "see";
                default: return null;
            }
        }

        // Words that may name a control. When all are filler, longer ones still count ("dov'è il menu"),
        // but "dov'è?" or "where is it?" leaves nothing to look for.
        internal static List<string> Content(string phrase)
        {
            var words = new List<string>();
            var longer = new List<string>();
            foreach (string word in Normalize(phrase).Split(' '))
            {
                if (word.Length == 0) continue;
                if (word.Length >= 3) longer.Add(word);
                if (!Filler.Contains(word)) words.Add(word);
            }
            return words.Count > 0 ? words : longer;
        }

        internal static List<string> Forms(string token)
        {
            var forms = new List<string> { token };
            // Italian infinitives ("salvare", "chiudere") and English gerunds point to the command form.
            if (token.Length > 5 && token.EndsWith("are", StringComparison.Ordinal))
                Add(forms, token.Substring(0, token.Length - 3) + "a");
            if (token.Length > 5 && (token.EndsWith("ere", StringComparison.Ordinal) || token.EndsWith("ire", StringComparison.Ordinal)))
                Add(forms, token.Substring(0, token.Length - 3) + "i");
            if (token.Length > 5 && token.EndsWith("ing", StringComparison.Ordinal))
                Add(forms, token.Substring(0, token.Length - 3));
            for (int i = 0, count = forms.Count; i < count; i++)
            {
                string[] group;
                if (Synonyms.TryGetValue(forms[i], out group))
                    foreach (string word in group) Add(forms, word);
            }
            return forms;
        }

        private static void Add(List<string> list, string word)
        {
            if (!list.Contains(word)) list.Add(word);
        }

        internal const double Threshold = .55, Margin = .1;

        // Best first; ties keep document order. One candidate per distinct name.
        internal static List<Candidate> Rank(IList<Element> elements, string target)
        {
            var ranked = new List<Candidate>();
            if (elements == null) return ranked;
            var tokens = Content(target);
            if (tokens.Count == 0) return ranked;
            string phrase = String.Join(" ", tokens.ToArray());
            var forms = new List<List<string>>();
            foreach (string token in tokens) forms.Add(Forms(token));
            var byName = new Dictionary<string, Candidate>(StringComparer.Ordinal);
            foreach (var element in elements)
            {
                if (element == null) continue;
                string name = String.Join(" ", Content(element.Name).ToArray());
                if (name.Length == 0) continue;
                double score = Score(phrase, tokens, forms, name);
                if (!element.Enabled) score -= .05;
                if (element.Kind == "listitem" || element.Kind == "treeitem") score -= .03;
                if (score < Threshold) continue;
                Candidate known;
                if (byName.TryGetValue(name, out known))
                {
                    if (score > known.Score) { known.Element = element; known.Score = score; }
                    continue;
                }
                known = new Candidate { Element = element, Score = score, Order = ranked.Count };
                byName[name] = known;
                ranked.Add(known);
            }
            ranked.Sort(delegate(Candidate a, Candidate b) {
                int order = b.Score.CompareTo(a.Score);
                return order != 0 ? order : a.Order.CompareTo(b.Order);
            });
            return ranked;
        }

        // One element means "go"; two or three mean "ask which"; none means "not found".
        internal static List<Element> Choose(List<Candidate> ranked)
        {
            var chosen = new List<Element>();
            if (ranked == null || ranked.Count == 0) return chosen;
            double top = ranked[0].Score;
            foreach (var candidate in ranked)
                if (candidate.Score >= top - Margin && chosen.Count < 3) chosen.Add(candidate.Element);
            return chosen;
        }

        private static double Score(string phrase, List<string> tokens, List<List<string>> forms, string name)
        {
            if (name == phrase) return 1.2;
            double whole = name.StartsWith(phrase + " ", StringComparison.Ordinal) ? 1 : 0;
            string[] words = name.Split(' ');
            int matched = 0;
            double best = 0;
            for (int i = 0; i < tokens.Count; i++)
            {
                double weight = tokens.Count > 1 && Light.Contains(tokens[i]) ? .6 : i == 0 ? 1 : .9;
                double similar = 0;
                foreach (string form in forms[i])
                    foreach (string word in words) similar = Math.Max(similar, Similar(form, word));
                if (similar <= 0) continue;
                matched++;
                best = Math.Max(best, weight * similar);
            }
            // Reward covering more of the request; prefer short names ("Salva" over "Salva con nome").
            if (matched > 0)
                best += .05 * (matched - 1) - Math.Min(.24, .12 * Math.Max(0, words.Length - matched));
            return Math.Max(whole, best);
        }

        internal static double Similar(string form, string word)
        {
            if (form == word) return 1;
            if (Math.Min(form.Length, word.Length) >= 4 &&
                (word.StartsWith(form, StringComparison.Ordinal) || form.StartsWith(word, StringComparison.Ordinal))) return .85;
            if (form.Length >= 5 && word.Length >= 5)
            {
                int distance = Distance(form, word, 2);
                if (distance <= 1) return .8;
                if (distance == 2) return .7;
            }
            return 0;
        }

        // Levenshtein distance, giving up early once it exceeds limit (returns limit + 1).
        internal static int Distance(string a, string b, int limit)
        {
            if (Math.Abs(a.Length - b.Length) > limit) return limit + 1;
            var previous = new int[b.Length + 1];
            var current = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) previous[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                current[0] = i;
                int lowest = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
                    lowest = Math.Min(lowest, current[j]);
                }
                if (lowest > limit) return limit + 1;
                var swap = previous; previous = current; current = swap;
            }
            return Math.Min(previous[b.Length], limit + 1);
        }
    }

    internal sealed class Candidate
    {
        internal Element Element;
        internal double Score;
        internal int Order;
    }
}
