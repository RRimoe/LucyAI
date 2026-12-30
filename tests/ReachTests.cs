using System;
using System.Collections.Generic;
using System.Linq;

namespace LucyAI
{
    // 1.10: sites, bookmarks and pages named in words. No model, no network, no list of sites in the code.
    internal static class ReachTests
    {
        private static readonly string[] Apps = { "Google Chrome", "Excel", "Spotify" };

        private static string Known(string name)
        {
            return Apps.FirstOrDefault(a => (" " + Intent.Normalize(a) + " ").Contains(" " + Intent.Normalize(name) + " "));
        }

        private static string Clean(string text) { return Reach.Clean(text, Known, a => a == "Google Chrome"); }

        // items: "role:name" separated by |. history separated by |. The step in one line.
        internal static string Next(string goal, string items, string history = "", string title = "Nuova scheda - Google Chrome", string app = "chrome", bool browser = true)
        {
            var request = new PlanRequest { Task = true, Goal = goal, App = app, Step = 1 };
            foreach (string item in items.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
                request.Items.Add(new PlanRequest.Item { Id = "e" + (request.Items.Count + 1), Role = item.Split(':')[0], Name = item.Substring(item.IndexOf(':') + 1) });
            request.History.AddRange(history.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries));
            var step = Reach.Next(request, new Around { Title = title, Browser = browser, Known = n => Known(n) != null, Near = n => Known(n) != null || n == "spotifi" });
            switch (step.Kind)
            {
                case Reach.Kind.Model: return "model " + step.Goal + " <" + String.Join("|", step.History) + ">";
                case Reach.Kind.Search: return "search " + step.Name + " +" + step.Goal;
                case Reach.Kind.Browser: return "browser";
                case Reach.Kind.Compose: return "compose " + step.Mail + " " + (step.Subject ?? "-") + " " + step.Body;
            }
            object target, extra;
            string action = (string)step.Plan["action"];
            if (step.Plan.TryGetValue("target", out target)) return action + " " + request.Items.First(i => i.Id == (string)target).Name;
            return step.Plan.TryGetValue("keys", out extra) || step.Plan.TryGetValue("app", out extra) ? action + " " + extra : action;
        }

