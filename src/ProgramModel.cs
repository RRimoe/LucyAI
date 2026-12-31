using System;
using System.Linq;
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

        private const string EngineOffer = "offered";

        // 1.13: models installed by an older Lucy stay on an engine that only knows the processor until the user agrees to
        // the new one. Said once for each engine, together with the better models the window may offer.
        private void OfferEngine()
        {
            string root = Voice.Root;
            var files = new[] { NativeDecision.ConfigName, "llm.json" }.Where(n => ModelStore.EngineOld(root, n))
                .Select(n => System.IO.Path.Combine(root, "models", n)).ToList();
            if (files.Count == 0 || files.All(f => MiniJson.Str(Engine.Read(f), EngineOffer) == ModelStore.EngineTag)) return;
            var later = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) }; // After the welcome.
            later.Tick += delegate {
                later.Stop();
                if (disposed) return;
                foreach (string file in files) Engine.Set(file, EngineOffer, ModelStore.EngineTag);
                bool better = ModelChoice.Upgrade(root, "llm.json", ModelChoice.Words, Hardware.Current) != null ||
                    ModelChoice.Upgrade(root, NativeDecision.ConfigName, ModelChoice.Steps, Hardware.Current) != null;
                string text = Lang.T("C’è un motore nuovo per i modelli, che può usare anche la scheda grafica" + (better ? ", e un modello migliore per questo PC" : "") + ". Apri Modelli dal menu vicino all’orologio e premi «Ottimizza per questo PC».",
                    "There is a new engine for the models, which can also use the graphics card" + (better ? ", and a better model for this PC" : "") + ". Open Models from the tray menu and press “Tune for this PC”.");
                chat.Add(false, text);
                EventHandler open = null, closed = null;
                open = delegate { tray.BalloonTipClicked -= open; tray.BalloonTipClosed -= closed; OpenModels(false); };
                closed = delegate { tray.BalloonTipClicked -= open; tray.BalloonTipClosed -= closed; };
                tray.BalloonTipClicked += open;
                tray.BalloonTipClosed += closed;
                Notify(text);
            };
            later.Start();
        }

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
