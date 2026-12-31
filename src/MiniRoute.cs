using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace LucyAI
{
    // From the user's words to one of Lucy's own programs, without a model.
    internal static class MiniRoute
    {
        internal sealed class Found
        {
            internal MiniProgram Program;
            internal MiniCommand Command;  // null for Open, Close and List.
            internal string Do = "run";    // run, open, close, list, reopen
            internal string Name = "";     // reopen: the document's name.
        }

        // Other programs' names: "crea una tabella in Excel" is for Excel.
        private static readonly Regex Others = new Regex(@"\b(?:excel|word|powerpoint|outlook|chrome|edge|firefox|opera|brave|google|gmail|acrobat|adobe|notepad|blocco note|libreoffice|vlc|paint|esplora risorse|file explorer|xlsx?|docx?|ods|odt)\b");
        private static readonly Regex Bring = new Regex(@"^(?:importa|import|copia|copy|porta|trasferisci|transfer|bring) .*(?:da|from) (?:google |microsoft )?(?:chrome|edge|brave)$"); // Into Lucy's own.
        private const string Polite = @"(?:(?:lucy|per favore|puoi|potresti|mi|please|can you|could you) )*", Article = @"(?:(?:il|lo|la|i|gli|le|un|uno|una|l|the|a|an|my|mio|mia|miei|mie|tuo|tua|tuoi|your|new|nuovo|nuova) )*";
        private static readonly Regex Start = new Regex("^" + Polite + @"(?:apri(?:mi)?|aprire|mostra(?:mi)?|avvia|open|show(?: me)?|start) " + Article + @"(?<what>.+)$");
        private static readonly Regex End = new Regex("^" + Polite + @"(?:chiudi|chiudere|close) " + Article + @"(?<what>.+)$");
        private static readonly Regex Again = new Regex("^" + Polite + @"(?:riapri(?:mi)?|riaprire|apri(?:mi)?|reopen|open) " + Article + @"(?<what>.+?) (?<name>\S.*)$");
        private static readonly Regex Which = new Regex(@"^(?:" + Polite + @"(?:mostra(?:mi)?|elenca|show(?: me)?|list) |(?:quali|che|what|which) )(?:i |le |gli |my |your |the )*(?:miei |mie )?(?<what>.+?) (?:(?:ho |hai )?salvat[ieo]|saved|(?:do i|have i) have|ho)$");
        private static readonly Regex Back = new Regex("^" + Polite + @"(?:annulla|annullalo|annulla (?:l ultima (?:modifica|cosa|operazione)|quello che hai fatto)|torna indietro|undo(?: that| it)?|undo the last change)$");
        private static readonly string[] Tail = { " di lucy", " tuo", " tua", " of lucy", " of yours", " per favore", " please" };

        // open: the programs on screen, the one in front first.
        internal static Found Find(string text, IList<MiniProgram> programs, IList<string> open, Func<MiniProgram, string, bool> hasDocument)
        {
            string said = Intent.Normalize(text);
            if (said.Length == 0) return null;
            bool others = Others.IsMatch(said) && !Bring.IsMatch(said);
            foreach (string id in open)
            {
                var program = programs.FirstOrDefault(p => p.Id == id);
                var command = program == null ? null : Read(program, text, true);
                if (command != null) return new Found { Program = program, Command = command };
            }
            // One action of Lucy's is one step back, in every program that edits.
            var front = open.Count == 0 ? null : programs.FirstOrDefault(p => p.Id == open[0]);
            if (front != null && front.Find(MiniApps.Undo) != null && Back.IsMatch(said)) return new Found { Program = front, Command = new MiniCommand(MiniApps.Undo) };
            if (!others)
            {
                foreach (var program in programs.Where(p => !open.Contains(p.Id)))
                {
                    var command = Read(program, text, false);
                    if (command != null) return new Found { Program = program, Command = command };
                }
            }
            if (others) return null;
            var match = Start.Match(said);
            var named = match.Success ? Named(programs, match.Groups["what"].Value) : null;
            if (named != null) return new Found { Program = named, Do = "open" };
            match = End.Match(said);
            named = match.Success ? Named(programs, match.Groups["what"].Value) : null;
            if (named != null && open.Contains(named.Id)) return new Found { Program = named, Do = "close" };
            match = Which.Match(said);
            named = match.Success ? Named(programs, match.Groups["what"].Value) : null;
            if (named != null && named.Documents) return new Found { Program = named, Do = "list" };
            match = Again.Match(said);
            if (match.Success)
            {
                // The longest name first: "foglio di calcolo spese".
                string rest = match.Groups["what"].Value + " " + match.Groups["name"].Value;
                foreach (var program in programs.Where(p => p.Documents))
                    foreach (string word in program.Words.Select(Intent.Normalize).OrderByDescending(w => w.Length))
                    {
                        if (!rest.StartsWith(word + " ", StringComparison.Ordinal)) continue;
                        string name = Regex.Replace(rest.Substring(word.Length + 1), "^(?:di|del|della|delle|dei|con|chiamato|chiamata|called|named|about) ", "");
                        if (hasDocument(program, name)) return new Found { Program = program, Do = "reopen", Name = name };
                    }
            }
            return null;
        }

        private static MiniCommand Read(MiniProgram program, string text, bool open)
        {
            MiniCommand command;
            try { command = program.Read(text, open); }
            catch (Exception) { return null; } // A phrase must never stop Lucy.
            var action = command == null ? null : program.Find(command.Action);
            return action == null || (!open && !action.Opens) ? null : command;
        }

        private static MiniProgram Named(IEnumerable<MiniProgram> programs, string what)
        {
            foreach (string tail in Tail) if (what.EndsWith(tail, StringComparison.Ordinal)) what = what.Substring(0, what.Length - tail.Length);
            return programs.FirstOrDefault(p => p.Words.Any(w => Intent.Normalize(w) == what) || Intent.Normalize(p.Name) == what);
        }

        // Whether an action runs now (null), needs a yes ("ask") or is not for this mode ("observe").
        // exact: the user's own words named it; false when a model or a program chose it.
        internal static string Gate(MiniRisk risk, Mode mode, bool exact)
        {
            if (risk == MiniRisk.Read) return null;
            if (mode == Mode.Observe) return "observe";
            return risk == MiniRisk.Outside && !(exact && mode == Mode.Act) ? "ask" : null;
        }

        private static readonly Regex About = new Regex(@"^" + Polite + @"(?:riassum(?:i|imi|ere)|riassunto|fammi (?:un |il )?riassunto|di cosa parla|di che parla|(?:che )?cosa (?:dice|c e scritto)|summari[sz]e|give me a summary|what does (?:it|this|the \w+) say|what is (?:it|this|the \w+) about)\b");
        private static readonly Regex Here = new Regex(@"\b(?:qui|questo|questa|pagina|documento|foglio|tabella|testo|pdf|here|this|page|document|sheet|table|text)\b");

        // Words about what the program in front shows, rather than something to do.
        internal static bool Asks(string text)
        {
            string said = Intent.Normalize(text);
            return About.IsMatch(said) || (text.TrimEnd().EndsWith("?", StringComparison.Ordinal) && Here.IsMatch(said));
        }

        internal const string None = "none";

        // 1.13: below these Lucy asks "is this what you want?" before doing what a model chose. Changing something needs more certainty than showing it.
        internal const double SureToShow = .7, SureToChange = .8;

        internal static MiniAction Choose(string request, MiniProgram program, string state, DecisionPlan.Judge judge)
        {
            bool unsure;
            return Choose(request, program, state, judge, out unsure);
        }

        // The action a model picks for the program in front, or null. unsure: the user should confirm it first.
        internal static MiniAction Choose(string request, MiniProgram program, string state, DecisionPlan.Judge judge, out bool unsure)
        {
            unsure = false;
            var offered = program.Actions.Where(a => a.Id != MiniApps.Press && a.Id != MiniApps.TypeText && !McpChoice.Opposite(request, a.Id)).Take(McpChoice.MaxOffered).ToArray();
            if (offered.Length == 0) return null;
            var options = offered.ToDictionary(a => a.Id, a => a.En);
            options[None] = "anything else: conversation, a question, general knowledge, or something to do in another program";
            // Only documents the user makes in Lucy are described: a web page or a PDF must not take part in the choice.
            var answer = judge("The user is working in " + program.About + ".\n" + (program.Documents && state.Length > 0 ? "On screen: " + McpTool.Clean(state, 400) + "\n" : "") +
                "The user says: " + request, "Which action does the user ask for?", options);
            if (answer == null) return null;
            var best = answer.OrderByDescending(p => p.Value).First();
            if (best.Key == None || best.Value < McpChoice.Sure) return null;
            var action = program.Find(best.Key);
            unsure = action != null && best.Value < (action.Risk == MiniRisk.Read ? SureToShow : SureToChange);
            return action;
        }

        // "clicca Accedi" in a page: the one control with that name, or null.
        internal static PlanRequest.Item Control(IList<PlanRequest.Item> items, string name)
        {
            string wanted = Intent.Normalize(name);
            if (items == null || wanted.Length == 0) return null;
            var usable = items.Where(i => i.Enabled && !String.IsNullOrEmpty(i.Name)).ToArray();
            var same = usable.Where(i => Intent.Normalize(i.Name) == wanted).ToArray();
            if (same.Length == 0) same = usable.Where(i => (" " + Intent.Normalize(i.Name) + " ").Contains(" " + wanted + " ")).ToArray();
            return same.Length == 1 ? same[0] : null;
        }

        // A shared thing by the name the user gave; without a name, the last used.
        internal static MiniShared Pick(IList<MiniShared> all, string name)
        {
            string wanted = Regex.Replace(Intent.Normalize(name), "^(?:(?:il|la|lo|the|questa|questo|quella|quello|this|that|tabella|foglio|testo|documento|table|sheet|text|document|di|del|della|delle|dei) ?)+\\b", "").Trim();
            if (wanted.Length == 0) return all.FirstOrDefault();
            return all.FirstOrDefault(s => Intent.Normalize(s.Name) == wanted) ??
                all.FirstOrDefault(s => (" " + Intent.Normalize(s.Name) + " ").Contains(" " + wanted + " "));
        }

        // A text that ran out of room, without its unfinished last sentence.
        internal static string Whole(string text)
        {
            var ends = Regex.Matches(text, @"[.!?…»”""](?=\s|\z)|\n");
            return ends.Count == 0 ? text : text.Substring(0, ends[ends.Count - 1].Index + 1).TrimEnd();
        }

        internal static object[] Prose(string request, bool english)
        {
            return new object[] {
                NativePlan.Message("system", "You write the text of a document for the user, in the language of the request (" + (english ? "English" : "Italian") +
                    " when unsure). Write only the finished text: no title unless asked, no comments, no markdown. Use only facts from the request; never invent names, dates or numbers. Keep it short unless asked otherwise."),
                NativePlan.Message("user", request) };
        }
    }
}
