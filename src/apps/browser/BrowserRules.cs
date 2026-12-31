using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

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
    }

    // Bookmarks, open tabs and recent pages. Only on this PC, never given to a model unless they are on screen.
    internal sealed class BrowserStore
    {
        internal const int MaxMarks = 1000, MaxRecent = 200;
        internal readonly List<BrowserMark> Marks = new List<BrowserMark>(), Tabs = new List<BrowserMark>(), Recent = new List<BrowserMark>();
        internal int Active;

        internal BrowserStore(IDictionary<string, object> map = null)
        {
            if (map == null) return;
            Fill(Marks, map, "bookmarks", MaxMarks);
            Fill(Tabs, map, "tabs", BrowserRules.MaxTabs);
            Fill(Recent, map, "recent", MaxRecent);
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
                if (list.Count < max && BrowserRules.Web(url)) list.Add(new BrowserMark { Name = Label(MiniJson.Str(item, "name"), url), Url = url });
            }
        }

        internal Dictionary<string, object> ToMap()
        {
            Func<List<BrowserMark>, List<object>> list = marks => marks.Select(m => (object)MiniJson.Map("name", m.Name, "url", m.Url)).ToList();
            return MiniJson.Map("bookmarks", list(Marks), "tabs", list(Tabs), "recent", list(Recent), "active", Active);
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

        // Addresses with a query often carry what was searched or a private key: only the page is remembered.
        internal void Visited(string name, string url)
        {
            if (!BrowserRules.Web(url)) return;
            string page = new Uri(url).GetLeftPart(UriPartial.Path);
            Recent.RemoveAll(r => r.Url == page);
            Recent.Insert(0, new BrowserMark { Name = Label(name, page), Url = page });
            if (Recent.Count > MaxRecent) Recent.RemoveRange(MaxRecent, Recent.Count - MaxRecent);
        }

        // Bookmarks first, then recent pages, for what is being typed in the address bar.
        internal List<BrowserMark> Suggest(string typed, int max)
        {
            var words = Intent.Normalize(typed).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (words.Length == 0) return new List<BrowserMark>();
            return Marks.Concat(Recent).Where(m => {
                string text = " " + Intent.Normalize(m.Name + " " + m.Url.Replace("https://", "").Replace("www.", ""));
                return words.All(w => text.Contains(" " + w)) && seen.Add(m.Url.TrimEnd('/'));
            }).Take(max).ToList();
        }

        // --- bookmarks of the other browsers, only when the user asks -----------------------------------------------

        internal static List<string> Sources()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var files = new List<string>();
            foreach (string at in new[] { @"Google\Chrome", @"Microsoft\Edge", @"BraveSoftware\Brave-Browser", "Chromium", "Vivaldi" })
            {
                string data = Path.Combine(local, at, "User Data");
                try
                {
                    if (!Directory.Exists(data)) continue;
                    foreach (string profile in new[] { Path.Combine(data, "Default") }.Concat(Directory.GetDirectories(data, "Profile *")))
                        if (File.Exists(Path.Combine(profile, "Bookmarks"))) files.Add(Path.Combine(profile, "Bookmarks"));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return files;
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

        internal int Import(IEnumerable<BrowserMark> marks)
        {
            int added = 0;
            foreach (var mark in marks)
                if (Marks.Count < MaxMarks && !Marked(mark.Url)) { Marks.Add(mark); added++; }
            return added;
        }
    }
}
