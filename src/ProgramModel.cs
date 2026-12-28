using System;
using System.Windows.Threading;

namespace LucyAI
{
    // 1.7: the local model runs only while it is needed. It starts with the first request that wants it and
    // gives its memory back (about 1.5 GB with Qwen 2B) after a quiet spell.
    internal sealed partial class Program
    {
        internal static readonly TimeSpan ModelIdle = TimeSpan.FromMinutes(10);
        private DispatcherTimer modelIdle;

        private bool StartModel()
        {
            if (disposed || brain.Active || !voice.Planner) return false;
            if (modelIdle == null)
            {
                modelIdle = new DispatcherTimer { Interval = ModelIdle };
                modelIdle.Tick += delegate {
                    if (voice.Active || mission != null || Jobs.Busy) return; // Still in use: look again later.
                    modelIdle.Stop();
                    localModel.Stop();
                    NativeBrain.Forget();
                };
            }
            modelIdle.Stop();
            modelIdle.Start();
            return localModel.Start();
        }
    }
}
