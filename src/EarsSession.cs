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
        private int quiet, waited, from;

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
                    if (audio.Count > Before) audio.RemoveRange(0, audio.Count - Before);
                    if (Listening && (waited += chunk.Length) >= Patience) { Stop(); tell("silence", ""); }
                    return;
                }
                speaking = true;
                quiet = 0;
                if (!Listening) { ears.OpenSpotter(); Spot(audio.ToArray()); }
            }
            else if (!Listening) Spot(chunk);
            quiet = voice ? 0 : quiet + chunk.Length;
            int length = audio.Count - from;
            // The detector itself waits a quarter of a second before it says that the voice stopped.
            if (quiet < (!Listening && length < NameLength + NameSilence ? NameSilence : Silence) - Rate / 4 && length < Longest)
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
            // The spotter answers with a delay: after a name said quickly it needs some silence to finish listening.
            if (!request && !spotted && audio.Count < Before + NameLength + NameSilence) Spot(new float[Rate / 2]);
            float[] phrase = request || spotted ? audio.GetRange(from, audio.Count - from).ToArray() : null;
            Listening = false;
            Forget();
            if (phrase == null) return;
            if (request) tell("thinking", "");
            string text = ears.Transcribe(phrase);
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

        // The recognizer closes every phrase with a full stop: «Apri Chrome.» is about Chrome, not "Chrome.".
        private static string Plain(string text) { return text.TrimEnd(' ', '.', '!', ',', '…'); }
    }
}
