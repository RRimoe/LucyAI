using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace LucyAI
{
    // 1.7: asks the local decision model (llama-server, POST /v1/systemone) and turns its choices into a plan.
    // The language model is started only when a step needs words: conversation, a text to write, a file request.
    internal static class NativeDecision
    {
        internal const string ConfigName = "steps.json";
        internal const int Budget = 60;

        internal static NativeBrain.Server Load()
        {
            try
            {
                var file = new FileInfo(Path.Combine(Voice.Root, "models", ConfigName));
                if (!file.Exists || file.Length > Settings.MaxBytes) return null;
                var map = MiniJson.Parse(File.ReadAllText(file.FullName)) as Map;
                var url = Endpoint(MiniJson.Str(map, "url"));
                return url == null ? null : new NativeBrain.Server { Url = url, Model = MiniJson.Str(map, "model") ?? "decision" };
            }
            catch (Exception) { return null; }
        }

        internal static bool Configured { get { return Load() != null; } }

        internal static Uri Endpoint(string url)
        {
            var chat = NativeBrain.Endpoint(url);
            return chat == null ? null : new Uri(chat, "/v1/systemone");
        }

        // The same replies as NativeBrain.Plan. words: the language model, started when it is needed; null without one.
        internal static string Plan(string json, NativeBrain.Server decision, Func<NativeBrain.Server> words, CancellationToken token, Action<int> eta)
        {
            if (decision == null) return NativeBrain.Plan(json, words == null ? null : words(), token, eta);
            var request = PlanRequest.Read(json);
            if (request == null) return "plan-none invalid";
            if (request.Opening) return NativeBrain.Wait(request);
            DecisionPlan.Result result;
            string error = "server";
            if (request.Conversation) result = new DecisionPlan.Result { Words = DecisionPlan.Words.Talk };
            else
            {
                if (eta != null) eta(NativeBrain.BudgetMin);
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    limit.CancelAfter(TimeSpan.FromSeconds(Budget));
                    result = DecisionPlan.Next(request, (state, question, options) => Ask(decision, state, question, options, limit.Token, out error));
                }
                if (result == null) return "plan-none " + error;
            }
            if (result.Plan != null) return "plan " + NativeBrain.Encode(MiniJson.Write(result.Plan));
            var writer = words == null ? null : words();
            if (result.Words == DecisionPlan.Words.Talk)
            {
                // Nothing on screen fits: words only, and the model is not shown the window.
                if (writer == null) return request.Conversation ? "plan-none no-model" : Answer(request.English ?
                    "I don’t see anything for that in this window." : "In questa finestra non vedo niente per farlo.");
                request.Items.Clear();
                return NativeBrain.Plan(request, writer, token, eta);
            }
            if (writer == null) return Answer(request.English ? "Tell me the exact words, for example: write: buy milk." :
                "Dimmi le parole esatte, per esempio: scrivi: comprare il latte.");
            request.Only = result.Words == DecisionPlan.Words.Text ? "type" : result.Words == DecisionPlan.Words.App ? "open" : "files";
            // The text goes into the focused control, or into the listed field chosen for it.
            var field = request.Only == "type" && result.Field != null ? request.Items.FirstOrDefault(i => i.Id == result.Field) : null;
            if (field != null) request.Focused = "edit " + field.Name;
            string reply = NativeBrain.Plan(request, writer, token, eta);
            if (field == null || !reply.StartsWith("plan ", StringComparison.Ordinal)) return reply;
            var plan = (Map)MiniJson.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(reply.Substring(5))));
            plan["target"] = field.Id;
            return "plan " + NativeBrain.Encode(MiniJson.Write(plan));
        }

        private static string Answer(string say)
        {
            return "plan " + NativeBrain.Encode(MiniJson.Write(MiniJson.Map("action", "answer", "say", say)));
        }

        // Loads the weights before the first request.
        internal static bool Warm(NativeBrain.Server server, CancellationToken token)
        {
            string error;
            return server != null && Ask(server, "Lucy is starting.", "Is Lucy starting?",
                new Dictionary<string, string> { { "yes", "it is starting" }, { "no", "it is not" } }, token, out error) != null;
        }

        // The probability of every option, or null with error set. Waits while the server loads the weights.
        internal static Dictionary<string, double> Ask(NativeBrain.Server server, string state, string question,
                                                       Dictionary<string, string> options, CancellationToken token, out string error)
        {
            error = "server";
            var criteria = new Dictionary<string, object>();
            foreach (var option in options) criteria[option.Key] = option.Value;
            var body = Encoding.UTF8.GetBytes(MiniJson.Write(MiniJson.Map("state", state, "questions", MiniJson.Map("step",
                MiniJson.Map("type", "choice", "instructions", question, "criteria", criteria)))));
            var call = new NativeBrain.Call(server, "decide", options.Count, Budget);
            var refused = Stopwatch.StartNew();
            while (true)
            {
                if (token.IsCancellationRequested) { error = call.Log("timeout"); return null; }
                try
                {
                    var answer = Read(NativeBrain.Post(server.Url, body, token), options);
                    error = call.Log(answer == null ? "invalid" : "ok");
                    return answer;
                }
                catch (WebException e)
                {
                    int status = 0;
                    using (var response = e.Response as HttpWebResponse) if (response != null) status = (int)response.StatusCode;
                    if (token.IsCancellationRequested) continue;
                    if (status == 503) refused.Restart(); // Still loading.
                    else if (e.Status != WebExceptionStatus.ConnectFailure || refused.Elapsed.TotalSeconds > 25) { error = call.Log("server"); return null; }
                    token.WaitHandle.WaitOne(300);
                }
                catch (Exception) { error = call.Log(token.IsCancellationRequested ? "timeout" : "server"); return null; }
            }
        }

        // Only the options Lucy offered, each with a probability from 0 to 1.
        internal static Dictionary<string, double> Read(Map reply, Dictionary<string, string> options)
        {
            var values = MiniJson.Obj(MiniJson.Obj(MiniJson.Obj(reply, "answers"), "step"), "probabilities");
            if (values == null || values.Keys.Any(k => !options.ContainsKey(k))) return null;
            var answer = new Dictionary<string, double>();
            foreach (string option in options.Keys)
            {
                double value = NativeBrain.Number(values, option);
                if (!(value >= 0 && value <= 1.0001)) return null;
                answer[option] = value;
            }
            return answer;
        }
    }
}
