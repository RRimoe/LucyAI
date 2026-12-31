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
        private const string Paddle = "https://huggingface.co/PaddlePaddle/";
        private const string TokenHash = "b60b6b43406a48bf3638526314f3d232d97058bc93472ff2de930d43686fa441";
        internal const long SherpaSize = 5487616, RuntimeSize = 15818040, ProviderSize = 21816; // ONNX Runtime 1.28.2, from Microsoft's release.
        private const string RuntimeHash = "1becbd71adbf49609d33195e29c9214969db3c3de69c81425bebe5a4b69aef97";
        private const string ProviderHash = "2e3a2a3903f1d4b1b15cd6887593ed2f269cd2b24e3d729fead45406ec9a25ac";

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
            request.UserAgent = "LucyAI/1.13.0";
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
            Runtime(root, "onnxruntime.dll", RuntimeSize, RuntimeHash, token);
            Runtime(root, "onnxruntime_providers_shared.dll", ProviderSize, ProviderHash, token);
            PrepareEars(root, token);
            string folder = Path.Combine(root, "models", "decision");
            Fetch(Mini + "tokenizer.json", Path.Combine(folder, "tokenizer.json"), 17082913, TokenHash,
                  token, n => progress((int)(n * 12 / 17082913)));
            Fetch(Mini + "onnx/model_quantized.onnx", Path.Combine(folder, "model_quantized.onnx"), 118308126, ModelHash,
                  token, n => progress(12 + (int)(n * 68 / 118308126)));
            // 1.13: reads the screen. PP-OCRv6 small by PaddlePaddle, Apache-2.0.
            folder = Path.Combine(root, "models", ScreenReader.Folder);
            Fetch(Paddle + "PP-OCRv6_small_det_onnx/resolve/28fe5895c24fd108c19eb3e8479f4ab385fbfc62/inference.onnx", Path.Combine(folder, ScreenReader.Finder),
                  ScreenReader.FinderSize, "d73e0058b7a8086bbd57f3d10b8bcd4ff95363f67e06e2762b5e814fe9c9410e", token, n => progress(80 + (int)(n * 6 / ScreenReader.FinderSize)));
            Fetch(Paddle + "PP-OCRv6_small_rec_onnx/resolve/b8f84f0b80c529de40b4fbb3544b84fa7233a513/inference.onnx", Path.Combine(folder, ScreenReader.Words),
                  ScreenReader.WordsSize, "5435fd747c9e0efe15a96d0b378d5bd157e9492ed8fd80edf08f30d02fa24634", token, n => progress(86 + (int)(n * 13 / ScreenReader.WordsSize)));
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
            new object[] { "sherpa-onnx-c-api.dll", (int)SherpaSize, "f14df8688ed285bc9c006c3c1272eacd2e02a4840bac956517ab5d7b69ec26ba" },
            new object[] { "encoder.onnx", 4807159, "1e721676515bcd42a186979733981213c66c80db680e1cc582dfedf3be76e678" },
            new object[] { "decoder.onnx", 277985, "e40ff43297abe815e8898494c17e71bba2152d9d40fa3eb803f75d0f7533329a" },
            new object[] { "joiner.onnx", 163380, "eae9da0c7e1e6c6a3f4cc42d167899c388f6c6701b94cb96320e4f55df79624c" },
            new object[] { "tokens.txt", 5006, "fd2ded4050a55d2b1578870ba8697d02371980217806b7558bd0a5cc60f3ba53" },
            new object[] { "vad.onnx", 1250932, "59892301a48e373121ff29ef512598b4e5ff7ebba1a461e05d490fb3c21b354b" },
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

        // Speech recognition: Parakeet Ultra (CC-BY-4.0), trained by Moondream from NVIDIA Parakeet TDT 0.6B v3, 25 European languages, converted for sherpa-onnx.
        private const string Parakeet = "https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-ultra-int8/resolve/4b0343cafa24552cee726dedd0c36d7aaf97d87d/";
        internal static void AddSpeech(string root, CancellationToken token, Action<int> progress)
        {
            if (!Ears.Small(root))
            {
                Runtime(root, "onnxruntime.dll", RuntimeSize, RuntimeHash, token);
                PrepareEars(root, token);
            }
            string folder = Path.Combine(root, "models", SherpaEars.Speech);
            // Leftovers of a download that Windows interrupted.
            if (Directory.Exists(folder)) foreach (string part in Directory.GetFiles(folder, "*.part")) try { File.Delete(part); } catch (IOException) { }
            Fetch(Parakeet + "tokens.txt", Path.Combine(folder, "tokens.txt"), 93939, "d58544679ea4bc6ac563d1f545eb7d474bd6cfa467f0a6e2c1dc1c7d37e3c35d", token, delegate { });
            Fetch(Parakeet + "bpe.vocab", Path.Combine(folder, "bpe.vocab"), 117408, "41d5e71b3591642eff088151efd7acd4e750124cc0054c8ba9fa3245187a4804", token, delegate { });
            Fetch(Parakeet + "joiner.int8.onnx", Path.Combine(folder, "joiner.int8.onnx"), 6355277,
                  "8a71aaccfdba3d451775507a889afd2257d2e754463fd81095a8c8f290f924c2", token, delegate { });
            Fetch(Parakeet + "decoder.int8.onnx", Path.Combine(folder, "decoder.int8.onnx"), 11845274,
                  "1fab98fe6c12aded87d2da66272cc9e148d0a0044ce3850a12fe56302ec4a922", token, n => progress((int)(n * 3 / 11845274)));
            Fetch(Parakeet + "encoder.int8.onnx", Path.Combine(folder, "encoder.int8.onnx"), 653312951,
                  "11c856ea0e80397aeff33bdb14ff80e7adf67d331da1797626a9c57b16aa1250", token, n => progress(3 + (int)(n * 97 / 653312951)));
            // The model of 1.11 is not needed any more: 670 MB back. If it is in use, the next start of the listening process no longer opens it.
            string old = Path.Combine(root, "models", SherpaEars.OldSpeech);
            if (Directory.Exists(old)) foreach (string file in SherpaEars.OldSpeechFiles)
                try { File.Delete(Path.Combine(old, file)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        // Lucy's voice: Supertonic 3 by Supertone (weights OpenRAIL-M, code MIT), 31 languages, converted for sherpa-onnx.
        private const string Supertonic = "https://huggingface.co/csukuangfj2/sherpa-onnx-supertonic-3-tts-int8-2026-05-11/resolve/cca5a0e6c96e1d2c720986bf7e75fcc81dee3ae4/";
        private static readonly object[][] VoiceFiles = {
            new object[] { "tts.json", 8253, "42078d3aef1cd43ab43021f3c54f47d2d75ceb4e75f627f118890128b06a0d09" },
            new object[] { "unicode_indexer.bin", 262144, "8402ca48e5189a8950138580b0fff64db6f072f24ac07cd54ba8b2fbb9883b30" },
            new object[] { "voice.bin", 517168, "67d5209b0ee8ce6c74105ffbe12fe6a7628aea3b4ba2fcb308a4a67938a93ce8" },
            new object[] { "duration_predictor.int8.onnx", 3700147, "c3eb91414d5ff8a7a239b7fe9e34e7e2bf8a8140d8375ffb14718b1c639325db" },
            new object[] { "vocoder.int8.onnx", 25991073, "e923d60f53f95eb1ce235f1dc33ec56d9c057823c96fa6f8acf98f32b0da6152" },
            new object[] { "text_encoder.int8.onnx", 36416150, "c7befd5ea8c3119769e8a6c1486c4edc6a3bc8365c67621c881bbb774b9902ff" },
            new object[] { "vector_estimator.int8.onnx", 78400833, "20cd86fa5c6effedfda0e7cffe5b0569ca401c440a0c3a1d72bf39286c0db3fd" },
        };

        internal static void AddVoice(string root, CancellationToken token, Action<int> progress)
        {
            if (!Ears.Library(root))
            {
                Runtime(root, "onnxruntime.dll", RuntimeSize, RuntimeHash, token);
                PrepareEars(root, token);
            }
            long all = 0, done = 0;
            foreach (var file in VoiceFiles) all += (int)file[1];
            foreach (var file in VoiceFiles)
            {
                long before = done;
                Fetch(Supertonic + (string)file[0], Path.Combine(root, "models", Speaking.Folder, (string)file[0]), (int)file[1], (string)file[2], token,
                      n => progress((int)((before + n) * 100 / all)));
                done += (int)file[1];
            }
        }

        // Opt-in models, each with its own llama-server. Existing server configurations stay as they are.
        // model: null for the best one on this PC. replace: also when another one is installed.
        internal static void AddChat(string root, CancellationToken token, Action<int> progress, ModelChoice.Model model = null, bool replace = false)
        {
            Add(root, "llm.json", model ?? ModelChoice.Best(ModelChoice.Words, Hardware.Current), null, replace, token, progress);
        }

        // 1.13: lets the model that talks look at pictures too (Sight). It starts again with the new file at the next request.
        internal static void AddSight(string root, CancellationToken token, Action<int> progress)
        {
            var projector = Sight.Missing(root);
            if (projector == null) throw new IOException();
            string place = Sight.Place(projector);
            Fetch(projector.Url, Path.Combine(root, place), projector.Size, projector.Hash, token, n => progress((int)(n * 95 / projector.Size)));
            if (!Engine.Set(Path.Combine(root, "models", "llm.json"), "mmproj", place)) throw new IOException();
            Engine.Tune(root, "llm.json", token);
            progress(100);
        }

        // Chooses the steps: a decision model fine-tuned from Qwen 3.5 0.8B (Apache-2.0).
        internal static void AddSteps(string root, CancellationToken token, Action<int> progress, ModelChoice.Model model = null, bool replace = false)
        {
            Add(root, NativeDecision.ConfigName, model ?? ModelChoice.Best(ModelChoice.Steps, Hardware.Current), "decision", replace, token, progress);
        }

        // The old model keeps answering until the new one is complete.
        private static void Add(string root, string name, ModelChoice.Model model, string kind, bool replace, CancellationToken token, Action<int> progress)
        {
            string config = Path.Combine(root, "models", name);
            if (File.Exists(config) && !replace) throw new IOException();
            string server = PrepareEngine(root, token, n => progress(n * 2 / 100));
            Fetch(model.Url, Path.Combine(root, "models", "llm", model.File), model.Size, model.Hash, token, n => progress(2 + (int)(n * 96 / model.Size)));
            var entry = MiniJson.Map("url", "http://127.0.0.1:" + Engine.FreePort() + "/v1", "model", model.Alias,
                "server", server, "gguf", @"models\llm\" + model.File, "ctx", LocalModel.DefaultCtx);
            if (model.Quiet) entry["reasoning"] = "off";
            if (kind != null) entry["kind"] = kind;
            string json = MiniJson.Write(entry);
            string tmp = config + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                token.ThrowIfCancellationRequested();
                if (File.Exists(config)) File.Replace(tmp, config, null); else File.Move(tmp, config);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
            progress(99);
            Engine.Tune(root, name, token);
            // The decision model just moved to the card, or left it: the writing model has another amount of room.
            if (kind != null && Engine.Pending(root, "llm.json")) Engine.Tune(root, "llm.json", token);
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

        // Runs on an engine Lucy installed, not on a server the user chose.
        internal static bool Managed(string root, string name)
        {
            return Ours.IsMatch(MiniJson.Str(Engine.Read(Path.Combine(root, "models", name)), "server") ?? "");
        }

        // A model installed by an older Lucy, still on the engine of that time.
        internal static bool EngineOld(string root, string name)
        {
            string server = MiniJson.Str(Engine.Read(Path.Combine(root, "models", name)), "server");
            return Managed(root, name) && !String.Equals(server, EnginePath, StringComparison.OrdinalIgnoreCase);
        }

        // Moves the installed models to this version's engine and compares card and processor again. Servers in use keep
        // running from the old folder until they stop. A server the user chose is never touched.
        internal static void UpdateEngine(string root, CancellationToken token, Action<int> progress, bool again = false)
        {
            var names = new[] { NativeDecision.ConfigName, "llm.json" }.Where(n => EngineOld(root, n)).ToList();
            if (names.Count > 0) PrepareEngine(root, token, n => progress(n * 3 / 10));
            foreach (string name in names)
                if (!Engine.Set(Path.Combine(root, "models", name), "server", EnginePath)) throw new IOException();
            foreach (string name in new[] { NativeDecision.ConfigName, "llm.json" })
            {
                progress(name == NativeDecision.ConfigName ? 30 : 60);
                if (again && Managed(root, name) || Engine.Pending(root, name)) Engine.Tune(root, name, token);
                token.ThrowIfCancellationRequested();
            }
            progress(100);
        }
    }
}
