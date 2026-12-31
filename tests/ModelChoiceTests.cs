using System;
using System.IO;
using System.Linq;

namespace LucyAI
{
    // 1.13: which models are offered on which PC, and when a better one is proposed.
    internal static class ModelChoiceTests
    {
        private static Hardware Pc(double ram, double card)
        {
            var pc = new Hardware { Cores = 4, Threads = 8, RamGb = ram };
            if (card > 0) pc.Adapters.Add(new Hardware.Adapter { DedicatedGb = card, SharedGb = ram / 2 });
            return pc;
        }

        private static string Words(double ram, double card) { return ModelChoice.Best(ModelChoice.Words, Pc(ram, card)).Alias; }

        internal static void Run(Action<bool, string> check)
        {
            check(Words(0, 0) == "qwen3.5-2b" && Words(3.9, 0) == "qwen3.5-2b", "models: little or unknown memory, the lightest");
            check(Words(5.9, 0) == "gemma-4-e2b" && Words(31.8, 0) == "gemma-4-e2b" && Words(7.9, 0) == "gemma-4-e2b" && Words(7.9, 1.95) == "gemma-4-e2b" , "models: on the processor the quick one, whatever the memory");
            check(Words(15.8, 7.8) == "gemma-4-e2b" && Words(15.8, 11.8) == "gemma-4-e4b" && Words(31.8, 15.8) == "gemma-4-12b" && Words(3.9, 15.8) != "gemma-4-12b", "models: cards of 8, 12 and 16 GB");
            Func<int, double, double, string> steps = (cores, ram, card) => { var pc = Pc(ram, card); pc.Cores = cores; return ModelChoice.Best(ModelChoice.Steps, pc).Alias; };
            check(steps(4, 15.8, 0) == "d3-lite" && steps(8, 7.9, 0) == "d3-lite" && steps(8, 15.8, 0) == "d3-nano" && steps(4, 7.9, 5.9) == "d3-nano", "models: the one that chooses the steps");
            foreach (double card in new[] { 7.8, 11.8, 15.8 })
                check(ModelChoice.Best(ModelChoice.Steps, Pc(15.8, card)).Gb + ModelChoice.Best(ModelChoice.Words, Pc(15.8, card)).Gb <= card - 1, "models: both fit on a card of " + card);
            foreach (var table in new[] { ModelChoice.Steps, ModelChoice.Words })
            {
                check(table.All(m => m.Hash.Length == 64 && m.Url.StartsWith("https://huggingface.co/", StringComparison.Ordinal) && m.Url.Contains("/resolve/") && !m.Url.Contains("/main/") && m.File.EndsWith(".gguf", StringComparison.Ordinal)),
                    "models: pinned addresses");
                check(table.Select(m => m.File).Distinct().Count() == table.Length, "models: one file name each");
            }
            string root = Path.Combine(Path.GetTempPath(), "lucy-choice-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root, "models"));
            try
            {
                string file = Path.Combine(root, "models", "llm.json");
                Action<string> has = gguf => File.WriteAllText(file, "{\"url\":\"http://127.0.0.1:8123/v1\",\"model\":\"x\",\"server\":\"tools\\\\a\\\\llama-server.exe\",\"gguf\":\"models\\\\llm\\\\" + gguf + "\"}");
                has("Qwen3.5-2B-Q4_K_M.gguf");
                check(ModelChoice.Upgrade(root, "llm.json", ModelChoice.Words, Pc(7.9, 0)).Alias == "gemma-4-e2b", "models: a better one for Qwen users");
                check(ModelChoice.Upgrade(root, "llm.json", ModelChoice.Words, Pc(3.9, 0)) == null, "models: nothing better on a small PC");
                has("gemma-4-12B-it-qat-UD-Q4_K_XL.gguf");
                check(ModelChoice.Upgrade(root, "llm.json", ModelChoice.Words, Pc(7.9, 0)) == null, "models: never a step down");
                has("mine.gguf");
                check(ModelChoice.Upgrade(root, "llm.json", ModelChoice.Words, Pc(63, 23)) == null, "models: the user's own model is left alone");
            }
            finally { Directory.Delete(root, true); }
        }
    }
}
