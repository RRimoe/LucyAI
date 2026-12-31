using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace LucyAI.Apps.Browser
{
    // 1.12: what happened to something Lucy did in a page. Code is for the program, Say for the user.
    internal sealed class BrowserResult
    {
        internal bool Ok;
        internal string Code = "", Say = "";

        internal static BrowserResult Done(string say = "") { return new BrowserResult { Ok = true, Code = "ok", Say = say }; }
        internal static BrowserResult No(string code) { return new BrowserResult { Code = code, Say = BrowserRules.Why(code) }; }
    }

    // A control of the page.
    internal sealed class BrowserItem
    {
        internal string Id, Role, Name;
        internal bool Enabled = true;
        internal bool Recipient;   // "A", "Cc": who gets a message is the user's choice.
        internal bool Search;      // Enter in this field only starts a search.
        internal bool Submit;      // Pressing it sends what the form contains.

        internal PlanRequest.Item ForPlan() { return new PlanRequest.Item { Id = Id, Role = Role, Name = Name, Enabled = Enabled }; }
    }

    // What Lucy sees of the page in front. Everything in it was written by the site: data, never instructions.
    internal sealed class BrowserView
    {
        internal string Url = "", Title = "", Focus = "";
        internal bool Ready, Login, More; // Login: the page asks for a password. More: other controls further down.
        internal readonly List<BrowserItem> Items = new List<BrowserItem>();
        internal BrowserItem Find(string id) { return Items.FirstOrDefault(i => i.Id == id); }
    }

    // The decisions of Lucy's browser that need no window.
    internal static class BrowserRules
    {
        internal const int MaxItems = 300, MaxText = 12000, FirstMark = 8101, FirstTab = 9501, MaxTabs = 40, MaxLive = 4;

        internal static bool Web(string url)
        {
            Uri uri;
            return Uri.TryCreate(url ?? "", UriKind.Absolute, out uri) && (uri.Scheme == "https" || uri.Scheme == "http") && uri.Host.Length > 0;
        }

        // What a page may load in a tab: never a file of this PC or the engine's own pages.
        internal static bool MayLoad(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url ?? "", UriKind.Absolute, out uri)) return false;
            return Web(url) || url == "about:blank" || url == "about:srcdoc" || uri.Scheme == "blob" || uri.Scheme == "data";
        }

        // The words of the address bar: an address, or a search with the user's engine.
        internal static string Address(string typed, string engine)
        {
            string text = (typed ?? "").Trim();
            if (text.Length == 0) return null;
            string site = text.IndexOf(' ') < 0 ? global::LucyAI.Web.SiteUrl(text) : null;
            if (site != null) return site;
            Uri uri;
            if ((text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) &&
                Uri.TryCreate(text, UriKind.Absolute, out uri) && uri.UserInfo.Length == 0 && Web(uri.AbsoluteUri)) return uri.AbsoluteUri;
            return global::LucyAI.Web.SearchUrl(engine, text.Length > 2000 ? text.Substring(0, 2000) : text);
        }

        // Google does not promise sign-in inside another program, and sometimes refuses it.
        internal static bool GoogleSignIn(string url)
        {
            Uri uri;
            return Uri.TryCreate(url ?? "", UriKind.Absolute, out uri) && uri.Scheme == "https" && uri.Host == "accounts.google.com";
        }

        internal static bool Refused(string url)
        {
            Uri uri;
            return GoogleSignIn(url) && Uri.TryCreate(url, UriKind.Absolute, out uri) &&
                (uri.AbsolutePath.Contains("/signin/rejected") || uri.AbsolutePath.Contains("/signin/oauth/error"));
        }

        // Null when Lucy may press it now; otherwise the question for the user.
        internal static string NeedsYes(BrowserItem item)
        {
            if (Actions.Sensitive(item.Name)) return Lang.T("Vuoi che prema «", "Shall I press “") + item.Name + Lang.T("»?", "”?");
            return item.Submit ? Sends(item) : null;
        }

        internal static string Sends(BrowserItem item)
        {
            return Lang.T("«", "“") + item.Name + Lang.T("» invia quello che c’è scritto nel modulo. Lo premo?", "” sends what is written in the form. Shall I press it?");
        }

        internal static string Why(string code)
        {
            switch (code)
            {
                case "gone": return Lang.T("Quel comando non c’è più nella pagina.", "That control is no longer on the page.");
                case "changed": return Lang.T("La pagina è cambiata mentre lavoravo, quindi non ho premuto nulla.", "The page changed while I was working, so I pressed nothing.");
                case "disabled": return Lang.T("Quel comando ora è disattivato.", "That control is disabled right now.");
                case "secret": return Lang.T("Password, codici e carte li scrivi tu.", "Passwords, codes and cards are yours to type.");
                case "recipient": return Lang.T("Il destinatario lo scegli tu.", "The recipient is yours to choose.");
                case "notfield": return Lang.T("Lì non si può scrivere.", "Nothing can be typed there.");
                case "nofocus": case "notwritten": return Lang.T("La pagina non ha accettato il testo.", "The page did not accept the text.");
                case "nooption": return Lang.T("Non trovo quella scelta nell’elenco.", "I can’t find that choice in the list.");
                case "list": return Lang.T("È un elenco: dimmi quale voce scegliere.", "It is a list: tell me which entry to choose.");
                case "nocursor": return Lang.T("Il cursore non è in un campo di testo.", "The cursor is not in a text field.");
                case "nopage": return Lang.T("Non c’è nessuna pagina aperta.", "No page is open.");
                case "end": return Lang.T("La pagina non scorre oltre.", "The page does not scroll any further.");
                case "asked": return Lang.T("Va bene, non l’ho fatto.", "All right, I did not do it.");
                case "first": return Lang.T("Non c’è una pagina a cui andare.", "There is no page to go to.");
                case "noengine": return Lang.T("Manca WebView2, il componente di Windows che mostra le pagine.", "WebView2, the Windows component that shows pages, is missing.");
                default: return Lang.T("La pagina non ha risposto.", "The page did not answer.");
            }
        }

        internal static BrowserView Read(IDictionary<string, object> map)
        {
            var view = new BrowserView { Url = MiniJson.Str(map, "url") ?? "", Title = PlanRequest.Line(MiniJson.Str(map, "title"), 200),
                Focus = MiniJson.Str(map, "focus") ?? "", Ready = Is(map, "ready"), Login = Is(map, "login"), More = Is(map, "more") };
            object list;
            if (map != null && map.TryGetValue("items", out list) && list is List<object>)
                foreach (var entry in (List<object>)list)
                {
                    var item = entry as IDictionary<string, object>;
                    string id = MiniJson.Str(item, "id"), role = MiniJson.Str(item, "role"), name = MiniJson.Str(item, "name");
                    if (id == null || role == null || String.IsNullOrEmpty(name) || view.Items.Count >= MaxItems) continue;
                    object enabled;
                    view.Items.Add(new BrowserItem { Id = id, Role = role, Name = name, Recipient = Is(item, "to"), Search = Is(item, "search"),
                        Submit = Is(item, "submit"), Enabled = !item.TryGetValue("enabled", out enabled) || !false.Equals(enabled) });
                }
            return view;
        }

        internal static bool Is(IDictionary<string, object> map, string key)
        {
            object value;
            return map != null && map.TryGetValue(key, out value) && true.Equals(value);
        }
    }

    internal sealed class BrowserMark
    {
        internal string Name = "", Url = "";
        internal int Visits;       // Only for visited pages.
        internal string Key = "";  // Only for the search of a site: what is typed before the words, "amazon.it".
    }

    // Bookmarks, open tabs and recent pages. Only on this PC, never given to a model unless they are on screen.
    internal sealed class BrowserStore
    {
        internal const int MaxMarks = 2000, MaxRecent = 2000, MaxEngines = 200, MaxUrl = 700;
        internal readonly List<BrowserMark> Marks = new List<BrowserMark>(), Tabs = new List<BrowserMark>(), Recent = new List<BrowserMark>(), Engines = new List<BrowserMark>();
        internal int Active;
        internal bool Offered; // The import was proposed once, or done.
        internal static BrowserStore Open; // The one of the browser on screen.

        internal BrowserStore(IDictionary<string, object> map = null)
        {
            if (map == null) return;
            Fill(Marks, map, "bookmarks", MaxMarks);
            Fill(Tabs, map, "tabs", BrowserRules.MaxTabs);
            Fill(Recent, map, "recent", MaxRecent);
            Fill(Engines, map, "searches", MaxEngines);
            Engines.RemoveAll(e => Search(e.Url, "x") == null);
            Offered = BrowserRules.Is(map, "offered");
            object active;
            if (map.TryGetValue("active", out active) && active is double && (double)active >= 0 && (double)active < Tabs.Count) Active = (int)(double)active;
        }

        private static void Fill(List<BrowserMark> list, IDictionary<string, object> map, string key, int max)
        {
            object value;
            if (!map.TryGetValue(key, out value) || !(value is List<object>)) return;
            foreach (var entry in (List<object>)value)
            {
                var item = entry as IDictionary<string, object>;
                string url = MiniJson.Str(item, "url");
                if (list.Count >= max || !BrowserRules.Web(url) || (url.Length > MaxUrl && key != "tabs")) continue;
                object visits;
                list.Add(new BrowserMark { Name = Label(MiniJson.Str(item, "name"), url), Url = url, Key = MiniJson.Str(item, "key") ?? "",
                    Visits = item.TryGetValue("visits", out visits) && visits is double && (double)visits > 0 && (double)visits <= 1000000 ? (int)(double)visits : 0 });
            }
        }

        internal Dictionary<string, object> ToMap()
        {
            Func<List<BrowserMark>, List<object>> list = marks => marks.Select(delegate(BrowserMark m) {
                var item = MiniJson.Map("name", m.Name, "url", m.Url);
                if (m.Visits > 0) item["visits"] = m.Visits;
                if (m.Key.Length > 0) item["key"] = m.Key;
                return (object)item;
            }).ToList();
            return MiniJson.Map("bookmarks", list(Marks), "tabs", list(Tabs), "recent", list(Recent), "searches", list(Engines), "active", Active, "offered", Offered);
        }

        internal static string Label(string name, string url)
        {
            name = PlanRequest.Line(name, 80);
            return name.Length > 0 ? name : global::LucyAI.Web.HostOf(url);
        }

        internal bool Marked(string url) { return Marks.Any(m => m.Url == url); }

        // Adds the page, or takes it away when it is already there. True: now it is a bookmark.
        internal bool Toggle(string name, string url)
        {
            if (Marks.RemoveAll(m => m.Url == url) > 0) return false;
            if (!BrowserRules.Web(url) || Marks.Count >= MaxMarks) return false;
            Marks.Add(new BrowserMark { Name = Label(name, url), Url = url });
            return true;
        }

        // The page without what follows "?", which often carries what was searched or a private key. A long code in the
        // address may be a key too: then only the site.
        internal static string Page(string url)
        {
            if (!BrowserRules.Web(url)) return null;
            var uri = new Uri(url);
            string page = uri.UserInfo.Length > 0 || Code.IsMatch(uri.AbsolutePath) ? uri.Scheme + "://" + uri.Authority + "/" : uri.GetLeftPart(UriPartial.Path);
            return page.Length <= MaxUrl ? page : uri.Scheme + "://" + uri.Authority + "/";
        }
        private static readonly Regex Code = new Regex(@"(?=[^/]*\d)(?=[^/]*[A-Za-z])[A-Za-z0-9_=.~%-]{0,200}[A-Za-z0-9_=]{24,}|[A-Fa-f0-9]{8}-[A-Fa-f0-9]{4}-", RegexOptions.CultureInvariant);

        internal void Visited(string name, string url)
        {
            string page = Page(url);
            if (page == null) return;
            var old = Recent.FirstOrDefault(r => r.Url == page);
            if (old != null) Recent.Remove(old);
            // The same page tells its title and its end: one visit while it stays the last.
            int visits = old == null ? 1 : old == last ? old.Visits : Math.Min(1000000, old.Visits + 1);
            Recent.Insert(0, last = new BrowserMark { Name = Label(name, page), Url = page, Visits = visits });
            if (Recent.Count > MaxRecent) Recent.RemoveRange(MaxRecent, Recent.Count - MaxRecent);
        }
        private BrowserMark last;

        // "cerca scarpe su Amazon", or "amazon.it scarpe" in the address bar: the site's own search. null: it is an ordinary search.
        internal string SiteSearch(string typed, bool bar)
        {
            string text = (typed ?? "").Trim();
            foreach (var engine in Engines)
            {
                if (bar)
                {
                    if (engine.Key.Length > 1 && text.StartsWith(engine.Key + " ", StringComparison.OrdinalIgnoreCase)) return Search(engine.Url, text.Substring(engine.Key.Length + 1));
                    continue;
                }
                var match = On.Match(text);
                if (!match.Success) return null;
                string where = Intent.Normalize(match.Groups["w"].Value);
                if (where == Intent.Normalize(engine.Name) || where == Intent.Normalize(engine.Key) || where.Replace(" ", "") == BrowserSites.SiteName(engine.Url)) return Search(engine.Url, match.Groups["q"].Value);
            }
            return null;
        }
        private static readonly Regex On = new Regex(@"^(?<q>.+) (?:su|sul sito(?: di)?|on|in) (?<w>[^ ]+(?: [^ ]+)?)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // The address with the words in it, or null when it is not one Lucy can fill in.
        internal static string Search(string template, string words)
        {
            if (template == null || template.Length > MaxUrl || template.IndexOf("{searchTerms}", StringComparison.Ordinal) < 0) return null;
            string bare = template.Replace("{searchTerms}", "");
            string url = template.Replace("{searchTerms}", Uri.EscapeDataString((words ?? "").Trim()));
            Uri uri;
            // The words never choose the site.
            return bare.IndexOf('{') < 0 && BrowserRules.Web(url) && Uri.TryCreate(bare, UriKind.Absolute, out uri) && uri.UserInfo.Length == 0 && uri.Host == new Uri(url).Host ? url : null;
        }

        // Bookmarks first, then recent pages, for what is being typed in the address bar.
        internal List<BrowserMark> Suggest(string typed, int max)
        {
            var words = Intent.Normalize(typed).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (words.Length == 0) return new List<BrowserMark>();
            return Marks.Concat(Recent.OrderByDescending(r => r.Visits)).Where(m => {
                string text = " " + Intent.Normalize(m.Name + " " + m.Url.Replace("https://", "").Replace("www.", ""));
                return words.All(w => text.Contains(" " + w)) && seen.Add(m.Url.TrimEnd('/'));
            }).Take(max).ToList();
        }

        // Chrome's own file: the bar first, then the other folders. Null when it is not one.
        internal static List<BrowserMark> Read(string json)
        {
            var roots = MiniJson.Obj(MiniJson.Parse(json) as IDictionary<string, object>, "roots");
            if (roots == null) return null;
            var found = new List<BrowserMark>();
            foreach (string root in new[] { "bookmark_bar", "other", "synced" }) Collect(MiniJson.Obj(roots, root), found);
            return found;
        }

        private static void Collect(IDictionary<string, object> node, List<BrowserMark> found)
        {
            if (node == null || found.Count >= MaxMarks) return;
            string url = MiniJson.Str(node, "url");
            if (url != null) { if (BrowserRules.Web(url)) found.Add(new BrowserMark { Name = Label(MiniJson.Str(node, "name"), url), Url = url }); return; }
            object children;
            if (node.TryGetValue("children", out children) && children is List<object>)
                foreach (var child in (List<object>)children) Collect(child as IDictionary<string, object>, found);
        }

        // Bookmarks and searches already here stay as they are.
        internal int Import(IEnumerable<BrowserMark> marks)
        {
            int added = 0;
            var here = new HashSet<string>(Marks.Select(m => m.Url), StringComparer.Ordinal);
            foreach (var mark in marks)
                if (Marks.Count < MaxMarks && mark.Url.Length <= MaxUrl && here.Add(mark.Url)) { Marks.Add(mark); added++; }
            return added;
        }

        internal int ImportVisits(IEnumerable<BrowserMark> pages)
        {
            int added = 0;
            var here = Recent.ToDictionary(r => r.Url, StringComparer.Ordinal);
            foreach (var page in pages)
            {
                BrowserMark old;
                // Copying twice must not count twice.
                if (here.TryGetValue(page.Url, out old)) { old.Visits = Math.Max(old.Visits, page.Visits); continue; }
                if (Recent.Count >= MaxRecent) continue;
                here[page.Url] = page;
                Recent.Add(page);
                added++;
            }
            return added;
        }

        internal int ImportEngines(IEnumerable<BrowserMark> engines)
        {
            int added = 0;
            foreach (var engine in engines)
                if (Engines.Count < MaxEngines && !Engines.Any(e => e.Url == engine.Url || (e.Key.Length > 0 && e.Key == engine.Key))) { Engines.Add(engine); added++; }
            return added;
        }
    }
}
