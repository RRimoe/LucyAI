using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace LucyAI
{
    // 1.13: when the graphics card may be used, and how Lucy goes back to the processor.
    internal static class EngineTests
    {
        private static Engine.Reading Made(double seconds, double yes = .9, string error = null, bool right = true)
        {
            return new Engine.Reading { Seconds = seconds, Error = error, Right = right,
                Choices = new List<Dictionary<string, double>> { new Dictionary<string, double> { { "yes", yes }, { "no", 1 - yes } } } };
        }

        // The readings are given in the order in which the test asks for them.
        private static Engine.Outcome Choose(string order, params Engine.Reading[] readings)
        {
            var asked = new List<string>();
            var result = Engine.Choose(use => { asked.Add(use.ToString().Substring(0, 1)); return readings[asked.Count - 1]; });
            return String.Join("", asked) == order ? result : new Engine.Outcome { Why = "asked " + String.Join("", asked) };
        }

        internal static void Run(Action<bool, string> check)
        {
            Func<Engine.Outcome, Engine.Use, string, bool> says = (o, use, why) => o.Use == use && o.Why == why;
            var clear = Choose("PC", Made(10), Made(4, .88));
            check(says(clear, Engine.Use.Card, "ok") && clear.Fast, "engine: a much faster card, one timing each");
            var close = Choose("PCHCP", Made(10), Made(9.8), Made(11), Made(9.9), Made(10.2));
            check(says(close, Engine.Use.Card, "ok") && !close.Fast && Math.Abs(close.Cpu.Seconds - 10.1) < .01, "engine: a small gain is timed twice and is enough");
            check(says(Choose("PCHCP", Made(10), Made(9.8), Made(14), Made(11), Made(10)), Engine.Use.Processor, "slower"), "engine: a small gain that the second timing denies");
            check(says(Choose("PCHCP", Made(10), Made(10), Made(14), Made(10), Made(10)), Engine.Use.Card, "ok"), "engine: at equal speed the card leaves the processor free");
            check(says(Choose("PCH", Made(10), Made(15), Made(7)), Engine.Use.Helper, "ok"), "engine: a small card helps with the long texts");
            check(says(Choose("PCH", Made(10), Made(20), Made(13)), Engine.Use.Processor, "slower"), "engine: a slow card");
            check(says(Choose("PCH", Made(10), Made(1, .2), Made(1, Double.NaN)), Engine.Use.Processor, "wrong"), "engine: a fast card with wrong answers");
            check(says(Choose("PCH", Made(10), Made(0, .9, "server"), Made(1, .9, null, false)), Engine.Use.Processor, "failed"), "engine: a card that fails");
            check(says(Choose("PCH", Made(10), Made(0, .9, "timeout"), Made(0, .9, "timeout")), Engine.Use.Processor, "slower"), "engine: a card that never ends is a slow card");
            check(says(Choose("PCH", Made(10), Made(0, .9, "server"), Made(6)), Engine.Use.Helper, "ok"), "engine: no room for the model, still a help");
            check(says(Choose("PCHCP", Made(10), Made(9), Made(20), Made(9, .2), Made(10)), Engine.Use.Processor, "wrong"), "engine: right once and wrong the second time");
            check(says(Choose("PCHCP", Made(10), Made(9), Made(20), Made(9), Made(0, .9, "timeout")), Engine.Use.Processor, "cpu"), "engine: the processor that fails the second time");
            check(says(Choose("P", Made(1, .9, "timeout")), Engine.Use.Processor, "cpu"), "engine: no comparison, no card");
            check(Engine.Listed("Available devices:\r\n  Vulkan0: NVIDIA GeForce MX150 (2048 MiB, 1720 MiB free)\r\n").Single() == "Vulkan0: NVIDIA GeForce MX150 (2048 MiB, 1720 MiB free)" &&
                  Engine.Listed("Available devices:\n  (none)\n").Count == 0, "engine: the cards it can drive");
            check(Engine.Holds("Purple.", "1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20") && !Engine.Holds("purple", "@@@@") && !Engine.Holds("red", "8, 9"), "engine: known answers");
            check(Engine.Rooms().Contains("Room 27: the walls are purple.") && Engine.Rooms().Split('\n').Count(l => l.Contains("purple")) == 1, "engine: one right answer");
            check(Enumerable.Range(0, 4).All(i => Engine.Options(i).Count == 30), "engine: distinct options");

            string root = Path.Combine(Path.GetTempPath(), "lucy-engine-" + Guid.NewGuid().ToString("N")), file = Path.Combine(root, "models", "llm.json");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                Directory.CreateDirectory(Path.Combine(root, "tools", "llama-b1"));
                File.WriteAllText(Path.Combine(root, "tools", "llama-b1", "llama-server.exe"), "");
                File.WriteAllText(Path.Combine(root, "models", "m.gguf"), "");
                File.WriteAllText(file, "{\"url\":\"http://127.0.0.1:8099/v1\",\"model\":\"m\",\"server\":\"tools\\\\llama-b1\\\\llama-server.exe\",\"gguf\":\"models\\\\m.gguf\",\"ctx\":4096}");
                var local = new LocalModel(root);
                check(local.Load().Gpu == null && !LocalModel.Arguments(local.Load()).Contains("--device"), "engine: an older file is left alone");
                check(Engine.Pending(root, "llm.json"), "engine: never compared");
                check(Engine.Tune(root, "llm.json", CancellationToken.None) == false && local.Load().Gpu == false && !local.Gpu && Engine.Explain(root, "llm.json").Contains("proces"), "engine: an engine without a usable card stays on the processor, and says so");
                check(!Engine.Pending(root, "llm.json") && LocalModel.Arguments(local.Load()).Contains("--device none"), "engine: compared once");
                check(Engine.Set(file, "gpu", true, "fast", true, "why", "ok", "tuned", "x") && local.Load().Gpu == true && local.Gpu && Engine.Pending(root, "llm.json") && LocalModel.Arguments(local.Load()).Contains("--fit-target ") && !LocalModel.Arguments(local.Load()).Contains("--device"), "engine: another card, another test");
                string steps = Path.Combine(root, "models", NativeDecision.ConfigName);
                File.WriteAllText(steps, File.ReadAllText(file).Replace("8099", "8098").Replace("\"ctx\"", "\"kind\":\"decision\",\"ctx\""));
                check(Engine.OnCard(root) != null && Engine.OnCard(root).Decision, "engine: the decision model is on the card");
                check(Engine.Distrust(steps) && Engine.OnCard(root) == null, "engine: and off it after a crash");
                File.Delete(steps);
                var tight = new LocalModelConfig { Gguf = "m", Gpu = true, SmallCard = true, Reserve = 1300 };
                check(LocalModel.Arguments(tight).Contains("--fit-target 1812"), "engine: room for the decision model");
                var lite = new LocalModelConfig { Decision = true, Model = NativeDecision.Adapted, Gguf = Path.Combine(root, ModelChoice.Steps[0].File) };
                check(LocalModel.Adapter(root, lite) == null, "adapter: missing file, the model works alone");
                Directory.CreateDirectory(Path.Combine(root, "resources"));
                File.WriteAllText(Path.Combine(root, LocalModel.AdapterFile), "");
                check(LocalModel.Adapter(root, lite) != null && LocalModel.Adapter(root, new LocalModelConfig { Decision = true, Model = NativeDecision.Adapted, Gguf = Path.Combine(root, ModelChoice.Steps[1].File) }) == null, "adapter: only for the model it was trained on");
                var named = lite.Copy();
                named.Model = "mine";
                check(LocalModel.Adapter(root, named) == null, "adapter: never where nobody would switch it off");
                check(LocalModel.Arguments(lite).Contains("--lora \""), "adapter: travels with Lucy");
                string details = Engine.Report(root);
                check(details.Contains("m.gguf: card, ok") && !details.Contains(root) && !details.Contains(Environment.UserName + "\\"), "engine: details to copy, without folders");
                check(Engine.Set(file, "helper", true, "fast", false) && !local.Gpu && LocalModel.Arguments(local.Load()).Contains("-ngl 0 --fit off") && Engine.Explain(root, "llm.json") != null, "engine: the card as a helper");
                check(Engine.Distrust(file) && local.Load().Gpu == false && File.ReadAllText(file).Contains("\"tuned\":\"x\"") && local.Load().Model == "m", "engine: back to the processor after a crash");
                check(Directory.GetFiles(Path.GetDirectoryName(file)).Length == 2, "engine: no temporary files left");
                Engine.Set(file, "server", "tools\\mine\\llama-server.exe", "tuned", "x");
                check(!Engine.Pending(root, "llm.json") && !ModelStore.EngineOld(root, "llm.json"), "engine: a server the user chose is left alone");
                check(!Engine.Set(Path.Combine(root, "models", "none.json"), "gpu", true) && Engine.Explain(root, "none.json") == null && !Engine.Pending(root, "none.json"), "engine: nothing installed");
            }
            finally { try { Directory.Delete(root, true); } catch (Exception) { } }
        }

        // bin\Tests.exe --engine <empty folder>: the real engine and models, installed and compared as on a user's PC.
        internal static void Measure(string folder)
        {
            NativeBrain.LogFile = null;
            string root = Path.GetFullPath(folder);
            Console.WriteLine("{0}, ARM {1}, {2}", Hardware.Current, Hardware.Arm, ModelStore.EnginePath);
            ModelStore.AddSteps(root, CancellationToken.None, delegate { });
            ModelStore.AddChat(root, CancellationToken.None, delegate { });
            foreach (string name in new[] { NativeDecision.ConfigName, "llm.json" })
            {
                var local = new LocalModel(root, name);
                Console.WriteLine(File.ReadAllText(local.ConfigPath));
                foreach (Engine.Use use in Enum.GetValues(typeof(Engine.Use)))
                {
                    var reading = Engine.Try(local.Load(), use, CancellationToken.None);
                    Console.WriteLine("ENGINE {0} {1}: {2:F1}s error={3} right={4} layers={5} best={6}", name, use, reading.Seconds, reading.Error ?? "no", reading.Right, reading.Layers,
                        String.Join(",", reading.Choices.Select(c => c.OrderByDescending(o => o.Value).First().Key)));
                }
            }
            foreach (string name in new[] { NativeDecision.ConfigName, "llm.json" }) { Engine.Tune(root, name, CancellationToken.None); Console.WriteLine(Engine.Explain(root, name)); }
            Console.WriteLine(Engine.Report(root));
            Console.WriteLine("graphics module present: " + File.Exists(Path.Combine(root, Path.GetDirectoryName(ModelStore.EnginePath), "ggml-vulkan.dll")));
        }
    }
}
