using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace LucyAI
{
    // What the listening session needs from the speech models.
    internal interface IEars : IDisposable
    {
        bool Voice(float[] chunk);      // Feeds the voice detector: is someone speaking now?
        void OpenSpotter();             // A new phrase: the spotter forgets the previous one.
        bool Spot(float[] samples);     // True when the spotter thinks it heard «Ehi Lucy».
        void Warm();                    // Starts loading the recognizer, without waiting.
        string Transcribe(float[] samples);
        void Restart();                 // The voice detector forgets what it heard.
        bool Quick { get; }             // The last transcription took little: more can be asked.
        void Rest();                    // Frees the recognizer's memory.
    }

    // sherpa-onnx (Apache-2.0) through its C interface. Used only in Lucy's listening process, whose current folder is
    // "models": the library opens files through the ANSI code page, so paths stay relative and work for any user name.
    internal sealed class SherpaEars : IEars
    {
        internal const string Folder = "ears", Speech = "speech-ultra", OldSpeech = "speech"; // OldSpeech: Parakeet v3, downloaded by 1.11 and 1.12.
        internal static readonly string[] SmallFiles = { "encoder.onnx", "decoder.onnx", "joiner.onnx", "tokens.txt", "vad.onnx" };
        internal static readonly string[] OldSpeechFiles = { "encoder.int8.onnx", "decoder.int8.onnx", "joiner.int8.onnx", "tokens.txt" };
        internal static readonly string[] SpeechFiles = { "encoder.int8.onnx", "decoder.int8.onnx", "joiner.int8.onnx", "tokens.txt", "bpe.vocab" };
        internal const int Rate = 16000;

        // What an English spotter writes when it hears the phrase, collected from many voices. Said the Italian way,
        // «Ehi» becomes "A", "I" or nothing at all and the name has eight spellings. Loose on purpose: WakeWord checks the words.
        internal static readonly string Keywords = Spellings();
        private static string Spellings()
        {
            var lines = new StringBuilder();
            foreach (string phrase in new[] { "▁HE Y ▁ LU C Y", "▁HE Y ▁ LU CI E", "▁E Y ▁ LU C Y", "▁HE Y ▁LO O SE Y", "▁HE Y ▁ LU S Y", "▁A Y ▁ LU C Y",
                "▁ LU C Y", "▁LO O SE Y", "▁ LU CI", "▁LO S I E" }) lines.Append(phrase).Append(" :2.0 #0.1\n");
            foreach (string call in new[] { "▁A ", "▁I " })
                foreach (string name in new[] { "▁ LU C Y", "▁ LU CI", "▁LO O SE Y", "▁LO S I E", "▁LO O SE", "▁LO S S I E", "▁ LU S I", "▁LO U IS I E" })
                    lines.Append(call).Append(name).Append(" :2.0 #0.1\n");
            return lines.ToString();
        }

        // Words that a request may consist of. Alone they are too short for the recognizer, which knows 25 languages: it is told to
        // expect them. «Sì» and «No» are not here: a confirmation must never be suggested.
        internal const string Expected = "Continua/Cerca/Leggi/Salva/Avanti/Indietro/Aiuto/Grazie/Basta/Conferma/Pausa/Apri/Chiudi/Annulla/Scrivi/Ferma/Invia/" +
            "Continue/Search/Read/Save/Next/Back/Help/Thanks/Stop/Confirm/Pause/Open/Close/Cancel/Write/Send";
        internal const int Brief = Rate * 5 / 2;

        private const string Dll = "sherpa-onnx-c-api";
        private const DllImportSearchPath Where = DllImportSearchPath.AssemblyDirectory;
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern IntPtr SherpaOnnxCreateOfflineRecognizer(IntPtr config);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern void SherpaOnnxDestroyOfflineRecognizer(IntPtr recognizer);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern IntPtr SherpaOnnxCreateOfflineStream(IntPtr recognizer);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern IntPtr SherpaOnnxCreateOfflineStreamWithHotwords(IntPtr recognizer, byte[] words);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern void SherpaOnnxDestroyOfflineStream(IntPtr stream);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern void SherpaOnnxAcceptWaveformOffline(IntPtr stream, int rate, float[] samples, int count);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern void SherpaOnnxDecodeOfflineStream(IntPtr recognizer, IntPtr stream);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern IntPtr SherpaOnnxGetOfflineStreamResult(IntPtr stream);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern void SherpaOnnxDestroyOfflineRecognizerResult(IntPtr result);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern IntPtr SherpaOnnxCreateKeywordSpotter(IntPtr config);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern void SherpaOnnxDestroyKeywordSpotter(IntPtr spotter);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern IntPtr SherpaOnnxCreateKeywordStream(IntPtr spotter);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern int SherpaOnnxIsKeywordStreamReady(IntPtr spotter, IntPtr stream);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern void SherpaOnnxDecodeKeywordStream(IntPtr spotter, IntPtr stream);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern IntPtr SherpaOnnxGetKeywordResult(IntPtr spotter, IntPtr stream);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern void SherpaOnnxDestroyKeywordResult(IntPtr result);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern void SherpaOnnxOnlineStreamAcceptWaveform(IntPtr stream, int rate, float[] samples, int count);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern void SherpaOnnxDestroyOnlineStream(IntPtr stream);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern IntPtr SherpaOnnxCreateVoiceActivityDetector(IntPtr config, float seconds);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern void SherpaOnnxDestroyVoiceActivityDetector(IntPtr detector);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern void SherpaOnnxVoiceActivityDetectorAcceptWaveform(IntPtr detector, float[] samples, int count);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern int SherpaOnnxVoiceActivityDetectorDetected(IntPtr detector);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern void SherpaOnnxVoiceActivityDetectorClear(IntPtr detector);

        // A C structure of version 2.0.4, written field by field at the offsets of its header. Everything else is zero,
        // which the library reads as "default". The library is pinned by hash, so the layout cannot drift.
        internal sealed class Block : IDisposable
        {
            internal readonly IntPtr Data;
            private readonly List<IntPtr> texts = new List<IntPtr>();
            internal Block(int size) { Data = Marshal.AllocHGlobal(size); Marshal.Copy(new byte[size], 0, Data, size); }
            internal Block Int(int at, int value) { Marshal.WriteInt32(Data, at, value); return this; }
            internal Block Real(int at, float value) { return Int(at, BitConverter.ToInt32(BitConverter.GetBytes(value), 0)); }
            internal Block Text(int at, string value)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(value + "\0");
                IntPtr text = Marshal.AllocHGlobal(bytes.Length);
                Marshal.Copy(bytes, 0, text, bytes.Length);
                texts.Add(text);
                Marshal.WriteIntPtr(Data, at, text);
                return this;
            }
            public void Dispose() { foreach (var text in texts) Marshal.FreeHGlobal(text); Marshal.FreeHGlobal(Data); }
        }

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern void SherpaOnnxVoiceActivityDetectorReset(IntPtr detector);

        private readonly IntPtr detector, spotter;
        private readonly int threads;
        private volatile bool biased; // The model in use can be told which words to expect.
        private IntPtr stream;
        private System.Threading.Tasks.Task<IntPtr> recognizer;

        internal SherpaEars()
        {
            if (IntPtr.Size != 8) throw new PlatformNotSupportedException();
            // The library ends the process when a file is missing: say it properly instead.
            foreach (string file in SmallFiles) if (!File.Exists(Folder + "/" + file)) throw new FileNotFoundException(file);
            threads = Math.Max(1, Math.Min(4, Environment.ProcessorCount / 2));
            using (var config = new Block(112).Text(0, Folder + "/vad.onnx").Real(8, .4f).Real(12, .25f).Real(16, .1f).Int(20, 512).Real(24, 60)
                .Int(32, Rate).Int(36, 1).Text(40, "cpu"))
                detector = SherpaOnnxCreateVoiceActivityDetector(config.Data, 5);
            int length = Encoding.UTF8.GetByteCount(Keywords);
            using (var config = new Block(192).Int(0, Rate).Int(4, 80).Text(8, Folder + "/encoder.onnx").Text(16, Folder + "/decoder.onnx")
                .Text(24, Folder + "/joiner.onnx").Text(56, Folder + "/tokens.txt").Int(64, 1).Text(72, "cpu").Int(152, 4).Int(156, 1)
                .Real(160, 1).Real(164, .25f).Text(176, Keywords).Int(184, length))
                spotter = SherpaOnnxCreateKeywordSpotter(config.Data);
            if (detector == IntPtr.Zero || spotter == IntPtr.Zero) throw new InvalidOperationException("sherpa-onnx");
        }

        public bool Voice(float[] chunk)
        {
            SherpaOnnxVoiceActivityDetectorAcceptWaveform(detector, chunk, chunk.Length);
            bool speaking = SherpaOnnxVoiceActivityDetectorDetected(detector) != 0;
            if (!speaking) SherpaOnnxVoiceActivityDetectorClear(detector); // The session keeps its own audio.
            return speaking;
        }

        public void Restart() { SherpaOnnxVoiceActivityDetectorReset(detector); }

        // On a slow PC reading ahead would only make her fall behind.
        public bool Quick { get; private set; } = true;

        public void OpenSpotter()
        {
            if (stream != IntPtr.Zero) SherpaOnnxDestroyOnlineStream(stream);
            stream = SherpaOnnxCreateKeywordStream(spotter);
        }

        public bool Spot(float[] samples)
        {
            if (stream == IntPtr.Zero) OpenSpotter();
            SherpaOnnxOnlineStreamAcceptWaveform(stream, Rate, samples, samples.Length);
            while (SherpaOnnxIsKeywordStreamReady(spotter, stream) != 0)
            {
                SherpaOnnxDecodeKeywordStream(spotter, stream);
                IntPtr result = SherpaOnnxGetKeywordResult(spotter, stream);
                if (result == IntPtr.Zero) continue;
                bool found = Utf8(Marshal.ReadIntPtr(result)).Length > 0;
                SherpaOnnxDestroyKeywordResult(result);
                if (found) return true;
            }
            return false;
        }

        public void Warm()
        {
            if (recognizer != null && !recognizer.IsFaulted) return;
            recognizer = System.Threading.Tasks.Task.Run(() => {
                biased = Complete(".", Speech, SpeechFiles);
                string folder = biased ? Speech : OldSpeech;
                if (!biased && !Complete(".", OldSpeech, OldSpeechFiles)) throw new FileNotFoundException(Speech);
                using (var config = new Block(640).Int(0, Rate).Int(4, 80).Text(8, folder + "/encoder.int8.onnx").Text(16, folder + "/decoder.int8.onnx")
                    .Text(24, folder + "/joiner.int8.onnx").Text(104, folder + "/tokens.txt").Int(112, threads).Text(120, "cpu")
                    .Text(128, "nemo_transducer").Text(544, biased ? "modified_beam_search" : "greedy_search").Int(552, 4))
                {
                    if (biased) config.Text(136, "bpe").Text(144, folder + "/bpe.vocab").Real(568, 1.5f);
                    IntPtr made = SherpaOnnxCreateOfflineRecognizer(config.Data);
                    if (made == IntPtr.Zero) throw new InvalidOperationException("parakeet");
                    return made;
                }
            });
        }

        public string Transcribe(float[] samples)
        {
            Warm();
            IntPtr engine = recognizer.GetAwaiter().GetResult();
            var watch = System.Diagnostics.Stopwatch.StartNew(); // Without the time to load the model.
            bool brief = biased && samples.Length < Brief;
            string text = Decode(engine, samples, Rate / 5, brief);
            // A very short word sometimes needs more silence around it.
            if (text.Length == 0 || WakeWord.Foreign(text))
            {
                string again = Decode(engine, samples, Rate, brief);
                if (again.Length > 0 && (text.Length == 0 || !WakeWord.Foreign(again))) text = again;
            }
            Quick = watch.ElapsedMilliseconds < 1200;
            return text;
        }

        private static string Decode(IntPtr engine, float[] samples, int silence, bool brief)
        {
            var padded = new float[samples.Length + 2 * silence];
            Array.Copy(samples, 0, padded, silence, samples.Length);
            IntPtr one = brief ? SherpaOnnxCreateOfflineStreamWithHotwords(engine, Encoding.UTF8.GetBytes(Expected + "\0")) : SherpaOnnxCreateOfflineStream(engine);
            try
            {
                SherpaOnnxAcceptWaveformOffline(one, Rate, padded, padded.Length);
                SherpaOnnxDecodeOfflineStream(engine, one);
                IntPtr result = SherpaOnnxGetOfflineStreamResult(one);
                if (result == IntPtr.Zero) return "";
                try { return Utf8(Marshal.ReadIntPtr(result)).Trim(); }
                finally { SherpaOnnxDestroyOfflineRecognizerResult(result); }
            }
            finally { SherpaOnnxDestroyOfflineStream(one); }
        }

        internal static bool Complete(string models, string folder, string[] files)
        {
            foreach (string file in files) if (!File.Exists(Path.Combine(models, folder, file))) return false;
            return true;
        }

        private static string Utf8(IntPtr text)
        {
            if (text == IntPtr.Zero) return "";
            int length = 0;
            while (length < 65536 && Marshal.ReadByte(text, length) != 0) length++;
            var bytes = new byte[length];
            Marshal.Copy(text, bytes, 0, length);
            return Encoding.UTF8.GetString(bytes);
        }

        public void Rest()
        {
            var old = recognizer;
            if (old == null || !old.IsCompleted) return;
            recognizer = null;
            if (old.Status == System.Threading.Tasks.TaskStatus.RanToCompletion) SherpaOnnxDestroyOfflineRecognizer(old.Result);
        }

        public void Dispose()
        {
            Rest();
            if (stream != IntPtr.Zero) SherpaOnnxDestroyOnlineStream(stream);
            SherpaOnnxDestroyKeywordSpotter(spotter);
            SherpaOnnxDestroyVoiceActivityDetector(detector);
        }
    }
}
