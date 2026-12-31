using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using LucyAI.Apps.Browser;

namespace LucyAI
{
    // The checks of src\apps\browser. Owned by that program's thread. Run alone with: Tests.exe --app browser
    // The pages are made here and served from this PC: nothing goes on the network.
    internal static class BrowserProgramTests
    {
        internal static void Run(Action<bool, string> check)
        {
            bool english = Lang.English;
            Lang.English = false;
            try
            {
                Phrases(check);
                Rules(check);
                Stored(check);
                BrowserImportTests.Rules(check);
                Live(check);
            }
            finally { Lang.English = english; }
        }

        private static string Say(MiniCommand c) { return c == null ? "-" : c.Action + String.Concat(c.Args.Select(a => " " + a.Key + "=" + a.Value)); }

        private static void Phrases(Action<bool, string> check)
        {
            var program = MiniApps.Find("browser");
            Action<string, bool, string> says = (text, open, expected) => {
                string got = Say(program.Read(text, open));
                check(got == expected, "browser: «" + text + "»" + (open ? " (open)" : "") + " -> " + expected + (got == expected ? "" : ", got " + got));
            };
            // Closed: only when it is called by name. The rest belongs to the user's own browser, as in 1.10.
            says("apri il tuo browser", false, "open_browser");
            says("Lucy, open your browser", false, "open_browser");
            says("cerca voli per Palermo nel tuo browser", false, "search_web query=voli per Palermo");
            says("nel tuo browser vai su wikipedia.org", false, "go_to place=wikipedia.org");
            says("apri il tuo browser e vai su Gmail", false, "go_to place=gmail");
            says("puoi aprire Claude nel tuo browser?", false, "go_to place=Claude");
            foreach (string other in new[] { "vai su Gmail", "apri il browser", "apri Chrome", "cerca voli per Palermo", "da Chrome apri Claude", "indietro", "premi Invio", "apri wikipedia.org", "scorri giù" })
                says(other, false, "-");
            // Open and in front.
            says("vai su Gmail", true, "go_to place=gmail");
            says("vai su Gmail e scrivi una mail dicendo che arrivo tardi", true, "go_to place=gmail then=scrivi una mail dicendo che arrivo tardi");
            says("vai nel progetto Argos", true, "go_to place=progetto argos");
            says("apri wikipedia.org", true, "go_to place=wikipedia.org");
            says("apri il sito del Comune di Roma", true, "go_to place=Comune di Roma");
            says("cerca il meteo di domani", true, "search_web query=il meteo di domani");
            says("torna indietro", true, "back");
            says("go back", true, "back");
            says("vai avanti", true, "forward");
            says("ricarica la pagina", true, "reload");
            says("apri una nuova scheda", true, "new_tab");
            says("passa alla scheda Gmail", true, "switch_tab name=Gmail");
            says("chiudi la scheda", true, "close_tab");
            says("chiudi la scheda di Gmail", true, "close_tab name=Gmail");
            says("scorri in basso", true, "scroll direction=down");
            says("vai su", true, "scroll direction=up");
            says("aggiungi ai preferiti", true, "add_bookmark");
            says("clicca su Accedi", true, "press id=Accedi");
            says("premi invio", true, "press_enter");
            says("scrivi «Mario Rossi» nel campo Nome", true, "type_text id=Nome text=Mario Rossi");
            says("scegli Francia nell'elenco Paese", true, "type_text id=Paese text=Francia");
            foreach (string other in new[] { "apri Excel", "apri Chrome e vai su Gmail", "cerca il file contratto", "cerca e dimmi chi era Volta", "vai a dormire", "scrivi una mail a Mario", "riassumi questa pagina", "che ore sono", "chiudi il browser" })
                says(other, true, "-");
        }

