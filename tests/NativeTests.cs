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
            check(reply["action"] == "answer" && reply["say"] == attack && !reply.ContainsKey("target"),
                "native: generated instructions stay text");
            check(NativeBrain.Answer(" ") == "plan-none invalid", "native: empty model response");
            string dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(dir);
                string target = Path.Combine(dir, "sample.bin");
                const string digest = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
                ModelStore.Save(new MemoryStream(Encoding.ASCII.GetBytes("abc")), target, 3, digest,
                    System.Threading.CancellationToken.None, delegate { });
                check(ModelStore.Valid(target, 3, digest), "models: accept verified file");
                foreach (string invalid in new[] { "ab", "bad", "abcd" })
                {
                    bool rejected = false;
                    try { ModelStore.Save(new MemoryStream(Encoding.ASCII.GetBytes(invalid)), target, 3, digest,
                        System.Threading.CancellationToken.None, delegate { }); }
                    catch (InvalidDataException) { rejected = true; }
                    check(rejected && ModelStore.Valid(target, 3, digest) && Directory.GetFiles(dir).Length == 1,
                        "models: damaged download cannot replace a working file");
                }
                bool cancelled = false;
                try { ModelStore.Save(new MemoryStream(Encoding.ASCII.GetBytes("abc")), target, 3, digest,
                    new System.Threading.CancellationToken(true), delegate { }); }
                catch (OperationCanceledException) { cancelled = true; }
                check(cancelled && Directory.GetFiles(dir).Length == 1, "models: cancelled download cleaned");
                Directory.CreateDirectory(Path.Combine(dir, "bin"));
                Directory.CreateDirectory(Path.Combine(dir, "models", "decision"));
                check(!OnnxDecisionEngine.Installed(dir), "native: no classifier required for rules");
                foreach (string file in new[] { "bin/lucy_decision.dll", "bin/onnxruntime.dll",
                    "models/decision/tokenizer.json", "models/decision/model_quantized.onnx" })
                    File.WriteAllText(Path.Combine(dir, file), "");
                check(OnnxDecisionEngine.Installed(dir), "native: independent of speech");
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }
    }
}
