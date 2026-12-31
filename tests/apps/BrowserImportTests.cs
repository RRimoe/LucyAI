using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using LucyAI.Apps.Browser;

namespace LucyAI
{
    // 1.13: what Lucy's browser takes from Chrome and Edge. Called by BrowserProgramTests.
    internal static class BrowserImportTests
    {
        internal static void Rules(Action<bool, string> check)
        {
            Func<string, string, string, string, string[]> row = (url, title, visits, typed) => new[] { url, title, visits, typed };
            var pages = BrowserImport.Pages(new List<string[]> {
                row("https://www.linkedin.com/feed/?trk=abc", "Feed", "5", "0"), row("https://www.linkedin.com/feed/", "Feed | LinkedIn", "20", "2"),
                row("https://it.linkedin.com/in/mario", "Mario", "1", "0"), row("https://accounts.google.com/v3/signin?x=1", "Accedi", "9", "0"),
                row("https://www.google.com/search?q=segreto", "segreto", "3", "0"), row("https://app.it/reset/a8f3b2c19d7e4f60a1b2c3d4e5f6", "Reset", "1", "0"), row("https://www.bbc.co.uk/news", "BBC", "2", "0") });
            check(pages.Count == 4 && pages[0].Url == "https://www.linkedin.com/feed/" && pages[0].Visits == 31, "import: the same page is one entry with its visits: " + String.Join(", ", pages.Select(p => p.Url + " " + p.Visits)));
            check(!pages.Any(p => p.Url.Contains("?") || p.Url.Contains("google.com") || p.Url.Contains("reset")), "import: searches, sign-ins and codes stay out");
            var engines = BrowserImport.Searches(new List<string[]> {
                new[] { "Amazon.it", "amazon.it", "https://www.amazon.it/s?k={searchTerms}&ie={inputEncoding}" }, new[] { "Strano", "x", "https://{searchTerms}.example.com/" },
                new[] { "Altro", "y", "https://a.it/?q={searchTerms}&z={google:foo}" } });
            check(engines.Count == 1 && engines[0].Key == "amazon.it", "import: only the site searches Lucy can fill in");

            var store = new BrowserStore();
            check(store.ImportVisits(pages) == 4 && store.ImportVisits(pages) == 0 && store.ImportEngines(engines) == 1 && store.ImportEngines(engines) == 0, "import: twice adds nothing");
            store.Toggle("Posta", "https://mail.google.com/mail/u/0/");
            check(store.SiteSearch("scarpe rosse su Amazon", false) == "https://www.amazon.it/s?k=scarpe%20rosse&ie=UTF-8" && store.SiteSearch("amazon.it scarpe", true) != null, "import: «cerca scarpe rosse su Amazon»");
            check(store.SiteSearch("un libro su Volta", false) == null && store.SiteSearch("amazon", true) == null, "import: other searches stay ordinary");
            foreach (string name in new[] { "linkedin", "LinkedIn", "Linked In" }) check(BrowserSites.Find(store, name) == "https://www.linkedin.com/", "import: «" + name + "» is the address the user goes to: " + BrowserSites.Find(store, name));
            check(BrowserSites.Find(store, "posta") == "https://mail.google.com/mail/u/0/" && BrowserSites.Find(store, "bbc") == "https://www.bbc.co.uk/", "import: bookmarks by name, sites by theirs");
            check(BrowserSites.Find(store, "feed") == null && BrowserSites.Find(store, "co") == null && BrowserSites.Find(store, "") == null, "import: a word in a title is not a site");
            var back = new BrowserStore((IDictionary<string, object>)MiniJson.Parse(MiniJson.Write(store.ToMap())));
            check(MiniJson.Write(back.ToMap()) == MiniJson.Write(store.ToMap()) && back.Engines.Count == 1 && back.Recent[0].Visits == 31, "import: kept after closing");
        }

