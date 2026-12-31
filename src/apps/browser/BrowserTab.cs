using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace LucyAI.Apps.Browser
{
    // One tab. Without a page, or put aside to save memory, it is only a name and an address.
    internal sealed class BrowserTab : IDisposable
    {
        internal string Url = "", Name = "";
        internal bool Loading, Closed;
        internal DateTime Used = DateTime.MinValue;  // When it was last in front.
        internal BrowserView Seen;                  // What Lucy last read here; null after the page changes.
        internal event Action<BrowserTab> Changed;  // Name, address or loading.
        internal event Action<BrowserTab, string> Trouble;                              // A sentence for the user.
        internal Action<BrowserTab, CoreWebView2NewWindowRequestedEventArgs> Popup;     // The page opens another one.
        internal Action<BrowserTab> CloseAsked;
        internal Action<BrowserTab, bool> FullScreen;
        internal event Action<string> Saved;                                            // A download has ended: its file name.

        private readonly Panel place;
        private WebView2 view;
        private Task waking;
        private string world;  // The isolated world of the page, "" until it is needed.
        private bool shown;

        internal BrowserTab(Panel place, string url = "", string name = "") { this.place = place; Url = url; Name = name; }

        internal bool Live { get { return view != null && view.CoreWebView2 != null; } }
        internal CoreWebView2 Core { get { return Live ? view.CoreWebView2 : null; } }
        internal string Label { get { return Name.Length > 0 ? Name : Url.Length > 0 ? BrowserStore.Label("", Url) : Lang.T("Nuova scheda", "New tab"); } }
        internal bool Playing { get { return Live && Core.IsDocumentPlayingAudio; } }

        private void Tell() { var changed = Changed; if (changed != null && !Closed) changed(this); }

        internal void Show(bool yes)
        {
            if (shown || yes) Used = DateTime.UtcNow;
            shown = yes;
            if (view == null) return;
            view.Visibility = yes ? Visibility.Visible : Visibility.Collapsed;
            if (!Live) return;
            Core.MemoryUsageTargetLevel = yes ? CoreWebView2MemoryUsageTargetLevel.Normal : CoreWebView2MemoryUsageTargetLevel.Low;
        }

        // Starts the engine for this tab and loads its address. go: false for a page another one opens.
        internal Task Wake(bool go = true)
        {
            if (Live) return Task.CompletedTask;
            if (waking == null || waking.IsCompleted) waking = Start(go);
            return waking;
        }

        private async Task Start(bool go)
        {
            var environment = await BrowserEngine.Start();
            if (Closed) return;
            var made = view = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.White, Visibility = Visibility.Visible };
            System.Windows.Automation.AutomationProperties.SetName(made, Lang.T("Pagina", "Page"));
            place.Children.Add(made);
            try { await made.EnsureCoreWebView2Async(environment); }
            catch (Exception)
            {
                if (view == made) Sleep();
                if (Closed) return;
                throw;
            }
            if (Closed || view != made) return;
            var core = made.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.IsStatusBarEnabled = true;
            core.NavigationStarting += delegate(object s, CoreWebView2NavigationStartingEventArgs e) {
                if (!BrowserRules.MayLoad(e.Uri)) { e.Cancel = true; return; }
                Loading = true;
                Tell();
            };
            core.ContentLoading += delegate { Forget(); };
            core.SourceChanged += delegate { Where(core); };
            core.DocumentTitleChanged += delegate { Where(core); };
            core.HistoryChanged += delegate { Tell(); };
            core.NavigationCompleted += delegate { Loading = false; Where(core); };
            core.NewWindowRequested += delegate(object s, CoreWebView2NewWindowRequestedEventArgs e) { Popup(this, e); };
            core.WindowCloseRequested += delegate { CloseAsked(this); };
            core.ContainsFullScreenElementChanged += delegate { FullScreen(this, core.ContainsFullScreenElement); };
            core.ProcessFailed += delegate(object s, CoreWebView2ProcessFailedEventArgs e) {
                if (e.ProcessFailedKind != CoreWebView2ProcessFailedKind.RenderProcessExited && e.ProcessFailedKind != CoreWebView2ProcessFailedKind.BrowserProcessExited) return;
                bool all = e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited;
                // Not inside its own event.
                made.Dispatcher.BeginInvoke(new Action(delegate {
                    if (Closed || view != made) return;
                    if (all) Sleep();
                    Loading = false;
                    Forget();
                    Tell();
                    var trouble = Trouble;
                    if (trouble != null) trouble(this, Lang.T("La pagina si è bloccata. Premi ⟳ per ricaricarla.", "The page crashed. Press ⟳ to load it again."));
                }));
            };
            core.DownloadStarting += delegate(object s, CoreWebView2DownloadStartingEventArgs e) {
                var file = e.DownloadOperation;
                file.StateChanged += delegate {
                    var saved = Saved;
                    if (file.State == CoreWebView2DownloadState.Completed && saved != null) saved(System.IO.Path.GetFileName(file.ResultFilePath));
                };
            };
            Show(shown);
            if (go && Url.Length > 0) core.Navigate(Url);
        }

        private void Where(CoreWebView2 core)
        {
            if (Closed || Core != core) return;
            string url = core.Source;
            if (BrowserRules.Web(url)) Url = url;
            string title = PlanRequest.Line(core.DocumentTitle, 120);
            // Before the title arrives the engine gives the address.
            Name = title.Length > 0 && !title.StartsWith("about:", StringComparison.Ordinal) ? title : "";
            Tell();
        }

        private void Forget() { world = null; Seen = null; }

        internal async Task Go(string url)
        {
            Url = url;
            Name = "";
            Forget();
            if (Live) { Loading = true; Core.Navigate(url); Tell(); }
            else { Tell(); await Wake(); }
        }

        internal void Focus() { if (Live && shown) view.Focus(); }

        internal bool CanBack { get { return Live && Core.CanGoBack; } }
        internal bool CanForward { get { return Live && Core.CanGoForward; } }

        // Gives the memory back and keeps name and address.
        internal void Sleep()
        {
            var old = view;
            view = null;
            waking = null;
            Loading = false;
            Forget();
            if (old == null) return;
            place.Children.Remove(old);
            old.Dispose();
        }

        // A tab at the back: paused, or put aside when many are open. A page with something written in it stays.
        internal async Task Rest(bool aside)
        {
            if (!Live || shown || Loading || Playing) return;
            if (aside)
            {
                bool dirty = true;
                try { dirty = BrowserRules.Is(await Script("dirty()"), "dirty"); } catch (Exception) { }
                if (!Live || shown || Playing) return;
                if (!dirty && Url.Length > 0) { Sleep(); return; }
            }
            try { if (!Core.IsSuspended) await Core.TrySuspendAsync(); }
            catch (InvalidOperationException) { } // It came back to the front meanwhile.
        }

        // Whether closing it would lose something the user wrote. A paused page wakes up to answer.
        internal async Task<bool> Written()
        {
            if (!Live) return false;
            if (Core.IsSuspended) Core.Resume();
            return BrowserRules.Is(await Script("dirty()"), "dirty");
        }

        public void Dispose()
        {
            Closed = true;
            Sleep();
        }

        // --- the page, for Lucy ----------------------------------------------------------------------------------------

        private async Task<Map> Devtools(string method, params object[] pairs)
        {
            var call = Core.CallDevToolsProtocolMethodAsync(method, MiniJson.Write(MiniJson.Map(pairs)));
            // A page that is stuck, or shows a question of its own, does not hold Lucy.
            if (await Task.WhenAny(call, Task.Delay(8000)) != call) { Watch(call); throw new TimeoutException(method); }
            return MiniJson.Parse(await call) as Map;
        }

        private static async void Watch(Task task) { try { await task; } catch (Exception) { } }

        // Runs one function of Browser.js where the page's own scripts cannot reach it.
        private async Task<Map> Script(string call)
        {
            for (int attempt = 0; ; attempt++)
            {
                if (!Live) return MiniJson.Map("why", "nopage");
                try
                {
                    string here = world;
                    if (here == null)
                    {
                        var frame = MiniJson.Obj(MiniJson.Obj(await Devtools("Page.getFrameTree"), "frameTree"), "frame");
                        var made = await Devtools("Page.createIsolatedWorld", "frameId", MiniJson.Str(frame, "id"), "worldName", "lucy");
                        here = Convert.ToString(made["executionContextId"], CultureInfo.InvariantCulture);
                        await Evaluate(here, Encoding.UTF8.GetString(BrowserEngine.Resource("Browser.js")));
                        world = here;
                    }
                    return await Evaluate(here, "lucy." + call);
                }
                catch (Exception e)
                {
                    // The page changed between two calls: once more, in the new one.
                    world = null;
                    if (attempt > 0 || e is TimeoutException) return MiniJson.Map("why", "noanswer");
                }
                await Task.Delay(150);
            }
        }

        private async Task<Map> Evaluate(string context, string code)
        {
            var reply = await Devtools("Runtime.evaluate", "expression", code, "contextId", Double.Parse(context, CultureInfo.InvariantCulture), "returnByValue", true, "userGesture", true);
            if (reply == null || reply.ContainsKey("exceptionDetails")) throw new InvalidOperationException("script");
            object value;
            var result = MiniJson.Obj(reply, "result");
            return result != null && result.TryGetValue("value", out value) ? value as Map : null;
        }

        private static string Q(string text) { return MiniJson.Quote(text); }
        private static bool Ok(Map map) { return BrowserRules.Is(map, "ok"); }
        private static BrowserResult Bad(Map map) { return BrowserResult.No(MiniJson.Str(map, "why") ?? "noanswer"); }

        // Until the page has loaded, for a while: some never finish.
        internal async Task Settle(int milliseconds, System.Threading.CancellationToken token)
        {
            var end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            await Task.Delay(200, token);
            while (Loading && DateTime.UtcNow < end) await Task.Delay(100, token);
        }

        internal async Task<BrowserView> Look(bool far)
        {
            var map = await Script("read(" + (far ? "true" : "false") + "," + BrowserRules.MaxItems + ")");
            if (map == null || !map.ContainsKey("items")) return null;
            return Seen = BrowserRules.Read(map);
        }

        internal async Task<BrowserResult> Press(BrowserItem item, Func<string, Task<bool>> ask)
        {
            string question = BrowserRules.NeedsYes(item);
            if (question != null && !await ask(question)) return BrowserResult.No("asked");
            string who = Q(item.Id) + "," + Q(item.Name);
            var at = await Script("place(" + who + ")");
            if (!Ok(at)) return Bad(at);
            if (BrowserRules.Is(at, "risky") && question == null)
            {
                // The form became one that sends something after Lucy read the page.
                if (!await ask(BrowserRules.Sends(item))) return BrowserResult.No("asked");
                at = await Script("place(" + who + ")");
                if (!Ok(at)) return Bad(at);
            }
            if (BrowserRules.Is(at, "popup")) return BrowserResult.No("list");
            if (BrowserRules.Is(at, "hit"))
            {
                object x = at["x"], y = at["y"];
                await Devtools("Input.dispatchMouseEvent", "type", "mouseMoved", "x", x, "y", y);
                await Devtools("Input.dispatchMouseEvent", "type", "mousePressed", "x", x, "y", y, "button", "left", "clickCount", 1);
                await Devtools("Input.dispatchMouseEvent", "type", "mouseReleased", "x", x, "y", y, "button", "left", "clickCount", 1);
            }
            else
            {
                // Something lies over it, such as a cookie notice.
                var clicked = await Script("click(" + who + ")");
                if (!Ok(clicked)) return Bad(clicked);
            }
            return BrowserResult.Done(Lang.T("Ho premuto «", "I pressed “") + item.Name + Lang.T("».", "”."));
        }

        internal async Task<BrowserResult> Type(BrowserItem item, string text)
        {
            if (item.Role == "combobox")
            {
                var chosen = await Script("choose(" + Q(item.Id) + "," + Q(item.Name) + "," + Q(text) + ")");
                if (Ok(chosen)) return BrowserResult.Done(Lang.T("Ho scelto «", "I chose “") + MiniJson.Str(chosen, "chosen") + Lang.T("».", "”."));
                var no = Bad(chosen);
                object options;
                if (chosen != null && chosen.TryGetValue("options", out options) && options is List<object>)
                    no.Say += " " + Lang.T("Ci sono: ", "There are: ") + String.Join(", ", ((List<object>)options).OfType<string>().ToArray()) + ".";
                return no;
            }
            if (item.Role != "edit") return BrowserResult.No("notfield");
            if (item.Recipient) return BrowserResult.No("recipient");
            var field = await Script("focus(" + Q(item.Id) + "," + Q(item.Name) + ")");
            if (!Ok(field)) return Bad(field);
            string value = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Replace("\0", "");
            // In a field of one line Enter would send the form.
            if (BrowserRules.Is(field, "line")) value = PlanRequest.Line(value, 4000);
            // A signature or a quoted message stays below.
            else if (BrowserRules.Is(field, "filled")) value = value.TrimEnd() + "\n\n";
            await Devtools("Input.insertText", "text", value);
            var wrote = await Script("wrote(" + Q(item.Id) + "," + Q(value) + ")");
            return Ok(wrote) ? BrowserResult.Done(Lang.T("Ho scritto in «", "I typed into “") + item.Name + Lang.T("».", "”.")) : Bad(wrote);
        }

        // Enter in the field with the cursor. Only a search starts without asking.
        internal async Task<BrowserResult> Enter(Func<string, Task<bool>> ask)
        {
            var view = await Look(false);
            if (view == null || view.Focus.Length == 0) return BrowserResult.No("nocursor");
            var field = await Script("enter(" + Q(view.Focus) + ")");
            if (!Ok(field)) return Bad(field);
            if (!BrowserRules.Is(field, "search"))
            {
                if (!await ask(Lang.T("Premere Invio qui può spedire quello che c’è scritto. Lo faccio?", "Pressing Enter here may send what is written. Shall I?"))) return BrowserResult.No("asked");
                field = await Script("enter(" + Q(view.Focus) + ")");
                if (!Ok(field)) return Bad(field);
            }
            await Devtools("Input.dispatchKeyEvent", "type", "keyDown", "key", "Enter", "code", "Enter", "windowsVirtualKeyCode", 13, "text", "\r");
            await Devtools("Input.dispatchKeyEvent", "type", "keyUp", "key", "Enter", "code", "Enter", "windowsVirtualKeyCode", 13);
            return BrowserResult.Done(Lang.T("Fatto.", "Done."));
        }

        internal async Task<BrowserResult> Scroll(bool down)
        {
            if (!Live) return BrowserResult.No("nopage");
            var moved = await Script("scroll(" + (down ? "true" : "false") + ")");
            return Ok(moved) ? BrowserResult.Done(Lang.T("Ecco.", "Here.")) : moved != null && moved.ContainsKey("ok") ? BrowserResult.No("end") : Bad(moved);
        }

        internal async Task<string> Read(int limit)
        {
            if (!Live) return "";
            var page = await Script("text(" + Math.Max(0, Math.Min(limit, 200000)).ToString(CultureInfo.InvariantCulture) + ")");
            return MiniJson.Str(page, "text") ?? "";
        }
    }
}
