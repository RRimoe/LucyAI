using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace LucyAI
{
    // Optional OpenAI-compatible llama.cpp server on this PC. It answers conversation, proposes the next
    // step of a task (NativePlan) and writes drafts (NativeCompose). Every reply is validated here and the
    // plans pass the mode gate and the confirmations in Program: nothing in this file touches the desktop.
    internal static class NativeBrain
    {
        internal const int BudgetMin = 20, BudgetMax = 150, ColdStart = 15, ComposeBudget = 115,
            PlanTokens = 160, TaskTokens = 400, ChatTokens = 128;

        internal sealed class Server
        {
            internal Uri Url;
            internal string Model;
            internal int Ctx = LocalModel.DefaultCtx;
            internal bool Gpu;
        }

        // What the server did since Lucy started: measured speed, cached instructions, schema support.
        private sealed class State
        {
            internal double Prompt, Predicted;
            internal string Cached;
            internal bool Answered, Measured, NoSchema;
        }

        private static readonly object Sync = new object();
        private static readonly Dictionary<string, State> States = new Dictionary<string, State>();

        private static State Of(Server server)
        {
            lock (Sync)
            {
                State state;
                if (!States.TryGetValue(server.Url.AbsoluteUri, out state))
                    States[server.Url.AbsoluteUri] = state = new State {
                        Prompt = server.Gpu ? 400 : 45, Predicted = server.Gpu ? 30 : 6 // Guesses until the first reply.
                    };
                return state;
            }
        }

        // The server was stopped: the next request waits for the weights again. The measured speed stays.
        internal static void Forget()
        {
            lock (Sync) foreach (var state in States.Values) { state.Answered = false; state.Cached = null; }
        }

        internal static bool SchemaAccepted(Server server) { lock (Sync) return !Of(server).NoSchema; }

        internal static string Encode(string text) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(text)); }

        internal static Uri Endpoint(string url)
        {
            string normal = BrainConfig.NormalizeUrl(url);
            int port = LocalModel.LoopbackPort(normal);
            if (port <= 0) return null;
            var uri = new Uri(normal);
            if (uri.AbsolutePath != "/v1") return null;
            return new Uri("http://127.0.0.1:" + port + "/v1/chat/completions");
        }

        internal static Server Load()
        {
            try
            {
                var file = new FileInfo(Path.Combine(Voice.Root, "models", "llm.json"));
                if (!file.Exists || file.Length > Settings.MaxBytes) return null;
                string json = File.ReadAllText(file.FullName);
                var map = MiniJson.Parse(json) as Map;
                string model = MiniJson.Str(map, "model");
                if (String.IsNullOrWhiteSpace(model) || model.Length > 128) return null;
                var url = Endpoint(MiniJson.Str(map, "url"));
                if (url == null) return null;
                int ctx = BrainConfig.ContextOf(json);
                return new Server { Url = url, Model = model, Gpu = BrainConfig.GpuOf(json), Ctx = ctx > 0 ? ctx : LocalModel.DefaultCtx };
            }
            catch (Exception) { return null; }
        }

        internal static bool Configured { get { return Load() != null; } }

        // Seconds a plan may take: the instructions not yet cached plus the reply at the measured speed, with
        // half again as margin; more while the server may still be loading the weights.
        internal static int Budget(int chars, int cached, int reply, double prompt, double predicted, bool cold)
        {
            double seconds = Math.Max(0, chars - cached) / 3.0 / Math.Max(1, prompt) + reply / Math.Max(.5, predicted);
            return (int)Math.Max(BudgetMin, Math.Min(BudgetMax, Math.Ceiling(seconds * 1.5 + 6 + (cold ? ColdStart : 0))));
        }

        private static int Budget(Server server, object[] messages, int reply)
        {
            var state = Of(server);
            string system = MiniJson.Str((Map)messages[0], "content");
            lock (Sync)
                return Budget(NativePlan.Chars(messages), state.Cached == system ? system.Length : 0, reply,
                              state.Prompt, state.Predicted, !state.Answered);
        }

        // Free conversation: words only, never read as a plan even when they look like one.
        internal static string Answer(string content)
        {
            string text = content ?? "";
            int end = text.LastIndexOf("</think>", StringComparison.Ordinal);
            text = PlanRequest.Line(end >= 0 ? text.Substring(end + 8) : text, Int32.MaxValue);
            if (text.Length == 0) return "plan-none invalid";
            if (text.Length > PlanRequest.MaxSay) text = PlanRequest.Line(text, PlanRequest.MaxSay - 1) + "…";
            return "plan " + Encode(MiniJson.Write(MiniJson.Map("action", "answer", "say", text)));
        }

        // "plan <base64 json>" or "plan-none <no-model|server|timeout|invalid|busy>". eta hears how many seconds
        // the reply may take, before the model is asked.
        internal static string Plan(string json, Server server, CancellationToken token, Action<int> eta)
        {
            if (server == null) return "plan-none no-model";
            var request = PlanRequest.Read(json);
            return request == null ? "plan-none invalid" : request.Opening ? Wait(request) : Plan(request, server, token, eta);
        }

        internal static string Wait(PlanRequest request)
        {
            return "plan " + Encode(MiniJson.Write(MiniJson.Map("action", "wait", "say",
                request.English ? "The app is opening, one moment." : "L’app si sta aprendo, un attimo.")));
        }

        internal static string Plan(PlanRequest request, Server server, CancellationToken token, Action<int> eta)
        {
            if (server == null) return "plan-none no-model";
            int tokens = request.Conversation ? ChatTokens : request.Task ? TaskTokens : PlanTokens;
            var messages = NativePlan.Fit(request, server.Ctx, tokens).ToList();
            if (request.Conversation) tokens = ChatTokens; // Fit may have dropped every control.
            int typical = request.Task ? 110 : 60;
            int seconds = Budget(server, messages.ToArray(), typical);
            if (eta != null) eta(seconds);
            var call = new Call(server, request.Conversation ? "chat" : request.Task ? "task" : "plan", request.Items.Count, seconds);
            var watch = Stopwatch.StartNew();
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                limit.CancelAfter(TimeSpan.FromSeconds(seconds));
                for (int attempt = 0; ; attempt++)
                {
                    string content = Ask(call, messages, tokens, request.Conversation ? null : NativePlan.Schema(request), limit.Token);
                    if (content == null) return "plan-none " + call.Log(call.Error);
                    if (request.Conversation) { call.Log("ok"); return Answer(content); }
                    var plan = NativePlan.Validate(content, request);
                    call.Log(plan == null ? "invalid" : "ok");
                    if (plan != null) return "plan " + Encode(MiniJson.Write(plan));
                    double speed;
                    lock (Sync) speed = Of(server).Predicted;
                    if (attempt > 0 || seconds - watch.Elapsed.TotalSeconds < Math.Max(6, typical / speed + 2)) return "plan-none invalid";
                    messages.Add(NativePlan.Message("assistant", PlanRequest.Line(content, 600)));
                    messages.Add(NativePlan.Message("user", NativePlan.Retry(request)));
                }
            }
        }

        // "composed <base64 json>" or "compose-none <reason>": the job then falls back to the user's own words.
        internal static string Compose(string json, Server server, CancellationToken token)
        {
            if (server == null) return "compose-none no-model";
            var request = ComposeRequest.Read(json);
            if (request == null) return "compose-none invalid";
            var messages = request.Messages().ToList();
            var call = new Call(server, "compose", 0, ComposeBudget);
            var watch = Stopwatch.StartNew();
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                limit.CancelAfter(TimeSpan.FromSeconds(ComposeBudget));
                for (int attempt = 0; ; attempt++)
                {
                    string content = Ask(call, messages, request.Tokens, request.Schema(), limit.Token);
                    if (content == null) return "compose-none " + call.Log(call.Error);
                    bool refused;
                    var result = request.Validate(content, out refused);
                    call.Log(refused ? "refused" : result == null ? "invalid" : "ok");
                    if (refused) return "compose-none refused";
                    if (result != null) return "composed " + Encode(MiniJson.Write(result));
                    if (attempt > 0 || watch.Elapsed.TotalSeconds > ComposeBudget - 25) return "compose-none invalid";
                    messages.Add(NativePlan.Message("assistant", PlanRequest.Line(content, 600)));
                    messages.Add(NativePlan.Message("user", request.Retry));
                }
            }
        }

        // 1.8: one short reply for an MCP tool, words or schema-bound JSON; null when the model could not answer.
        internal static string Say(object[] messages, int tokens, object schema, Server server, CancellationToken token, bool whole = false, Action cut = null)
        {
            if (server == null) return null;
            int seconds = whole ? 110 : Budget(server, messages, Math.Min(tokens, 80)); // whole: a finished text, for which the user waits longer.
            var call = new Call(server, schema == null ? "sum" : "fill", 0, seconds);
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                limit.CancelAfter(TimeSpan.FromSeconds(seconds));
                string content = Ask(call, messages.ToList(), tokens, schema, limit.Token);
                call.Log(content == null ? call.Error : "ok");
                if (content == null) return null;
                if (call.Cut && cut != null) cut();
                int end = content.LastIndexOf("</think>", StringComparison.Ordinal);
                return (end >= 0 ? content.Substring(end + 8) : content).Trim();
            }
        }

        // 1.13: an answer about a picture (Sight). Low temperature: it reports, it does not invent.
        internal static string Look(object[] messages, int tokens, int seconds, Server server, CancellationToken token)
        {
            var call = new Call(server, "see", 0, seconds) { Heat = .1 };
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                limit.CancelAfter(TimeSpan.FromSeconds(seconds));
                string content = Ask(call, messages, tokens, null, limit.Token);
                call.Log(content == null ? call.Error : "ok");
                return content;
            }
        }

        // Loads the weights and caches the task instructions, so the first request does not pay for them.
        internal static bool Warm(bool english, Server server, CancellationToken token)
        {
            if (server == null) return false;
            var call = new Call(server, "warm", 0, BudgetMax);
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                limit.CancelAfter(TimeSpan.FromSeconds(BudgetMax));
                bool ok = Ask(call, new[] { (object)NativePlan.Message("system", NativePlan.TaskSystem(english)),
                    NativePlan.Message("user", NativePlan.Fenced(NativePlan.Fence(), "", new object[0], false)) }, 1, null, limit.Token) != null;
                call.Log(ok ? "ok" : call.Error);
                return ok;
            }
        }

        // --- transport ------------------------------------------------------------------------------

        internal sealed class Call
        {
            internal readonly Server Server;
            internal bool Cut; // The reply ran out of room.
            internal double Heat = .7; // Temperature of free text.
            internal string Error = "server";
            internal Map Timings;
            private readonly string mode;
            private readonly int elements, budget;
            private Stopwatch watch = Stopwatch.StartNew();

            internal Call(Server server, string mode, int elements, int budget)
            {
                Server = server; this.mode = mode; this.elements = elements; this.budget = budget;
            }

            // One brain.log line: fixed words and numbers only, never requests, screen names or replies.
            internal string Log(string outcome)
            {
                var line = new StringBuilder(DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
                line.Append("\tmode=").Append(mode).Append("\telements=").Append(elements).Append("\tbudget=").Append(budget);
                foreach (string key in new[] { "cache_n", "prompt_n", "prompt_ms", "predicted_n", "predicted_ms" })
                {
                    double value = Number(Timings, key);
                    if (value >= 0) line.Append('\t').Append(key).Append('=').Append(Math.Round(value).ToString(CultureInfo.InvariantCulture));
                }
                line.Append("\telapsed_ms=").Append(watch.ElapsedMilliseconds).Append("\toutcome=").Append(outcome).Append('\n');
                watch = Stopwatch.StartNew();
                Timings = null;
                if (LogFile != null)
                    try
                    {
                        lock (Sync)
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(LogFile));
                            var file = new FileInfo(LogFile);
                            if (file.Exists && file.Length > 262144)
                            {
                                File.Delete(LogFile + ".1");
                                File.Move(LogFile, LogFile + ".1");
                            }
                            File.AppendAllText(LogFile, line.ToString(), new UTF8Encoding(false));
                        }
                    }
                    catch (Exception) { } // Measurements are optional.
                return outcome;
            }
        }

        // Tests and measurements point this elsewhere; null writes nothing.
        internal static string LogFile = Voice.ModelLog;

        internal static double Number(Map map, string key)
        {
            object value;
            return map != null && map.TryGetValue(key, out value) && value is double && (double)value >= 0 ? (double)value : -1;
        }

        // The reply's text, or null with call.Error set. Waits while the server starts and loads the weights.
        private static string Ask(Call call, IList<object> messages, int tokens, object schema, CancellationToken limit)
        {
            var state = Of(call.Server);
            var refused = Stopwatch.StartNew();
            while (true)
            {
                if (limit.IsCancellationRequested) { call.Error = "timeout"; return null; }
                bool constrained;
                lock (Sync) constrained = schema != null && !state.NoSchema;
                var body = MiniJson.Map("model", call.Server.Model, "stream", false, "temperature", schema == null ? call.Heat : .1,
                    "max_tokens", tokens, "cache_prompt", true, "chat_template_kwargs", MiniJson.Map("enable_thinking", false), "messages", messages);
                if (constrained)
                    body["response_format"] = MiniJson.Map("type", "json_schema", "json_schema", MiniJson.Map("name", "lucy", "strict", true, "schema", schema));
                else if (schema != null) body["response_format"] = MiniJson.Map("type", "json_object");
                try
                {
                    var reply = Post(call.Server.Url, Encoding.UTF8.GetBytes(MiniJson.Write(body)), limit);
                    object value;
                    var choices = PlanRequest.List(reply, "choices");
                    string content = choices.Count == 0 ? null : MiniJson.Str(MiniJson.Obj(choices[0] as Map, "message"), "content");
                    if (content == null) { call.Error = "invalid"; return null; }
                    call.Cut = MiniJson.Str(choices[0] as Map, "finish_reason") == "length";
                    call.Timings = reply.TryGetValue("timings", out value) ? value as Map : null;
                    Learn(state, call.Timings, MiniJson.Str((Map)messages[0], "content"));
                    return content;
                }
                catch (WebException e)
                {
                    if (limit.IsCancellationRequested) { call.Error = "timeout"; return null; }
                    int status = 0;
                    string said = "";
                    using (var response = e.Response as HttpWebResponse)
                        if (response != null)
                        {
                            status = (int)response.StatusCode;
                            if (status == 400) said = Head(response);
                        }
                    if (status == 400 && constrained && said.IndexOf("context", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        lock (Sync) state.NoSchema = true; // An older server: plain JSON, checked just the same.
                        continue;
                    }
                    if (status == 503) refused.Restart();
                    else if (e.Status != WebExceptionStatus.ConnectFailure || refused.Elapsed.TotalSeconds > 25)
                    {
                        call.Error = status == 429 ? "busy" : e.Status == WebExceptionStatus.Timeout ? "timeout" : "server";
                        lock (Sync) { state.Answered = false; state.Cached = null; }
                        return null;
                    }
                    limit.WaitHandle.WaitOne(500);
                }
                catch (Exception)
                {
                    call.Error = limit.IsCancellationRequested ? "timeout" : "server";
                    return null;
                }
            }
        }

        private static string Head(HttpWebResponse response)
        {
            try
            {
                using (var stream = response.GetResponseStream())
                {
                    var bytes = new byte[4096];
                    int length = 0, n;
                    while (length < bytes.Length && (n = stream.Read(bytes, length, bytes.Length - length)) > 0) length += n;
                    return Encoding.UTF8.GetString(bytes, 0, length);
                }
            }
            catch (Exception) { return ""; }
        }

        private static void Learn(State state, Map timings, string system)
        {
            double prompt = Number(timings, "prompt_n"), promptMs = Number(timings, "prompt_ms"),
                predicted = Number(timings, "predicted_n"), predictedMs = Number(timings, "predicted_ms");
            lock (Sync)
            {
                // Short samples say little about the speed.
                if (prompt >= 64 && promptMs > 0) state.Prompt = Blend(state.Prompt, prompt * 1000 / promptMs, state.Measured);
                if (predicted >= 8 && predictedMs > 0) state.Predicted = Blend(state.Predicted, predicted * 1000 / predictedMs, state.Measured);
                state.Measured |= prompt >= 64;
                state.Answered = true;
                state.Cached = system;
            }
        }

        private static double Blend(double known, double measured, bool before) { return before ? (known + measured) / 2 : measured; }

        internal static Map Post(Uri url, byte[] data, CancellationToken token)
        {
            var request = WebRequest.CreateHttp(url);
            request.Method = "POST";
            request.Proxy = null;
            request.AllowAutoRedirect = false;
            request.Timeout = request.ReadWriteTimeout = (BudgetMax + 10) * 1000; // The caller's token is the real limit.
            request.ContentType = "application/json";
            request.ContentLength = data.Length;
            using (token.Register(request.Abort))
            {
                using (var stream = request.GetRequestStream()) stream.Write(data, 0, data.Length);
                using (var response = (HttpWebResponse)request.GetResponse())
                using (var body = response.GetResponseStream())
                using (var buffer = new MemoryStream())
                {
                    if (response.StatusCode != HttpStatusCode.OK) return null;
                    var chunk = new byte[8192];
                    int n;
                    while ((n = body.Read(chunk, 0, chunk.Length)) > 0)
                    {
                        if (buffer.Length + n > 262144) return null;
                        buffer.Write(chunk, 0, n);
                    }
                    return MiniJson.Parse(Encoding.UTF8.GetString(buffer.ToArray())) as Map;
                }
            }
        }
    }
}
