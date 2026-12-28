#if LUCY_NATIVE
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;

namespace LucyAI
{
    // Optional OpenAI-compatible llama.cpp server. Only text can come back to the planner.
    internal static class NativeBrain
    {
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

        private static Uri Config(out string model)
        {
            model = null;
            try
            {
                var file = new FileInfo(Path.Combine(Voice.Root, "models", "llm.json"));
                if (!file.Exists || file.Length > Settings.MaxBytes) return null;
                var map = MiniJson.Parse(File.ReadAllText(file.FullName)) as IDictionary<string, object>;
                model = MiniJson.Str(map, "model");
                if (String.IsNullOrWhiteSpace(model) || model.Length > 128) return null;
                return Endpoint(MiniJson.Str(map, "url"));
            }
            catch (Exception) { return null; }
        }

        internal static bool Configured { get { string model; return Config(out model) != null; } }

        internal static string Answer(string content)
        {
            string text = (content ?? "").Trim();
            if (text.Length == 0) return "plan-none invalid";
            if (text.Length > 200) text = text.Substring(0, 199) + "…";
            // Never interpret generated JSON as instructions or pass through an action or target.
            return "plan " + Encode(MiniJson.Write(MiniJson.Map("action", "done", "say", text)));
        }

        internal static string Reply(string json, bool compose, CancellationToken token)
        {
            string failure = compose ? "compose-none " : "plan-none ";
            string model;
            var url = Config(out model);
            if (url == null) return failure + "no-model";
            var input = MiniJson.Parse(json) as IDictionary<string, object>;
            string kind = MiniJson.Str(input, "kind");
            string prompt = MiniJson.Str(input, "lang") == "en" ? "Reply in English. " : "Rispondi in italiano. ";
            if (compose)
            {
                if (kind == "email") prompt += "Return only JSON with kind=email and strings subject and body.";
                else if (kind == "table") prompt += "Return only JSON with kind=table, columns (string array) and rows (array of arrays).";
                else return failure + "invalid";
            }
            else
            {
                // Leave screen elements, tools, paths and memory out of the conversation.
                json = MiniJson.Str(input, "goal") ?? MiniJson.Str(input, "text");
                if (String.IsNullOrWhiteSpace(json)) return failure + "invalid";
                prompt += "Reply as Lucy in plain text, under 200 characters. You cannot see the screen or perform actions.";
            }
            byte[] data = Encoding.UTF8.GetBytes(MiniJson.Write(MiniJson.Map("model", model, "stream", false,
                "max_tokens", compose ? 1024 : 128, "messages", new[] {
                    MiniJson.Map("role", "system", "content", prompt),
                    MiniJson.Map("role", "user", "content", json)
                })));
            try
            {
                for (int attempt = 0; ; attempt++)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        string content = Post(url, data, token);
                        if (!compose) return Answer(content);
                        var draft = MiniJson.Parse(content) as IDictionary<string, object>;
                        return MiniJson.Str(draft, "kind") == kind ? "composed " + Encode(content) : failure + "invalid";
                    }
                    catch (WebException e)
                    {
                        using (var response = e.Response as HttpWebResponse)
                            if (attempt >= 20 || (e.Status != WebExceptionStatus.ConnectFailure &&
                                (response == null || response.StatusCode != HttpStatusCode.ServiceUnavailable))) throw;
                        // The managed server may still be loading weights.
                        token.WaitHandle.WaitOne(500);
                    }
                }
            }
            catch (Exception) { return failure + (token.IsCancellationRequested ? "timeout" : "invalid"); }
        }

        private static string Post(Uri url, byte[] data, CancellationToken token)
        {
            var request = WebRequest.CreateHttp(url);
            request.Method = "POST";
            request.Proxy = null;
            request.AllowAutoRedirect = false;
            request.Timeout = request.ReadWriteTimeout = 120000;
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
                    var result = MiniJson.Parse(Encoding.UTF8.GetString(buffer.ToArray())) as IDictionary<string, object>;
                    object value;
                    if (result == null || !result.TryGetValue("choices", out value) ||
                        !(value is List<object> choices) || choices.Count == 0) return null;
                    return MiniJson.Str(MiniJson.Obj(choices[0] as IDictionary<string, object>, "message"), "content");
                }
            }
        }
    }
}
#endif
