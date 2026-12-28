using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Automation;

// 1.2 web: search the web and read pages.
//
// A) «cerca su internet …», «cerca Leroy Merlin vicino a me», «apri il sito leroymerlin.it», "search the web
//    for …": no model, no network from Lucy. The search (Google by default, or Bing, DuckDuckGo) or the site
//    opens in the user's default browser.
// B) «cerca e dimmi …», «cosa dice internet su …», «riassumi questa pagina», "summarize this page": answers
//    from the web, OFF by default (tray Web → Ricerca sul web, after a consent dialog naming the host).
//    voice\web.py (stdlib only, in its own short-lived worker like compose) searches html.duckduckgo.com,
//    reads up to 3 result pages with an SSRF guard and asks the brain for a short answer with sources.
//    Python, because the worker already owns the brain and its fenced prompts; C# only parses phrases.
// C) MCP tools web_search and web_read, under the same switch.
namespace LucyAI
{
    internal sealed class WebAsk
    {
        internal string Kind = "";    // Web.Search, Web.Site, Web.Answer or Web.Summarize.
        internal string Query = "";   // Search and Answer: the user's words.
        internal string Url = "";     // Site, and Summarize of a given link ("" = the page in the browser).
        internal string Engine = "";  // Search: an engine the user named ("su google"), else "" (the setting).
    }

    internal static class Web
    {
        internal const string Search = "search", Site = "site", Answer = "answer", Summarize = "summarize";
        internal const string Google = "google", Bing = "bing", DuckDuckGo = "duckduckgo";
        internal static readonly string[] Engines = { Google, Bing, DuckDuckGo };
        internal const string ReadHost = "html.duckduckgo.com"; // The one host that receives answer queries.
        internal const int MaxQuery = 300;

        internal static bool IsEngine(string value) { return Array.IndexOf(Engines, value) >= 0; }

        // --- phrases -------------------------------------------------------------------------------

        private const string Marker = @"(?<m>su internet|in internet|sul web|nel web|online|on line|in rete|su google|con google|su bing|su duckduckgo|" +
            @"on the web|on the internet|on google|on bing|on duckduckgo|the web|the internet|google|bing|duckduckgo)";
        private const string Near = @"(?:vicino a me|qui vicino|vicino casa|nei dintorni|in zona|piu vicino|piu vicina|near me|nearby|around here|close to me|closest)";
        // Words of the files feature: a "cerca"/"find" about these is never a web search unless the web is named.
        private static readonly Regex FileWords = new Regex(@"\b(?:file|files|cartella|cartelle|foto|documento|documenti|folder|folders|photo|photos|document|documents|picture|pictures)\b");
        private const string Url = @"(?<u>(?:https?://)?(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,24}(?::\d{1,5})?(?:[/?#]\S*)?)";
        private static readonly Regex Domain = new Regex("^" + Url + "$");
        private static readonly HashSet<string> FileTypes = new HashSet<string>(StringComparer.Ordinal) {
            "txt", "doc", "docx", "pdf", "xls", "xlsx", "xlsm", "ppt", "pptx", "jpg", "jpeg", "png", "gif", "bmp", "exe", "msi",
            "zip", "rar", "mp3", "mp4", "wav", "avi", "mkv", "mov", "csv", "json", "xml", "log", "ini", "lnk", "bat", "cmd",
            "ps1", "py", "cs", "odt", "ods", "rtf", "svg", "webp", "heic", "md", "dll", "sys", "tmp", "bak", "iso"
        };

