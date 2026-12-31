using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace LucyAI.Apps.Browser
{
    // A profile of another browser on this PC.
    internal sealed class ImportSource
    {
        internal string Browser = "", Profile = "", Folder = "";
        internal bool Used; // The profile used last.
        internal string Label { get { return Profile.Length > 0 ? Browser + " · " + Profile : Browser; } }
    }

    internal sealed class ImportResult
    {
        internal List<BrowserMark> Marks, Visits, Engines; // null: not asked, or it could not be read (then it is in Failed).
        internal readonly List<string> Failed = new List<string>();
    }

    // 1.13: bookmarks, history and site searches of Chrome, Edge and the browsers made like them, only when the user asks. Their
    // files are read where they are and never copied or changed. Passwords, cookies and cards are not touched: Chrome protects
    // them, and Lucy does not work around that.
    internal static class BrowserImport
    {
        internal static List<ImportSource> Sources(string local = null)
        {
            local = local ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var found = new List<ImportSource>();
            foreach (var at in new[] { new[] { "Chrome", @"Google\Chrome" }, new[] { "Edge", @"Microsoft\Edge" }, new[] { "Brave", @"BraveSoftware\Brave-Browser" }, new[] { "Vivaldi", "Vivaldi" } })
                try { found.AddRange(Profiles(at[0], Path.Combine(local, at[1], "User Data"))); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            return found;
        }

        internal static List<ImportSource> Profiles(string browser, string data)
        {
            var found = new List<ImportSource>();
            if (!Directory.Exists(data)) return found;
            IDictionary<string, object> names = null;
            string last = "";
            try
            {
                var profile = MiniJson.Obj(MiniJson.Parse(Shared(Path.Combine(data, "Local State"))) as IDictionary<string, object>, "profile");
                names = MiniJson.Obj(profile, "info_cache");
                last = MiniJson.Str(profile, "last_used") ?? "";
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            foreach (string folder in new[] { Path.Combine(data, "Default") }.Concat(Directory.GetDirectories(data, "Profile *")))
            {
                if (!File.Exists(Path.Combine(folder, "Bookmarks")) && !File.Exists(Path.Combine(folder, "History"))) continue;
                string id = Path.GetFileName(folder);
                found.Add(new ImportSource { Browser = browser, Folder = folder, Used = id == last,
                    Profile = PlanRequest.Line(MiniJson.Str(MiniJson.Obj(names, id), "name"), 40) });
            }
            if (found.Count == 1) found[0].Profile = ""; // One person: the browser's name is enough.
            return found.OrderByDescending(s => s.Used).ToList();
        }

        // The other browser may be open.
        private static string Shared(string file)
        {
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, Encoding.UTF8)) return reader.ReadToEnd();
        }

        // Takes a moment: not on the desktop thread.
        internal static ImportResult Read(ImportSource source, bool marks, bool visits, bool engines)
        {
            var result = new ImportResult();
            if (marks) result.Marks = Try(result, "marks", () => Marks(source.Folder));
            if (visits) result.Visits = Try(result, "visits", () => Visits(Path.Combine(source.Folder, "History")));
            if (engines) result.Engines = Try(result, "engines", () => Engines(Path.Combine(source.Folder, "Web Data")));
            return result;
        }

        private static List<BrowserMark> Try(ImportResult result, string what, Func<List<BrowserMark>> read)
        {
            try { var list = read(); if (list != null) return list; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is DllNotFoundException || e is EntryPointNotFoundException) { }
            result.Failed.Add(what);
            return null;
        }

        // Chrome keeps the bookmarks of the Google account in a second file.
        private static List<BrowserMark> Marks(string folder)
        {
            List<BrowserMark> all = null;
            foreach (string name in new[] { "Bookmarks", "AccountBookmarks" })
            {
                string file = Path.Combine(folder, name);
                if (!File.Exists(file)) continue;
                // Synchronization data can be larger than the bookmarks.
                var some = BrowserStore.Read(Regex.Replace(Shared(file), "\"sync_metadata\"\\s*:\\s*\"[^\"]*\"", "\"sync_metadata\":\"\""));
                if (some != null) all = (all ?? new List<BrowserMark>()).Concat(some).ToList();
            }
            return all ?? (File.Exists(Path.Combine(folder, "Bookmarks")) ? null : new List<BrowserMark>());
        }

        private static List<BrowserMark> Visits(string file)
        {
            if (!File.Exists(file)) return new List<BrowserMark>();
            var rows = Sqlite.Query(file, "SELECT url, title, visit_count, typed_count FROM urls WHERE hidden = 0 AND url LIKE 'http%' ORDER BY last_visit_time DESC LIMIT 30000", 4);
            return rows == null ? null : Pages(rows);
        }

        // One entry for each page, without what follows "?": the most visited and the most recent.
        internal static List<BrowserMark> Pages(List<string[]> rows)
        {
            var pages = new Dictionary<string, BrowserMark>(StringComparer.Ordinal);
            var order = new List<BrowserMark>();
            foreach (var row in rows)
            {
                string url = BrowserStore.Page(row[0]);
                if (url == null || Passing.IsMatch(url)) continue;
                int visits, typed;
                Int32.TryParse(row[2], out visits);
                Int32.TryParse(row[3], out typed);
                BrowserMark page;
                if (!pages.TryGetValue(url, out page))
                {
                    pages[url] = page = new BrowserMark { Name = BrowserStore.Label(url == row[0] ? row[1] : "", url), Url = url };
                    order.Add(page);
                }
                // An address typed by hand says more than a link.
                page.Visits = (int)Math.Min(1000000L, page.Visits + (long)Math.Max(1, visits) + 3L * Math.Max(0, typed));
            }
            int half = BrowserStore.MaxRecent / 2;
            var keep = new HashSet<BrowserMark>(order.OrderByDescending(p => p.Visits).Take(half));
            foreach (var page in order) { if (keep.Count >= BrowserStore.MaxRecent) break; keep.Add(page); }
            return order.Where(keep.Contains).ToList();
        }

        // Sign-in and redirect pages lead nowhere the second time.
        private static readonly Regex Passing = new Regex(@"^https?://(?:accounts\.google\.com|login\.microsoftonline\.com|login\.live\.com|consent\.[^/]+)/|^https?://(?:www\.)?google\.[a-z.]+/(?:search|url)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static List<BrowserMark> Engines(string file)
        {
            if (!File.Exists(file)) return new List<BrowserMark>();
            // Only the table of the search engines: this file holds cards and addresses too.
            var rows = Sqlite.Query(file, "SELECT short_name, keyword, url FROM keywords WHERE url LIKE 'http%{searchTerms}%' LIMIT 2000", 3);
            return rows == null ? null : Searches(rows);
        }

        internal static List<BrowserMark> Searches(List<string[]> rows)
        {
            var list = new List<BrowserMark>();
            foreach (var row in rows)
            {
                string url = row[2].Replace("{inputEncoding}", "UTF-8").Replace("{outputEncoding}", "UTF-8").Replace("{language}", Lang.T("it", "en"));
                if (BrowserStore.Search(url, "x") == null || list.Count >= BrowserStore.MaxEngines) continue;
                list.Add(new BrowserMark { Name = BrowserStore.Label(row[0], url), Url = url, Key = PlanRequest.Line(row[1], 40).ToLowerInvariant() });
            }
            return list;
        }
    }

    // Reads a database of another program with the SQLite that Windows 10 and 11 have inside.
    internal static class Sqlite
    {
        private const string Dll = "winsqlite3.dll";
        private const int ReadOnly = 1, IsUri = 0x40, Row = 100, Done = 101;
        [DllImport(Dll)] private static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(Dll)] private static extern int sqlite3_close(IntPtr db);
        [DllImport(Dll)] private static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int bytes, out IntPtr query, IntPtr tail);
        [DllImport(Dll)] private static extern int sqlite3_step(IntPtr query);
        [DllImport(Dll)] private static extern int sqlite3_finalize(IntPtr query);
        [DllImport(Dll)] private static extern IntPtr sqlite3_column_text(IntPtr query, int column);
        [DllImport(Dll)] private static extern int sqlite3_column_bytes(IntPtr query, int column);

        internal static string Address(string file)
        {
            // "immutable": the locks of a running browser are ignored and nothing is ever written, not even beside the file.
            return "file:///" + String.Join("/", Path.GetFullPath(file).Split('\\', '/').Select((p, i) => i == 0 ? p : Uri.EscapeDataString(p)).ToArray()) + "?mode=ro&immutable=1";
        }

        // null when it can't be read. The browser may be writing meanwhile: a page caught halfway is read again.
        internal static List<string[]> Query(string file, string sql, int columns)
        {
            for (int attempt = 0; attempt < 4; attempt++)
            {
                if (attempt > 0) Thread.Sleep(250);
                var rows = Once(file, sql, columns);
                if (rows != null) return rows;
            }
            return null;
        }

        private static List<string[]> Once(string file, string sql, int columns)
        {
            IntPtr db = IntPtr.Zero, query = IntPtr.Zero;
            try
            {
                if (sqlite3_open_v2(Text(Address(file)), out db, ReadOnly | IsUri, IntPtr.Zero) != 0) return null;
                if (sqlite3_prepare_v2(db, Text(sql), -1, out query, IntPtr.Zero) != 0) return null;
                var rows = new List<string[]>();
                int step;
                while ((step = sqlite3_step(query)) == Row)
                {
                    var row = new string[columns];
                    for (int i = 0; i < columns; i++)
                    {
                        IntPtr text = sqlite3_column_text(query, i);
                        var bytes = new byte[text == IntPtr.Zero ? 0 : sqlite3_column_bytes(query, i)];
                        if (bytes.Length > 0) Marshal.Copy(text, bytes, 0, bytes.Length);
                        row[i] = Encoding.UTF8.GetString(bytes);
                    }
                    rows.Add(row);
                }
                return step == Done ? rows : null;
            }
            finally
            {
                if (query != IntPtr.Zero) sqlite3_finalize(query);
                if (db != IntPtr.Zero) sqlite3_close(db);
            }
        }

        private static byte[] Text(string value) { return Encoding.UTF8.GetBytes(value + "\0"); }
    }

    // "apri LinkedIn": the address among the user's own bookmarks and visited sites. No model, no network, also with the browser closed.
    internal static class BrowserSites
    {
        internal static string Find(string name)
        {
            var open = BrowserStore.Open;
            if (open == null)
            {
                var saved = MiniStore.Load("browser", "last");
                if (saved == null) return null;
                open = new BrowserStore(saved.Data);
            }
            return Find(open, name);
        }

        internal static string Find(BrowserStore store, string name)
        {
            string wanted = Intent.Normalize(name);
            if (wanted.Length < 2) return null;
            var mark = store.Marks.FirstOrDefault(m => Intent.Normalize(m.Name) == wanted);
            if (mark != null) return mark.Url;
            // The site's own name, not a word somewhere in it: the most visited of its addresses.
            string joined = wanted.Replace(" ", "");
            var site = store.Marks.Concat(store.Recent).Where(m => SiteName(m.Url) == joined)
                .GroupBy(m => new Uri(m.Url).GetLeftPart(UriPartial.Authority))
                .OrderByDescending(g => g.Key.StartsWith("https:", StringComparison.Ordinal)).ThenByDescending(g => g.Sum(m => (long)Math.Max(1, m.Visits))).FirstOrDefault();
            return site == null ? null : site.Key + "/";
        }

        private static readonly HashSet<string> Second = new HashSet<string>(StringComparer.Ordinal) { "co", "com", "org", "net", "gov", "edu", "ac" };

        // "https://it.linkedin.com/feed" -> "linkedin"; "https://www.bbc.co.uk/" -> "bbc".
        internal static string SiteName(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url ?? "", UriKind.Absolute, out uri) || uri.HostNameType != UriHostNameType.Dns) return "";
            var parts = uri.Host.ToLowerInvariant().Split('.');
            int at = parts.Length - 2;
            if (at < 0) return "";
            if (at > 0 && parts[parts.Length - 1].Length == 2 && Second.Contains(parts[at])) at--;
            return parts[at].Replace("-", "");
        }
    }
}
