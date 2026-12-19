using System;

namespace LucyAI
{
    // 1.2 web: phrases, search and site URLs, settings. No window, no network.
    internal static class WebTests
    {
        private static string Kind(string text)
        {
            var ask = Web.Parse(text);
            return ask == null ? null : ask.Kind;
        }

        internal static void Run(Action<bool, string> check)
        {
            var near = Web.Parse("Lucy, cerca Leroy Merlin vicino a me");
            check(near != null && near.Kind == Web.Search && near.Query == "leroy merlin vicino a me" && near.Engine == "", "web: near me");
            var chrome = Web.Parse("apri chrome e cerca leroy merlin vicino a me");
            check(chrome != null && chrome.Kind == Web.Search && chrome.Query == "leroy merlin vicino a me", "web: open the browser and search");
            var google = Web.Parse("cerca su Google il prezzo del trapano?");
            check(google != null && google.Query == "il prezzo del trapano" && google.Engine == Web.Google, "web: on google");
            var internet = Web.Parse("cerca ricette con le zucchine su internet");
            check(internet != null && internet.Query == "ricette con le zucchine" && internet.Engine == "", "web: marker at the end");
            var english = Web.Parse("Search the web for cheap flights to Rome");
            check(english != null && english.Kind == Web.Search && english.Query == "cheap flights to rome", "web: search the web for");
            check(Kind("find a pharmacy near me") == Web.Search && Kind("googla meteo Milano") == Web.Search &&
                  Kind("search bing for weather") == Web.Search && Web.Parse("search bing for weather").Engine == Web.Bing, "web: other searches");

            // Narrow: guides, files and apps keep their phrases.
            foreach (string other in new[] { "cerca Salva", "cerca il pulsante Stampa", "trova il file relazione", "trova la cartella foto",
                                             "cerca la foto del mare vicino a me", "find the file report", "find Save", "apri Calcolatrice",
                                             "apri relazione.docx", "leggi qui", "leggi relazione.pdf", "riassumi", "apri il menu File",
                                             "dov'è Salva?", "vai su Excel", "apri excel e cerca la cella A1", "" })
                check(Web.Parse(other) == null, "web: not for the web: " + other);

            var answer = Web.Parse("cerca e dimmi chi ha vinto il Giro d'Italia");
            check(answer != null && answer.Kind == Web.Answer && answer.Query == "chi ha vinto il giro d italia", "web: search and tell me");
            check(Kind("cosa dice internet sul nuovo iPhone?") == Web.Answer && Web.Parse("cosa dice internet sul nuovo iPhone?").Query == "nuovo iphone", "web: what the internet says");
            check(Kind("what does the web say about solar panels") == Web.Answer, "web: what the web says");
            check(Kind("leggi l'articolo sulle elezioni") == Web.Answer, "web: read the article about");
            var page = Web.Parse("riassumi questa pagina");
            check(page != null && page.Kind == Web.Summarize && page.Url == "", "web: summarize this page");
            check(Kind("Summarize this page.") == Web.Summarize && Kind("fammi un riassunto della pagina") == Web.Summarize, "web: summaries");
            var link = Web.Parse("riassumi https://www.example.org/news/1?id=2");
            check(link != null && link.Kind == Web.Summarize && link.Url == "https://www.example.org/news/1?id=2", "web: summarize a link");
            var site = Web.Parse("apri il sito leroymerlin.it");
            check(site != null && site.Kind == Web.Site && site.Url == "https://leroymerlin.it/", "web: open the website");
            check(Web.Parse("vai su wikipedia.org").Url == "https://wikipedia.org/" && Kind("open the website of Leroy Merlin") == Web.Search, "web: sites");

            // URLs.
            check(Web.SearchUrl(Web.Google, "leroy merlin & co") == "https://www.google.com/search?q=leroy%20merlin%20%26%20co", "web: google url encoded");
            check(Web.SearchUrl(Web.Bing, "caffè?") == "https://www.bing.com/search?q=caff%C3%A8%3F", "web: bing url utf-8");
            check(Web.SearchUrl(Web.DuckDuckGo, "a/b#c") == "https://duckduckgo.com/?q=a%2Fb%23c" && Web.SearchUrl("evil", "x").StartsWith("https://www.google.com/"), "web: engines");
            check(Web.SiteUrl("leroymerlin.it/negozi") == "https://leroymerlin.it/negozi" && Web.SiteUrl("http://x.org/a") == "http://x.org/a", "web: address bar values");
            foreach (string bad in new[] { "relazione.docx", "javascript:alert(1)", "file:///c:/x", "Search Google or type a URL", "https://user:pw@x.org/", "ftp://x.org", "", null })
                check(Web.SiteUrl(bad) == null, "web: not a site: " + bad);
            check(Web.SiteUrl("www.report.pdf") != null, "web: www. is a site");
            check(Web.Request("answer", "q\"x", "", "it") == "{\"op\":\"answer\",\"query\":\"q\\\"x\",\"url\":\"\",\"lang\":\"it\"}", "web: worker request");
            var result = Web.Result("web " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("{\"say\":\"ok\",\"sources\":[{\"title\":\"T\",\"url\":\"https://x.org/\"},{\"title\":\"bad\",\"url\":\"javascript:x\"}]}")));
            object sources = null;
            check(result != null && result.TryGetValue("sources", out sources) && Web.Links(sources, 5) == "1. T\n   https://x.org/", "web: sources list, http(s) only");
            check(Web.Result("web-none blocked") == null && Web.Result("web !!") == null, "web: failures");

            // Settings: off by default, Google by default, round trip.
            var defaults = Settings.Parse(null);
            check(!defaults.WebSearch && defaults.SearchEngine == Web.Google, "web: settings defaults");
            var saved = Settings.Defaults("it");
            saved.WebSearch = true; saved.SearchEngine = Web.DuckDuckGo;
            var again = Settings.Parse(saved.ToJson());
            check(again.WebSearch && again.SearchEngine == Web.DuckDuckGo, "web: settings round trip");
            check(Settings.Parse("{\"searchEngine\":\"evil\",\"webSearch\":\"yes\"}").SearchEngine == Web.Google &&
                  !Settings.Parse("{\"webSearch\":\"yes\"}").WebSearch, "web: settings invalid values");
            check(Tools.Known("web_search") && Tools.Known("web_read"), "web: MCP tools listed");
        }
    }
}