        private static readonly Regex[] Answers = {
            new Regex(@"^(?:cerca|cercami|cerca su internet|cercami su internet|cerca online|cerca sul web|cerca in rete) e (?:poi )?(?:dimmi|riassumi|riassumimi|spiegami|raccontami)(?: che cosa| cosa)?(?: su| di)? (?<q>.+)$"),
            new Regex(@"^(?:cosa|che cosa|che) dice (?:internet|il web|la rete|google) (?:su|sul|sulla|sullo|sui|sugli|sulle|di|del|della|dello|dei|delle|riguardo a|a proposito di) (?<q>.+)$"),
            new Regex(@"^(?:search|search the web|search online|look up|look online|google)(?: for)? and (?:tell me|summarize|summarise|explain)(?: about)? (?<q>.+)$"),
            new Regex(@"^what does (?:the internet|the web|google) say (?:about|on) (?<q>.+)$")
        };
        private static readonly Regex[] Summaries = {
            new Regex(@"^(?:riassumi(?:mi)?|fammi (?:un )?riassunto (?:di |della |del |dell )?|leggi(?:mi)? e riassumi) ?(?:questa |la |questo |l |il |sta )?(?:pagina(?: web)?|articolo|sito)(?: " + Url + ")?$"),
            new Regex(@"^(?:riassumi(?:mi)?|leggi(?:mi)?|leggi(?:mi)? (?:l articolo|la pagina)) " + Url + "$"),
            new Regex(@"^(?:summarize|summarise|sum up|give me a summary of) (?:this |the )?(?:page|web page|webpage|article|website|site)(?: " + Url + ")?$"),
            new Regex(@"^(?:summarize|summarise|sum up|read(?: me)?(?: the article| the page)?) " + Url + "$")
        };
        // «leggi l'articolo su …» without a link: an answer about it.
        private static readonly Regex[] Articles = {
            new Regex(@"^leggi(?:mi)? (?:l articolo|questo articolo|la pagina|questa pagina)(?: (?:su|sul|sulla|di|del|della|che parla di))? (?<q>.+)$"),
            new Regex(@"^read(?: me)? (?:the|this) (?:article|page)(?: (?:about|on))? (?<q>.+)$")
        };
        private static readonly Regex[] Searches = {
            new Regex(@"^(?:cerca|cercami|cercare|ricerca|fai una ricerca|trova|trovami|search|search for|look up|look for|find)(?: (?:di|su|per|for|on))? " + Marker + @"(?: (?:per|di|for))? (?<q>.+)$"),
            new Regex(@"^(?:cerca|cercami|ricerca|fai una ricerca(?: di| su)?|trova|trovami|search|search for|look up|look for|find|google) (?<q>.+) " + Marker + "$"),
            new Regex(@"^(?:googla|googlami|google) (?<q>.+)$")
        };
        private static readonly Regex Nearby = new Regex(@"^(?:cerca|cercami|trova|trovami|dove trovo|search|search for|find|look for|look up|where can i find) (?<q>.+ " + Near + @"|" + Near + @" .+)$");
        private static readonly Regex[] Sites = {
            new Regex(@"^(?:apri|aprimi|vai|vai su|vai a|vai al|vai sul|visita|open|go to|visit)(?: il| the)? (?:sito|website|web site|site)(?: web)?(?: (?:di|del|della|dello|of|for))? (?<t>.+)$"),
            new Regex(@"^(?:apri|aprimi|vai su|vai a|vai al|visita|open|go to|visit) (?<t>\S+)$")
        };

        // Lowercase, accents and apostrophes off, URL characters kept, trailing punctuation and "Lucy" dropped.
        internal static string Clean(string text)
        {
            if (String.IsNullOrEmpty(text)) return "";
            string decomposed = text.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
            var plain = new StringBuilder(decomposed.Length);
            foreach (char c in decomposed)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                bool keep = Char.IsLetterOrDigit(c) || "./:-_?&=%#+~@".IndexOf(c) >= 0;
                plain.Append(keep ? c : ' ');
            }
            string s = Regex.Replace(plain.ToString(), @"\s+", " ").Trim();
            s = Regex.Replace(s, @"[.?!:]+$", "").Trim();
            s = Regex.Replace(s, @"^(?:(?:ehi|ciao|hey|hello|hi|ok|okay) )?(?:lucy|luci|lusi) ", "");
            s = Regex.Replace(s, @"^(?:per favore|please|scusa) ", "");
            s = Regex.Replace(s, @" (?:per favore|please|grazie|thanks)$", "");
            return s;
        }

        // A web request in the user's words, or null (then the other features read the words as before).
        internal static WebAsk Parse(string text)
        {
            string s = Clean(text);
            if (s.Length == 0) return null;
            // «apri Chrome e cerca …»: the search opens in the default browser, whatever was named first.
            var lead = Regex.Match(s, @"^(?:apri|aprimi|avvia|open|launch|start) (?:il |the )?\S+(?: \S+)? (?:e|and) (?<rest>(?:cerca|cercami|search|google|googla|vai|go|look) .+)$");
            if (lead.Success) s = lead.Groups["rest"].Value;
            Match match;
            foreach (var regex in Summaries)
                if ((match = regex.Match(s)).Success)
                {
                    string link = match.Groups["u"].Success ? SiteUrl(match.Groups["u"].Value) : "";
                    if (link == null) return null;
                    return new WebAsk { Kind = Summarize, Url = link };
                }
            foreach (var regex in Answers)
                if ((match = regex.Match(s)).Success) return Ask(Answer, match.Groups["q"].Value, "");
            foreach (var regex in Articles)
                if ((match = regex.Match(s)).Success) return Ask(Answer, match.Groups["q"].Value, "");
            foreach (var regex in Searches)
                if ((match = regex.Match(s)).Success)
                {
                    string q = match.Groups["q"].Value;
                    if (match.Groups["m"].Success) return Ask(Search, q, EngineOf(match.Groups["m"].Value));
                    return FileWords.IsMatch(q) ? null : Ask(Search, q, Google); // «googla …»
                }
            if ((match = Nearby.Match(s)).Success && !FileWords.IsMatch(s)) return Ask(Search, match.Groups["q"].Value, "");
            for (int i = 0; i < Sites.Length; i++)
                if ((match = Sites[i].Match(s)).Success)
                {
                    string target = match.Groups["t"].Value, link = SiteUrl(target);
                    if (link != null) return new WebAsk { Kind = Site, Url = link };
                    // «apri il sito di Leroy Merlin»: a search finds it. A bare «apri Calcolatrice» is not for the web.
                    if (i == 0 && !FileWords.IsMatch(target)) return Ask(Search, target, "");
                }
            return null;
        }

