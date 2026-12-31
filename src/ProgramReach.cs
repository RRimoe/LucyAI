using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Win32;

namespace LucyAI
{
    // 1.10: tasks in the window the user has open, a web browser above all (Reach.cs decides, this acts).
    internal sealed partial class Program
    {
        // The browsers Windows knows about: "chrome", "msedge", "firefox"… Any browser registers itself there.
        private static readonly Lazy<HashSet<string>> BrowserNames = new Lazy<HashSet<string>>(delegate {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
                try
                {
                    using (var list = hive.OpenSubKey(@"SOFTWARE\Clients\StartMenuInternet"))
                    {
                        if (list == null) continue;
                        foreach (string key in list.GetSubKeyNames())
                            using (var command = list.OpenSubKey(key + @"\shell\open\command"))
                            {
                                string path = command == null ? null : command.GetValue(null) as string;
                                if (String.IsNullOrEmpty(path)) continue;
                                path = path.Trim();
                                int end = path[0] == '"' ? path.IndexOf('"', 1) : path.IndexOf(".exe", StringComparison.OrdinalIgnoreCase) + 4;
                                if (end > 3 && end <= path.Length) names.Add(Path.GetFileNameWithoutExtension(path.Substring(0, end).Trim('"')));
                            }
                    }
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.GetType().Name); }
            names.Remove("iexplore");
            return names;
        });

        internal static bool IsBrowser(string process) { return BrowserNames.Value.Contains(process ?? ""); }

        // The default browser as the Start menu writes it: "Google Chrome".
        private static string DefaultBrowser()
        {
            uint size = 260;
            var name = new StringBuilder((int)size);
            const int FriendlyName = 4;
            return AssocQueryString(0, FriendlyName, "https", null, name, ref size) == 0 ? name.ToString() : "";
        }

