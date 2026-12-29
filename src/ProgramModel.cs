using System;
using System.Windows.Threading;

namespace LucyAI
{
    // 1.7: the local models run only while they are needed and give their memory back after a quiet spell.
    // The decision model (about 1.1 GB) starts with the first request that needs it; with it installed, the
    // language model (about 1.5 GB) starts only when Lucy has something to say or write.
    internal sealed partial class Program
    {
        internal static readonly TimeSpan ModelIdle = TimeSpan.FromMinutes(10), WordsIdle = TimeSpan.FromMinutes(3);
        private readonly LocalModel stepsModel = new LocalModel(Voice.Root, NativeDecision.ConfigName);
        private DispatcherTimer modelIdle, wordsIdle;

        // The model that answers first: the decision model, or the language model alone.
        private bool StartModel()
        {
            if (disposed || brain.Active || !voice.Planner) return false;
            if (!NativeDecision.Configured) return StartWords();
            Rest(ref modelIdle, ModelIdle, stepsModel);
            return stepsModel.Start();
        }

        private bool StartWords()
        {
            if (disposed || !NativeBrain.Configured) return false;
            Rest(ref wordsIdle, NativeDecision.Configured ? WordsIdle : ModelIdle, localModel);
            return localModel.Start();
        }

        // Restarts the countdown to the moment the model gives its memory back.
        private void Rest(ref DispatcherTimer timer, TimeSpan quiet, LocalModel model)
        {
            if (timer == null)
            {
                var idle = timer = new DispatcherTimer();
                idle.Tick += delegate {
                    if (voice.Active || mission != null || Jobs.Busy) return; // Still in use: look again later.
                    idle.Stop();
                    model.Stop();
                    if (model == localModel) NativeBrain.Forget();
                };
            }
            timer.Stop();
            timer.Interval = quiet;
            timer.Start();
        }
    }
}
