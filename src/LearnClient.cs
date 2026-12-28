using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace LucyAI
{
    internal sealed class LearnHit
    {
        internal readonly string Title, Url;
        internal LearnHit(string title, string url) { Title = title; Url = url; }
    }

    internal sealed class LearnClient
    {
        internal const string Tool = "microsoft_docs_search";
        private readonly McpSession session;
        internal LearnClient(IMcpTransport transport) { session = new McpSession(transport, Tool, Compatible); }
        internal void Discover(CancellationToken token) { session.Discover(token); }

        internal static bool Compatible(Map tool)
        {
            var schema = MiniJson.Obj(tool, "inputSchema");
            var properties = MiniJson.Obj(schema, "properties");
            var hints = MiniJson.Obj(tool, "annotations");
            if (MiniJson.Str(tool, "name") != Tool || MiniJson.Str(schema, "type") != "object" ||
                properties == null || properties.Count != 1 || MiniJson.Str(MiniJson.Obj(properties, "query"), "type") != "string" ||
                hints == null || !hints.TryGetValue("readOnlyHint", out var read) || !true.Equals(read) ||
                (hints.TryGetValue("destructiveHint", out var destructive) && !false.Equals(destructive))) return false;
            if (schema.TryGetValue("required", out var required) &&
                (!(required is List<object> keys) || keys.Count > 1 || keys.Any(x => !Object.Equals(x, "query")))) return false;
            return !schema.Keys.Any(k => k == "oneOf" || k == "anyOf" || k == "allOf" || k == "$ref");
        }

        internal List<LearnHit> Search(string query, CancellationToken token)
        {
            if (!LearnRoute.Safe(query)) throw new InvalidDataException();
            var result = session.Call(MiniJson.Map("query", query), token);
            var data = MiniJson.Obj(result, "structuredContent");
            if (data == null || !data.TryGetValue("results", out var rows) || !(rows is List<object> items) || items.Count > 50)
                throw new InvalidDataException();
            var hits = new List<LearnHit>();
            foreach (var item in items)
            {
                string title = MiniJson.Str(item as Map, "title"), url = MiniJson.Str(item as Map, "contentUrl");
                if (!AllowedUrl(url) || String.IsNullOrWhiteSpace(title) || title.Length > 300 ||
                    title.Any(c => Char.IsControl(c) || Char.GetUnicodeCategory(c) == UnicodeCategory.Format) ||
                    hits.Any(h => h.Url == url)) continue;
                hits.Add(new LearnHit(title.Length > 110 ? title.Substring(0, 109) + "…" : title, url));
                if (hits.Count == 3) break;
            }
            if (items.Count > 0 && hits.Count == 0) throw new InvalidDataException();
            return hits;
        }

        internal static bool AllowedUrl(string url)
        {
            return !String.IsNullOrEmpty(url) && url.Length <= 1024 && !url.Any(c => c <= 32 || c == '"' || Char.GetUnicodeCategory(c) == UnicodeCategory.Format || c == '\\') &&
                Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https" &&
                u.Host == "learn.microsoft.com" && u.IsDefaultPort && u.UserInfo.Length == 0;
        }
    }

    internal static class LearnRoute
    {
        internal const string It = "Cerca su Microsoft Learn tabelle pivot Excel";
        internal const string En = "Search Microsoft Learn for Excel pivot tables";
        private static readonly Regex Prefix = new Regex(
            @"^(?:(?:ehi |hey )?lucy[, ]+)?(?:(?:cerca|trova|search|find)\s+(?:(?:su|in|on)\s+)?microsoft\s+learn\b|microsoft\s+learn\b)\s*[:,-]?\s*(?:for\s+)?(.*)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
        // null means another handler owns the command. An empty query asks for clarification.
        internal static string Query(string text)
        {
            var match = Prefix.Match((text ?? "").Trim());
            return match.Success ? match.Groups[1].Value.Trim() : null;
        }
        internal static bool Safe(string query)
        {
            return !String.IsNullOrWhiteSpace(query) && query.Length <= 160 &&
                !query.Any(c => Char.IsControl(c) || Char.GetUnicodeCategory(c) == UnicodeCategory.Format) &&
                !Regex.IsMatch(query, @"[@:;/\\=]|\b(bearer|token|secret|segreto|apikey|api key)\b|\d{7}", RegexOptions.IgnoreCase) &&
                DecisionRouter.MaySample(query);
        }
        internal static string Policy(string query, bool enabled, Mode mode, bool sensitive)
        {
            if (!enabled) return "disabled";
            if (sensitive || !Safe(query)) return "refuse";
            return mode == Mode.Act ? "search" : "preview";
        }
    }
}
