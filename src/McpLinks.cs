using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace LucyAI
{
    // Streamable HTTP: one POST per message, answered with JSON or a short event stream. Never follows redirects,
    // so a key goes only to the address the user typed.
    internal sealed class McpHttp : IMcpLink
    {
        internal const int Limit = 4 * 1024 * 1024;
        private readonly string url;
        private readonly Dictionary<string, string> secrets;
        private string session, spoken;

        internal McpHttp(string url, Dictionary<string, string> headers) { this.url = url; secrets = headers; }
        public bool Http { get { return true; } }
        public bool Alive { get { return true; } }

        private HttpWebRequest Prepare(string method, string version)
        {
            var request = WebRequest.CreateHttp(url);
            request.Method = method;
            request.AllowAutoRedirect = false;
            request.Accept = "application/json, text/event-stream";
            request.UserAgent = "LucyAI/1.11.0";
            foreach (var header in secrets) request.Headers[header.Key] = header.Value;
            if (version != null) request.Headers["MCP-Protocol-Version"] = version;
            if (session != null) request.Headers["Mcp-Session-Id"] = session;
            return request;
        }

        public Map Send(McpMessage message, TimeSpan limit, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var request = Prepare("POST", message.Version);
            request.ContentType = "application/json";
            request.Timeout = request.ReadWriteTimeout = (int)limit.TotalMilliseconds;
            if (message.Version == McpClient.Modern)
            {
                request.Headers["Mcp-Method"] = message.Method;
                if (message.Name != null) request.Headers["Mcp-Name"] = McpClient.Encode(message.Name);
                foreach (var header in message.Headers) request.Headers[header.Key] = header.Value;
            }
            byte[] data = Encoding.UTF8.GetBytes(message.Json);
            request.ContentLength = data.Length;
            using (var timer = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                timer.CancelAfter(limit);
                using (timer.Token.Register(request.Abort))
                    try
                    {
                        using (var stream = request.GetRequestStream()) stream.Write(data, 0, data.Length);
                        using (var response = (HttpWebResponse)request.GetResponse()) return Read(response, message, timer.Token);
                    }
                    catch (WebException e)
                    {
                        token.ThrowIfCancellationRequested();
                        if (timer.IsCancellationRequested || e.Status == WebExceptionStatus.Timeout) throw new McpException("timeout");
                        using (var response = e.Response as HttpWebResponse)
                        {
                            if (response == null) throw new McpException("network");
                            return Refused(response, message);
                        }
                    }
                    catch (IOException)
                    {
                        token.ThrowIfCancellationRequested();
                        throw new McpException(timer.IsCancellationRequested ? "timeout" : "network");
                    }
                    catch (OperationCanceledException)
                    {
                        token.ThrowIfCancellationRequested();
                        throw new McpException("timeout");
                    }
            }
        }

        private Map Read(HttpWebResponse response, McpMessage message, CancellationToken token)
        {
            int status = (int)response.StatusCode;
            if (status >= 300) return Refused(response, message);
            string id = response.Headers["Mcp-Session-Id"];
            if (id != null && message.Method == "initialize")
            {
                if (id.Length == 0 || id.Length > 2048 || id.Any(c => c < 33 || c > 126)) throw new McpException("protocol");
                session = id;
            }
            if (message.Version != null) spoken = message.Version;
            if (message.Id == 0) return null;
            string type = (response.ContentType ?? "").Split(';')[0].Trim().ToLowerInvariant();
            if (type != "application/json" && type != "text/event-stream") throw new McpException("http");
            using (var stream = response.GetResponseStream())
                return type == "application/json" ? Reply(All(stream, Limit, token), message.Id) ?? throw new McpException("protocol") : Events(stream, message.Id, token);
        }

        // Newer servers explain a refusal in JSON; anything else is only a status.
        private static Map Refused(HttpWebResponse response, McpMessage message)
        {
            int status = (int)response.StatusCode;
            if (status == 401 || status == 403) throw new McpException("auth");
            if (status >= 300 && status < 400) throw new McpException("redirect");
            Map reply = null;
            if (message.Id != 0)
                try
                {
                    using (var stream = response.GetResponseStream()) reply = MiniJson.Parse(All(stream, 65536, CancellationToken.None)) as Map;
                }
                catch (Exception) { }
            if (reply != null && MiniJson.Str(reply, "jsonrpc") == "2.0" && MiniJson.Obj(reply, "error") != null) return reply;
            throw new McpException("http", "HTTP " + status);
        }

        private static string All(Stream stream, int limit, CancellationToken token)
        {
            var chunk = new byte[8192];
            using (var buffer = new MemoryStream())
            {
                int n;
                while ((n = stream.Read(chunk, 0, chunk.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    if (buffer.Length + n > limit) throw new McpException("large");
                    buffer.Write(chunk, 0, n);
                }
                return Encoding.UTF8.GetString(buffer.ToArray());
            }
        }

        // The reply to this request, or null for anything else a server may add (progress, logs, its own requests).
        internal static Map Reply(string json, int id)
        {
            object parsed, value;
            if (!MiniJson.TryParse(json, out parsed)) throw new McpException("protocol");
            var map = parsed as Map;
            return map != null && !map.ContainsKey("method") && map.TryGetValue("id", out value) && value is double && (double)value == id ? map : null;
        }

        internal static Map Events(Stream stream, int id, CancellationToken token)
        {
            var chunk = new byte[8192];
            var line = new MemoryStream();
            var data = new StringBuilder();
            long total = 0;
            int n;
            bool returned = false;
            while ((n = stream.Read(chunk, 0, chunk.Length)) > 0)
            {
                token.ThrowIfCancellationRequested();
                if ((total += n) > Limit) throw new McpException("large");
                for (int i = 0; i < n; i++)
                {
                    if (chunk[i] == 10 && returned) { returned = false; continue; } // The second half of \r\n.
                    returned = chunk[i] == 13;
                    if (chunk[i] != 10 && chunk[i] != 13) { line.WriteByte(chunk[i]); continue; }
                    string text = Encoding.UTF8.GetString(line.ToArray());
                    line.SetLength(0);
                    if (text.StartsWith("data:", StringComparison.Ordinal)) data.Append(data.Length > 0 ? "\n" : "").Append(text.Substring(text.StartsWith("data: ", StringComparison.Ordinal) ? 6 : 5));
                    if (text.Length > 0 || data.Length == 0) continue;
                    var reply = Reply(data.ToString(), id);
                    data.Clear();
                    if (reply != null) return reply;
                }
            }
            throw new McpException("network");
        }

        // Older servers keep a session: tell them it is over, without waiting for long.
        public void Dispose()
        {
            if (session == null) return;
            try
            {
                var request = Prepare("DELETE", spoken);
                session = null;
                request.Timeout = 2000;
                using (request.GetResponse()) { }
            }
            catch (Exception) { }
        }
    }

    // A program on this PC, spoken to through its standard input and output. Started without a window, only from the
    // command the user added, and ended with Lucy.
    internal sealed class McpProcess : IMcpLink
    {
        private const int MaxLine = 4 * 1024 * 1024;
        private readonly object sync = new object();
        private readonly Dictionary<int, Map> replies = new Dictionary<int, Map>();
        private Process process;
        private Stream input;
        private IntPtr job;
        private bool ended, broken;

        public bool Http { get { return false; } }
        public bool Alive { get { lock (sync) return !ended && !broken; } }

        internal McpProcess(McpServer server)
        {
            string path = SearchPath();
            string program = Find(server.Command, path, Environment.GetEnvironmentVariable("PATHEXT"), File.Exists);
            if (program == null) throw new McpException("command", server.Command);
            var info = new ProcessStartInfo {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false),
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            };
            string arguments = CommandLine(program, server.Args);
            if (arguments == null) throw new McpException("arguments");
            bool script = IsScript(program);
            info.FileName = script ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : program;
            info.Arguments = script ? "/d /s /c \"" + arguments + "\"" : arguments;
            info.EnvironmentVariables["PATH"] = path;
            foreach (var pair in server.Env) info.EnvironmentVariables[pair.Key] = pair.Value;
            try { process = Process.Start(info); }
            catch (Win32Exception e) { throw new McpException("start", e.Message); }
            catch (InvalidOperationException) { throw new McpException("start"); }
            job = LocalModel.Tie(process);
            input = process.StandardInput.BaseStream;
            // .NET Framework may have sent a byte order mark already: end that line.
            if (process.StandardInput.Encoding.GetPreamble().Length > 0) try { input.WriteByte(10); input.Flush(); } catch (IOException) { }
            new Thread(Listen) { IsBackground = true, Name = "MCP output" }.Start(process.StandardOutput.BaseStream);
            new Thread(Drain) { IsBackground = true, Name = "MCP errors" }.Start(process.StandardError.BaseStream);
        }

        // Lucy may have started before Node or Python was installed: add the current PATH of Windows.
        private static string SearchPath()
        {
            var parts = new List<string>();
            foreach (var target in new[] { EnvironmentVariableTarget.Process, EnvironmentVariableTarget.Machine, EnvironmentVariableTarget.User })
                try
                {
                    foreach (string part in (Environment.GetEnvironmentVariable("PATH", target) ?? "").Split(Path.PathSeparator))
                        if (part.Trim().Length > 0 && !parts.Contains(part.Trim(), StringComparer.OrdinalIgnoreCase)) parts.Add(part.Trim());
                }
                catch (Exception) { }
            return String.Join(Path.PathSeparator.ToString(), parts);
        }

        // "npx" is npx.cmd on Windows. The current folder is never searched.
        internal static string Find(string command, string path, string extensions, Func<string, bool> exists)
        {
            string name = Environment.ExpandEnvironmentVariables(command);
            bool full = name.IndexOf('\\') >= 0 || name.IndexOf('/') >= 0;
            var folders = full ? new[] { "" } : (path ?? "").Split(Path.PathSeparator);
            var endings = new List<string>();
            if (Path.GetExtension(name).Length > 0 || Path.DirectorySeparatorChar == '/') endings.Add("");
            endings.AddRange((extensions ?? ".COM;.EXE;.BAT;.CMD").Split(';').Where(e => new[] { ".com", ".exe", ".bat", ".cmd" }.Contains(e.ToLowerInvariant())).Select(e => e.ToLowerInvariant()));
            foreach (string folder in folders)
                foreach (string ending in endings)
                    try
                    {
                        string candidate = full ? name + ending : Path.Combine(folder.Trim('"', ' '), name + ending);
                        if (Path.IsPathRooted(candidate) && !candidate.StartsWith(@"\\", StringComparison.Ordinal) && exists(candidate)) return candidate;
                    }
                    catch (ArgumentException) { }
            return null;
        }

        private static bool IsScript(string program)
        {
            return program.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || program.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);
        }

        // Arguments for CreateProcess. Scripts also pass through cmd.exe, where some characters cannot be made safe: null then.
        internal static string CommandLine(string program, IList<string> args)
        {
            bool script = IsScript(program);
            if (script && (args.Any(a => a.IndexOfAny(new[] { '"', '%', '\r', '\n' }) >= 0) || program.IndexOf('%') >= 0)) return null;
            var line = new StringBuilder(script ? "\"" + program + "\"" : "");
            foreach (string arg in args)
            {
                if (line.Length > 0) line.Append(' ');
                line.Append(Quote(arg, script));
            }
            return line.ToString();
        }

        private static string Quote(string arg, bool always)
        {
            if (!always && arg.Length > 0 && !arg.Any(c => Char.IsWhiteSpace(c) || c == '"')) return arg;
            var text = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in arg)
            {
                if (c == '\\') { slashes++; continue; }
                text.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
                slashes = 0;
            }
            return text.Append('\\', slashes * 2).Append('"').ToString();
        }

        private void Drain(object stream)
        {
            var bytes = new byte[4096];
            try { while (((Stream)stream).Read(bytes, 0, bytes.Length) > 0) { } } // Not kept: it may contain private data.
            catch (Exception) { }
        }

        private void Listen(object stream)
        {
            try
            {
                var output = (Stream)stream;
                var chunk = new byte[8192];
                var line = new MemoryStream();
                int n;
                while ((n = output.Read(chunk, 0, chunk.Length)) > 0)
                    for (int i = 0; i < n; i++)
                    {
                        if (chunk[i] != 10) { line.WriteByte(chunk[i]); if (line.Length > MaxLine) throw new IOException(); continue; }
                        Heard(Encoding.UTF8.GetString(line.ToArray()));
                        line.SetLength(0);
                    }
            }
            catch (Exception) { lock (sync) broken = true; }
            lock (sync) { ended = true; Monitor.PulseAll(sync); }
        }

        private void Heard(string line)
        {
            var map = MiniJson.Parse(line) as Map; // Some servers print a greeting: ignored.
            object id;
            if (map == null || !map.TryGetValue("id", out id)) return;
            string method = MiniJson.Str(map, "method");
            if (method != null)
            {
                // A server may only check that Lucy is there.
                Write(MiniJson.Write(method == "ping" ? MiniJson.Map("jsonrpc", "2.0", "id", id, "result", MiniJson.Map()) :
                    MiniJson.Map("jsonrpc", "2.0", "id", id, "error", MiniJson.Map("code", -32601, "message", "Not supported"))));
                return;
            }
            if (!(id is double) || (double)id < 1 || (double)id > Int32.MaxValue) return;
            lock (sync)
            {
                if (replies.Count < 16) replies[(int)(double)id] = map;
                Monitor.PulseAll(sync);
            }
        }

        private bool Write(string json)
        {
            byte[] data = Encoding.UTF8.GetBytes(json + "\n");
            try { lock (input) { input.Write(data, 0, data.Length); input.Flush(); } return true; }
            catch (Exception) { return false; }
        }

        public Map Send(McpMessage message, TimeSpan limit, CancellationToken token)
        {
            if (!Write(message.Json)) throw new McpException("exit");
            if (message.Id == 0) return null;
            var watch = Stopwatch.StartNew();
            using (token.Register(delegate { lock (sync) Monitor.PulseAll(sync); }))
                lock (sync)
                    while (true)
                    {
                        Map reply;
                        if (replies.TryGetValue(message.Id, out reply)) { replies.Clear(); return reply; }
                        if (ended) throw new McpException("exit");
                        if (token.IsCancellationRequested) { Cancelled(message); token.ThrowIfCancellationRequested(); }
                        var left = limit - watch.Elapsed;
                        if (left <= TimeSpan.Zero) { Cancelled(message); throw new McpException("timeout"); }
                        Monitor.Wait(sync, left);
                    }
        }

        // The handshake itself must not be cancelled; a tool call should stop working.
        private void Cancelled(McpMessage message)
        {
            if (message.Method != "tools/call") return;
            string json = MiniJson.Write(MiniJson.Map("jsonrpc", "2.0", "method", "notifications/cancelled", "params", MiniJson.Map("requestId", message.Id)));
            ThreadPool.QueueUserWorkItem(delegate { Write(json); });
        }

        public void Dispose()
        {
            var old = process;
            process = null;
            if (old == null) return;
            // Closing its input asks the server to finish; the job then ends it and anything it started.
            try { input.Close(); } catch (Exception) { }
            try { if (!old.WaitForExit(1000)) old.Kill(); } catch (Exception) { }
            LocalModel.Release(ref job);
            old.Dispose();
        }
    }
}
