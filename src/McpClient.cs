using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace LucyAI
{
    // Kind is one of the fixed words explained by McpSay; Detail is untrusted text, shown but never followed.
    internal sealed class McpException : Exception
    {
        internal readonly string Kind, Detail;
        internal McpException(string kind, string detail = null) : base(kind) { Kind = kind; Detail = McpTool.Clean(detail, 300); }
    }

    internal sealed class McpMessage
    {
        internal string Method, Version, Name;
        internal Map Params;
        internal int Id; // 0 for a notification.
        internal Dictionary<string, string> Headers = new Dictionary<string, string>();
        internal string Json
        {
            get
            {
                var map = MiniJson.Map("jsonrpc", "2.0", "method", Method);
                if (Id != 0) map["id"] = Id;
                if (Params != null) map["params"] = Params;
                return MiniJson.Write(map);
            }
        }
    }

    // One connection: HTTP or a program on this PC. Send returns the JSON-RPC reply, or null for a notification.
    internal interface IMcpLink : IDisposable
    {
        bool Http { get; }
        bool Alive { get; }
        Map Send(McpMessage message, TimeSpan limit, CancellationToken token);
    }

    internal sealed class McpResult
    {
        internal string Text;
        internal bool Failed;
    }

    // A session with one server. Speaks the stateless revision 2026-07-28 and falls back to the older handshake.
    // Declares no capabilities: a server cannot ask Lucy for files, models or answers.
    internal sealed class McpClient : IDisposable
    {
        internal const string Modern = "2026-07-28";
        internal static readonly string[] Legacy = { "2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05" };
        internal const int MaxTools = 128, MaxResult = 65536;
        internal static TimeSpan ProbeLimit = TimeSpan.FromSeconds(12), StartLimit = TimeSpan.FromSeconds(90), CallLimit = TimeSpan.FromSeconds(60);
        private readonly Func<IMcpLink> open;
        private IMcpLink link;
        private string version;
        private int sequence;

        internal McpClient(Func<IMcpLink> open) { this.open = open; }
        internal string Version { get { return version; } }
        internal bool Ready { get { return version != null && link != null && link.Alive; } }

        internal void Connect(CancellationToken token)
        {
            if (Ready) return;
            Close();
            link = open();
            string shared = null;
            bool silent = false;
            try
            {
                var reply = Request("server/discover", null, Modern, ProbeLimit, token);
                var error = MiniJson.Obj(reply, "error");
                if (error == null)
                {
                    var offered = PlanRequest.List(MiniJson.Obj(reply, "result"), "supportedVersions");
                    if (offered.Contains(Modern)) { version = Modern; return; }
                    shared = Legacy.FirstOrDefault(offered.Contains);
                    if (offered.Count > 0 && shared == null) throw new McpException("version");
                }
                else if (Code(error) == -32022) // A server of the new kind that names what it speaks.
                {
                    var offered = PlanRequest.List(MiniJson.Obj(error, "data"), "supported");
                    shared = Legacy.FirstOrDefault(offered.Contains);
                    if (shared == null) throw new McpException("version");
                }
                else if (Code(error) == -32020 || Code(error) == -32021) throw new McpException("refused", MiniJson.Str(error, "message"));
            }
            catch (McpException e)
            {
                // Older servers may refuse, ignore or even quit at a request before their handshake.
                if (e.Kind != "timeout" && e.Kind != "exit" && e.Kind != "http" && e.Kind != "protocol") throw;
                silent = e.Kind == "timeout";
                if (!link.Alive) { link.Dispose(); link = open(); }
            }
            Handshake(shared ?? Legacy[0], silent, token);
        }

        private void Handshake(string wanted, bool silent, CancellationToken token)
        {
            var reply = Request("initialize", MiniJson.Map("protocolVersion", wanted, "capabilities", MiniJson.Map(),
                "clientInfo", Info()), null, silent || !link.Http ? StartLimit : CallLimit, token);
            var result = Result(reply);
            string agreed = MiniJson.Str(result, "protocolVersion");
            if (Array.IndexOf(Legacy, agreed) < 0) throw new McpException("version");
            version = agreed;
            link.Send(new McpMessage { Method = "notifications/initialized", Version = version }, CallLimit, token);
        }

        internal List<McpTool> List(CancellationToken token)
        {
            bool reused = Ready;
            try { return Read(token); }
            catch (McpException e)
            {
                // A session kept from before may have expired. Reading the list again changes nothing.
                if (!reused || e.Kind == "auth") throw;
                Close();
                return Read(token);
            }
        }

        private List<McpTool> Read(CancellationToken token)
        {
            Connect(token);
            var tools = new List<McpTool>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            string cursor = null;
            for (int page = 0; page < 16; page++)
            {
                var result = Result(Request("tools/list", cursor == null ? null : MiniJson.Map("cursor", cursor), version, CallLimit, token));
                object raw;
                if (!result.TryGetValue("tools", out raw) || !(raw is List<object>)) throw new McpException("protocol");
                foreach (var item in (List<object>)raw)
                {
                    var tool = McpTool.Read(item as Map);
                    if (tool == null || (link.Http && version == Modern && Mirrored(tool.Schema) == null)) continue; // One bad definition does not hide the others.
                    if (!names.Add(tool.Name)) { tools.RemoveAll(t => t.Name == tool.Name); continue; } // Two tools, one name: neither is safe to call.
                    if (tools.Count < MaxTools) tools.Add(tool);
                }
                string next = MiniJson.Str(result, "nextCursor");
                if (String.IsNullOrEmpty(next)) return tools;
                if (next == cursor || next.Length > 4096) throw new McpException("protocol");
                cursor = next;
            }
            return tools;
        }

        // The tool must still be the one the user saw: its definition is read again before every call.
        internal McpResult Call(McpTool expected, Map arguments, CancellationToken token)
        {
            var tool = List(token).FirstOrDefault(t => t.Name == expected.Name);
            if (tool == null) throw new McpException("missing");
            if (tool.Hash != expected.Hash) throw new McpException("changed");
            var headers = link.Http && version == Modern ? Headers(tool.Schema, arguments) : null;
            var result = Result(Request("tools/call", MiniJson.Map("name", tool.Name, "arguments", arguments), version, CallLimit, token, headers));
            string kind = MiniJson.Str(result, "resultType");
            if (kind == "input_required") throw new McpException("input");
            if (kind != null && kind != "complete") throw new McpException("protocol");
            return new McpResult { Text = Words(result), Failed = McpTool.Is(result, "isError", true) };
        }

        // --- messages -------------------------------------------------------------------------------

        private static Map Info() { return MiniJson.Map("name", "LucyAI", "version", "1.10.0"); }

        private Map Request(string method, Map args, string speaks, TimeSpan limit, CancellationToken token, Dictionary<string, string> headers = null)
        {
            token.ThrowIfCancellationRequested();
            args = args == null ? new Dictionary<string, object>() : new Dictionary<string, object>(args);
            if (speaks == Modern)
                args["_meta"] = MiniJson.Map("io.modelcontextprotocol/protocolVersion", Modern, "io.modelcontextprotocol/clientInfo", Info(),
                    "io.modelcontextprotocol/clientCapabilities", MiniJson.Map());
            var message = new McpMessage { Method = method, Params = args, Id = ++sequence, Version = speaks, Name = method == "tools/call" ? MiniJson.Str(args, "name") : null };
            if (headers != null) message.Headers = headers;
            var reply = link.Send(message, limit, token);
            token.ThrowIfCancellationRequested();
            if (reply == null || MiniJson.Str(reply, "jsonrpc") != "2.0" || (!reply.ContainsKey("result") && !reply.ContainsKey("error"))) throw new McpException("protocol");
            return reply;
        }

        private static Map Result(Map reply)
        {
            var error = MiniJson.Obj(reply, "error");
            if (error != null) throw new McpException("refused", MiniJson.Str(error, "message"));
            return MiniJson.Obj(reply, "result") ?? throw new McpException("protocol");
        }

        private static int Code(Map error)
        {
            object code;
            return error.TryGetValue("code", out code) && code is double ? (int)Math.Max(Int32.MinValue, Math.Min(Int32.MaxValue, (double)code)) : 0;
        }

        // Text for the user. Pictures, sound and files are named, not opened; links stay plain text.
        internal static string Words(Map result)
        {
            var parts = new List<string>();
            foreach (var item in PlanRequest.List(result, "content"))
            {
                var part = item as Map;
                string type = MiniJson.Str(part, "type");
                if (type == "text") parts.Add(MiniJson.Str(part, "text") ?? "");
                else if (type == "resource_link") parts.Add((MiniJson.Str(part, "name") ?? "") + " " + (MiniJson.Str(part, "uri") ?? ""));
                else if (type == "resource") parts.Add(MiniJson.Str(MiniJson.Obj(part, "resource"), "text") ?? Lang.T("[file non mostrato]", "[file not shown]"));
                else if (type != null) parts.Add(Lang.T("[contenuto non mostrato: ", "[content not shown: ") + McpTool.Clean(type, 20) + "]");
            }
            object data;
            string text = Lines(String.Join("\n", parts));
            if (text.Length == 0 && result.TryGetValue("structuredContent", out data) && data != null) text = Lines(MiniJson.Write(data));
            return text;
        }

        internal static string Lines(string text)
        {
            var plain = new StringBuilder();
            foreach (char c in (text ?? "").Replace("\r\n", "\n"))
            {
                if (plain.Length >= MaxResult) break;
                if (c == '\n') plain.Append(c);
                else if (Char.GetUnicodeCategory(c) == UnicodeCategory.Format) continue;
                else plain.Append(Char.IsControl(c) ? ' ' : c);
            }
            return plain.ToString().Trim();
        }

        // --- x-mcp-header (2026-07-28, HTTP only) -----------------------------------------------------

        // Header name -> path of the parameter to copy. null when the definition breaks the rules.
        internal static Dictionary<string, string[]> Mirrored(Map schema)
        {
            var found = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            return Collect(schema, new string[0], true, found) ? found : null;
        }

        private static bool Collect(object node, string[] path, bool reachable, Dictionary<string, string[]> found)
        {
            var list = node as List<object>;
            if (list != null) return list.All(item => Collect(item, path, false, found));
            var map = node as Map;
            if (map == null) return true;
            object mark;
            if (map.TryGetValue("x-mcp-header", out mark))
            {
                string name = mark as string, type = MiniJson.Str(map, "type");
                if (!reachable || path.Length == 0 || String.IsNullOrEmpty(name) || name.Length > 64 || !name.All(c => c < 128 && (Char.IsLetterOrDigit(c) || "!#$%&'*+-.^_`|~".IndexOf(c) >= 0)) ||
                    (type != "string" && type != "integer" && type != "boolean") || found.ContainsKey(name)) return false;
                found[name] = path;
            }
            foreach (var pair in map)
            {
                var children = pair.Key == "properties" ? pair.Value as Map : null;
                if (children == null) { if (!Collect(pair.Value, path, false, found)) return false; }
                else foreach (var child in children) if (!Collect(child.Value, path.Concat(new[] { child.Key }).ToArray(), reachable, found)) return false;
            }
            return true;
        }

        internal static Dictionary<string, string> Headers(Map schema, Map arguments)
        {
            var headers = new Dictionary<string, string>();
            foreach (var pair in Mirrored(schema) ?? new Dictionary<string, string[]>())
            {
                object value = arguments;
                foreach (string step in pair.Value)
                {
                    object next = null;
                    if (value is Map) ((Map)value).TryGetValue(step, out next);
                    value = next;
                }
                if (value == null || value is Map) continue;
                headers["Mcp-Param-" + pair.Key] = Encode(value as string ?? MiniJson.Write(value));
            }
            return headers;
        }

        internal static string Encode(string value)
        {
            bool plain = value.Length > 0 && value.All(c => c >= ' ' && c <= '~') && value.Trim() == value &&
                !(value.StartsWith("=?base64?", StringComparison.Ordinal) && value.EndsWith("?=", StringComparison.Ordinal));
            return plain ? value : "=?base64?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(value)) + "?=";
        }

        private void Close()
        {
            version = null;
            var old = link;
            link = null;
            if (old != null) old.Dispose();
        }

        public void Dispose() { Close(); }
    }
}
