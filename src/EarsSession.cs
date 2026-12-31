using System;
using System.Collections.Generic;

namespace LucyAI
{
    // Turns microphone chunks into requests. One thread, no clock: time is counted in samples, so it can be tested with
    // files. Audio stays in memory, only while someone speaks, and is dropped as soon as the phrase is over.
    internal sealed class EarsSession
    {
        internal const int Rate = SherpaEars.Rate;
        internal const int Before = Rate * 6 / 10;            // Kept from before the voice starts.
        internal const int Silence = Rate * 9 / 10;           // Ends a request.
        internal const int Glance = Rate * 35 / 100;          // After this much, the words so far are read ahead of time:
        internal const int Complete = Rate * 7 / 10;          // a sentence that sounds complete ends here,
        internal const int Hanging = Rate * 14 / 10;          // one that stops at "with the" waits for the rest.
        internal const int Murmur = Rate * 12 / 10;           // Only a much softer voice for this long: not the person who asked.
        internal const int Calm = Rate * 5;                   // Without a voice, the detector starts afresh this often.
        internal const int NameSilence = Rate * 45 / 100;     // Ends a phrase as short as the name.
        internal const int NameLength = Rate * 18 / 10;
        internal const int Patience = Rate * 8;               // How long a request may take to start.
        internal const int Longest = Rate * 45;
        internal const int Window = Rate * 12;                // Without the name, only the last seconds are kept.
        internal const int Lead = Rate * 2;                   // The spotter answers up to this long after the name began.

        private readonly IEars ears;
        private readonly Action<string, string> tell;         // (event, text)
        private readonly List<float> audio = new List<float>();
        private bool speaking, spotted;
        private int quiet, waited, from, calm;
        private float loud;                                   // The loudest tenth of a second, slowly forgotten.
        private string early;                                 // What the phrase says so far, read during a pause.

        internal bool Wake { get; private set; }
        internal bool Listening { get; private set; }
        internal bool Needed { get { return Wake || Listening; } }

        internal EarsSession(IEars ears, Action<string, string> tell) { this.ears = ears; this.tell = tell; }

        internal void SetWake(bool on)
        {
            Wake = on;
            if (!Listening) Forget();
        }

        // A request is coming: from the shortcut (fresh) or right after the name, when the user may already be speaking.
        internal void Listen(bool fresh)
        {
            if (fresh || spotted) Forget();
            if (fresh) Restart();
            Listening = true;
            waited = 0;
            ears.Warm();
            tell("listening", "");
        }

        internal void Stop()
        {
            Listening = false;
            Forget();
        }

        private void Forget()
        {
            audio.Clear();
            speaking = spotted = false;
            quiet = from = 0;
            loud = 0;
            early = null;
        }

        // The detector remembers what it heard. After noise or hours of listening it no longer notices a normal voice.
        private void Restart() { ears.Restart(); calm = 0; }

        private static float Level(float[] chunk)
        {
            double sum = 0;
            foreach (float sample in chunk) sum += sample * sample;
            return (float)Math.Sqrt(sum / Math.Max(1, chunk.Length));
        }

        internal void Feed(float[] chunk)
        {
            if (!Needed) return;
            bool voice = ears.Voice(chunk);
            audio.AddRange(chunk);
            if (!speaking)
            {
                if (!voice)
                {
                    if ((calm += chunk.Length) >= Calm) Restart();
                    if (audio.Count > Before) audio.RemoveRange(0, audio.Count - Before);
                    if (Listening && (waited += chunk.Length) >= Patience) { Stop(); tell("silence", ""); }
                    return;
                }
                speaking = true;
                quiet = 0;
                if (!Listening) { ears.OpenSpotter(); Spot(audio.ToArray()); }
            }
            else if (!Listening) Spot(chunk);
            // Someone else talking, or a television: much softer than the person who asked, so it does not keep the request open.
            float level = Level(chunk);
            loud = Math.Max(loud * .99f, voice ? level : 0);
            bool soft = voice && level < loud * .45f;
            quiet = voice && !soft ? 0 : quiet + chunk.Length;
            if (voice) early = null;
            int length = audio.Count - from;
            bool ours = Listening || spotted;
            int pause = quiet == 0 || soft ? quiet : quiet + Rate / 4; // The detector itself waits a quarter of a second before it says that the voice stopped.
            if (ours && !voice && early == null && pause >= Glance && ears.Quick) early = ears.Transcribe(audio.GetRange(from, length).ToArray());
            int enough = soft ? Murmur : !Listening && length < NameLength + NameSilence ? NameSilence : early == null || WakeWord.Command(early) == "" ? Silence : Enough(early);
            if (pause < enough && length < Longest)
            {
                if (!Listening && !spotted && audio.Count > Window) audio.RemoveRange(0, audio.Count - Lead);
                return;
            }
            Finish();
        }

        private void Spot(float[] samples)
        {
            if (spotted || !ears.Spot(samples)) return;
            spotted = true;
            from = Math.Max(0, audio.Count - Lead);
            ears.Warm();
        }

        private void Finish()
        {
            bool request = Listening;
            string read = early;
            // The spotter answers with a delay: after a name said quickly it needs some silence to finish listening.
            if (!request && !spotted && audio.Count < Before + NameLength + NameSilence) Spot(new float[Rate / 2]);
            float[] phrase = request || spotted ? audio.GetRange(from, audio.Count - from).ToArray() : null;
            Listening = false;
            Forget();
            Restart();
            if (phrase == null) return;
            if (request) tell("thinking", "");
            string text = read ?? ears.Transcribe(phrase);
            if (request) text = ShortWords.Fix(text, Lang.English);
            string command = WakeWord.Command(text, !request && phrase.Length < NameLength + Rate);
            if (request)
            {
                if (command == "") { Listen(true); return; } // Only the name: keep listening for the request.
                text = command ?? text;                      // «Ehi Lucy, apri…» works after the shortcut too.
                if (String.IsNullOrWhiteSpace(text) || WakeWord.Foreign(text)) tell("silence", "");
                else tell("text", Plain(text));
            }
            else if (command != null) tell("wake", WakeWord.Foreign(command) ? "" : Plain(command));
        }

        private static readonly HashSet<string> Open = new HashSet<string>(("dell all dall nell sull di a da in con su per tra fra il lo la l i gli le un uno una e ed o oppure ma che del dello della dei degli delle al allo alla ai agli alle " +
            "dal dallo dalla dai dalle nel nello nella nei nelle sul sullo sulla sui sulle mio mia tuo tua ehm eh the an to of on for with and or but my your um").Split(' '));

        // How long a silence ends a request that says this.
        internal static int Enough(string text)
        {
            string[] words = (text ?? "").ToLowerInvariant().Split(new[] { ' ', '\'', '’', '.', ',', '!', '?', '…' }, StringSplitOptions.RemoveEmptyEntries);
            return words.Length < 2 ? Silence : Open.Contains(words[words.Length - 1]) ? Hanging : Complete;
        }

        // The recognizer closes every phrase with a full stop: «Apri Chrome.» is about Chrome, not "Chrome.".
        private static string Plain(string text) { return text.TrimEnd(' ', '.', '!', ',', '…'); }
    }
}