        private static void Rules(Action<bool, string> check)
        {
            check(BrowserRules.Address("wikipedia.org", "google") == "https://wikipedia.org/", "browser: a site name is an address");
            check(BrowserRules.Address("http://localhost:8080/a", "google") == "http://localhost:8080/a", "browser: a full address stays as written");
            check(BrowserRules.Address("gatti neri", "google") == "https://www.google.com/search?q=gatti%20neri", "browser: words are a search");
            foreach (string bad in new[] { "javascript:alert(1)", "file:///c:/windows/win.ini", "edge://settings", "https://a:b@example.com/" })
                check(BrowserRules.Address(bad, "google").StartsWith("https://www.google.com/search?q="), "browser: " + bad + " is never opened");
            check(!BrowserRules.MayLoad("file:///C:/x.html") && !BrowserRules.MayLoad("edge://flags") && !BrowserRules.MayLoad("ms-settings:") && BrowserRules.MayLoad("https://a.it/") && BrowserRules.MayLoad("about:blank"), "browser: pages can’t open files of the PC");
            check(BrowserRules.GoogleSignIn("https://accounts.google.com/v3/signin/identifier?x=1") && !BrowserRules.GoogleSignIn("https://accounts.google.com.evil.it/"), "browser: Google’s sign-in is recognised");
            check(BrowserRules.Refused("https://accounts.google.com/v3/signin/rejected?x=1") && !BrowserRules.Refused("https://accounts.google.com/v3/signin/identifier"), "browser: Google’s refusal is recognised");
            check(BrowserRules.NeedsYes(new BrowserItem { Name = "Invia" }) != null && BrowserRules.NeedsYes(new BrowserItem { Name = "OK", Submit = true }) != null && BrowserRules.NeedsYes(new BrowserItem { Name = "Scrivi" }) == null, "browser: sending needs a yes");
        }

        private static void Stored(Action<bool, string> check)
        {
            var store = new BrowserStore();
            check(store.Toggle("Gmail", "https://mail.google.com/") && !store.Toggle("Gmail", "https://mail.google.com/") && store.Marks.Count == 0, "browser: a bookmark is added and taken away");
            store.Visited("Banca", "https://banca.it/conto?token=segreto#x");
            check(store.Recent.Count == 1 && store.Recent[0].Url == "https://banca.it/conto", "browser: history keeps no keys of the address");
            var marks = BrowserStore.Read("{\"roots\":{\"bookmark_bar\":{\"children\":[{\"type\":\"url\",\"name\":\"Gmail\",\"url\":\"https://mail.google.com/\"},{\"type\":\"folder\",\"children\":[{\"type\":\"url\",\"name\":\"Claude\",\"url\":\"https://claude.ai/\"},{\"type\":\"url\",\"name\":\"x\",\"url\":\"javascript:alert(1)\"}]}]},\"other\":{\"children\":[]}}}");
            check(marks != null && marks.Count == 2 && marks[1].Name == "Claude", "browser: Chrome’s bookmarks are read, scripts left out");
            check(store.Import(marks) == 2 && store.Import(marks) == 0, "browser: copying twice adds nothing");
            check(store.Suggest("cla", 6).Count == 1 && store.Suggest("banca", 6).Count == 1 && store.Suggest("zzz", 6).Count == 0, "browser: the address bar suggests");
            check(BrowserStore.Read("[]") == null, "browser: another file is not a list of bookmarks");
        }

        // --- a real window and the real engine ----------------------------------------------------------------------------------

        private const string Mail = @"<!DOCTYPE html><meta charset=utf-8><title>Gmail</title><div id=a>...</div><script>
setTimeout(function () { document.title = 'Posta in arrivo (2) - prova@example.com - Gmail';
  document.getElementById('a').innerHTML = '<div role=button tabindex=0 id=n>Scrivi</div><div id=b></div>';
  document.getElementById('n').onmousedown = function (e) { if (!e.isTrusted) return; setTimeout(function () {
    document.getElementById('b').innerHTML = '<input aria-label=""Destinatari""><input aria-label=Oggetto><div role=textbox aria-multiline=true contenteditable aria-label=""Corpo del messaggio"" style=""height:150px;border:1px solid"">-- firma</div><div role=button tabindex=0 onclick=""document.title=\'SENT\'"">Invia</div>'; }, 600); };
}, 900);</script>";
        private const string Form = @"<!DOCTYPE html><meta charset=utf-8><title>Modulo</title><h1>Un articolo di prova</h1><p>Testo da leggere.</p>
<script>JSON.stringify = function () { return 'x'; }; Array.prototype.slice = function () { return []; };</script>
<form method=post action=/sent><label>Nome <input id=nome value=vecchio></label><label>Paese <select id=paese><option>Italia<option>Francia</select></label>
<input type=password placeholder=Password><input placeholder=""Numero carta""><button>Va bene</button></form>
<form action=/found><input name=q placeholder=Cerca></form><a href=/due target=_blank>Pagina due</a> <a href=/file>Scarica il listino</a> <button onclick=""document.title='premuto'"">Premi qui</button>
<button id=z onclick=""document.title='coperto'"" style=""position:fixed;bottom:0;left:0"">Coperto</button><div style=""position:fixed;bottom:0;left:0;width:200px;height:80px;background:#ccc"">Cookie</div>
<div style=height:3000px></div><button onclick=""document.title='lontano'"">In fondo</button>";

