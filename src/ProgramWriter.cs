using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Map = System.Collections.Generic.IDictionary<string, object>;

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
            string size = ModelChoice.Best(ModelChoice.Words, Hardware.Current).Download;
            Reply(Lang.T("Per " + what + " mi serve il modello per i testi: " + size + " da scaricare una volta sola, poi lavora sul tuo PC. Lo scarico? Con «sì» parto appena è pronto. Con «no» uso le tue parole così come sono.",
                "To " + what + " I need the writing model: a one-time " + size + " download that then works on your PC. Shall I get it? With “yes” I start as soon as it’s ready. With “no” I use your words as they are."));
        }

        // The answer to that question. Any other words mean it no longer stands.
        private bool TryWriter(string text, bool written)
        {
            if (writerAsk == null || disposed || session.Paused) return false;
            var ask = writerAsk;
            string kind = Intent.Parse(text).Kind;
            writerAsk = null;
            if (DateTime.Now > ask.End || pending != null || (kind != "yes" && kind != "no")) return false;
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

        // --- mails: where they open and what the user already said ---------------------------------

        private const int MailMinutes = 10;
        private MailRequest lastMail;     // The last mail with something to say, so "scrivi la mail" does not ask again.
        private DateTime lastMailAt;
        private Action<string> mailWords; // After "Cosa devo scrivere?": the next words are the message.
        private Map openDraft;            // After "Vuoi che la apra?".
        private DateTime mailEnd;

        private bool TryMail(string text, bool written)
        {
            if (disposed || session.Paused) return false;
            var words = mailWords;
            var draft = openDraft;
            mailWords = null;
            openDraft = null;
            bool fresh = DateTime.Now <= mailEnd && pending == null && mission == null;
            string kind = Intent.Parse(text).Kind;
            if (draft != null && fresh && (kind == "yes" || kind == "no"))
            {
                typed = written;
                Reply(kind == "no" ? Lang.T("Va bene.", "Okay.") : OpenDraft(draft) ? Lang.T("Aperta. Controllala e inviala tu.", "Opened. Check it and send it yourself.") :
                    Lang.T("Non riesco ad aprirla da qui: la trovi dove ti ho detto.", "I can’t open it from here: it’s where I told you."));
                return true;
            }
            if (words != null && fresh && kind == "unknown") { typed = written; voice.Stop(); words(text); return true; }

            string app, request;
            if (!Requests.Led(text, out app, out request)) return false;
            var mail = Requests.Mail(request);
            if (mail.What.Length > 0) { lastMail = mail; lastMailAt = DateTime.Now; }
            // Another app: the task goes on in its window, step by step.
            if (mode == Mode.Observe || !Requests.IsMailApp(app, MailHandlers())) return false;
            typed = written;
            voice.Stop();
            EndMission(null);
            StartDraft(request, true);
            return true;
        }

        // "scrivi la mail" right after describing it means that one.
        private MailRequest CompleteMail(MailRequest request)
        {
            if (request.What.Length > 0) { lastMail = request; lastMailAt = DateTime.Now; }
            else if (lastMail != null && DateTime.Now - lastMailAt < TimeSpan.FromMinutes(MailMinutes))
                return request.To.Length == 0 || request.To == lastMail.To ? lastMail :
                    new MailRequest { To = request.To, What = lastMail.What, Raw = lastMail.Raw };
            return request;
        }

        private void AskMail(string heard, bool show)
        {
            Reply(Lang.T("Cosa devo scrivere? Dimmelo in poche parole, per esempio «che domani arrivo tardi».",
                         "What should it say? Tell me in a few words, like “that I’ll be late tomorrow”."));
            mailEnd = DateTime.Now.AddSeconds(WriterAnswerSeconds);
            mailWords = delegate(string words) {
                lastMail = new MailRequest { To = Requests.Mail(heard).To, What = words.Trim(), Raw = heard.Trim().TrimEnd('.', '!') + ": " + words.Trim() };
                lastMailAt = DateTime.Now;
                StartDraft(heard, show);
            };
        }

        // Asked only while the user is writing to Lucy and nothing else waits for a yes.
        private void OfferDraft(Job job, bool shown)
        {
            if (shown || job.State != JobState.Done || job.Data == null || !typed || !chat.IsVisible || mode == Mode.Observe || SensorBusy() || writerAsk != null) return;
            openDraft = job.Data;
            mailEnd = DateTime.Now.AddSeconds(WriterAnswerSeconds);
            chat.Add(false, Lang.T("Vuoi che la apra?", "Shall I open it?"));
        }

        // The draft Lucy has just written, in the user's mail app. Nothing is sent.
        private static bool OpenDraft(Map draft)
        {
            try
            {
                if (MiniJson.Str(draft, "where") == "outlook") return !String.IsNullOrEmpty(MiniJson.Str(draft, "id")) && OutlookDrafts.Show(MiniJson.Str(draft, "id"));
                string path = MiniJson.Str(draft, "path");
                if (String.IsNullOrEmpty(path) || !path.EndsWith(".eml", StringComparison.OrdinalIgnoreCase) || !System.IO.File.Exists(path)) return false;
                using (Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })) return true;
            }
            catch (Exception) { return false; }
        }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        private static extern int AssocQueryString(int flags, int what, string association, string extra, StringBuilder result, ref uint size);

        // The names of the programs that open mail on this PC.
        private static List<string> MailHandlers()
        {
            var names = new List<string>();
            foreach (string association in new[] { ".eml", "mailto" })
            {
                uint size = 260;
                var name = new StringBuilder((int)size);
                const int FriendlyName = 4;
                if (AssocQueryString(0, FriendlyName, association, null, name, ref size) == 0) names.Add(name.ToString());
            }
            if (OutlookDrafts.Available()) names.Add("Outlook");
            return names;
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
