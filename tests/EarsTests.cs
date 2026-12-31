using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace LucyAI
{
    // 1.11: «Ehi Lucy» and local speech recognition.
    internal static class EarsTests
    {
        // Loudness is the voice, .9 is the name.
        private sealed class Fake : IEars
        {
            internal string Text = "";
            internal int Loads, Heard;
            public bool Voice(float[] chunk) { return chunk[0] > 0; }
            public void OpenSpotter() { }
            public void Restart() { }
            public bool Quick { get { return true; } }
            public bool Spot(float[] samples) { return samples.Contains(.9f); }
            public void Warm() { Loads++; }
            public string Transcribe(float[] samples) { Heard = samples.Length; return Text; }
            public void Rest() { }
            public void Dispose() { }
        }

        internal static void Run(Action<bool, string> check)
        {
            // As the recognizer really wrote the phrase for different voices.
            foreach (string name in new[] { "Ei, Lucy!", "A Lucy.", "Ey, Lucy.", "Ehi Lucy", "Hey Lucy.", "Ей, Луси.", "È lusi", "È illusi" })
                check(WakeWord.Command(name) == "", "wake: name alone: " + name);
            foreach (var pair in new[] { "Ehi Lucy, apri Chrome|Apri Chrome", "E Lucy scrivi una mail a Marco.|Scrivi una mail a Marco.",
                "È ilusi che ore sono?|Che ore sono?", "Allora ehi Lucy, che ore sono?|Che ore sono?", "Ehi Lu si apri Excel|Apri Excel" })
                check(WakeWord.Command(pair.Split('|')[0]) == pair.Split('|')[1], "wake: request after the name: " + pair);
            foreach (string other in new[] { "Lucy è una mia amica di Milano.", "Ehi Luca, vieni qui.", "Ehi Luigi, come stai?", "Ei Lucia, andiamo", "Hai lucidato la macchina?",
                "Ehi, lì ci sono le chiavi.", "È lui che lo dice.", "Le luci sono accese.", "E lui sì che è bravo.", "E lo so", "Dillo a Lucy", "", null, "…" })
                check(WakeWord.Command(other) == null, "wake: not the name: " + other);
            check(WakeWord.Command("Ei, losi", true) == "" && WakeWord.Command("Ehi Luca", true) == null && WakeWord.Command("È Lucia", true) == null, "wake: short phrase");
            foreach (string name in new[] { "Rei Lucy", "Yeah Lucy.", "I Lucy", "Bay Lucy", "Lucy!", "Ej, Lucy" })
                check(WakeWord.Command(name, true) == "" , "wake: called alone: " + name);
            foreach (string other in new[] { "Dai Lucy", "La Lucy", "Di Lucy", "Le luci", "Luci", "E lo sa.", "Hey Usia" })
                check(WakeWord.Command(other, true) == null, "wake: not called: " + other);
            foreach (var pair in new[] { "Se|Se", "See|Sì", "Sí|Sì", "C|Sì", "Sy|Sy", "Черка.|Cerca", "Cerka|Cerca", "Continúa.|Continua", "Enola|Annulla", "Va been.|Va bene", "Kiudi|Chiudi",
                "Circa|Circa", "Certa|Certa", "Sai|Sai", "Apri Chrome|Apri Chrome", "No.|No", "Leggi il messaggio|Leggi il messaggio" })
                check(ShortWords.Fix(pair.Split('|')[0], false) == pair.Split('|')[1], "short words: " + pair + " -> " + ShortWords.Fix(pair.Split('|')[0], false));
            check(ShortWords.Fix("See", true) == "See", "short words: English stays as it is");
            foreach (var pair in new[] { "La riunione è alle 15:30 del 12 gennaio 2027.|La riunione è alle quindici e trenta del dodici gennaio duemilaventisette.",
                "Costa 19,90 € IVA inclusa.|Costa diciannove euro e novanta IVA inclusa.", "Il totale è 2.500 euro.|Il totale è duemilacinquecento euro.", "Sono al 75%.|Sono al settantacinque per cento.",
                "Premi Ctrl + Alt + V|Premi control, Alt, vu", "Salvo «Spese.xlsx»?|Salvo Spese punto ics elle esse ics?", "123.456 file|centoventitremilaquattrocentocinquantasei file",
                "Versione 1.13.0|Versione uno punto tredici punto zero", "Scrivi a info@example.com|Scrivi a info chiocciola example punto com", "Fatto! 🎉|Fatto!", "|" })
                check(SpokenText.Prepare(pair.Split('|')[0], false) == pair.Split('|')[1], "spoken: " + pair + " -> " + SpokenText.Prepare(pair.Split('|')[0], false));
            check(SpokenText.Prepare("$2,500 at 9:05", true) == "two thousand five hundred dollars at nine oh five", "spoken: English: " + SpokenText.Prepare("$2,500 at 9:05", true));
            check(SpokenText.Pieces("Fatto, ho salvato. Vuoi altro?").Count == 2 && SpokenText.Pieces("…").Count == 0, "spoken: one sentence at a time");
            check(WakeWord.Foreign("Ти Бай.") && !WakeWord.Foreign("Perché è così"), "wake: other alphabets");

            var fake = new Fake();
            var said = new List<string>();
            var session = new EarsSession(fake, (what, text) => said.Add(what + ":" + text));
            Action<float, double> hear = (level, seconds) => {
                for (int i = 0; i < (int)Math.Round(seconds * 10); i++) session.Feed(Enumerable.Repeat(level, 1600).ToArray());
            };
            Func<string> all = () => { string line = String.Join("|", said); said.Clear(); return line; };
            hear(.5f, 3);
            check(all() == "" && !session.Needed, "ears: nothing is heard until asked");
            session.SetWake(true);
            fake.Text = "Ehi Lucy, che ore sono?";
            hear(0, 5); hear(.5f, 3); hear(0, 2);
            check(all() == "" && fake.Loads == 0 && fake.Heard == 0, "ears: other talk is never transcribed");
            hear(.9f, .1); hear(.5f, 2); hear(0, 2);
            check(all() == "wake:Che ore sono?" && fake.Loads == 1, "ears: name and request together");
            fake.Text = "Ehi Lucy";
            hear(.9f, .1); hear(.5f, .7); hear(0, .5);
            check(all() == "wake:", "ears: the name alone answers quickly");
            fake.Text = "Apri Excel.";
            session.Listen(false); hear(0, .5); hear(.5f, 2); hear(0, 2);
            check(all() == "listening:|thinking:|text:Apri Excel" && session.Wake && !session.Listening, "ears: request after the name");
            session.Listen(true); hear(0, 9);
            check(all() == "listening:|silence:", "ears: nobody speaks");
            fake.Text = "Ехи";
            session.Listen(true); hear(.5f, 1); hear(0, 2);
            check(all() == "listening:|thinking:|silence:", "ears: gibberish is not a request");
            fake.Text = "Ehi Luca, vieni qui";
            hear(.9f, .1); hear(.5f, 1); hear(0, 2);
            check(all() == "", "ears: a name that only sounds alike");
            fake.Text = "Ehi Lucy, apri";
            hear(.5f, 60); fake.Heard = 0; hear(.9f, .1); hear(.5f, 1); hear(0, 2);
            check(all() == "wake:Apri" && fake.Heard < EarsSession.Rate * 5, "ears: a long talk before the name is dropped");
            session.Listen(true); hear(.5f, 1); session.Stop(); hear(0, 2);
            check(all() == "listening:", "ears: stop");
            fake.Text = "Apri Excel";
            session.Listen(true); hear(.5f, 1); hear(0, .5);
            check(all() == "listening:|thinking:|text:Apri Excel", "ears: a finished sentence ends early");
            fake.Text = "Crea una tabella con le";
            session.Listen(true); hear(.5f, 1); hear(0, 1);
            check(all() == "listening:", "ears: an unfinished sentence waits");
            fake.Text = "Crea una tabella con le spese"; hear(.5f, 1); hear(0, .5);
            check(all() == "thinking:|text:Crea una tabella con le spese", "ears: and goes on after the pause");
            session.Listen(true); hear(.5f, 1); hear(.1f, 1.3);
            check(all() == "listening:|thinking:|text:Crea una tabella con le spese", "ears: a television in the background does not keep a request open");
            check(EarsSession.Enough("Apri") == EarsSession.Silence && EarsSession.Enough("Cerca le foto dell’") == EarsSession.Hanging, "ears: how long a pause may last");
            session.SetWake(false); hear(.9f, 1); hear(0, 2);
            check(all() == "" && !session.Needed, "ears: off");

            foreach (string words in new[] { "Che ore sono?", "Sì", "No", "Annulla", "Apri Chrome", "Cosa puoi fare?", "Continua" })
                check(DecisionRouter.Parse(words, true).Kind == DecisionRouter.Parse(words.ToLowerInvariant().TrimEnd('?'), true).Kind, "ears: written like the recognizer does: " + words);

            var settings = Settings.Parse("{}");
            check(!settings.Wake && !settings.WakeAsked, "ears: the microphone is off by default");
            settings.Wake = settings.WakeAsked = settings.SpeechOffered = true;
            settings = Settings.Parse(settings.ToJson());
            check(settings.Wake && settings.WakeAsked && settings.SpeechOffered, "ears: the choice is saved");
            check(Ears.Decode(Ears.Encode("perché")) == "perché" && Ears.Decode("%") == "", "ears: replies");
        }

        // Real models on Windows: Tests.exe --ears <empty folder> [folder with FLEURS clips and test.tsv]
        internal static void Measure(string[] args, Action<bool, string> check)
        {
            string root = Path.GetFullPath(args[1]);
            Directory.CreateDirectory(root);
            foreach (string part in new[] { "bin", "resources" })
            {
                Directory.CreateDirectory(Path.Combine(root, part));
                foreach (string file in Directory.GetFiles(Path.Combine(Voice.Root, part), part == "bin" ? "LucyAI.exe" : "*.zip"))
                    File.Copy(file, Path.Combine(root, part, Path.GetFileName(file)), true);
            }
            ModelStore.AddSpeech(root, CancellationToken.None, delegate { });
            check(Ears.Installed(root), "speech model downloaded and verified");
            Process(root, check);
            string samples = Path.Combine(Voice.Root, "tests", "voice");
            foreach (string dll in new[] { "sherpa-onnx-c-api.dll", "onnxruntime.dll" })
                File.Copy(Path.Combine(root, "bin", dll), Path.Combine(Voice.Root, "bin", dll), true);
            Directory.SetCurrentDirectory(Path.Combine(root, "models"));
            using (var ears = new SherpaEars())
            {
                var time = Stopwatch.StartNew();
                int answered = 0; // Out of five. Processors round differently, so one borderline voice may be missed on some.
                foreach (string file in Directory.GetFiles(samples, "*.wav").OrderBy(f => f))
                {
                    string said = Hear(ears, Wav(file));
                    string name = Path.GetFileName(file);
                    Console.WriteLine(name + " -> " + (said ?? "-"));
                    if (name.StartsWith("pos")) { if (said != null) answered++; else Console.WriteLine("  missed"); }
                    else check(said == null, "no answer to " + name);
                }
                check(answered >= 4, "answers to her name: " + answered + " of 5");
                string text = ears.Transcribe(Wav(Path.Combine(samples, "cmd_0.wav")));
                check(text == "Apri Excel e crea una tabella con le spese di gennaio.", "transcript: " + text);
                Console.WriteLine("samples " + time.Elapsed.TotalSeconds.ToString("F1") + " s, memory " + System.Diagnostics.Process.GetCurrentProcess().WorkingSet64 / 1048576 + " MB");
                Speak(root, ears, check);
                if (args.Length > 2) Fleurs(ears, args[2]);
            }
        }

        // Lucy's voice, heard by Lucy: speed, memory and whether the words can be understood.
        private static void Speak(string root, IEars ears, Action<bool, string> check)
        {
            ModelStore.AddVoice(root, CancellationToken.None, delegate { });
            check(Speaking.Installed(root), "voice downloaded and verified");
            long before = System.Diagnostics.Process.GetCurrentProcess().WorkingSet64;
            using (var voice = new SherpaVoice())
            {
                int wrong = 0, words = 0;
                double spent = 0, length = 0, first = 0;
                foreach (string line in new[] { "Ho aperto Excel e ho preparato la tabella con le spese di gennaio.", "La riunione è fissata per giovedì alle dieci e mezza.",
                    "Non trovo il file che cerchi. Vuoi che guardi anche nella cartella Documenti?", "Posso scrivere la bozza, ma l’invio resta a te.",
                    "Il documento è pronto: l’ho salvato sul desktop.", "Domani mattina ricordati di chiamare il medico.", "Ho trovato tre messaggi nuovi e nessuno sembra urgente.",
                    "Questa finestra serve a scegliere la stampante e il numero di copie.", "Per continuare premi il pulsante verde in basso a destra.", "Ho cambiato il titolo del grafico, come mi avevi chiesto.",
                    "Il totale delle fatture di marzo è più alto di quello di febbraio.", "Se vuoi posso leggere ad alta voce la pagina aperta." })
                {
                    var time = Stopwatch.StartNew();
                    float[] sound = voice.Say(line, Voice.Timbre, false);
                    spent += time.Elapsed.TotalSeconds;
                    if (first == 0) first = spent;
                    length += sound.Length / (double)voice.Rate;
                    var low = new float[(int)(sound.Length * (long)EarsSession.Rate / voice.Rate)]; // Good enough for the ears.
                    for (int i = 0; i < low.Length; i++)
                    {
                        int at = (int)(i * (long)voice.Rate / EarsSession.Rate), n = 0;
                        for (int k = at; k < Math.Min(sound.Length, at + voice.Rate / EarsSession.Rate + 1); k++, n++) low[i] += sound[k];
                        low[i] /= Math.Max(1, n);
                    }
                    string heard = ears.Transcribe(low);
                    string[] a = Words(line), b = Words(heard);
                    words += a.Length;
                    wrong += Distance(a, b);
                    Console.WriteLine("  said: " + heard);
                }
                Console.WriteLine("voice: {0:F2} s for a second of speech, first sentence {1:F1} s, {2} steps, +{3} MB, wrong words {4} of {5}", spent / length, first, voice.Steps,
                    (System.Diagnostics.Process.GetCurrentProcess().WorkingSet64 - before) / 1048576, wrong, words);
                check(wrong * 10 <= words, "voice understood");
            }
            // The speaking process. Build machines have no loudspeaker: it must say so and stay alive.
            using (var process = System.Diagnostics.Process.Start(new ProcessStartInfo(Path.Combine(root, "bin", "LucyAI.exe"), Speaking.Option) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true }))
            {
                process.StandardInput.WriteLine("say it 1 " + Ears.Encode("Ciao, sono Lucy."));
                var read = process.StandardOutput.ReadLineAsync();
                Console.WriteLine("speaking process: " + (read.Wait(15000) ? read.Result : "speaks"));
                check(!process.HasExited, "speaking process stays alive");
                process.StandardInput.Close();
                check(process.WaitForExit(15000) && process.ExitCode == 0, "speaking process ends with Lucy");
            }
        }

        // The listening process itself. Build machines have no microphone: it must say so and stay alive.
        private static void Process(string root, Action<bool, string> check)
        {
            var start = new ProcessStartInfo(Path.Combine(root, "bin", "LucyAI.exe"), Ears.Option) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true };
            using (var process = System.Diagnostics.Process.Start(start))
            {
                process.StandardInput.WriteLine("listen 7");
                var read = process.StandardOutput.ReadLineAsync();
                check(read.Wait(30000), "listening process answers");
                Console.WriteLine("process: " + read.Result);
                check(read.Result == "error 7" || read.Result == "mic 1", "listening process: " + read.Result);
                process.StandardInput.WriteLine("wake 1");
                Thread.Sleep(1500);
                process.Refresh();
                check(!process.HasExited, "listening process stays alive");
                Console.WriteLine("waiting for the name: " + process.WorkingSet64 / 1048576 + " MB, processor " + process.TotalProcessorTime.TotalSeconds.ToString("F1") + " s");
                process.StandardInput.Close();
                check(process.WaitForExit(10000) && process.ExitCode == 0, "listening process ends with Lucy");
            }
        }

        private static string Hear(IEars ears, float[] audio)
        {
            string said = null;
            var session = new EarsSession(ears, (what, text) => { if (what == "wake") said = text; });
            session.SetWake(true);
            audio = audio.Concat(new float[EarsSession.Rate * 2]).ToArray();
            for (int i = 0; i + 1600 <= audio.Length; i += 1600) { var chunk = new float[1600]; Array.Copy(audio, i, chunk, 0, 1600); session.Feed(chunk); }
            return said;
        }

        // Real people reading Italian: how many words are wrong, and how often Lucy answers by mistake.
        private static void Fleurs(IEars ears, string folder)
        {
            int words = 0, wrong = 0, files = 0, woken = 0, foreign = 0;
            double audio = 0, spent = 0;
            foreach (string line in File.ReadAllLines(Path.Combine(folder, "test.tsv"), Encoding.UTF8))
            {
                string[] part = line.Split('\t');
                string file = part.Length > 3 ? Path.Combine(folder, part[1]) : null;
                if (file == null || !File.Exists(file)) continue;
                var samples = Wav(file);
                var time = Stopwatch.StartNew();
                if (files == 0) Console.WriteLine("  first clip: {0} samples, loudest {1:F3}", samples.Length, samples.Max());
                string text = ears.Transcribe(samples);
                spent += time.Elapsed.TotalSeconds;
                audio += samples.Length / (double)EarsSession.Rate;
                if (++files % 20 == 0) Console.WriteLine("  {0} clips, {1:F0} s of audio in {2:F0} s", files, audio, spent);
                if (WakeWord.Foreign(text)) foreign++;
                string[] a = Words(part[2]), b = Words(text);
                words += a.Length;
                int errors = Distance(a, b);
                wrong += errors;
                if (errors > 0 && files % 10 == 0) Console.WriteLine("  " + part[2] + "\n  " + text);
                string said = Hear(ears, samples);
                if (said != null) { woken++; Console.WriteLine("  WOKEN by: " + text); }
            }
            Console.WriteLine("FLEURS it: {0} clips, {1:F0} min, word errors {2:P1}, wrong alphabet {3}, time per second of audio {4:F3} s, false wakes {5}",
                files, audio / 60, wrong / (double)Math.Max(1, words), foreign, spent / Math.Max(1, audio), woken);
        }

        private static string[] Words(string text)
        {
            var clean = new StringBuilder();
            foreach (char c in text.ToLowerInvariant()) clean.Append(Char.IsLetterOrDigit(c) ? c : ' ');
            return clean.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        }

        internal static int Distance(string[] a, string[] b)
        {
            var row = Enumerable.Range(0, b.Length + 1).ToArray();
            for (int i = 1; i <= a.Length; i++)
            {
                int corner = row[0];
                row[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    int old = row[j];
                    row[j] = Math.Min(Math.Min(row[j], row[j - 1]) + 1, corner + (a[i - 1] == b[j - 1] ? 0 : 1));
                    corner = old;
                }
            }
            return row[b.Length];
        }

        // 16 kHz mono files: 16-bit, or floating point as in FLEURS.
        private static float[] Wav(string file)
        {
            byte[] bytes = File.ReadAllBytes(file);
            int at = 12, size = 2;
            for (; Encoding.ASCII.GetString(bytes, at, 4) != "data"; at += 8 + BitConverter.ToInt32(bytes, at + 4))
            {
                if (Encoding.ASCII.GetString(bytes, at, 4) != "fmt ") continue;
                size = BitConverter.ToInt16(bytes, at + 22) / 8;
                if (BitConverter.ToInt16(bytes, at + 10) != 1 || BitConverter.ToInt32(bytes, at + 12) != EarsSession.Rate) throw new InvalidDataException(file);
            }
            int count = Math.Min(BitConverter.ToInt32(bytes, at + 4), bytes.Length - at - 8) / size;
            var samples = new float[count];
            for (int i = 0; i < count; i++)
            {
                int from = at + 8 + size * i;
                samples[i] = size == 2 ? BitConverter.ToInt16(bytes, from) / 32768f : size == 4 ? BitConverter.ToSingle(bytes, from) : (float)BitConverter.ToDouble(bytes, from);
            }
            return samples;
        }
    }
}
