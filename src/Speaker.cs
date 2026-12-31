using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace LucyAI
{
    // 1.13: Lucy's own voice, Supertonic 3 (weights OpenRAIL-M, code MIT) through sherpa-onnx, instead of the one in Windows.
    // It runs in another LucyAI.exe (--speak), like the ears: 250 MB that go back to the PC three minutes after the last word.
    // Requests:  say it|en <voice> <base64> · stop · warm        Replies:  error
    internal static class Speaking
    {
        internal const string Option = "--speak", Folder = "voice";
        internal const int Voices = 5; // The first five are women's voices. The other five are not offered: Lucy is a woman.
        private const int IdleSeconds = 180;
        internal static readonly string[] Files = { "duration_predictor.int8.onnx", "text_encoder.int8.onnx", "vector_estimator.int8.onnx", "vocoder.int8.onnx",
            "tts.json", "unicode_indexer.bin", "voice.bin" };

        internal static bool Installed(string root)
        {
            return Ears.Library(root) && SherpaEars.Complete(Path.Combine(root, "models"), Folder, Files);
        }

        internal static int Run(string root)
        {
            var queue = new BlockingCollection<string>();
            int asked = 0; // Changes with every request, so what is being said stops at once.
            Directory.SetCurrentDirectory(Path.Combine(root, "models"));
            Loudspeaker speaker = null;
            new Thread(() => {
                using (var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)))
                    for (string line; (line = input.ReadLine()) != null;)
                    {
                        if (line == "warm") continue; // Being started was enough.
                        Interlocked.Increment(ref asked);
                        var playing = Volatile.Read(ref speaker);
                        if (playing != null) playing.Stop();
                        queue.Add(line);
                    }
                Interlocked.Increment(ref asked);
                queue.Add("quit");
            }) { IsBackground = true }.Start();
            using (var voice = new SherpaVoice())
                while (true)
                {
                    string line;
                    if (!queue.TryTake(out line, IdleSeconds * 1000) || line == "quit") return 0;
                    if (queue.Count > 0) continue; // Something newer was asked.
                    int mine = Volatile.Read(ref asked);
                    string[] part = line.Split(' ');
                    if (part[0] != "say" || part.Length < 4) continue;
                    bool english = part[1] == "en";
                    int who;
                    if (!Int32.TryParse(part[2], out who) || who < 0 || who >= Voices) who = 0;
                    try
                    {
                        using (var open = new Loudspeaker(voice.Rate))
                        {
                            Volatile.Write(ref speaker, open);
                            foreach (string piece in SpokenText.Pieces(SpokenText.Prepare(Ears.Decode(part[3]), english)))
                            {
                                if (mine != Volatile.Read(ref asked)) break;
                                float[] sound = voice.Say(piece, who, english);
                                if (mine != Volatile.Read(ref asked)) break;
                                open.Play(sound);
                            }
                            while (mine == Volatile.Read(ref asked) && open.Busy) Thread.Sleep(20);
                            Volatile.Write(ref speaker, null);
                        }
                    }
                    catch (InvalidOperationException) { Volatile.Write(ref speaker, null); Console.WriteLine("error"); }
                }
        }
    }

    internal sealed class SherpaVoice : IDisposable
    {
        private const string Dll = "sherpa-onnx-c-api";
        private const DllImportSearchPath Where = DllImportSearchPath.AssemblyDirectory;
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern IntPtr SherpaOnnxCreateOfflineTts(IntPtr config);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern void SherpaOnnxDestroyOfflineTts(IntPtr tts);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern int SherpaOnnxOfflineTtsSampleRate(IntPtr tts);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern IntPtr SherpaOnnxOfflineTtsGenerateWithConfig(IntPtr tts, byte[] text, IntPtr config, IntPtr callback, IntPtr argument);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Where)] private static extern void SherpaOnnxDestroyOfflineTtsGeneratedAudio(IntPtr audio);

        // Eight steps are the quality of the original; a PC that cannot keep up gets five, still clear.
        internal const int Best = 8, Fast = 5;
        private readonly IntPtr tts;
        internal readonly int Rate;
        internal int Steps { get; private set; }

        internal SherpaVoice()
        {
            Steps = Best;
            if (IntPtr.Size != 8) throw new PlatformNotSupportedException();
            string folder = Speaking.Folder;
            // The library ends the process when a file is missing: say it properly instead.
            foreach (string file in Speaking.Files) if (!File.Exists(folder + "/" + file)) throw new FileNotFoundException(file);
            using (var config = new SherpaEars.Block(456))
            {
                for (int i = 0; i < Speaking.Files.Length; i++) config.Text(368 + 8 * i, folder + "/" + Speaking.Files[i]);
                config.Int(56, Math.Max(1, Math.Min(4, Environment.ProcessorCount / 2))).Text(64, "cpu");
                tts = SherpaOnnxCreateOfflineTts(config.Data);
            }
            if (tts == IntPtr.Zero) throw new InvalidOperationException("supertonic");
            Rate = SherpaOnnxOfflineTtsSampleRate(tts);
        }

        internal float[] Say(string text, int who, bool english)
        {
            var time = Stopwatch.StartNew();
            using (var config = new SherpaEars.Block(104).Real(0, .2f).Real(4, 1).Int(8, who).Int(40, Steps).Text(48, english ? "{\"lang\": \"en\"}" : "{\"lang\": \"it\"}"))
            {
                IntPtr audio = SherpaOnnxOfflineTtsGenerateWithConfig(tts, Encoding.UTF8.GetBytes(text + "\0"), config.Data, IntPtr.Zero, IntPtr.Zero);
                if (audio == IntPtr.Zero) return new float[0];
                try
                {
                    var samples = new float[Math.Max(0, Marshal.ReadInt32(audio, 8))];
                    if (samples.Length > 0) Marshal.Copy(Marshal.ReadIntPtr(audio), samples, 0, samples.Length);
                    if (samples.Length > Rate && time.Elapsed.TotalSeconds > .7 * samples.Length / Rate) Steps = Fast;
                    return samples;
                }
                finally { SherpaOnnxDestroyOfflineTtsGeneratedAudio(audio); }
            }
        }

        public void Dispose() { SherpaOnnxDestroyOfflineTts(tts); }
    }

    // The default loudspeaker through winmm. Play adds to what is already playing.
    internal sealed class Loudspeaker : IDisposable
    {
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct Format { internal ushort Tag, Channels; internal uint Rate, Bytes; internal ushort Align, Bits, Extra; }
        [StructLayout(LayoutKind.Sequential)]
        private struct Header { internal IntPtr Data; internal uint Length, Recorded; internal IntPtr User; internal uint Flags, Loops; internal IntPtr Next, Reserved; }
        [DllImport("winmm.dll")] private static extern int waveOutOpen(out IntPtr handle, uint device, ref Format format, IntPtr callback, IntPtr instance, uint flags);
        [DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(IntPtr handle, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern int waveOutUnprepareHeader(IntPtr handle, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern int waveOutWrite(IntPtr handle, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern int waveOutReset(IntPtr handle);
        [DllImport("winmm.dll")] private static extern int waveOutClose(IntPtr handle);

        private static readonly int Size = Marshal.SizeOf(typeof(Header));
        private readonly System.Collections.Generic.List<IntPtr> blocks = new System.Collections.Generic.List<IntPtr>();
        private readonly object sync = new object();
        private readonly IntPtr handle;
        private bool closed;

        internal Loudspeaker(int rate)
        {
            var format = new Format { Tag = 1, Channels = 1, Rate = (uint)rate, Bytes = (uint)rate * 2, Align = 2, Bits = 16 };
            if (waveOutOpen(out handle, 0xFFFFFFFF, ref format, IntPtr.Zero, IntPtr.Zero, 0) != 0) throw new InvalidOperationException("loudspeaker");
        }

        internal void Play(float[] samples)
        {
            if (samples.Length == 0) return;
            var sound = new short[samples.Length];
            for (int i = 0; i < sound.Length; i++) sound[i] = (short)(Math.Max(-1f, Math.Min(1f, samples[i])) * 32767);
            lock (sync)
            {
                if (closed) return;
                IntPtr block = Marshal.AllocHGlobal(Size + sound.Length * 2);
                Marshal.StructureToPtr(new Header { Data = IntPtr.Add(block, Size), Length = (uint)sound.Length * 2 }, block, false);
                Marshal.Copy(sound, 0, IntPtr.Add(block, Size), sound.Length);
                blocks.Add(block);
                if (waveOutPrepareHeader(handle, block, Size) != 0 || waveOutWrite(handle, block, Size) != 0) throw new InvalidOperationException("loudspeaker");
            }
        }

        internal bool Busy
        {
            get
            {
                lock (sync)
                    foreach (IntPtr block in blocks)
                        if ((((Header)Marshal.PtrToStructure(block, typeof(Header))).Flags & 1) == 0) return !closed; // WHDR_DONE
                return false;
            }
        }

        internal void Stop() { lock (sync) if (!closed) waveOutReset(handle); }

        public void Dispose()
        {
            lock (sync)
            {
                if (closed) return;
                closed = true;
                waveOutReset(handle);
                foreach (IntPtr block in blocks) { waveOutUnprepareHeader(handle, block, Size); Marshal.FreeHGlobal(block); }
                waveOutClose(handle);
            }
        }
    }

    // Lucy's side.
    internal sealed class SpeakingClient : IDisposable
    {
        private readonly object sync = new object();
        private readonly Action failed; // On a background thread: no loudspeaker, or the voice cannot start.
        private Process process;
        private int failures;

        internal SpeakingClient(Action failed) { this.failed = failed; }

        // False when the voice of Windows has to speak instead.
        internal bool Say(string text, bool english, int voice)
        {
            return Send("say " + (english ? "en " : "it ") + voice.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + Ears.Encode(text), true);
        }

        internal void Warm() { Send("warm", true); }
        internal void Stop() { Send("stop", false); }

        private bool Send(string line, bool start)
        {
            lock (sync)
            {
                if (process == null && (!start || failures > 2 || !Start())) return false;
                try { process.StandardInput.WriteLine(line); process.StandardInput.Flush(); return true; }
                catch (Exception) { return false; } // Its Exited event cleans up.
            }
        }

        private bool Start()
        {
            if (!Speaking.Installed(Voice.Root)) return false;
            Process started = null;
            try
            {
                started = new Process { EnableRaisingEvents = true, StartInfo = new ProcessStartInfo(Path.Combine(Voice.Root, "bin", "LucyAI.exe"), Speaking.Option) {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true } };
                started.OutputDataReceived += (sender, e) => { if (e.Data == "error") failed(); };
                started.Exited += delegate {
                    lock (sync)
                    {
                        if (process != started) return;
                        process = null;
                        if (started.ExitCode != 0) failures++;
                    }
                    if (started.ExitCode != 0) failed();
                };
                started.Start();
                started.BeginOutputReadLine();
                process = started;
                return true;
            }
            catch (Exception) { failures++; if (started != null) started.Dispose(); return false; }
        }

        public void Dispose()
        {
            lock (sync)
            {
                if (process == null) return;
                var old = process;
                process = null;
                try { old.StandardInput.Close(); } catch (Exception) { }
            }
        }
    }
}