        private static WebAsk Ask(string kind, string query, string engine)
        {
            query = query.Trim();
            if (query.Length > MaxQuery) query = query.Substring(0, MaxQuery);
            return query.Length == 0 ? null : new WebAsk { Kind = kind, Query = query, Engine = engine };
        }

        private static string EngineOf(string marker)
        {
            if (marker.Contains("google")) return Google;
            if (marker.Contains("bing")) return Bing;
            if (marker.Contains("duckduckgo")) return DuckDuckGo;
            return "";
        }

        // --- URLs ----------------------------------------------------------------------------------

        // The search page of engine (Google when unknown) for query, properly encoded.
        internal static string SearchUrl(string engine, string query)
        {
            string q = Uri.EscapeDataString((query ?? "").Trim());
            switch (engine)
            {
                case Bing: return "https://www.bing.com/search?q=" + q;
                case DuckDuckGo: return "https://duckduckgo.com/?q=" + q;
                default: return "https://www.google.com/search?q=" + q;
            }
        }

        // https://<domain>/… for something that looks like a web address ("leroymerlin.it", "http://x.org/a"),
        // or null: file names (relazione.docx), other schemes, spaces, user:password.
        internal static string SiteUrl(string text)
        {
            string value = (text ?? "").Trim().TrimEnd('.', ',', ';');
            if (value.Length == 0 || value.Length > 2000) return null;
            var match = Domain.Match(value.ToLowerInvariant());
            if (!match.Success) return null;
            if (!value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !value.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                string host = value.Split('/', '?', '#', ':')[0];
                string top = host.Substring(host.LastIndexOf('.') + 1).ToLowerInvariant();
                if (FileTypes.Contains(top) && !host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) return null;
                value = "https://" + value;
            }
            Uri uri;
            if (!Uri.TryCreate(value, UriKind.Absolute, out uri) || (uri.Scheme != "https" && uri.Scheme != "http") ||
                uri.UserInfo.Length > 0 || uri.HostNameType != UriHostNameType.Dns) return null;
            return uri.AbsoluteUri;
        }

        internal static string HostOf(string url)
        {
            Uri uri;
            return Uri.TryCreate(url ?? "", UriKind.Absolute, out uri) ? uri.Host : "";
        }

