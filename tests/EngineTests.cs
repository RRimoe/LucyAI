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
        private static Engine.Reading Made(double seconds, double yes, string error = null, bool right = true)
        {
            return new Engine.Reading { Seconds = seconds, Error = error, Right = right,
                Choices = new List<Dictionary<string, double>> { new Dictionary<string, double> { { "yes", yes }, { "no", 1 - yes } } } };
        }

        internal static void Run(Action<bool, string> check)
        {
            var cpu = Made(10, .9);
            check(Engine.Prefer(cpu, Made(5, .88)), "engine: a faster card with the same answers");
            check(!Engine.Prefer(cpu, Made(9, .9)), "engine: a card that is hardly faster is not worth it");
            check(!Engine.Prefer(cpu, Made(1, .2)) && !Engine.Prefer(cpu, Made(1, Double.NaN)), "engine: a fast card with wrong answers");
            check(!Engine.Prefer(cpu, Made(1, .9, "server")) && !Engine.Prefer(cpu, null) && !Engine.Prefer(cpu, Made(1, .9, null, false)), "engine: a card that fails");
            check(!Engine.Prefer(Made(1, .9, "timeout"), Made(1, .9)), "engine: no comparison, no card");
            check(Engine.Holds("Purple.", "1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20") && !Engine.Holds("purple", "@@@@") && !Engine.Holds("red", "8, 9"), "engine: known answers");
            check(Engine.Rooms().Contains("Room 27: the walls are purple.") && Engine.Rooms().Split('\n').Count(l => l.Contains("purple")) == 1, "engine: one right answer");
            check(Enumerable.Range(0, 4).All(i => Engine.Options(i).Count == 30), "engine: distinct options");

            string root = Path.Combine(Path.GetTempPath(), "lucy-engine-" + Guid.NewGuid().ToString("N")), file = Path.Combine(root, "models", "llm.json");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                Directory.CreateDirectory(Path.Combine(root, "tools", "llama-x"));
                File.WriteAllText(Path.Combine(root, "tools", "llama-x", "llama-server.exe"), "");
                File.WriteAllText(Path.Combine(root, "models", "m.gguf"), "");
                File.WriteAllText(file, "{\"url\":\"http://127.0.0.1:8099/v1\",\"model\":\"m\",\"server\":\"tools\\\\llama-x\\\\llama-server.exe\",\"gguf\":\"models\\\\m.gguf\",\"ctx\":4096}");
                var local = new LocalModel(root);
                check(local.Load().Gpu == null && !LocalModel.Arguments(local.Load()).Contains("--device"), "engine: an older file is left alone");
                check(Engine.Pending(root, "llm.json"), "engine: never compared");
                check(Engine.Tune(root, "llm.json", CancellationToken.None) == false && local.Load().Gpu == false && !local.Gpu, "engine: a build without graphics support stays on the processor");
                check(!Engine.Pending(root, "llm.json") && LocalModel.Arguments(local.Load()).Contains("--device none"), "engine: compared once");
                check(Engine.Save(file, true, "x") && local.Load().Gpu == true && local.Gpu && Engine.Pending(root, "llm.json") && LocalModel.Arguments(local.Load()).Contains("--fit-target ") && !LocalModel.Arguments(local.Load()).Contains("--device"), "engine: another card, another test");
                string steps = Path.Combine(root, "models", NativeDecision.ConfigName);
                File.WriteAllText(steps, File.ReadAllText(file).Replace("8099", "8098").Replace("\"ctx\"", "\"kind\":\"decision\",\"ctx\""));
                check(Engine.OnCard(root) != null && Engine.OnCard(root).Decision, "engine: the decision model is on the card");
                check(Engine.Distrust(steps) && Engine.OnCard(root) == null, "engine: and off it after a crash");
                File.Delete(steps);
                var tight = new LocalModelConfig { Gguf = "m", Gpu = true, SmallCard = true, Reserve = 1300 };
                check(LocalModel.Arguments(tight).Contains("--fit-target 1812"), "engine: room for the decision model");
                check(Engine.Distrust(file) && local.Load().Gpu == false && File.ReadAllText(file).Contains("\"tuned\":\"x\"") && local.Load().Model == "m", "engine: back to the processor after a crash");
                check(Directory.GetFiles(Path.GetDirectoryName(file)).Length == 2, "engine: no temporary files left");
                check(!Engine.Save(Path.Combine(root, "models", "none.json"), true, null) && !Engine.Pending(root, "none.json"), "engine: nothing installed");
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
                foreach (bool gpu in new[] { false, true })
                {
                    var reading = Engine.Try(local.Load(), gpu, CancellationToken.None);
                    Console.WriteLine("ENGINE {0} card={1}: {2:F1}s error={3} right={4} best={5}", name, gpu, reading.Seconds, reading.Error ?? "no", reading.Right,
                        String.Join(",", reading.Choices.Select(c => c.OrderByDescending(o => o.Value).First().Key)));
                }
            }
            Console.WriteLine("graphics module present: " + File.Exists(Path.Combine(root, Path.GetDirectoryName(ModelStore.EnginePath), "ggml-vulkan.dll")));
        }
    }
}
