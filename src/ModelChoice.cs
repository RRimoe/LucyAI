using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace LucyAI
{
    // 1.13: which models Lucy offers on this PC. The tables go from the lightest to the best; the best one that leaves
    // room for Windows and for the other model wins. Measurements and reasons: docs/MODELS.md.
    internal static class ModelChoice
    {
        internal sealed class Model
        {
            internal string Name, Alias, Url, Hash;
            internal long Size;
            internal double Gb; // Memory while it works: weights that are read every time, context and buffers.
            internal double Ram, Card; // The least PC memory, or memory of the graphics card, it is offered with. 0: not on that side.
            internal int Cores; // The least physical cores when it works on the processor.
            internal bool Quiet; // Thinks unless told not to.
            internal string File { get { return Url.Substring(Url.LastIndexOf('/') + 1); } }
            // As shown to the user: the engine is another 31 MB.
            internal string Download { get { return ((Size + 31258848) / 1e9).ToString("F1", Lang.English ? System.Globalization.CultureInfo.InvariantCulture : new System.Globalization.CultureInfo("it-IT")) + " GB"; } }
        }

        internal static readonly Model[] Steps = {
            new Model { Name = "d3-lite", Alias = "d3-lite", Size = 1082017408, Gb = 1.1, Hash = "14e1d3ad398bdc245b5afe42e4e2a90e12b17fac699d3ab28c3b7632aaacc827",
                Url = "https://huggingface.co/ggml-org/vllm-d3-lite-GGUF/resolve/0d544132bc35075d6346013f56454ea6dc19e640/vllm-d3-lite-Q8_0.gguf" },
            // More steps right and half the questions to the user, but over twice the time: a graphics card, or many cores.
            new Model { Name = "d3-nano", Alias = "d3-nano", Size = 2552358496, Gb = 3.1, Ram = 15, Cores = 6, Card = 5.5, Hash = "a4d7563d9622a4c34cc7276a3381c3e27a25bbf8d4c0f5ee2f1404fc89ce2ab9",
                Url = "https://huggingface.co/ggml-org/vllm-d3-nano-GGUF/resolve/f2256dfaff5b8337e8bf67ca064aeef18ee14a79/vllm-d3-nano-Q8_0.gguf" },
        };

        // The limits for a card count d3-nano next to the model that writes: both have to fit.
        internal static readonly Model[] Words = {
            new Model { Name = "Qwen 3.5 2B", Alias = "qwen3.5-2b", Size = 1280835840, Gb = 1.9, Hash = "aaf42c8b7c3cab2bf3d69c355048d4a0ee9973d48f16c731c0520ee914699223",
                Url = "https://huggingface.co/unsloth/Qwen3.5-2B-GGUF/resolve/f6d5376be1edb4d416d56da11e5397a961aca8ae/Qwen3.5-2B-Q4_K_M.gguf" },
            new Model { Name = "Gemma 4 E2B", Alias = "gemma-4-e2b", Size = 2620370976, Gb = 3, Ram = 5.5, Quiet = true, Hash = "e531007218dfab990486a5de7676a6932d6ea8dea233d1f698d7c21cf8a16889",
                Url = "https://huggingface.co/unsloth/gemma-4-E2B-it-qat-GGUF/resolve/66a399f68ddd113b06dff02fca9523e55465d11d/gemma-4-E2B-it-qat-UD-Q4_K_XL.gguf" },
            // Better at conversation and at ignoring orders hidden in a page, but on a processor three times slower than E2B.
            new Model { Name = "Gemma 4 E4B", Alias = "gemma-4-e4b", Size = 4215695776, Gb = 5, Card = 11, Quiet = true, Hash = "df0fd4ee07072c607c29a0a1cb4f98918426cca12f45a2776bdd6ee6d09a4de3",
                Url = "https://huggingface.co/unsloth/gemma-4-E4B-it-qat-GGUF/resolve/8c5a9e4fd5482e2be20fe0bf013b4c262a8f4265/gemma-4-E4B-it-qat-UD-Q4_K_XL.gguf" },
            new Model { Name = "Gemma 4 12B", Alias = "gemma-4-12b", Size = 6716356800, Gb = 8, Card = 15, Quiet = true, Hash = "90fd44e29e0d7cffeb0fd00dc73cfdab9ed0b0e95306ecf7821ea634c940c370",
                Url = "https://huggingface.co/unsloth/gemma-4-12B-it-qat-GGUF/resolve/980b060c40a8539ac159e0501a3e0f66a6365af3/gemma-4-12B-it-qat-UD-Q4_K_XL.gguf" },
        };

        internal static Model Best(Model[] table, Hardware pc)
        {
            double card = pc.Best == null ? 0 : pc.Best.DedicatedGb;
            return table.Last(m => m == table[0] || (m.Ram > 0 && pc.RamGb >= m.Ram && pc.Cores >= m.Cores) || (m.Card > 0 && card >= m.Card && pc.RamGb >= 7));
        }

        internal static Model Known(Model[] table, string gguf)
        {
            return gguf == null ? null : table.FirstOrDefault(m => String.Equals(m.File, Path.GetFileName(gguf), StringComparison.OrdinalIgnoreCase));
        }

        // The better model for a user who has an older or lighter one, or null. A model Lucy did not install is the user's choice.
        internal static Model Upgrade(string root, string name, Model[] table, Hardware pc)
        {
            var config = new LocalModel(root, name).Load();
            var mine = config == null ? null : Known(table, config.Gguf);
            var best = Best(table, pc);
            return mine != null && Array.IndexOf(table, best) > Array.IndexOf(table, mine) ? best : null;
        }
    }
}