        // A real Chrome, open while Lucy reads. at: the pages of the test, on this PC.
        internal static void Live(Action<bool, string> check, string at)
        {
            string root = Path.Combine(Path.GetTempPath(), "lucy import è " + Guid.NewGuid().ToString("N").Substring(0, 6)), data = Path.Combine(root, "User Data"), profile = Path.Combine(data, "Default");
            string chrome = new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }.Select(f => Path.Combine(Environment.GetFolderPath(f), @"Google\Chrome\Application\chrome.exe")).FirstOrDefault(File.Exists);
            if (chrome == null) { Console.WriteLine("     no Chrome on this PC: the live import was not checked"); return; }
            Directory.CreateDirectory(profile);
            File.WriteAllText(Path.Combine(profile, "Bookmarks"), "{\"version\":1,\"roots\":{\"bookmark_bar\":{\"children\":[{\"type\":\"url\",\"id\":\"5\",\"name\":\"Argos\",\"url\":\"" + at + "argos\"}],\"id\":\"1\",\"name\":\"bar\",\"type\":\"folder\"},\"other\":{\"children\":[],\"id\":\"2\",\"name\":\"o\",\"type\":\"folder\"},\"synced\":{\"children\":[],\"id\":\"3\",\"name\":\"s\",\"type\":\"folder\"}}}");
            var process = Process.Start(new ProcessStartInfo(chrome, "--user-data-dir=\"" + data + "\" --no-first-run --no-default-browser-check --disable-sync --window-position=0,0 --window-size=500,400 \"" + at + "storia?chiave=segreta\"") { UseShellExecute = false });
            var host = new FakeHost();
            var pane = (BrowserPane)MiniApps.Find("browser").Create(host);
            var window = new Window { Content = pane.Body, Width = 900, Height = 760, Left = 20, Top = 20, ShowActivated = false };
            try
            {
                List<ImportSource> found = null;
                ImportResult read = null;
                var clock = Stopwatch.StartNew();
                while (clock.Elapsed.TotalSeconds < 40)
                {
                    AppTests.Pump(500);
                    found = BrowserImport.Profiles("Chrome", data);
                    if (found.Count == 0) continue;
                    read = BrowserImport.Read(found[0], true, true, true);
                    if (read.Visits != null && read.Visits.Any(v => v.Url == at + "storia") && read.Engines != null) break;
                }
                check(!process.HasExited && found.Count == 1 && read != null, "import: Chrome is open and its profile is found");
                check(read.Failed.Count == 0, "import: everything could be read while it is open, failed: " + String.Join(", ", read.Failed));
                check(read.Marks.Count == 1 && read.Marks[0].Name == "Argos", "import: its bookmarks");
                check(read.Visits.Any(v => v.Url == at + "storia" && v.Visits > 0) && !read.Visits.Any(v => v.Url.Contains("segreta")), "import: its history, without what follows the ?");
                Console.WriteLine("     site searches of a new Chrome: " + read.Engines.Count + ", ready in " + clock.ElapsedMilliseconds + " ms");

                pane.Finder = () => found;
                window.Show();
                var wait = Stopwatch.StartNew();
                Func<string, bool> has = text => Texts(pane.Body).Any(t => t.Contains(text));
                while (!has("Porta qui le tue cose") && wait.Elapsed.TotalSeconds < 10) AppTests.Pump(50);
                check(has("Porta qui le tue cose") && has("Cronologia"), "import: offered at the first opening, with the choice of what");
                if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != null) Picture(pane.Body, Path.Combine("shots", "browser-importa.jpg"));
                pane.Import(found[0], true, true, true);
                wait.Restart();
                while (pane.Store.Marks.Count == 0 && wait.Elapsed.TotalSeconds < 15) AppTests.Pump(50);
                AppTests.Pump(300);
                check(pane.Store.Marks.Count == 1 && pane.Store.Recent.Any(r => r.Url == at + "storia") && !has("Porta qui le tue cose") && has("Ho aggiunto 1 preferito,") , "import: the things are here and the offer is gone");
                check(BrowserSites.Find("argos") == at + "argos", "import: the open browser knows them");
            }
            finally
            {
                window.Content = null; pane.Dispose(); window.Close();
                try { process.CloseMainWindow(); if (!process.WaitForExit(5000)) process.Kill(); } catch (InvalidOperationException) { }
                process.Dispose();
                try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            check(BrowserStore.Open == null, "import: closed, nothing stays behind");
        }

        // For the "Pictures" step of the workflow. The first page is WPF only, so it can be drawn without the screen.
        private static void Picture(FrameworkElement from, string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var image = new System.Windows.Media.Imaging.RenderTargetBitmap((int)from.ActualWidth, (int)from.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            image.Render(from);
            var code = new System.Windows.Media.Imaging.JpegBitmapEncoder();
            code.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
            using (var file = File.Create(path)) code.Save(file);
        }

        private static IEnumerable<string> Texts(DependencyObject from)
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(from); i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(from, i);
                var text = child as System.Windows.Controls.TextBlock;
                if (text != null) yield return text.Text;
                foreach (string inner in Texts(child)) yield return inner;
            }
        }
    }
}
