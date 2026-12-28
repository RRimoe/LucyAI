using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace LucyAI
{
    // One pinned base model. A failed transfer never replaces a working file.
    internal static class ModelStore
    {
        private const string Mini = "https://huggingface.co/Xenova/paraphrase-multilingual-MiniLM-L12-v2/resolve/2c4055b12046f11709e9df2c122e59ffbdc2f900/";
        private const string ModelHash = "66fc00f5f29afcaff34092e1bdd20008ca3918265a82fb9695a551e510cc4ebc";
        private const string TokenHash = "b60b6b43406a48bf3638526314f3d232d97058bc93472ff2de930d43686fa441";
        private const string RuntimeHash = "dec964ab1ee36cc9b0ae247d13b376627992fc57dec0454354017ab8fd84f1ea";
        private const string ProviderHash = "a2b3a50956aa75a9879c8472bc7df4f7a8072bcd2db19a1b7d988e7688f293ef";
        private const string ServerHash = "68a6b1fa1c3ed2ee6e0944fb2b377b6f751c6f6942d45d12ba186773332978be";
        private const string QwenHash = "aaf42c8b7c3cab2bf3d69c355048d4a0ee9973d48f16c731c0520ee914699223";

        internal static bool Valid(string path, long size, string digest)
        {
            if (!File.Exists(path) || new FileInfo(path).Length != size) return false;
            using (var stream = File.OpenRead(path))
            using (var hash = SHA256.Create())
                return String.Equals(BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", ""),
                                     digest, StringComparison.OrdinalIgnoreCase);
        }

        internal static void Save(Stream input, string path, long size, string hash,
                                  CancellationToken cancel, Action<long> report)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    byte[] buffer = new byte[131072];
                    int n;
                    long next = 0;
                    while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        cancel.ThrowIfCancellationRequested();
                        if (file.Position + n > size) throw new InvalidDataException();
                        file.Write(buffer, 0, n);
                        if (file.Position >= next)
                        {
                            report(file.Position);
                            next = file.Position + 524288;
                        }
                    }
                }
                if (!Valid(temp, size, hash)) throw new InvalidDataException();
                cancel.ThrowIfCancellationRequested();
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        private static void Fetch(string url, string path, long size, string hash,
                                  CancellationToken cancel, Action<long> report)
        {
            cancel.ThrowIfCancellationRequested();
            if (Valid(path, size, hash)) { report(size); return; }
            var request = WebRequest.CreateHttp(url);
            request.UserAgent = "LucyAI/1.6.0";
            request.Timeout = request.ReadWriteTimeout = 60000;
            using (cancel.Register(request.Abort))
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var stream = response.GetResponseStream())
            {
                if (response.ResponseUri.Scheme != "https" || response.StatusCode != HttpStatusCode.OK)
                    throw new InvalidDataException();
                Save(stream, path, size, hash, cancel, report);
            }
        }

        private static void Runtime(string root, string dll, long size, string hash, CancellationToken token)
        {
            string target = Path.Combine(root, "bin", dll);
            if (Valid(target, size, hash)) return;
            using (var stream = File.OpenRead(Path.Combine(root, "resources", "onnxruntime-win-x64.zip")))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                var member = zip.GetEntry(dll);
                if (member == null) throw new InvalidDataException();
                using (var input = member.Open()) Save(input, target, size, hash, token, delegate { });
            }
        }

        internal static void Prepare(string root, CancellationToken token, Action<int> progress)
        {
            if (!Environment.Is64BitProcess || !File.Exists(Path.Combine(root, "bin", "lucy_decision.dll")))
                throw new DllNotFoundException();
            Runtime(root, "onnxruntime.dll", 14186016, RuntimeHash, token);
            Runtime(root, "onnxruntime_providers_shared.dll", 22088, ProviderHash, token);
            string folder = Path.Combine(root, "models", "decision");
            Fetch(Mini + "tokenizer.json", Path.Combine(folder, "tokenizer.json"), 17082913, TokenHash,
                  token, n => progress((int)(n * 12 / 17082913)));
            Fetch(Mini + "onnx/model_quantized.onnx", Path.Combine(folder, "model_quantized.onnx"), 118308126, ModelHash,
                  token, n => progress(12 + (int)(n * 87 / 118308126)));
            token.ThrowIfCancellationRequested();
            using (var engine = new OnnxDecisionEngine(root))
            {
                var answer = engine.Decide("aiuto", new[] { new Capability("help", "aiuto", "help") }, token);
                token.ThrowIfCancellationRequested();
                if (answer.Abstained || answer.Scores[0] < .99) throw new DllNotFoundException();
            }
            progress(100);
        }

        // Opt-in chat model. Leave existing server configurations intact.
        internal static void AddChat(string root, CancellationToken token, Action<int> progress)
        {
            string config = Path.Combine(root, "models", "llm.json");
            if (File.Exists(config)) throw new IOException();
            string server = Path.Combine(root, "tools", "llama-b12939");
            string archive = server + ".zip";
            Fetch("https://github.com/ggml-org/llama.cpp/releases/download/b12939/llama-b12939-bin-win-cpu-x64.zip",
                  archive, 25586205, ServerHash, token, n => progress((int)(n * 2 / 25586205)));
            const string model = "Qwen3.5-2B-Q4_K_M.gguf";
            Fetch("https://huggingface.co/unsloth/Qwen3.5-2B-GGUF/resolve/f6d5376be1edb4d416d56da11e5397a961aca8ae/" + model,
                  Path.Combine(root, "models", "llm", model), 1280835840, QwenHash, token,
                  n => progress(2 + (int)(n * 97 / 1280835840)));
            Directory.CreateDirectory(server);
            using (var file = File.OpenRead(archive))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
                foreach (var member in zip.Entries)
                {
                    token.ThrowIfCancellationRequested();
                    string name = member.Name;
                    if (name != member.FullName || !(name == "llama-server.exe" || name.EndsWith(".dll",
                        StringComparison.OrdinalIgnoreCase) || name.StartsWith("LICENSE-", StringComparison.Ordinal))) continue;
                    using (var input = member.Open())
                    using (var output = File.Create(Path.Combine(server, name))) input.CopyTo(output);
                }
            if (!File.Exists(Path.Combine(server, "llama-server.exe"))) throw new InvalidDataException();
            var listener = new TcpListener(IPAddress.Loopback, 0);
            int port;
            try { listener.Start(); port = ((IPEndPoint)listener.LocalEndpoint).Port; }
            finally { listener.Stop(); }
            string json = MiniJson.Write(MiniJson.Map("url", "http://127.0.0.1:" + port + "/v1", "model", "qwen3.5-2b",
                "server", @"tools\llama-b12939\llama-server.exe", "gguf", @"models\llm\" + model, "ctx", 4096));
            string tmp = config + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                token.ThrowIfCancellationRequested();
                File.Move(tmp, config);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
            progress(100);
        }
    }
}
