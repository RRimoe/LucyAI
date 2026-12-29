using System;

namespace LucyAI
{
    // 1.9.1: texts need the writing model. Lucy says when it is missing and offers to fetch it, instead of
    // handing over the user's own words as if they were a finished text.
    internal sealed partial class Program
    {
        private sealed class WriterAsk
        {
            internal Action Go;
            internal DateTime End;
        }

        private const int WriterAnswerSeconds = 180;
        private WriterAsk writerAsk;
        private bool writerDeclined; // One "no" is enough until Lucy is opened again.

        // Runs the job now, or asks first when nothing on this PC can write.
        private void WithWriter(string what, Action go)
        {
            if (writerDeclined || brain.Active || NativeBrain.Configured) { go(); return; }
            writerAsk = new WriterAsk { Go = go, End = DateTime.Now.AddSeconds(WriterAnswerSeconds) };
            Reply(Lang.T("Per " + what + " mi serve il modello per i testi: 1,31 GB da scaricare una volta sola, poi lavora sul tuo PC. Lo scarico? Con «sì» parto appena è pronto. Con «no» uso le tue parole così come sono.",
                "To " + what + " I need the writing model: a one-time 1.31 GB download that then works on your PC. Shall I get it? With “yes” I start as soon as it’s ready. With “no” I use your words as they are."));
        }

        // The answer to that question. Any other words mean it no longer stands.
        private bool TryWriter(string text, bool written)
        {
            if (writerAsk == null || disposed || session.Paused) return false;
            var ask = writerAsk;
            string kind = Intent.Parse(text).Kind;
            writerAsk = null;
            if (DateTime.Now > ask.End || (kind != "yes" && kind != "no")) return false;
            typed = written;
            voice.Stop();
            if (kind == "no") { writerDeclined = true; ask.Go(); return true; }
            OpenModels(false);
            if (modelsWindow.Busy)
            {
                Reply(Lang.T("Sto già scaricando un altro modello. Quando ha finito, richiedimelo.", "I’m already downloading another model. Ask me again when it’s done."));
                return true;
            }
            Reply(Lang.T("Lo scarico adesso: vedi l’avanzamento nella finestra dei modelli. Lasciala aperta, poi continuo da sola.",
                         "Downloading now: the models window shows the progress. Leave it open and I’ll carry on by myself."));
            modelsWindow.Begin(ModelsWindow.Talk, delegate(bool ready) {
                if (disposed) return;
                if (ready && NativeBrain.Configured) ask.Go();
                else Reply(Lang.T("Il download non è finito, quindi non ho scritto niente. Riprova da Impostazioni · Modelli e poi richiedimelo.",
                                  "The download didn’t finish, so I wrote nothing. Retry from Settings · Models, then ask me again."));
            });
            return true;
        }

        // Why the text is only the user's own words.
        internal static string PlainNote(string reason)
        {
            string why =
                reason == "no-model" ? Lang.T("manca il modello per i testi, lo trovi in Impostazioni · Modelli", "the writing model is missing: see Settings · Models") :
                reason == "timeout" ? Lang.T("il modello per i testi ci ha messo troppo tempo", "the writing model took too long") :
                reason == "server" ? Lang.T("il modello per i testi non è partito", "the writing model did not start") :
                Lang.T("il modello per i testi non ha dato una risposta valida", "the writing model gave no valid answer");
            return Lang.T(" Sono solo le tue parole, non un testo curato: ", " These are just your words, not a finished text: ") + why + ".";
        }
    }
}