        // An installed app or an open window with exactly these words in its name, or null. Spelling mistakes are for Near.
        private static string NamedApp(string spoken)
        {
            var words = Intent.Normalize(spoken).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || String.Concat(words).Length < 3) return null;
            Func<string, bool> has = name => { string n = " " + Intent.Normalize(name) + " "; return n.Contains(" " + String.Join(" ", words) + " "); };
            var names = Shortcuts.List().Select(s => s.Name).Where(has).OrderBy(n => n.Length).ToList();
            if (names.Count > 0) return names[0];
            foreach (var window in TopWindows.Visible()) if (has(window.Process)) return window.Process;
            return null;
        }

        private static bool NearApp(string spoken)
        {
            List<string> ambiguous;
            return Shortcuts.Find(Shortcuts.List(), spoken, out ambiguous) != null || ambiguous.Count > 1;
        }

        private Around LookAround(IntPtr window)
        {
            var known = new Dictionary<string, bool>();
            return new Around {
                Title = Desktop.Title(window), Browser = IsBrowser(Desktop.AppName(window)), Near = NearApp,
                Known = delegate(string name) { bool yes; if (!known.TryGetValue(name, out yes)) known[name] = yes = NamedApp(name) != null; return yes; }
            };
        }

        private bool theirWeb; // The last request named the user's own browser.

        // "chrome" and "edge", as people say them.
        private static bool NamesBrowser(string word)
        {
            return IsBrowser(word) || IsBrowser("ms" + word);
        }

        // 1.13: web requests go to Lucy's own browser, unless the user names another. False: she cannot, or they are not for the web.
        private bool OwnWeb(string heard, IntPtr window)
        {
            if (mode == Mode.Observe || theirWeb) return false;
            bool browsing = window == IntPtr.Zero || IsBrowser(Desktop.AppName(window));
            string query = browsing ? Web.Plain(heard) : null;
            var command = query != null ? new MiniCommand("search_web", "query", query) : Reach.Own(heard, LookAround(window), browsing);
            return command != null && OwnBrowser(command, heard, false);
        }

        private bool OwnBrowser(MiniCommand command, string heard, bool quiet)
        {
            var program = MiniApps.Ready.FirstOrDefault(p => p.Id == "browser");
            if (program == null || !WebEngine()) return false;
            if (mission != null) EndMission(null);
            Start(new AppCall { Program = program, Action = program.Find(command.Action), Command = command, Request = heard, Exact = true, Quiet = quiet });
            return true;
        }

        // Whether Windows has the engine of Lucy's browser. Where Microsoft says to look for it.
        private static bool WebEngine()
        {
            const string at = @"Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
            foreach (var place in new[] { Tuple.Create(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\"), Tuple.Create(Registry.LocalMachine, @"SOFTWARE\"), Tuple.Create(Registry.CurrentUser, @"Software\") })
                try
                {
                    using (var key = place.Item1.OpenSubKey(place.Item2 + at))
                    {
                        string version = key == null ? null : key.GetValue("pv") as string;
                        if (!String.IsNullOrEmpty(version) && version != "0.0.0.0") return true;
                    }
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.GetType().Name); }
            return false;
        }

        // The user's words without "ora" and "adesso", and with "da Chrome apri…" in the order Lucy works.
        private string Phrase(string text)
        {
            theirWeb = Reach.Theirs(ref text) || Reach.Names(text, NamesBrowser);
            return Reach.Clean(text, NamedApp, delegate(string app) {
                List<string> ambiguous;
                if (IsBrowser(app)) return true;
                string friendly = DefaultBrowser();
                if (friendly.Length > 0 && Intent.Normalize(friendly) == Intent.Normalize(app)) return true;
                var window = TopWindows.Find(TopWindows.Visible(), app, out ambiguous);
                if (window != null && IsBrowser(window.Process)) return true;
                string name = " " + Intent.Normalize(app) + " ";
                return BrowserNames.Value.Any(b => name.Contains(" " + b.ToLowerInvariant() + " ") || (b.StartsWith("ms", StringComparison.OrdinalIgnoreCase) && name.Contains(" " + b.Substring(2).ToLowerInvariant() + " ")));
            });
        }

        // "vai su Gmail", "apri Chrome e vai su Claude": a task in the window, also when no model is installed.
        private bool GoTo(string heard, Intent intent)
        {
            if (mode == Mode.Observe || (intent.Kind != "open" && intent.Kind != "switch" && intent.Kind != "unknown" && intent.Kind != "guide")) return false;
            if (OwnWeb(heard, session.Window)) return true;
            string there = theirWeb ? Web.Plain(Reach.Without(heard, NamesBrowser)) : null;
            if (there != null)
            {
                OpenTheirs(Web.SearchUrl(settings.SearchEngine, there), Lang.T("Cerco «", "Searching for “") + there + Lang.T("» nel tuo browser.", "” in your browser."));
                return true;
            }
            if (intent.Kind == "guide") return false;
            if (intent.Kind == "switch")
            {
                List<string> ambiguous; // A window that is open is simply brought to the front.
                if (TopWindows.Find(TopWindows.Visible(), intent.Argument, out ambiguous) != null && DecisionPlan.Parts(heard).Count == 1) return false;
            }
            if (!Reach.Asked(heard, LookAround(session.Window))) return false;
            StartMission(heard, true);
            if (mission != null) mission.Theirs = theirWeb;
            return true;
        }

        // The next step when the words themselves say it. False: a model has to choose, for goal and history.
        private bool Placed(Mission current, Snapshot snapshot, string words, out string goal, out List<string> history)
        {
            goal = null;
            history = null;
            if (!current.MayAct || current.Queue != null) return false;
            var request = PlanRequest.Read(current.Payload(words, app, snapshot, 60000));
            if (request == null) return false;
            var step = Reach.Next(request, LookAround(snapshot.Window));
            // Nothing on screen with that name: in a browser the next look covers the whole page.
            current.Far = step.Kind == Reach.Kind.Plan && Equals(step.Plan["action"], "wait") && mode == Mode.Act && IsBrowser(app);
            if (step.Kind == Reach.Kind.Model)
            {
                snapshot.Elements.RemoveAll(e => e.Far); // A model only chooses among what the user sees.
                goal = step.Goal;
                history = step.History;
                return false;
            }
            pondering = snapshot;
            ponderingAct = true;
            ponderingMission = true;
            if (step.Kind == Reach.Kind.Compose)
            {
                if (current.MailText == null) { WriteHere(current, step.Mail); return true; }
                step = step.Subject != null && current.MailSubject.Length > 0 ? Reach.Type(step.Subject, current.MailSubject, true, Lang.English) :
                    Reach.Type(step.Body, current.MailText, false, Lang.English);
            }
            if (step.Kind == Reach.Kind.Plan) { OnPlan("plan " + NativeBrain.Encode(MiniJson.Write(step.Plan))); return true; }
            if (step.Kind == Reach.Kind.Browser)
            {
                string site = Web.Known(step.Name) ?? step.Name;
                if (!current.Theirs && OwnBrowser(step.Goal.Length > 0 ? new MiniCommand("go_to", "place", site, "then", step.Goal) : new MiniCommand("go_to", "place", site), current.Goal, false))
                {
                    pondering = null;
                    return true;
                }
                if (ToBrowser()) return true;
            }
            SearchPlace(current, step.Name, step.Goal.Length > 0);
            return true;
        }

        // The browser that is already open, or the default one.
        private bool ToBrowser()
        {
            var open = TopWindows.Visible().FirstOrDefault(w => IsBrowser(w.Process));
            string name = DefaultBrowser();
            if (open == null && (name.Length == 0 || NamedApp(name) == null)) return false;
            var plan = NewPlan(open != null ? Verb.Switch : Verb.Open, open != null ? open.Process : name);
            if (open != null)
            {
                plan.Destination = open.Handle;
                plan.DestinationPid = open.Pid;
            }
            Mode effective = mission.Hands ? Mode.Act : mode;
            if (open == null && effective == Mode.Act && !Prepare(plan)) return true;
            Propose(plan, Lang.T("Vado nel browser.", "Going to the browser."), effective);
            return true;
        }

        // Nothing on this PC has that name. Lucy opens the search but does not choose among the results: some are advertising.
        private void SearchPlace(Mission current, string name, bool more)
        {
            string browser = DefaultBrowser();
            if (mode == Mode.Act || current.Hands)
            {
                current.Step = "opened " + name;
                current.Record("");
                if (browser.Length > 0) current.Expect(browser, 0, DateTime.UtcNow.AddMinutes(3));
            }
            else EndMission(null);
            OpenTheirs(Web.SearchUrl(settings.SearchEngine, name), Lang.T("Non trovo «", "I can’t find “") + name + Lang.T("» tra i preferiti, le schede e i programmi, quindi ho aperto la ricerca. Scegli tu il sito giusto",
                "” in your bookmarks, tabs or apps, so I opened a search. Choose the right site") + (mission != null && more ? Lang.T(", poi dimmi «continua».", ", then say “continue”.") : "."));
            if (mission != null && !more) EndMission(null);
        }

        // The mail for the fields of the page: the writing model writes it once, then Lucy types it.
        private void WriteHere(Mission current, string heard)
        {
            var request = CompleteMail(Requests.Mail(heard));
            if (request.What.Length == 0)
            {
                EndMission(Lang.T("La finestra è pronta. Dimmi cosa scrivere, per esempio: «scrivi: domani arrivo tardi».", "The window is ready. Tell me what to write, for example: “write: I’ll be late tomorrow”."));
                return;
            }
            var remembered = FactsFor(heard);
            WithWriter(Lang.T("scrivere bene una mail", "write a good email"), delegate {
                if (mission != current) { Reply(Lang.T("Il compito di prima si è chiuso. Richiedimelo e la scrivo.", "The earlier task ended. Ask me again and I’ll write it.")); return; }
                overlay.Message("LUCY", app, Lang.T("Scrivo la mail…", "Writing the email…"), BrainLabel(false), 60);
                if (typed && chat.IsVisible) chat.Thinking(true);
                Compose(Facts.Attach(Requests.EmailJson(request, Lang.T("it", "en")), remembered), delegate(string json, string reason) {
                    if (disposed || mission != current) return;
                    string subject, body;
                    if (!Requests.ParseEmail(json, out subject, out body))
                    {
                        Requests.Fallback(request, out subject, out body);
                        chat.Add(false, PlainNote(reason).Trim());
                    }
                    current.MailSubject = subject;
                    current.MailText = body.Replace("\r\n", "\n").Trim();
                    LookAndPlan(current, "");
                });
            });
        }
    }
}