        private static void Live(Action<bool, string> check)
        {
            string folder = BrowserEngine.Folder;
            // As inside Lucy: what follows an await comes back to the desktop thread.
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
            BrowserEngine.Folder = Path.Combine(Path.GetTempPath(), "lucy-browser-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var posts = new List<string>();
            using (var server = new HttpListener())
            {
                string at = null;
                for (int port = 48211; at == null; port++)
                {
                    try { server.Prefixes.Clear(); server.Prefixes.Add("http://localhost:" + port + "/"); server.Start(); at = "http://localhost:" + port + "/"; }
                    catch (HttpListenerException) { if (port > 48230) throw; }
                }
                new Thread(delegate() {
                    try
                    {
                        while (true)
                        {
                            var c = server.GetContext();
                            string path = c.Request.Url.AbsolutePath;
                            lock (posts) if (c.Request.HttpMethod == "POST") posts.Add(path);
                            string page = path == "/mail" ? Mail : path == "/form" ? Form : "<!DOCTYPE html><meta charset=utf-8><title>" + (path == "/found" ? "Trovato " + c.Request.QueryString["q"] : path == "/due" ? "Pagina due" : path == "/sent" ? "Inviato" : "Altro") + "</title>ok";
                            byte[] data = Encoding.UTF8.GetBytes(page);
                            c.Response.ContentType = "text/html; charset=utf-8";
                            if (path == "/file") { c.Response.ContentType = "application/octet-stream"; c.Response.AddHeader("Content-Disposition", "attachment; filename=listino.bin"); }
                            c.Response.OutputStream.Write(data, 0, data.Length);
                            c.Response.Close();
                        }
                    }
                    catch (Exception) { } // The test is over.
                }) { IsBackground = true }.Start();
                BrowserImportTests.Live(check, at);
                Pages(check, at, posts);
            }
            BrowserEngine.Folder = folder;
        }

        private static void Pages(Action<bool, string> check, string at, List<string> posts)
        {
            var program = MiniApps.Find("browser");
            var host = new FakeHost { Yes = false };
            var pane = (BrowserPane)program.Create(host);
            var window = new Window { Content = pane.Body, Width = 900, Height = 700, Left = 20, Top = 20, Title = "Lucy browser test", ShowActivated = false };
            Action<Func<bool>, int, string> wait = (done, seconds, what) => {
                var clock = Stopwatch.StartNew();
                while (!done() && clock.Elapsed.TotalSeconds < seconds) AppTests.Pump(50);
                check(done(), "browser: " + what + (done() ? "" : " [" + pane.State().Replace("\r\n", " / ") + "]"));
            };
            Func<string, object[], MiniResult> run = (action, pairs) => {
                var result = AppTests.Wait(pane.Run(action, MiniJson.Map(pairs), CancellationToken.None), 60);
                Console.WriteLine("     " + action + " -> " + (result.Ok ? "ok: " : "no: ") + result.Say);
                return result;
            };
            Func<string, bool> title = text => pane.Active.Name == text;
            try
            {
                pane.Finder = () => new List<ImportSource>();
                window.Show();
                pane.Load((IDictionary<string, object>)MiniJson.Parse(MiniJson.Write(MiniJson.Map("bookmarks", new List<object> { MiniJson.Map("name", "Gmail", "url", at + "mail"), MiniJson.Map("name", "Modulo", "url", at + "form") }))));
                check(!pane.Active.Live, "browser: an empty tab does not start the engine");
                check(!run("back", new object[0]).Ok && !run("press", new object[] { "id", "Salva" }).Ok, "browser: nothing to press without a page");

                // The phrase of 1.10, without a model: bookmark, slow page, new message, fields.
                var clock = Stopwatch.StartNew();
                var mail = run("go_to", new object[] { "place", "gmail", "then", "scrivi una mail dicendo che sarò in ferie fino al 4 gennaio" });
                Console.WriteLine("     first page and mail in " + clock.ElapsedMilliseconds + " ms");
                check(mail.Ok && mail.Say.Contains("destinatario"), "browser: the mail is written in the page");
                string body = AppTests.Wait(pane.Text(4000, CancellationToken.None));
                check(body.IndexOf("ferie fino al 4 gennaio", StringComparison.OrdinalIgnoreCase) >= 0 && body.IndexOf("-- firma", StringComparison.Ordinal) > body.IndexOf("ferie", StringComparison.Ordinal), "browser: above the signature: " + body.Replace("\n", " / "));
                check(!run("type_text", new object[] { "id", "Destinatari", "text", "a@b.it" }).Ok, "browser: the recipient is left to the user");
                host.Asked.Clear();
                check(!run("press", new object[] { "id", "Invia" }).Ok && host.Asked.Count == 1 && pane.Active.Name != "SENT", "browser: sending asks and a no is a no");
                check(!run("close_tab", new object[0]).Ok && host.Asked.Count == 2, "browser: a tab with a message in it is not closed without asking");

                // Another address goes in another tab: the message stays.
                check(run("go_to", new object[] { "place", "modulo" }).Ok && pane.Tabs.Count == 2, "browser: another site opens beside");
                wait(() => title("Modulo"), 10, "the form is open");
                var items = AppTests.Wait(pane.Controls(CancellationToken.None));
                Func<string, PlanRequest.Item> item = name => items.FirstOrDefault(i => i.Name == name);
                check(item("Nome") != null && item("Paese").Role == "combobox" && item("In fondo") != null, "browser: the controls are listed, also far down and on a page that breaks JavaScript: " + String.Join(", ", items.Select(i => i.Name)));
                check(item("Password") == null && item("Numero carta") == null, "browser: passwords and cards are not listed");
                check(items.All(i => i.Name.IndexOf("vecchio", StringComparison.Ordinal) < 0), "browser: what is written in a field stays there");
                check(PlanRequest.Read(MiniJson.Write(MiniJson.Map("text", "x", "lang", "it", "elements", items.Select(i => (object)i.ToMap()).ToList()))).Items.Count == items.Count, "browser: the planner accepts every control");
                check(run("type_text", new object[] { "id", item("Nome").Id, "text", "Mario\nRossi" }).Ok, "browser: a field is filled by id");
                check(run("type_text", new object[] { "id", "Paese", "text", "francia" }).Ok && !run("type_text", new object[] { "id", "Paese", "text", "Marte" }).Ok, "browser: a choice of a list");
                check(run("press", new object[] { "id", "Premi qui" }).Ok, "browser: a button by name");
                wait(() => title("premuto"), 5, "the button did its work");
                check(run("press", new object[] { "id", "Coperto" }).Ok, "browser: a button under a notice");
                wait(() => title("coperto"), 5, "it did its work too");
                check(run("press", new object[] { "id", "In fondo" }).Ok, "browser: a button far down");
                wait(() => title("lontano"), 5, "and that one");
                check(!run("press", new object[] { "id", "Va bene" }).Ok && posts.Count == 0, "browser: a form is not sent without a yes, whatever its button says");
                host.Yes = true;
                check(run("press", new object[] { "id", "Va bene" }).Ok, "browser: with a yes it is");
                wait(() => title("Inviato") && posts.Count == 1, 10, "the form arrived");
                check(run("back", new object[0]).Ok, "browser: back");
                wait(() => pane.Active.Url == at + "form", 10, "the form again");
                host.Asked.Clear();
                check(run("type_text", new object[] { "id", "Cerca", "text", "gatti" }).Ok && run("press_enter", new object[0]).Ok && host.Asked.Count == 0, "browser: a search starts without asking");
                wait(() => title("Trovato gatti"), 10, "the results are open");
                run("back", new object[0]);
                wait(() => pane.Active.Url == at + "form", 10, "back once more");
                check(run("scroll", new object[] { "direction", "down" }).Ok && !run("scroll", new object[] { "direction", "up" }).Say.Contains("risposto"), "browser: scrolling");
                int count = pane.Tabs.Count;
                check(run("press", new object[] { "id", "Pagina due" }).Ok, "browser: a link that opens a window");
                wait(() => pane.Tabs.Count == count + 1 && title("Pagina due"), 10, "becomes a tab");

                // "vai su … e cerca …": the page's own search field, without asking.
                host.Asked.Clear();
                var inside = run("go_to", new object[] { "place", "modulo", "then", "cerca cani" });
                check(inside.Ok && host.Asked.Count == 0, "browser: a search inside the site");
                wait(() => title("Trovato cani"), 10, "its results are open");
                run("back", new object[0]);
                wait(() => pane.Active.Url == at + "form", 10, "back to the form");

                // Zoomed pages: the press still lands on the button.
                run("switch_tab", new object[] { "name", "Modulo" });
                run("reload", new object[0]);
                wait(() => title("Modulo"), 10, "the form, loaded again");
                Zoom(pane, 1.5);
                AppTests.Pump(500);
                check(run("press", new object[] { "id", "Premi qui" }).Ok, "browser: a button on a zoomed page");
                wait(() => title("premuto"), 5, "was pressed in the right place");

                // A download is told in the chat and never opened.
                string folder = Path.Combine(BrowserEngine.Folder, "files");
                Directory.CreateDirectory(folder);
                Downloads(pane, folder);
                check(run("press", new object[] { "id", "Scarica il listino" }).Ok, "browser: a link that downloads");
                wait(() => host.Said.Any(x => x.Contains("listino.bin")) && File.Exists(Path.Combine(folder, "listino.bin")), 15, "the file arrives and Lucy says so");
                check(host.Opened.Count == 0, "browser: she does not open it");

                // The keys work also while the page has the cursor.
                // Another window can come to the front of a hosted machine, and the keys would go to it.
                var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
                Func<bool> front = () => Native.GetForegroundWindow() == handle || Input.Bring(handle) && Native.GetForegroundWindow() == handle;
                wait(front, 10, "the test window is in front");
                window.Activate();
                Focus(pane);
                AppTests.Pump(500);
                Console.WriteLine("In front before the keys: {0}, page focused: {1}", Native.GetForegroundWindow() == handle, pane.Body.IsKeyboardFocusWithin);
                int before = pane.Tabs.Count;
                System.Windows.Forms.SendKeys.SendWait("^t");
                wait(() => pane.Tabs.Count == before + 1 && pane.Active.Url.Length == 0, 5, "Ctrl + T from inside the page");
                System.Windows.Forms.SendKeys.SendWait("^w");
                wait(() => pane.Tabs.Count == before, 5, "Ctrl + W");
                check(pane.Active.Url == at + "form", "browser: closing a tab goes back to the one before");
                run("reload", new object[0]);
                wait(() => title("Modulo"), 10, "the form is in front");

                check(run("add_bookmark", new object[0]).Ok && pane.Store.Marks.Count == 2, "browser: already a bookmark");
                check(!run("go_to", new object[] { "place", "zanzibarnet inesistente" }).Say.Contains("Siamo su"), "browser: an unknown name becomes a search");
                check(pane.Active.Url.StartsWith("https://www.google.com/search?q=") || pane.Active.Url.Contains("google.com"), "browser: on the search page: " + pane.Active.Url);

                // Many tabs: the oldest give their memory back, the one with the message does not.
                var letter = pane.Tabs.First(t => t.Url == at + "mail");
                foreach (string path in new[] { "1", "2", "3", "4", "5" }) { pane.Open(at + path, true); wait(() => title("Altro"), 15, "tab " + path); }
                AppTests.Pump(2500);
                int live = pane.Tabs.Count(t => t.Live);
                Console.WriteLine("     tabs " + pane.Tabs.Count + ", live " + live + ", engine memory " + Memory() + " MB");
                check(live <= BrowserRules.MaxLive + 1 && live < pane.Tabs.Count, "browser: only a few tabs stay in memory, " + live + " of " + pane.Tabs.Count);
                check(letter.Live, "browser: a page with something written in it is never put aside");
                var asleep = pane.Tabs.First(t => !t.Live && t.Url.StartsWith(at));
                pane.Select(asleep, true);
                wait(() => asleep.Live && !asleep.Loading, 15, "a tab put aside comes back");

                pane.Wipe();
                wait(() => pane.Noticed && pane.Store.Recent.Count <= 1, 20, "browsing data is cleared");
                check(pane.Store.Marks.Count == 2, "browser: bookmarks stay");

                var saved = MiniJson.Write(pane.Save());
                check(saved.Contains("/mail") && !saved.Contains("ferie"), "browser: tabs are remembered, what was written is not");
            }
            finally { window.Content = null; pane.Dispose(); window.Close(); }
            var quit = Stopwatch.StartNew();
            while (Engines().Length > 0 && quit.Elapsed.TotalSeconds < 20) AppTests.Pump(250);
            check(Engines().Length == 0, "browser: closing the window frees the engine");
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void Zoom(BrowserPane pane, double factor)
        {
            foreach (var view in ((Grid)pane.Body).Children.OfType<Grid>().SelectMany(g => g.Children.OfType<Microsoft.Web.WebView2.Wpf.WebView2>()))
                if (view.CoreWebView2 == pane.Active.Core) view.ZoomFactor = factor;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void Downloads(BrowserPane pane, string folder) { pane.Active.Core.Profile.DefaultDownloadFolderPath = folder; }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void Focus(BrowserPane pane)
        {
            foreach (var view in ((Grid)pane.Body).Children.OfType<Grid>().SelectMany(g => g.Children.OfType<Microsoft.Web.WebView2.Wpf.WebView2>()))
                if (view.CoreWebView2 == pane.Active.Core) view.Focus();
        }

        private static Process[] Engines() { return Process.GetProcessesByName("msedgewebview2"); }
        private static long Memory() { return Engines().Sum(p => { try { return p.PrivateMemorySize64; } catch (Exception) { return 0; } }) >> 20; }
    }
}
