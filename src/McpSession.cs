using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace LucyAI
{
    // One session per explicit command. Server instructions and descriptions are never prompts.
    internal interface IMcpTransport
    {
        string Exchange(string json, bool notification, CancellationToken token);
    }

    internal sealed class LearnHttp : IMcpTransport
    {
        private const string Endpoint = "https://learn.microsoft.com/api/mcp";
        private const int Limit = 524288;
        private string session;
        internal static string Read(Stream stream, bool sse, CancellationToken token)
        {
            var bytes = new byte[8192];
            using (var buffer = new MemoryStream())
            {
                int n, start = 0;
                while ((n = stream.Read(bytes, 0, bytes.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    if (buffer.Length + n > Limit) throw new InvalidDataException();
                    buffer.Write(bytes, 0, n);
                    if (!sse) continue;
                    // Accept one response event; ignore keepalive comments, never follow instructions.
                    byte[] data = buffer.GetBuffer();
                    for (int i = (int)buffer.Length - n; i < buffer.Length; i++)
                    {
                        if (data[i] != 10 || i < 1 || !(data[i - 1] == 10 ||
                            (i >= 2 && data[i - 1] == 13 && data[i - 2] == 10))) continue;
                        string answer = Data(new UTF8Encoding(false, true).GetString(data, start, i + 1 - start));
                        if (answer.Length > 0) return answer;
                        start = i + 1;
                    }
                }
                string body = new UTF8Encoding(false, true).GetString(buffer.ToArray());
                return sse ? Data(body) : body;
            }
        }

        private static string Data(string body)
        {
            return String.Join("\n", body.Split('\n').Where(x => x.StartsWith("data:", StringComparison.Ordinal))
                .Select(x => x.Substring(5).Trim()));
        }

        public string Exchange(string json, bool notification, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var request = WebRequest.CreateHttp(Endpoint);
            request.Method = "POST";
            request.AllowAutoRedirect = false;
            request.Timeout = request.ReadWriteTimeout = 12000;
            request.Accept = "application/json, text/event-stream";
            request.ContentType = "application/json";
            request.UserAgent = "LucyAI/1.12.0";
            request.Headers["MCP-Protocol-Version"] = McpSession.Protocol;
            if (session != null) request.Headers["Mcp-Session-Id"] = session;
            byte[] data = Encoding.UTF8.GetBytes(json);
            request.ContentLength = data.Length;
            using (token.Register(request.Abort))
            {
                using (var stream = request.GetRequestStream()) stream.Write(data, 0, data.Length);
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    if (notification && response.StatusCode == HttpStatusCode.Accepted) return "";
                    if (response.StatusCode != HttpStatusCode.OK) throw new InvalidDataException();
                    string id = response.Headers["Mcp-Session-Id"];
                    if (id != null)
                    {
                        if (id.Length == 0 || id.Length > 2048 || id.Any(c => c < 33 || c > 126) ||
                            (session != null && id != session)) throw new InvalidDataException();
                        session = id;
                    }
                    if (notification) return "";
                    string type = response.ContentType.Split(';')[0].Trim().ToLowerInvariant();
                    if (type != "application/json" && type != "text/event-stream") throw new InvalidDataException();
                    using (var stream = response.GetResponseStream()) return Read(stream, type == "text/event-stream", token);
                }
            }
        }
    }

    // Each adapter pins one local tool name and validates its schema before invocation.
    internal sealed class McpSession
    {
        internal const string Protocol = "2025-06-18";
        private readonly IMcpTransport transport;
        private readonly string name;
        private readonly Func<Map, bool> compatible;
        private int sequence;

        internal McpSession(IMcpTransport transport, string name, Func<Map, bool> compatible)
        {
            this.transport = transport;
            this.name = name;
            this.compatible = compatible;
        }

        private Map Request(string method, Map args, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            int id = ++sequence;
            var payload = MiniJson.Map("jsonrpc", "2.0", "id", id, "method", method, "params", args);
            var reply = MiniJson.Parse(transport.Exchange(MiniJson.Write(payload), false, token)) as Map;
            token.ThrowIfCancellationRequested();
            if (MiniJson.Str(reply, "jsonrpc") != "2.0" || !reply.TryGetValue("id", out var value) ||
                !(value is double number) || number != id || reply.ContainsKey("error") || reply.ContainsKey("method"))
                throw new InvalidDataException();
            return MiniJson.Obj(reply, "result") ?? throw new InvalidDataException();
        }

        internal void Discover(CancellationToken token)
        {
            var hello = Request("initialize", MiniJson.Map("protocolVersion", Protocol, "capabilities", MiniJson.Map(),
                "clientInfo", MiniJson.Map("name", "LucyAI", "version", "1.12.0")), token);
            if (MiniJson.Str(hello, "protocolVersion") != Protocol ||
                MiniJson.Obj(MiniJson.Obj(hello, "capabilities"), "tools") == null) throw new InvalidDataException();
            transport.Exchange(MiniJson.Write(MiniJson.Map("jsonrpc", "2.0", "method", "notifications/initialized")), true, token);
            string cursor = null;
            bool found = false;
            for (int page = 0; page < 4; page++)
            {
                var result = Request("tools/list", cursor == null ? MiniJson.Map() : MiniJson.Map("cursor", cursor), token);
                if (!result.TryGetValue("tools", out var list) || !(list is List<object> tools) || tools.Count > 128)
                    throw new InvalidDataException();
                foreach (var item in tools)
                {
                    if (!(item is Map tool) || MiniJson.Str(tool, "name") != name) continue;
                    if (found || !compatible(tool)) throw new InvalidDataException();
                    found = true;
                }
                if (!result.TryGetValue("nextCursor", out var next) || next == null)
                {
                    if (!found) throw new InvalidDataException();
                    return;
                }
                cursor = next as string;
                if (String.IsNullOrEmpty(cursor) || cursor.Length > 512) throw new InvalidDataException();
            }
            throw new InvalidDataException();
        }

        internal Map Call(Map arguments, CancellationToken token)
        {
            Discover(token);
            var result = Request("tools/call", MiniJson.Map("name", name, "arguments", arguments), token);
            if (result.TryGetValue("isError", out var error) && !false.Equals(error)) throw new InvalidDataException();
            return result;
        }
    }
}