        internal static void Run(Action<bool, string> check)
        {
            Action<string, string> same = (actual, expected) => check(actual == expected, "reach: expected «" + expected + "», got «" + actual + "»");
            bool english = Lang.English;
            Lang.English = false;

            // The user's own phrases of 30 December.
            same(Clean("ora vai su gmail e scrivi una mail scrivendo che sarò in ferie fino al 4 gennaio"), "vai su gmail e scrivi una mail scrivendo che sarò in ferie fino al 4 gennaio");
            same(Clean("da chrome apri claude e vai nel progetto argos"), "apri Google Chrome e vai su claude e vai nel progetto argos");
            same(Clean("apri claude con chrome e vai nel progetto argos"), "apri Google Chrome e vai su claude e vai nel progetto argos");
            same(Clean("da Excel apri il file spese"), "apri Excel e apri il file spese");
            same(Clean("ok, adesso apri Spotify"), "apri Spotify");
            same(Clean("puoi andare su YouTube?"), "andare su YouTube?");
            foreach (string left in new[] { "ora piove", "da domani sono in ferie", "in ufficio fa freddo", "ora", "e poi", "con chi parlo?", "da Milano vai a Roma", "scrivi ciao su Chrome" })
                same(Clean(left), left);

            var around = new Around { Browser = true, Known = n => Known(n) != null };
            foreach (string yes in new[] { "vai su gmail e scrivi una mail scrivendo che torno il 7", "vai su claude e vai nel progetto argos", "apri Google Chrome e vai su claude", "vai nel progetto argos",
                                           "apri youtube", "andare su YouTube?", "open the project Argos", "go to GitHub", "entra nella cartella Fatture" })
                check(Reach.Asked(yes, around), "reach: a place is asked for in " + yes);
            foreach (string no in new[] { "apri Excel", "vai avanti", "vai giù", "vai a capo", "apri Excel e crea una tabella", "vai a dormire", "clicca Salva", "come stai?", "vai alla riga 10", "torna indietro", "vai alla prossima pagina" })
                check(!Reach.Asked(no, around), "reach: no place in " + no);

            check(Requests.Kind(Intent.Normalize("scrivi una mail scrivendo che sarò in ferie fino al 4 gennaio")) == "draft", "reach: his mail is a mail");
            same(Requests.Mail("scrivi una mail scrivendo che sarò in ferie fino al 4 gennaio").What, "sarò in ferie fino al 4 gennaio");

            // Gmail, one look at a time.
            const string gmail = "vai su gmail e scrivi una mail scrivendo che sarò in ferie fino al 4 gennaio", mail = "scrivi una mail scrivendo che sarò in ferie fino al 4 gennaio";
            const string bar = "tab:migliori modelli ai - Cerca con Google|button:Indietro|edit:Barra degli indirizzi e di ricerca|button:Gmail|button:Claude|link:Gmail: email gratuita e privata|link:Accedi a Gmail";
            const string inbox = "button:Gmail|button:Claude|button:Scrivi|link:Posta in arrivo 12|link:Bozze 3|edit:Cerca nella posta";
            same(Next(gmail, bar, "", "migliori modelli ai - Cerca con Google - Google Chrome"), "invoke Gmail");
            same(Next(gmail, bar, "pressed button Gmail: Fatto: ho premuto «Gmail»."), "wait");
            same(Next(gmail, inbox, "pressed button Gmail: Fatto: ho premuto «Gmail».|waited"), "invoke Scrivi");
            same(Next(gmail, inbox, "pressed button Gmail: done|waited|pressed button Scrivi: done"), "wait");
            const string compose = inbox + "|edit:Oggetto|edit:Corpo del messaggio|button:Invia ‪(Ctrl-Invio)‬";
            same(Next(gmail, compose, "pressed button Gmail: done|waited|pressed button Scrivi: done|waited"), "compose " + mail + " e7 e8");
            same(Next(gmail, compose, "pressed button Gmail: done|pressed button Scrivi: done|typed 20 characters into edit Oggetto"), "compose " + mail + " - e8");
            same(Next(gmail, compose, "pressed button Gmail: done|pressed button Scrivi: done|typed 20 characters into edit Oggetto|typed 90 characters into edit Corpo del messaggio"), "done");
            same(Next(gmail + " e inviala", compose, "pressed button Gmail: done|pressed button Scrivi: done"), "compose " + mail + " e7 e8");
            same(Next(gmail, inbox, "", "Posta in arrivo (12) - me@example.com - Gmail - Google Chrome"), "invoke Scrivi"); // Already there.

            // Claude: the project is in the list, or in the section of the projects.
            const string argos = "apri Google Chrome e vai su claude e vai nel progetto argos";
            same(Next(argos, bar), "invoke Claude");
            same(Next(argos, "button:Excel|edit:Casella nome", "", "Cartel1 - Excel", "EXCEL", false), "open google chrome");
            same(Next(argos, bar, "opened Google Chrome"), "invoke Claude");
            same(Next(argos, "button:Claude|link:Chat|link:Projects|button:Altre opzioni per Argos", "pressed button Claude: done|waited|waited|waited|waited", "Claude - Google Chrome"), "invoke Projects");
            same(Next(argos, "button:Claude|link:Projects|link:Argos Aggiornato 2 giorni fa|link:Argos Due", "pressed button Claude: done|pressed link Projects: done", "Projects - Claude - Google Chrome"), "invoke Argos Due");
            same(Next(argos, "button:Claude|link:Projects|link:Argos|link:Argos Due", "pressed button Claude: done|pressed link Projects: done"), "invoke Argos");
            same(Next(argos, "button:Claude|link:Argos", "pressed button Claude: done|pressed link Argos: done"), "done");
            same(Next("vai nel progetto argos", "link:Argos web|link:Argos app"), "answer"); // Two of them: the user chooses.

            // Not on screen: a new tab shows the bookmarks, then a search the user completes. Lucy never picks a result.
            const string results = "tab:gmail - Cerca con Google|link:Gmail: email gratuita e privata|link:Accedi a Gmail|link:Gmail di Google mail.google.com";
            same(Next("vai su gmail", results, "", "gmail - Cerca con Google - Google Chrome"), "keys ctrl+t");
            same(Next("vai su gmail", results, "pressed ctrl+t: |waited|waited"), "search gmail +");
            same(Next(gmail, "button:Nuova scheda", "pressed ctrl+t|waited|waited"), "search gmail +" + mail);
            same(Next(gmail, inbox, "pressed ctrl+t|waited|waited|opened gmail", "Posta - Gmail"), "invoke Scrivi");
            same(Next("vai su gmail", "button:Salva", "", "Cartel1 - Excel", "EXCEL", false), "browser");
            same(Next("apri spotifi", "button:Salva", "", "Cartel1 - Excel", "EXCEL", false), "open spotifi");
            same(Next("apri le impostazioni", bar), "model apri le impostazioni <>");
            same(Next("vai su bozze", inbox), "invoke Bozze 3");
            // A press that did nothing is not repeated; what comes after the places is left to the model, without the steps already used.
            same(Next("vai su gmail", bar, "pressed button Gmail: nothing changed"), "wait");
            same(Next("vai su claude e crea una chat", bar, "pressed button Claude: done|pressed button Nuova: done"), "model crea una chat <pressed button Nuova: done>");
            // In a program a control is only taken by its whole name.
            same(Next("vai su vendite", "tab:Vendite 2026 nord|tab:Vendite", "", "Cartel1 - Excel", "EXCEL", false), "invoke Vendite");
            same(Next("vai nel foglio vendite", "tab:Vendite nord|tab:Home", "", "Cartel1 - Excel", "EXCEL", false), "invoke Vendite nord");
            Lang.English = english;
        }
    }
}
