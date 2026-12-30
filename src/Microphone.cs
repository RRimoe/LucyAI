using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace LucyAI
{
    // The default microphone through winmm: 16 kHz mono, a tenth of a second at a time. Windows converts the format.
    internal sealed class Microphone : IDisposable
    {
        private const int Buffers = 12, Samples = SherpaEars.Rate / 10;
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct Format { internal ushort Tag, Channels; internal uint Rate, Bytes; internal ushort Align, Bits, Extra; }
        [StructLayout(LayoutKind.Sequential)]
        private struct Header { internal IntPtr Data; internal uint Length, Recorded; internal IntPtr User; internal uint Flags, Loops; internal IntPtr Next, Reserved; }
        [DllImport("winmm.dll")] private static extern uint waveInGetNumDevs();
        [DllImport("winmm.dll")] private static extern int waveInOpen(out IntPtr handle, uint device, ref Format format, IntPtr callback, IntPtr instance, uint flags);
        [DllImport("winmm.dll")] private static extern int waveInPrepareHeader(IntPtr handle, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern int waveInUnprepareHeader(IntPtr handle, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern int waveInAddBuffer(IntPtr handle, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern int waveInStart(IntPtr handle);
        [DllImport("winmm.dll")] private static extern int waveInReset(IntPtr handle);
        [DllImport("winmm.dll")] private static extern int waveInClose(IntPtr handle);

        private readonly AutoResetEvent signal = new AutoResetEvent(false);
        private readonly IntPtr[] headers = new IntPtr[Buffers];
        private readonly Action<float[]> receive;
        private readonly Thread thread;
        private IntPtr handle;
        private volatile bool closing;
        private int last = Environment.TickCount;

        // The device was unplugged or taken away: nothing arrives any more.
        internal bool Dead { get { return unchecked(Environment.TickCount - last) > 4000; } }

        internal Microphone(Action<float[]> receive)
        {
            this.receive = receive;
            var format = new Format { Tag = 1, Channels = 1, Rate = SherpaEars.Rate, Bytes = SherpaEars.Rate * 2, Align = 2, Bits = 16 };
            if (waveInGetNumDevs() == 0 || waveInOpen(out handle, 0xFFFFFFFF, ref format, signal.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, 0x50000) != 0)
            {
                handle = IntPtr.Zero;
                signal.Dispose();
                throw new InvalidOperationException("microphone");
            }
            int size = Marshal.SizeOf(typeof(Header));
            for (int i = 0; i < Buffers; i++)
            {
                headers[i] = Marshal.AllocHGlobal(size + Samples * 2);
                Marshal.StructureToPtr(new Header { Data = IntPtr.Add(headers[i], size), Length = Samples * 2 }, headers[i], false);
                waveInPrepareHeader(handle, headers[i], size);
                waveInAddBuffer(handle, headers[i], size);
            }
            thread = new Thread(Read) { IsBackground = true, Name = "Microphone" };
            thread.Start();
            if (waveInStart(handle) == 0) return;
            Dispose();
            throw new InvalidOperationException("microphone");
        }

        private void Read()
        {
            int size = Marshal.SizeOf(typeof(Header)), next = 0;
            var bytes = new short[Samples];
            while (!closing)
            {
                signal.WaitOne(500);
                while (!closing)
                {
                    var header = (Header)Marshal.PtrToStructure(headers[next], typeof(Header));
                    if ((header.Flags & 1) == 0) break; // WHDR_DONE
                    int count = Math.Min(Samples, (int)header.Recorded / 2);
                    Marshal.Copy(header.Data, bytes, 0, count);
                    waveInAddBuffer(handle, headers[next], size);
                    next = (next + 1) % Buffers;
                    if (count == 0) continue;
                    last = Environment.TickCount;
                    var samples = new float[count];
                    for (int i = 0; i < count; i++) samples[i] = bytes[i] / 32768f;
                    receive(samples);
                }
            }
        }

        public void Dispose()
        {
            if (closing) return;
            closing = true;
            signal.Set();
            thread.Join();
            waveInReset(handle);
            int size = Marshal.SizeOf(typeof(Header));
            foreach (IntPtr header in headers) { waveInUnprepareHeader(handle, header, size); Marshal.FreeHGlobal(header); }
            waveInClose(handle);
            signal.Dispose();
        }
    }
}
