using System;

namespace LucyAI
{
    // 1.13: the hardware tiers, with made-up PCs and the real one.
    internal static class HardwareTests
    {
        private static Hardware Pc(int cores, double ram, params double[] vram)
        {
            var pc = new Hardware { Cores = cores, Threads = cores * 2, RamGb = ram };
            foreach (double gb in vram) pc.Adapters.Add(new Hardware.Adapter { DedicatedGb = gb, SharedGb = ram / 2 });
            return pc;
        }

        internal static void Run(Action<bool, string> check)
        {
            check(new Hardware().Level == Hardware.Tier.Weak, "hardware: nothing known, the careful choice");
            check(Pc(2, 15.8).Level == Hardware.Tier.Weak && Pc(8, 3.9).Level == Hardware.Tier.Weak, "hardware: two cores or 4 GB");
            check(Pc(4, 7.9).Level == Hardware.Tier.Cpu && Pc(4, 7.9, .1).Level == Hardware.Tier.Cpu, "hardware: CPU, integrated graphics without memory to lend");
            check(Pc(8, 15.7, .5).Level == Hardware.Tier.SmallGpu && Pc(4, 7.9, 1.95).Level == Hardware.Tier.SmallGpu, "hardware: integrated with 16 GB, 2 GB card");
            check(Pc(6, 15.8, .1, 5.9).Level == Hardware.Tier.Gpu && Pc(6, 15.8, 7.8).Level == Hardware.Tier.Gpu, "hardware: the larger of two cards, 6 and 8 GB");
            check(Pc(8, 31.8, 11.8).Level == Hardware.Tier.BigGpu, "hardware: 12 GB");
            var here = Hardware.Read();
            check(here.RamGb > .5 && here.Cores >= 1 && here.Cores <= here.Threads, "hardware: this PC, " + here);
        }
    }
}