        // Opens an http(s) URL built above in the default browser. Never any other scheme or a path.
        internal static bool Open(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url ?? "", UriKind.Absolute, out uri) || (uri.Scheme != "https" && uri.Scheme != "http")) return false;
            try { using (Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })) { } return true; }
            catch (Exception) { return false; }
        }

        // The address of the page open in a browser window: the topmost edit field whose value is a web address
        // (every browser's address bar). Generic UI Automation; call it on an MTA worker. null when none.
        internal static string PageUrl(IntPtr window)
        {
            try
            {
                var root = AutomationElement.FromHandle(window);
                var edits = root.FindAll(TreeScope.Descendants, new AndCondition(
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                    new PropertyCondition(AutomationElement.IsPasswordProperty, false)));
                string best = null;
                double top = Double.MaxValue;
                int seen = 0;
                foreach (AutomationElement edit in edits)
                {
                    if (++seen > 40) break;
                    object pattern;
                    if (!edit.TryGetCurrentPattern(ValuePattern.Pattern, out pattern)) continue;
                    string link = SiteUrl(((ValuePattern)pattern).Current.Value);
                    double y = edit.Current.BoundingRectangle.Top;
                    if (link != null && y < top) { best = link; top = y; }
                }
                return best;
            }
            catch (Exception) { return null; }
        }

        // --- the worker (voice\web.py) ---------------------------------------------------------------

        internal static string Request(string op, string query, string url, string lang)
        {
            return MiniJson.Write(MiniJson.Map("op", op, "query", query ?? "", "url", url ?? "", "lang", lang == "en" ? "en" : "it"));
        }

        private static readonly object Gate = new object();
        private static Process running = null;

        // Ctrl+Alt+X: the running web worker, if any, stops at once.
        internal static void Cancel()
        {
            lock (Gate)
            {
                try { if (running != null && !running.HasExited) running.Kill(); }
                catch (Exception) { }
            }
        }

        // done gets "web <base64 json>" or "web-none <reason>" once, on the caller's SynchronizationContext.
        internal static void Run(string request, Action<string> done)
        {
            var context = System.Threading.SynchronizationContext.Current;
            System.Threading.Tasks.Task.Run(delegate { return Worker(request); }).ContinueWith(task => {
                string reply = task.Status == System.Threading.Tasks.TaskStatus.RanToCompletion ? task.Result : "web-none invalid";
                if (context == null) done(reply); else context.Post(delegate { done(reply); }, null);
            }, System.Threading.Tasks.TaskScheduler.Default);
        }

        private static string Worker(string request)
        {
#if !LUCY_NATIVE
            string python = Path.Combine(Voice.Root, @".voice\Scripts\python.exe");
            if (!File.Exists(python)) return "web-none python";
            var info = new ProcessStartInfo(python, @"-I -u voice\worker.py --web") {
                WorkingDirectory = Voice.Root, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true
            };
            Process process = null;
            try
            {
                process = Process.Start(info);
                lock (Gate) running = process;
                process.StandardInput.WriteLine("1 web " + Convert.ToBase64String(Encoding.UTF8.GetBytes(request ?? "")));
                process.StandardInput.Close();
                var line = process.StandardOutput.ReadLineAsync();
                // Search 8 s + pages 8 s (in parallel) + the model's 120 s, and a margin.
                if (!line.Wait(TimeSpan.FromSeconds(170))) return "web-none timeout";
                string result = line.Result;
                return result != null && (result.StartsWith("1 web ", StringComparison.Ordinal) || result.StartsWith("1 web-none ", StringComparison.Ordinal)) ?
                    result.Substring(2) : "web-none cancelled";
            }
            catch (Exception) { return "web-none invalid"; }
            finally
            {
                lock (Gate) if (running == process) running = null;
                try { if (process != null && !process.HasExited) process.Kill(); }
                catch (Exception) { }
                if (process != null) process.Dispose();
            }
#else
            return "web-none disabled";
#endif
        }

        // The JSON object of a "web <base64>" reply, or null.
        internal static IDictionary<string, object> Result(string reply)
        {
            if (reply == null || !reply.StartsWith("web ", StringComparison.Ordinal)) return null;
            try
            {
                object value;
                string json = Encoding.UTF8.GetString(Convert.FromBase64String(reply.Substring(4)));
                return MiniJson.TryParse(json, out value) ? value as IDictionary<string, object> : null;
            }
            catch (FormatException) { return null; }
        }

        // "1. Title\n   https://…" lines for the chat, from a list of {"title","url"} objects (http(s) links only).
        internal static string Links(object list, int max)
        {
            var lines = new List<string>();
            var items = list as IList<object>;
            if (items == null) return "";
            foreach (var item in items)
            {
                var map = item as IDictionary<string, object>;
                if (map == null) continue;
                string url = MiniJson.Str(map, "url") ?? "", title = Target.Clean(MiniJson.Str(map, "title") ?? "");
                if (!url.StartsWith("https://", StringComparison.Ordinal) && !url.StartsWith("http://", StringComparison.Ordinal)) continue;
                if (title.Length > 120) title = title.Substring(0, 120);
                lines.Add((lines.Count + 1) + ". " + (title.Length > 0 ? title : HostOf(url)) + "\n   " + Target.Clean(url));
                if (lines.Count >= max) break;
            }
            return String.Join("\n", lines.ToArray());
        }

        // What Lucy says for a "web-none <reason>" reply.
        internal static string Failure(string reply)
        {
            switch ((reply ?? "").Replace("web-none ", ""))
            {
                case "blocked": return Lang.T("Non apro questo indirizzo: non è un sito pubblico (rete locale o indirizzo non valido).", "I won’t open that address: it isn’t a public website (local network or invalid address).");
                case "network": return Lang.T("Non riesco a raggiungere il sito. Controlla la connessione e riprova.", "I can’t reach the website. Check the connection and try again.");
                case "no-results": return Lang.T("Non ho trovato risultati.", "I found no results.");
                case "empty": return Lang.T("In quella pagina non trovo testo da leggere.", "I find no text to read on that page.");
                case "timeout": return Lang.T("Ci ho messo troppo. Riprova.", "That took too long. Try again.");
                case "python": return Lang.T("Per le risposte dal web servono i componenti vocali: installali dal menu di Lucy.", "Web answers need the voice components: install them from Lucy’s menu.");
                case "cancelled": return Lang.T("Ricerca interrotta.", "Search stopped.");
                default: return Lang.T("Qualcosa è andato storto con la ricerca.", "Something went wrong with the search.");
            }
        }
    }
}
