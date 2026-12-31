using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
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
        private const string StepsHash = "14e1d3ad398bdc245b5afe42e4e2a90e12b17fac699d3ab28c3b7632aaacc827";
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
            request.UserAgent = "LucyAI/1.12.0";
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
            Unpack(root, "onnxruntime-win-x64.zip", dll, Path.Combine(root, "bin", dll), size, hash, token);
        }

        private static void Unpack(string root, string archive, string dll, string target, long size, string hash, CancellationToken token)
        {
            if (Valid(target, size, hash)) return;
            using (var stream = File.OpenRead(Path.Combine(root, "resources", archive)))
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
            PrepareEars(root, token);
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

        // 1.11: the voice detector and the «Ehi Lucy» spotter travel with Lucy (resources\ears.zip).
        private static readonly object[][] EarFiles = {
            new object[] { "sherpa-onnx-c-api.dll", 4013056, "01021605e2186fc81301f78e224438183fb01576c21db2952ddf0322aa820da8" },
            new object[] { "encoder.onnx", 4807159, "1e721676515bcd42a186979733981213c66c80db680e1cc582dfedf3be76e678" },
            new object[] { "decoder.onnx", 277985, "e40ff43297abe815e8898494c17e71bba2152d9d40fa3eb803f75d0f7533329a" },
            new object[] { "joiner.onnx", 163380, "eae9da0c7e1e6c6a3f4cc42d167899c388f6c6701b94cb96320e4f55df79624c" },
            new object[] { "tokens.txt", 5006, "fd2ded4050a55d2b1578870ba8697d02371980217806b7558bd0a5cc60f3ba53" },
            new object[] { "vad.onnx", 643854, "9e2449e1087496d8d4caba907f23e0bd3f78d91fa552479bb9c23ac09cbb1fd6" },
        };

        internal static void PrepareEars(string root, CancellationToken token)
        {
            foreach (var file in EarFiles)
            {
                string name = (string)file[0];
                string target = name.EndsWith(".dll", StringComparison.Ordinal) ? Path.Combine(root, "bin", name) : Path.Combine(root, "models", SherpaEars.Folder, name);
                Unpack(root, "ears.zip", name, target, (int)file[1], (string)file[2], token);
            }
        }

        // Speech recognition: NVIDIA Parakeet TDT 0.6B v3 (CC-BY-4.0), 25 European languages, converted for sherpa-onnx.
        private const string Parakeet = "https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8/resolve/2bda32ec70b097a55adaa07d9a7173915b43cc78/";
        internal static void AddSpeech(string root, CancellationToken token, Action<int> progress)
        {
            if (!Ears.Small(root))
            {
                Runtime(root, "onnxruntime.dll", 14186016, RuntimeHash, token);
                PrepareEars(root, token);
            }
            string folder = Path.Combine(root, "models", SherpaEars.Speech);
            // Leftovers of a download that Windows interrupted.
            if (Directory.Exists(folder)) foreach (string part in Directory.GetFiles(folder, "*.part")) try { File.Delete(part); } catch (IOException) { }
            Fetch(Parakeet + "tokens.txt", Path.Combine(folder, "tokens.txt"), 93939, "d58544679ea4bc6ac563d1f545eb7d474bd6cfa467f0a6e2c1dc1c7d37e3c35d", token, delegate { });
            Fetch(Parakeet + "joiner.int8.onnx", Path.Combine(folder, "joiner.int8.onnx"), 6355277,
                  "3164c13fc2821009440d20fcb5fdc78bff28b4db2f8d0f0b329101719c0948b3", token, delegate { });
            Fetch(Parakeet + "decoder.int8.onnx", Path.Combine(folder, "decoder.int8.onnx"), 11845275,
                  "179e50c43d1a9de79c8a24149a2f9bac6eb5981823f2a2ed88d655b24248db4e", token, n => progress((int)(n * 3 / 11845275)));
            Fetch(Parakeet + "encoder.int8.onnx", Path.Combine(folder, "encoder.int8.onnx"), 652184281,
                  "acfc2b4456377e15d04f0243af540b7fe7c992f8d898d751cf134c3a55fd2247", token, n => progress(3 + (int)(n * 97 / 652184281)));
        }

        // Opt-in models, each with its own llama-server. Existing server configurations stay as they are.
        internal static void AddChat(string root, CancellationToken token, Action<int> progress)
        {
            Add(root, "llm.json", "https://huggingface.co/unsloth/Qwen3.5-2B-GGUF/resolve/f6d5376be1edb4d416d56da11e5397a961aca8ae/Qwen3.5-2B-Q4_K_M.gguf",
                1280835840, QwenHash, "qwen3.5-2b", 4096, null, token, progress);
        }

        // Chooses the steps: a decision model fine-tuned from Qwen 3.5 0.8B (Apache-2.0).
        internal static void AddSteps(string root, CancellationToken token, Action<int> progress)
        {
            Add(root, NativeDecision.ConfigName, "https://huggingface.co/ggml-org/vllm-d3-lite-GGUF/resolve/0d544132bc35075d6346013f56454ea6dc19e640/vllm-d3-lite-Q8_0.gguf",
                1082017408, StepsHash, "d3-lite", 4096, "decision", token, progress);
        }

        private static void Add(string root, string name, string url, long size, string hash, string alias, int ctx, string kind,
                                CancellationToken token, Action<int> progress)
        {
            string config = Path.Combine(root, "models", name);
            if (File.Exists(config)) throw new IOException();
            string server = PrepareEngine(root, token, n => progress(n * 2 / 100));
            string model = url.Substring(url.LastIndexOf('/') + 1);
            Fetch(url, Path.Combine(root, "models", "llm", model), size, hash, token, n => progress(2 + (int)(n * 96 / size)));
            var entry = MiniJson.Map("url", "http://127.0.0.1:" + Engine.FreePort() + "/v1", "model", alias,
                "server", server, "gguf", @"models\llm\" + model, "ctx", ctx);
            if (kind != null) entry["kind"] = kind;
            string json = MiniJson.Write(entry);
            string tmp = config + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                token.ThrowIfCancellationRequested();
                File.Move(tmp, config);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
            progress(99);
            Engine.Tune(root, name, token);
            progress(100);
        }

        // 1.13: one llama.cpp build for every PC. It drives any graphics card through Vulkan and also holds the code for
        // every processor; on Windows for ARM the native build replaces emulation.
        internal const string EngineTag = "b13852";
        private static readonly Regex Ours = new Regex(@"^tools\\llama-b[0-9]+(?:-[a-z0-9-]+)?\\llama-server\.exe\z", RegexOptions.IgnoreCase);

        internal static string EngineKind { get { return Hardware.Arm ? "vulkan-arm64" : "vulkan-x64"; } }
        internal static string EnginePath { get { return @"tools\llama-" + EngineTag + "-" + EngineKind + @"\llama-server.exe"; } }

        // Downloads and unpacks the engine; returns its path inside the Lucy folder.
        internal static string PrepareEngine(string root, CancellationToken token, Action<int> progress)
        {
            string path = EnginePath, server = Path.GetDirectoryName(Path.Combine(root, path)), archive = server + ".zip";
            long size = Hardware.Arm ? 20448207 : 31258848;
            string hash = Hardware.Arm ? "04553f786b22650d08b9d2ee8017a56a2fb1bb9e45c7a1baf01ac8e712a0e6cf" : "be9ab01bd55391629e8632b16af314a043e6b228c8ede02118f3bea07b31cdf9";
            Fetch("https://github.com/ggml-org/llama.cpp/releases/download/" + EngineTag + "/llama-" + EngineTag + "-bin-win-" + EngineKind + ".zip",
                  archive, size, hash, token, n => progress((int)(n * 100 / size)));
            Directory.CreateDirectory(server);
            using (var packed = File.OpenRead(archive))
            using (var zip = new ZipArchive(packed, ZipArchiveMode.Read))
                foreach (var member in zip.Entries)
                {
                    token.ThrowIfCancellationRequested();
                    string part = member.Name;
                    if (part != member.FullName || !(part == "llama-server.exe" || part.EndsWith(".dll",
                        StringComparison.OrdinalIgnoreCase) || part.StartsWith("LICENSE", StringComparison.Ordinal))) continue;
                    string file = Path.Combine(server, part);
                    if (File.Exists(file) && new FileInfo(file).Length == member.Length) continue; // The other model may be running from here.
                    using (var input = member.Open())
                    using (var output = File.Create(file)) input.CopyTo(output);
                }
            if (!File.Exists(Path.Combine(root, path))) throw new InvalidDataException();
            return path;
        }

        // A model installed by an older Lucy, still on the engine of that time.
        internal static bool EngineOld(string root, string name)
        {
            string server = MiniJson.Str(Engine.Read(Path.Combine(root, "models", name)), "server");
            return server != null && Ours.IsMatch(server) && !String.Equals(server, EnginePath, StringComparison.OrdinalIgnoreCase);
        }

        // Moves the installed models to this version's engine and compares card and processor again. Servers in use keep
        // running from the old folder until they stop. A server the user chose is never touched.
        internal static void UpdateEngine(string root, CancellationToken token, Action<int> progress)
        {
            var names = new[] { NativeDecision.ConfigName, "llm.json" }.Where(n => EngineOld(root, n)).ToList();
            if (names.Count > 0) PrepareEngine(root, token, n => progress(n * 9 / 10));
            foreach (string name in names)
                if (!Engine.Set(Path.Combine(root, "models", name), "server", EnginePath)) throw new IOException();
            foreach (string name in new[] { NativeDecision.ConfigName, "llm.json" })
                if (Engine.Pending(root, name)) Engine.Tune(root, name, token);
            progress(100);
        }
    }
}
