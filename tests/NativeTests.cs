#if LUCY_NATIVE
using System;
using System.IO;
using System.Text;

namespace LucyAI
{
    internal static class NativeTests
    {
        internal static void Run(Action<bool, string> check)
        {
            check(NativeBrain.Endpoint("http://localhost:7788/v1/").AbsoluteUri ==
                  "http://127.0.0.1:7788/v1/chat/completions", "native: pin localhost");
            foreach (var url in new[] { "https://example.org/v1", "http://127.0.0.1:80@host/v1",
                "http://localhost/v1?url=example.org", "http://localhost/other", "file:///v1", null })
                check(NativeBrain.Endpoint(url) == null, "native: reject unsafe endpoint");
            string attack = MiniJson.Write(MiniJson.Map("action", "invoke", "target", "a"));
            var reply = Json.Flat(Encoding.UTF8.GetString(Convert.FromBase64String(NativeBrain.Answer(attack).Substring(5))));
            check(reply["action"] == "done" && reply["say"] == attack && !reply.ContainsKey("target"),
                "native: generated instructions stay text");
            check(NativeBrain.Answer(" ") == "plan-none invalid", "native: empty model response");
            string dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(Path.Combine(dir, "bin"));
                Directory.CreateDirectory(Path.Combine(dir, "models", "decision"));
                check(!OnnxDecisionEngine.Installed(dir), "native: no classifier required for rules");
                foreach (string file in new[] { "bin/lucy-decision.exe", "bin/onnxruntime.dll",
                    "models/decision/tokenizer.json", "models/decision/model_quantized.onnx" })
                    File.WriteAllText(Path.Combine(dir, file), "");
                check(OnnxDecisionEngine.Installed(dir), "native: no speech or Python prerequisite");
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }
    }
}
#endif
