using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace LucyAI
{
    // 1.8: the MCP servers the user added, their tools and what each tool may do. Commands, addresses and
    // secrets come only from the user. Names, descriptions and schemas come from the servers: untrusted data.
    internal sealed class McpTool
    {
        internal const int MaxSchema = 32768, MaxDescription = 600;
        private static readonly Regex Valid = new Regex(@"^[A-Za-z0-9_.\-/]{1,128}\z");
        internal string Name, Title, Description, Hash;
        internal Map Schema;
        internal bool ReadOnly;

        // null when the definition cannot be used.
        internal static McpTool Read(Map map)
        {
            string name = MiniJson.Str(map, "name");
            var schema = MiniJson.Obj(map, "inputSchema");
            if (name == null || !Valid.IsMatch(name) || schema == null || MiniJson.Str(schema, "type") != "object") return null;
            string text = Canonical(schema);
            if (text.Length > MaxSchema) return null;
            var hints = MiniJson.Obj(map, "annotations");
            string description = MiniJson.Str(map, "description") ?? "";
            var tool = new McpTool {
                Name = name, Title = Clean(MiniJson.Str(map, "title") ?? MiniJson.Str(hints, "title"), 80), Description = Clean(description, MaxDescription), Schema = schema,
                ReadOnly = Is(hints, "readOnlyHint", true) && !Is(hints, "destructiveHint", true)
            };
            using (var sha = SHA256.Create())
                tool.Hash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(name + "\n" + description + "\n" + tool.ReadOnly + "\n" + text)))
                    .Replace("-", "").ToLowerInvariant();
            return tool;
        }

        internal Map ToMap()
        {
            return MiniJson.Map("name", Name, "title", Title, "description", Description, "inputSchema", Schema, "readOnly", ReadOnly, "hash", Hash);
        }

        // From Lucy's own encrypted file: the hash is the one of the definition the user saw.
        internal static McpTool Stored(Map map)
        {
            string hash = MiniJson.Str(map, "hash");
            var tool = Read(map);
            if (tool == null || hash == null || hash.Length != 64) return null;
            tool.Hash = hash;
            tool.ReadOnly = Is(map, "readOnly", true);
            return tool;
        }

        internal static bool Is(Map map, string key, bool value)
        {
            object found;
            return map != null && map.TryGetValue(key, out found) && found is bool && (bool)found == value;
        }

        // One line without control or invisible formatting characters.
        internal static string Clean(string text, int limit)
        {
            var plain = new StringBuilder();
            foreach (char c in text ?? "")
            {
                if (Char.GetUnicodeCategory(c) == UnicodeCategory.Format) continue;
                plain.Append(Char.IsControl(c) || Char.IsWhiteSpace(c) ? ' ' : c);
            }
            string line = Regex.Replace(plain.ToString(), " {2,}", " ").Trim();
            return line.Length > limit ? line.Substring(0, limit - 1).TrimEnd() + "…" : line;
        }

        // The same JSON whatever the order in which a server lists its keys.
        internal static string Canonical(object value)
        {
            var map = value as Map;
            if (map != null) return "{" + String.Join(",", map.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => MiniJson.Quote(p.Key) + ":" + Canonical(p.Value))) + "}";
            var list = value as List<object>;
            return list != null ? "[" + String.Join(",", list.Select(Canonical)) + "]" : MiniJson.Write(value);
        }
    }

    internal sealed class McpServer
    {
        // What a tool may do: never; after a yes with its data shown; without asking (read-only tools only).
        internal const string Off = "off", Ask = "ask", Allow = "allow";
        internal string Name, Command, Url;
        internal List<string> Args = new List<string>();
        internal Dictionary<string, string> Env = new Dictionary<string, string>(), Headers = new Dictionary<string, string>();
        internal bool Enabled;
        internal List<McpTool> Tools = new List<McpTool>();
        private readonly Dictionary<string, string> rules = new Dictionary<string, string>(StringComparer.Ordinal); // tool -> rule:hash

        internal bool Local { get { return Command != null; } }

        internal string Rule(McpTool tool)
        {
            string saved;
            if (!rules.TryGetValue(tool.Name, out saved)) return Ask;
            if (saved == Off) return Off;
            // Permission without questions belongs to the exact definition the user saw.
            return tool.ReadOnly && saved == Allow + ":" + tool.Hash ? Allow : Ask;
        }

        internal bool SetRule(McpTool tool, string rule)
        {
            if (rule == Allow && !tool.ReadOnly) return false;
            if (rule == Ask) rules.Remove(tool.Name);
            else rules[tool.Name] = rule == Allow ? Allow + ":" + tool.Hash : Off;
            return true;
        }

        internal IEnumerable<McpTool> Usable { get { return Tools.Where(t => Rule(t) != Off); } }

        // What the user reads before agreeing. Values that may be secret are hidden.
        internal string Describe()
        {
            string text = Local ? String.Join(" ", new[] { Command }.Concat(Args).Select(a => a.IndexOf(' ') >= 0 ? "\"" + a + "\"" : a)) : Url;
            var hidden = (Local ? Env : Headers).Keys.ToArray();
            return text + (hidden.Length == 0 ? "" : "\n" + (Local ? Lang.T("Variabili: ", "Variables: ") : Lang.T("Intestazioni: ", "Headers: ")) + String.Join(", ", hidden));
        }

        internal Map ToMap()
        {
            var map = MiniJson.Map("name", Name, "enabled", Enabled, "tools", Tools.Select(t => (object)t.ToMap()).ToList(), "rules", Strings(rules));
            if (Local) { map["command"] = Command; map["args"] = Args; map["env"] = Strings(Env); }
            else { map["url"] = Url; map["headers"] = Strings(Headers); }
            return map;
        }

        private static Map Strings(Dictionary<string, string> values) { return values.ToDictionary(p => p.Key, p => (object)p.Value); }

        internal static McpServer FromMap(Map map)
        {
            string error;
            var server = McpConfig.Server(MiniJson.Str(map, "name"), map, out error);
            if (server == null) return null;
            server.Enabled = McpTool.Is(map, "enabled", true);
            foreach (var item in PlanRequest.List(map, "tools"))
            {
                var tool = McpTool.Stored(item as Map);
                if (tool != null && server.Tools.Count < McpClient.MaxTools) server.Tools.Add(tool);
            }
            var saved = MiniJson.Obj(map, "rules");
            if (saved != null) foreach (var pair in saved) if (pair.Value is string) server.rules[pair.Key] = (string)pair.Value;
            return server;
        }
    }

    // Reads what people paste: the usual {"mcpServers": {...}} JSON, an address or a command line.
    internal static class McpConfig
    {
        internal const int MaxServers = 20, MaxText = 65536;
        private static readonly Regex Variable = new Regex(@"^[A-Za-z_][A-Za-z0-9_]{0,127}\z"), Token = new Regex(@"^[A-Za-z0-9!#$%&'*+.^_`|~\-]{1,64}\z"),
            Placeholder = new Regex(@"\$\{[^}]*\}|<[A-Za-z][A-Za-z0-9 _\-]*>|\b(?-i:YOUR)[_\- ]", RegexOptions.IgnoreCase);
        private static readonly HashSet<string> Reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "Accept", "Connection", "Content-Length", "Content-Type", "Cookie", "Date", "Expect", "Host", "If-Modified-Since", "Origin", "Proxy-Authorization",
            "Proxy-Connection", "Range", "Referer", "Transfer-Encoding", "Upgrade", "User-Agent", "Last-Event-ID"
        };

        internal static List<McpServer> Parse(string text, out string error)
        {
            error = null;
            text = (text ?? "").Trim().TrimStart('\uFEFF');
            if (text.Length == 0) { error = Lang.T("Incolla un indirizzo, un comando o la configurazione del server.", "Paste an address, a command or the server’s configuration."); return null; }
            if (text.Length > MaxText) { error = Lang.T("La configurazione è troppo lunga.", "The configuration is too long."); return null; }
            if (text[0] != '{' && text[0] != '"') return Simple(text, out error);
            if (text[0] == '"') text = "{" + text.TrimEnd(',') + "}"; // One entry copied from the middle of a file.
            var root = MiniJson.Parse(text) as Map;
            if (root == null) { error = Lang.T("Il testo JSON non è valido. Copialo per intero, comprese le parentesi.", "The JSON is not valid. Copy all of it, including the braces."); return null; }
            var servers = MiniJson.Obj(root, "mcpServers") ?? MiniJson.Obj(root, "servers") ?? MiniJson.Obj(MiniJson.Obj(root, "mcp"), "servers") ?? root;
            if (servers.ContainsKey("command") || servers.ContainsKey("url")) servers = MiniJson.Map(MiniJson.Str(servers, "name") ?? "server", servers);
            var list = new List<McpServer>();
            foreach (var pair in servers)
            {
                var server = Server(pair.Key, pair.Value as Map, out error);
                if (server == null) { error = Clean(pair.Key) + ": " + error; return null; }
                if (list.Any(s => Same(s.Name, server.Name))) { error = Lang.T("Ci sono due server con lo stesso nome.", "Two servers have the same name."); return null; }
                list.Add(server);
            }
            if (list.Count == 0 || list.Count > MaxServers) { error = Lang.T("Non trovo server in questo testo.", "I can’t find servers in this text."); return null; }
            return list;
        }

        internal static bool Same(string a, string b) { return Intent.Normalize(a) == Intent.Normalize(b); }

        private static string Clean(string name) { return McpTool.Clean(name, 40); }

        private static List<McpServer> Simple(string text, out string error)
        {
            Map map;
            string name;
            if (Regex.IsMatch(text, @"^[a-z][a-z0-9+.\-]*://", RegexOptions.IgnoreCase))
            {
                Uri uri;
                if (!Uri.TryCreate(text, UriKind.Absolute, out uri)) { error = Lang.T("L’indirizzo non è valido.", "The address is not valid."); return null; }
                var labels = uri.Host.Split('.').Where(l => l != "mcp" && l != "api" && l != "www").ToArray();
                name = labels.Length == 0 ? uri.Host : labels[0];
                map = MiniJson.Map("url", text);
            }
            else
            {
                if (text.IndexOfAny(new[] { '\r', '\n' }) >= 0) { error = Lang.T("Incolla un solo comando, su una riga.", "Paste a single command, on one line."); return null; }
                var words = Split(text);
                if (words == null) { error = Lang.T("Nel comando manca una virgoletta di chiusura.", "The command has an unclosed quote."); return null; }
                // The package says more than the program that runs it.
                string label = words.Skip(1).FirstOrDefault(w => !w.StartsWith("-", StringComparison.Ordinal)) ?? words[0];
                label = Regex.Replace(label.Replace('\\', '/').TrimEnd('/'), @"(?<=.)@[^/@]*$", "").Split('/').Last();
                label = Regex.Replace(label, @"\.(exe|cmd|bat|js|py)$", "", RegexOptions.IgnoreCase);
                name = Regex.Replace(label, @"^(mcp-server-|server-|mcp-)|(-mcp-server|-server|-mcp)$", "");
                map = MiniJson.Map("command", words[0], "args", words.Skip(1).Cast<object>().ToList());
            }
            var server = Server(name, map, out error);
            return server == null ? null : new List<McpServer> { server };
        }

        // Spaces separate, double quotes group: no variables, pipes or other shell features.
        internal static List<string> Split(string text)
        {
            var words = new List<string>();
            var word = new StringBuilder();
            bool quoted = false, open = false;
            foreach (char c in text)
            {
                if (c == '"') { quoted = !quoted; open = true; continue; }
                if (!quoted && Char.IsWhiteSpace(c)) { if (open) words.Add(word.ToString()); word.Clear(); open = false; continue; }
                word.Append(c);
                open = true;
            }
            if (quoted) return null;
            if (open) words.Add(word.ToString());
            return words;
        }

        internal static McpServer Server(string name, Map map, out string error)
        {
            error = Lang.T("servono «command» oppure «url».", "“command” or “url” is needed.");
            if (map == null) return null;
            var server = new McpServer { Name = Clean(name), Command = MiniJson.Str(map, "command"), Url = MiniJson.Str(map, "url") ?? MiniJson.Str(map, "serverUrl") };
            if (Intent.Normalize(server.Name).Length < 2) { error = Lang.T("il nome non va bene.", "the name won’t work."); return null; }
            if ((server.Command == null) == (server.Url == null)) return null;
            if (MiniJson.Str(map, "type") == "sse" || MiniJson.Str(map, "transport") == "sse")
            { error = Lang.T("usa il vecchio collegamento SSE, che Lucy non supporta. Cerca l’indirizzo «Streamable HTTP».", "it uses the old SSE transport, which Lucy doesn’t support. Look for a “Streamable HTTP” address."); return null; }
            error = Lang.T("un valore non è valido.", "a value is not valid.");
            if (server.Local)
            {
                server.Command = server.Command.Trim();
                if (!Text(server.Command, 512) || server.Command.IndexOf('"') >= 0) return null;
                object raw;
                if (map.TryGetValue("args", out raw) && raw != null)
                {
                    var items = raw as System.Collections.IEnumerable;
                    if (items == null || raw is string) return null;
                    foreach (object item in items)
                    {
                        if (!(item is string) || ((string)item).Length > 4096 || ((string)item).Any(Char.IsControl) || server.Args.Count >= 64) return null;
                        server.Args.Add((string)item);
                    }
                }
                if (!Pairs(map, "env", server.Env, Variable)) return null;
            }
            else
            {
                server.Url = server.Url.Trim();
                if (!Address(server.Url)) { error = Lang.T("serve un indirizzo https (http solo per questo PC).", "an https address is needed (http only for this PC)."); return null; }
                if (!Pairs(map, "headers", server.Headers, Token) || server.Headers.Keys.Any(h => Reserved.Contains(h) || h.StartsWith("Mcp-", StringComparison.OrdinalIgnoreCase)))
                    return null;
            }
            foreach (string value in server.Args.Concat(server.Env.Values).Concat(server.Headers.Values).Concat(new[] { server.Url ?? "" }))
                if (Placeholder.IsMatch(value))
                { error = Lang.T("sostituisci i segnaposto (per esempio la chiave) con i tuoi valori.", "replace the placeholders (such as the key) with your own values."); return null; }
            error = null;
            return server;
        }

        internal static bool Address(string url)
        {
            Uri uri;
            return url != null && url.Length <= 2048 && !url.Any(c => c <= ' ' || c > '~' || c == '\\') && Uri.TryCreate(url, UriKind.Absolute, out uri) &&
                uri.UserInfo.Length == 0 && uri.Fragment.Length == 0 && (uri.Scheme == "https" || (uri.Scheme == "http" && uri.IsLoopback));
        }

        private static bool Text(string value, int limit) { return !String.IsNullOrWhiteSpace(value) && value.Length <= limit && !value.Any(Char.IsControl); }

        private static bool Pairs(Map map, string key, Dictionary<string, string> into, Regex names)
        {
            object raw;
            if (!map.TryGetValue(key, out raw) || raw == null) return true;
            var pairs = raw as Map;
            if (pairs == null || pairs.Count > 32) return false;
            foreach (var pair in pairs)
            {
                string value = pair.Value as string ?? (pair.Value is bool || pair.Value is double ? MiniJson.Write(pair.Value) : null);
                if (value == null || value.Length > 8192 || value.Any(c => Char.IsControl(c) || (names == Token && c > '~')) || !names.IsMatch(pair.Key)) return false;
                into[pair.Key] = value;
            }
            return true;
        }
    }

    // %APPDATA%\LucyAI\mcp-servers.dat, encrypted for the current Windows user: it may hold keys.
    internal static class McpStore
    {
        private const int MaxBytes = 4 * 1024 * 1024;
        internal static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"LucyAI\mcp-servers.dat");
        internal static IProtector Protector { get { return new Dpapi("LucyAI.mcp.v1"); } }

        // Never null. readable is false when a file exists but could not be read: it must not be overwritten silently.
        internal static List<McpServer> Load(string path, IProtector protector, out bool readable)
        {
            var list = new List<McpServer>();
            readable = true;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) return list;
                readable = false;
                if (info.Length == 0 || info.Length > MaxBytes) return list;
                byte[] plain = protector.Unprotect(File.ReadAllBytes(path));
                var root = plain == null ? null : MiniJson.Parse(new UTF8Encoding(false).GetString(plain)) as Map;
                if (root == null) return list;
                foreach (var item in PlanRequest.List(root, "servers"))
                {
                    var server = McpServer.FromMap(item as Map);
                    if (server != null && list.Count < McpConfig.MaxServers && !list.Any(s => McpConfig.Same(s.Name, server.Name))) list.Add(server);
                }
                readable = true;
            }
            catch (Exception) { }
            return list;
        }

        internal static bool Save(IEnumerable<McpServer> servers, string path, IProtector protector)
        {
            try
            {
                var root = MiniJson.Map("servers", servers.Select(s => (object)s.ToMap()).ToList());
                byte[] data = protector.Protect(new UTF8Encoding(false).GetBytes(MiniJson.Write(root)));
                if (data == null || data.Length > MaxBytes) return false;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string temp = path + ".tmp";
                File.WriteAllBytes(temp, data);
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
                return true;
            }
            catch (Exception) { return false; }
        }
    }
}
