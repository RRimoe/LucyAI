using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace LucyAI
{
    // 1.13: reads text in a picture with PP-OCRv6 small (PaddlePaddle, Apache-2.0): one network finds the lines, another reads
    // them. It knows accents, small print and dark windows better than the reader of Windows, and needs no language pack.
    // Everything stays in memory. The ONNX Runtime library is the one that Lucy already carries.
    internal static class ScreenReader
    {
        internal const string Folder = "ocr", Finder = "PP-OCRv6_small_det.onnx", Words = "PP-OCRv6_small_rec.onnx";
        internal const long FinderSize = 9880512, WordsSize = 21159378;
        private const int IdleSeconds = 60, MostSeconds = 8, LineHeight = 48, MaxLine = 3200;
        private static readonly object gate = new object();
        private static Network finder, words;
        private static Timer idle;

        internal static bool Installed(string root)
        {
            return Has(root, Finder, FinderSize) && Has(root, Words, WordsSize) && File.Exists(Path.Combine(root, "bin", "onnxruntime.dll"));
        }

        private static bool Has(string root, string name, long size)
        {
            var file = new FileInfo(Path.Combine(root, "models", Folder, name));
            return file.Exists && file.Length == size;
        }

        // Lucy's own reader when it is there, else the one of Windows. Null when neither can read.
        internal static List<OcrLine> Recognize(string root, Bitmap bitmap, string lang)
        {
            if (bitmap == null) return null;
            if (Installed(root))
            {
                var data = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                byte[] pixels = new byte[data.Width * 4 * data.Height];
                try { for (int y = 0; y < data.Height; y++) Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * data.Width * 4, data.Width * 4); }
                finally { bitmap.UnlockBits(data); }
                var lines = Read(root, pixels, bitmap.Width, bitmap.Height);
                if (lines != null) return lines;
            }
            return WindowsOcr.Recognize(bitmap, lang);
        }

        // Lines in the pixels of the picture, or null when it cannot read (the caller then uses Windows).
        // pixels: blue, green, red and one unused byte for each point.
        internal static List<OcrLine> Read(string root, byte[] pixels, int width, int height)
        {
            lock (gate)
            {
                try
                {
                    if (finder == null || words == null)
                    {
                        string folder = Path.Combine(root, "models", Folder);
                        finder = new Network(File.ReadAllBytes(Path.Combine(folder, Finder)));
                        words = new Network(File.ReadAllBytes(Path.Combine(folder, Words)));
                    }
                    var watch = Stopwatch.StartNew();
                    var lines = new List<OcrLine>();
                    foreach (var box in Find(pixels, width, height))
                    {
                        if (watch.Elapsed.TotalSeconds > MostSeconds) return null; // A page full of text on a slow PC: Windows is quicker.
                        if (lines.Count >= OcrText.MaxLines) break;
                        var line = Line(pixels, width, height, box);
                        if (line != null) lines.Add(line);
                    }
                    return lines;
                }
                catch (Exception) { Close(); return null; } // A missing library or a damaged file: Windows reads instead.
                finally
                {
                    if (idle == null) idle = new Timer(delegate { lock (gate) Close(); });
                    idle.Change(IdleSeconds * 1000, Timeout.Infinite); // 80 MB back when nobody asks to read.
                }
            }
        }

        private static void Close()
        {
            if (finder != null) finder.Dispose();
            if (words != null) words.Dispose();
            finder = words = null;
        }

        // ---- Where the lines are ----

        internal static double Zoom(int width, int height)
        {
            double zoom = Math.Max(1, Math.Min(2, 736.0 / Math.Min(width, height))); // Small print in a small picture.
            return Math.Min(zoom, 1920.0 / Math.Max(width, height));
        }

        private static List<Rectangle> Find(byte[] pixels, int width, int height)
        {
            double zoom = Zoom(width, height);
            int w = Math.Max(32, (int)Math.Round(width * zoom / 32) * 32), h = Math.Max(32, (int)Math.Round(height * zoom / 32) * 32);
            long[] shape;
            var map = finder.Run(Scale(pixels, width, height, new Rectangle(0, 0, width, height), w, h, w), new long[] { 1, 3, h, w }, out shape);
            if (shape.Length != 4 || shape[2] != h || shape[3] != w) throw new InvalidDataException();
            var boxes = new List<Rectangle>();
            foreach (var box in Boxes(map, w, h))
            {
                int left = Math.Max(0, (int)Math.Round((double)box.Left * width / w)), top = Math.Max(0, (int)Math.Round((double)box.Top * height / h));
                int right = Math.Min(width, (int)Math.Round((double)box.Right * width / w)), bottom = Math.Min(height, (int)Math.Round((double)box.Bottom * height / h));
                if (right - left > 3 && bottom - top > 3) boxes.Add(Rectangle.FromLTRB(left, top, right, bottom));
            }
            return boxes;
        }

        // Connected areas that are probably text, grown to the size of the letters: the network draws only the middle of a line.
        internal static List<Rectangle> Boxes(float[] map, int w, int h)
        {
            var on = new bool[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (map[y * w + x] > .3f)
                    {
                        on[y * w + x] = true;
                        if (x + 1 < w) on[y * w + x + 1] = true;
                        if (y + 1 < h) on[(y + 1) * w + x] = true;
                        if (x + 1 < w && y + 1 < h) on[(y + 1) * w + x + 1] = true;
                    }
            var boxes = new List<Rectangle>();
            var todo = new Stack<int>();
            for (int start = 0; start < on.Length; start++)
            {
                if (!on[start]) continue;
                int left = w, top = h, right = 0, bottom = 0, count = 0;
                double sum = 0;
                on[start] = false;
                todo.Push(start);
                while (todo.Count > 0)
                {
                    int at = todo.Pop(), x = at % w, y = at / w;
                    left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                    if (map[at] > .3f) { sum += map[at]; count++; }
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy, next = ny * w + nx;
                            if (nx < 0 || ny < 0 || nx >= w || ny >= h || !on[next]) continue;
                            on[next] = false;
                            todo.Push(next);
                        }
                }
                double boxWidth = right - left, boxHeight = bottom - top;
                if (Math.Min(boxWidth, boxHeight) < 3 || count == 0 || sum / count < .5) continue;
                double grow = boxWidth * boxHeight * 1.6 / (2 * (boxWidth + boxHeight));
                boxes.Add(Rectangle.FromLTRB((int)Math.Floor(left - grow), (int)Math.Floor(top - grow), (int)Math.Ceiling(right + grow), (int)Math.Ceiling(bottom + grow)));
            }
            return boxes;
        }

        // ---- What they say ----

        private static OcrLine Line(byte[] pixels, int width, int height, Rectangle box)
        {
            int w = Math.Max(16, Math.Min(MaxLine, (int)Math.Ceiling((double)LineHeight * box.Width / box.Height))), wide = Math.Max(160, (w + 7) / 8 * 8);
            long[] shape;
            var scores = words.Run(Scale(pixels, width, height, box, w, LineHeight, wide), new long[] { 1, 3, LineHeight, wide }, out shape);
            if (shape.Length != 3 || shape[2] < 1300) throw new InvalidDataException();
            int steps = (int)shape[1], classes = (int)shape[2], last = 0;
            var line = new OcrLine { Box = box };
            var text = new StringBuilder();
            var word = new StringBuilder();
            double sum = 0, perStep = (double)wide / steps * box.Width / w;
            int count = 0, from = 0, to = 0;
            Action close = () => {
                if (word.Length == 0) return;
                int left = Math.Max(box.Left, box.Left + (int)((from - .5) * perStep)), right = Math.Min(box.Right, box.Left + (int)Math.Ceiling((to + 1.5) * perStep));
                line.Words.Add(new OcrWord { Text = word.ToString(), Box = Rectangle.FromLTRB(left, box.Top, Math.Max(left + 1, right), box.Bottom) });
                word.Clear();
            };
            for (int step = 0; step < steps; step++)
            {
                int best = 0, row = step * classes;
                foreach (int c in Known) if (scores[row + c] > scores[row + best]) best = c;
                if (scores[row + classes - 1] > scores[row + best]) best = classes - 1; // The space comes last.
                if (best != 0 && best != last)
                {
                    char letter = best == classes - 1 ? ' ' : Letters[best];
                    text.Append(letter);
                    sum += scores[row + best]; count++;
                    if (letter == ' ') close();
                    else { if (word.Length == 0) from = step; to = step; word.Append(letter); }
                }
                last = best;
            }
            close();
            line.Text = Regex.Replace(Target.Clean(text.ToString()), @"\b[0Oo][x×](?=[0-9A-Fa-f]{4,})", "0x"); // Error codes.
            if (line.Text.Length > OcrText.MaxText) line.Text = line.Text.Substring(0, OcrText.MaxText);
            line.Conf = count == 0 ? 0 : sum / count;
            return line.Text.Length == 0 || line.Conf < .5 ? null : line;
        }

        // The network knows 18,708 characters, nearly all Chinese and Japanese: an icon would be read as one of them.
        // Only European letters and common signs count. Its list follows Unicode, so the place of each is known.
        private static readonly Dictionary<int, char> Letters = Alphabet();
        private static readonly int[] Known = new List<int>(Letters.Keys).ToArray();

        private static Dictionary<int, char> Alphabet()
        {
            var letters = new Dictionary<int, char>();
            Action<int, char, char> add = (at, first, end) => { for (int c = first; c <= end; c++) letters[at + c - first] = (char)c; };
            string plain = "!\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~";
            for (int i = 0; i < plain.Length; i++) letters[1 + i] = plain[i];
            add(33, '0', '9');
            add(43, 'A', 'Z');
            add(69, 'a', 'z');
            add(95, '\u00a2', '\u00ac');
            add(106, '\u00ae', '\u017f');
            string signs = "–—―‖‘’“”†‡•‥…‰′″";
            for (int i = 0; i < signs.Length; i++) letters[698 + i] = signs[i];
            add(757, '€', '€');
            add(1299, '●', '●');
            add(1568, '✓', '✓');
            return letters;
        }

        // ---- Pictures and the library ----

        // Part of the picture at another size, as the networks want it: blue, green and red apart, from -1 to 1. Zero on the right.
        private static float[] Scale(byte[] pixels, int width, int height, Rectangle part, int w, int h, int wide)
        {
            var result = new float[3 * h * wide];
            var x0 = new int[w]; var x1 = new int[w]; var fx = new float[w];
            for (int x = 0; x < w; x++)
            {
                double at = Math.Max(0, Math.Min(part.Width - 1, (x + .5) * part.Width / w - .5));
                x0[x] = (part.Left + (int)at) * 4; x1[x] = (part.Left + Math.Min(part.Width - 1, (int)at + 1)) * 4; fx[x] = (float)(at - (int)at);
            }
            for (int y = 0; y < h; y++)
            {
                double at = Math.Max(0, Math.Min(part.Height - 1, (y + .5) * part.Height / h - .5));
                int above = (part.Top + (int)at) * width * 4, below = (part.Top + Math.Min(part.Height - 1, (int)at + 1)) * width * 4;
                float fy = (float)(at - (int)at);
                for (int c = 0; c < 3; c++)
                {
                    int row = (c * h + y) * wide;
                    for (int x = 0; x < w; x++)
                    {
                        float up = pixels[above + x0[x] + c] + (pixels[above + x1[x] + c] - pixels[above + x0[x] + c]) * fx[x];
                        float down = pixels[below + x0[x] + c] + (pixels[below + x1[x] + c] - pixels[below + x0[x] + c]) * fx[x];
                        result[row + x] = (up + (down - up) * fy) / 127.5f - 1;
                    }
                }
            }
            return result;
        }

        // The few calls of the ONNX Runtime C interface that are needed, by their place in its table (fixed since version 1).
        private sealed class Network : IDisposable
        {
            [DllImport("onnxruntime", ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)] private static extern IntPtr OrtGetApiBase();
            [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr GetApi(uint version);
            [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr Message(IntPtr status);
            [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Free(IntPtr item);
            [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr Make(out IntPtr item);
            [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr Set(IntPtr item);
            [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr SetNumber(IntPtr item, int value);
            [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr MakeEnv(int level, IntPtr name, out IntPtr env);
            [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr MakeSession(IntPtr env, byte[] model, UIntPtr size, IntPtr options, out IntPtr session);
            [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr MakeMemory(int allocator, int kind, out IntPtr info);
            [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr MakeTensor(IntPtr info, IntPtr data, UIntPtr bytes, long[] shape, UIntPtr rank, int type, out IntPtr value);
            [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr Get(IntPtr item, out IntPtr value);
            [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr GetShape(IntPtr info, long[] shape, UIntPtr rank);
            [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr RunSession(IntPtr session, IntPtr options, IntPtr[] inputNames, IntPtr[] inputs, UIntPtr inputCount,
                IntPtr[] outputNames, UIntPtr outputCount, IntPtr[] outputs);

            private static IntPtr api, env, memory, input, output;
            private IntPtr session;

            private static T Call<T>(int place) where T : class
            {
                return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(api, place * IntPtr.Size), typeof(T));
            }

            private static void Check(IntPtr status)
            {
                if (status == IntPtr.Zero) return;
                string message = Marshal.PtrToStringAnsi(Call<Message>(2)(status));
                Call<Free>(93)(status);
                throw new InvalidOperationException(message);
            }

            internal Network(byte[] model)
            {
                if (api == IntPtr.Zero)
                {
                    var table = ((GetApi)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(OrtGetApiBase()), typeof(GetApi)))(17);
                    if (table == IntPtr.Zero) throw new DllNotFoundException();
                    api = table;
                    input = Marshal.StringToHGlobalAnsi("x");
                    output = Marshal.StringToHGlobalAnsi("fetch_name_0");
                }
                if (env == IntPtr.Zero) Check(Call<MakeEnv>(3)(3, input, out env));
                if (memory == IntPtr.Zero) Check(Call<MakeMemory>(69)(1, 0, out memory));
                IntPtr options;
                Check(Call<Make>(10)(out options));
                try
                {
                    Check(Call<SetNumber>(24)(options, Math.Max(1, Math.Min(4, Environment.ProcessorCount / 2))));
                    Check(Call<Set>(19)(options)); // No memory kept between one picture and the next: their sizes differ.
                    Check(Call<Set>(17)(options));
                    Check(Call<MakeSession>(8)(env, model, (UIntPtr)model.Length, options, out session));
                }
                finally { Call<Free>(100)(options); }
            }

            internal float[] Run(float[] data, long[] shape, out long[] resultShape)
            {
                var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
                IntPtr tensor = IntPtr.Zero, info = IntPtr.Zero;
                var results = new IntPtr[1];
                try
                {
                    Check(Call<MakeTensor>(49)(memory, pin.AddrOfPinnedObject(), (UIntPtr)(data.Length * 4L), shape, (UIntPtr)shape.Length, 1, out tensor));
                    Check(Call<RunSession>(9)(session, IntPtr.Zero, new[] { input }, new[] { tensor }, (UIntPtr)1, new[] { output }, (UIntPtr)1, results));
                    IntPtr rank, values;
                    Check(Call<Get>(65)(results[0], out info));
                    Check(Call<Get>(61)(info, out rank));
                    resultShape = new long[(int)rank];
                    Check(Call<GetShape>(62)(info, resultShape, (UIntPtr)resultShape.Length));
                    long count = 1;
                    foreach (long side in resultShape) count *= side;
                    var result = new float[count];
                    Check(Call<Get>(51)(results[0], out values));
                    Marshal.Copy(values, result, 0, result.Length);
                    return result;
                }
                finally
                {
                    pin.Free();
                    if (info != IntPtr.Zero) Call<Free>(99)(info);
                    if (results[0] != IntPtr.Zero) Call<Free>(96)(results[0]);
                    if (tensor != IntPtr.Zero) Call<Free>(96)(tensor);
                }
            }

            public void Dispose()
            {
                if (session != IntPtr.Zero) Call<Free>(95)(session);
                session = IntPtr.Zero;
            }
        }
    }
}
