using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace LucyAI
{
    // One line of recognized text. Box is in the pixels of the image that was read.
    // Recognized text is spoken and shown, never logged or saved.
    internal sealed class OcrLine
    {
        internal string Text = "";
        internal Rectangle Box;
        internal double Conf = 1;
        internal List<OcrWord> Words = new List<OcrWord>();
    }

    internal sealed class OcrWord
    {
        internal string Text = "";
        internal Rectangle Box;
    }

    // Pure helpers: worker replies, reading order, what to say, and where a named command is.
    internal static class OcrText
    {
        internal const int MaxLines = 200, MaxText = 200;

        // {"lines":[{"text": "...", "box": [x, y, w, h], "conf": 0.98}, ...]} from voice\ocr.py, or null.
        internal static List<OcrLine> Parse(string json)
        {
            var root = MiniJson.Parse(json) as Dictionary<string, object>;
            object value;
            if (root == null || !root.TryGetValue("lines", out value) || !(value is List<object>)) return null;
            var lines = new List<OcrLine>();
            foreach (object item in (List<object>)value)
            {
                if (lines.Count >= MaxLines) break;
                var line = item as Dictionary<string, object>;
                if (line == null) continue;
                object text, box, conf;
                if (!line.TryGetValue("text", out text) || !(text is string) ||
                    !line.TryGetValue("box", out box) || !(box is List<object>)) continue;
                var numbers = (List<object>)box;
                if (numbers.Count != 4 || !(numbers[0] is double && numbers[1] is double &&
                                            numbers[2] is double && numbers[3] is double)) continue;
                int x = Clamp((double)numbers[0]), y = Clamp((double)numbers[1]);
                int w = Clamp((double)numbers[2]), h = Clamp((double)numbers[3]);
                string clean = Target.Clean((string)text);
                if (clean.Length == 0 || w <= 0 || h <= 0) continue;
                if (clean.Length > MaxText) clean = clean.Substring(0, MaxText);
                double confidence = line.TryGetValue("conf", out conf) && conf is double ? (double)conf : 1;
                lines.Add(new OcrLine { Text = clean, Box = new Rectangle(x, y, w, h),
                                        Conf = Math.Max(0, Math.Min(1, confidence)) });
            }
            return lines;
        }

        private static int Clamp(double value)
        {
            if (Double.IsNaN(value)) return -1;
            return (int)Math.Max(-1, Math.Min(100000, Math.Round(value)));
        }

        // Reading order: rows top to bottom (lines whose vertical centres fall inside each other),
        // left to right inside a row.
        internal static List<OcrLine> Order(IEnumerable<OcrLine> lines)
        {
            var sorted = new List<OcrLine>();
            if (lines == null) return sorted;
            foreach (var line in lines) if (line != null && line.Text.Length > 0) sorted.Add(line);
            sorted.Sort(delegate(OcrLine a, OcrLine b) {
                int ca = a.Box.Top + a.Box.Height / 2, cb = b.Box.Top + b.Box.Height / 2;
                bool sameRow = Math.Abs(ca - cb) <= Math.Max(4, Math.Min(a.Box.Height, b.Box.Height) / 2);
                if (sameRow && a.Box.Left != b.Box.Left) return a.Box.Left.CompareTo(b.Box.Left);
                return ca != cb ? ca.CompareTo(cb) : a.Box.Left.CompareTo(b.Box.Left);
            });
            return sorted;
        }

        // Ordered lines starting at the row under (or nearest above/below) the point.
        internal static List<OcrLine> From(List<OcrLine> ordered, Point point)
        {
            if (ordered == null || ordered.Count == 0) return new List<OcrLine>();
            int start = 0;
            double best = Double.MaxValue;
            for (int i = 0; i < ordered.Count; i++)
            {
                var box = ordered[i].Box;
                double dy = point.Y < box.Top ? box.Top - point.Y : point.Y > box.Bottom ? point.Y - box.Bottom : 0;
                double dx = point.X < box.Left ? box.Left - point.X : point.X > box.Right ? point.X - box.Right : 0;
                double distance = dy * 100 + dx; // The row comes first, then the column.
                if (distance < best) { best = distance; start = i; }
            }
            // Begin with the whole row: the pointer may rest in the middle of a sentence.
            int row = ordered[start].Box.Top + ordered[start].Box.Height / 2;
            while (start > 0)
            {
                var previous = ordered[start - 1].Box;
                if (Math.Abs(previous.Top + previous.Height / 2 - row) > Math.Max(4, previous.Height / 2)) break;
                start--;
            }
            return ordered.GetRange(start, ordered.Count - start);
        }

        // Up to maxSentences sentences and maxChars characters, cut at a sentence or word boundary.
        internal static string Speakable(IEnumerable<OcrLine> lines, int maxSentences, int maxChars)
        {
            var text = new StringBuilder();
            if (lines != null)
                foreach (var line in lines)
                {
                    if (text.Length > maxChars * 2) break;
                    string part = line.Text.Trim();
                    if (part.Length == 0) continue;
                    // A hyphen at the end of a line joins the word.
                    if (text.Length > 0 && text[text.Length - 1] == '-') text.Length--;
                    else if (text.Length > 0) text.Append(' ');
                    text.Append(part);
                }
            string all = Target.Clean(text.ToString());
            int sentences = 0, end = -1;
            for (int i = 0; i < all.Length && i < maxChars; i++)
            {
                char c = all[i];
                if ((c == '.' || c == '!' || c == '?' || c == ':') && (i + 1 == all.Length || all[i + 1] == ' '))
                {
                    end = i + 1;
                    if (++sentences >= maxSentences) break;
                }
            }
            if (end > 0 && (sentences >= maxSentences || all.Length > maxChars)) return all.Substring(0, end);
            if (all.Length <= maxChars) return all;
            int space = all.LastIndexOf(' ', maxChars - 1);
            return (space > maxChars / 2 ? all.Substring(0, space) : all.Substring(0, maxChars)).TrimEnd() + "…";
        }

        // Union of the boxes (image pixels).
        internal static Rectangle Bounds(IEnumerable<OcrLine> lines)
        {
            var union = Rectangle.Empty;
            if (lines == null) return union;
            foreach (var line in lines) union = union.IsEmpty ? line.Box : Rectangle.Union(union, line.Box);
            return union;
        }

        // The part of a line that holds the words of target: word boxes when the engine gave them,
        // else an estimate from character positions (monospace approximation, good enough to point).
        internal static Rectangle Narrow(OcrLine line, string target)
        {
            var wanted = Intent.Content(target);
            if (line == null || wanted.Count == 0) return line == null ? Rectangle.Empty : line.Box;
            if (line.Words.Count > 0)
            {
                var hit = Rectangle.Empty;
                foreach (var word in line.Words)
                {
                    string spoken = Intent.Normalize(word.Text);
                    bool match = false;
                    foreach (string token in wanted)
                        foreach (string form in Intent.Forms(token))
                            if (spoken.Length > 0 && Intent.Similar(form, spoken) > 0) match = true;
                    if (match) hit = hit.IsEmpty ? word.Box : Rectangle.Union(hit, word.Box);
                }
                return hit.IsEmpty ? line.Box : hit;
            }
            string text = line.Text;
            string lower = Intent.Normalize(text);
            if (lower.Length != text.Length) return line.Box; // Normalization moved characters: keep the line.
            int first = -1, last = -1;
            foreach (string token in wanted)
                foreach (string form in Intent.Forms(token))
                {
                    int at = IndexOfWord(lower, form);
                    if (at < 0) continue;
                    first = first < 0 ? at : Math.Min(first, at);
                    last = Math.Max(last, at + form.Length);
                    break;
                }
            if (first < 0) return line.Box;
            double perChar = (double)line.Box.Width / Math.Max(1, text.Length);
            int left = line.Box.Left + (int)Math.Floor(first * perChar);
            int right = line.Box.Left + (int)Math.Ceiling(last * perChar);
            return Rectangle.FromLTRB(Math.Max(line.Box.Left, left - 2), line.Box.Top,
                                      Math.Min(line.Box.Right, Math.Max(left + 4, right + 2)), line.Box.Bottom);
        }

        private static int IndexOfWord(string text, string word)
        {
            for (int at = text.IndexOf(word, StringComparison.Ordinal); at >= 0;
                 at = text.IndexOf(word, at + 1, StringComparison.Ordinal))
                if (at == 0 || text[at - 1] == ' ') return at;
            return -1;
        }

        // Text lines as pseudo-elements in screen pixels, for the same matching as Guide me.
        // Id "t<n>" is the line's position in lines, counted from 1.
        internal static List<Element> Elements(IList<OcrLine> lines, Rectangle region, Size image)
        {
            var elements = new List<Element>();
            if (lines == null) return elements;
            for (int i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                string name = line == null ? "" : Target.Clean(line.Text);
                if (name.Length == 0 || name.Length > 80 || line.Conf < .5) continue;
                var bounds = Capture.ToScreen(line.Box, region, image);
                if (bounds.IsEmpty) continue;
                elements.Add(new Element {
                    Id = "t" + (i + 1).ToString(CultureInfo.InvariantCulture), Kind = "text", Name = name,
                    Type = System.Windows.Automation.ControlType.Text, Bounds = bounds, Enabled = true
                });
            }
            return elements;
        }

        // The line an element of Elements came from, or null.
        internal static OcrLine LineOf(IList<OcrLine> lines, Element element)
        {
            int index;
            if (lines == null || element == null || element.Id == null || !element.Id.StartsWith("t", StringComparison.Ordinal) ||
                !Int32.TryParse(element.Id.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out index) ||
                index < 1 || index > lines.Count) return null;
            return lines[index - 1];
        }
    }

    // Minimal strict JSON reader: objects, arrays, strings, numbers (as double), true, false, null.
    internal static class MiniJson
    {
        internal static object Parse(string json)
        {
            if (json == null || json.Length > (4 << 20)) return null;
            int i = 0;
            try
            {
                object value = Value(json, ref i, 0);
                Skip(json, ref i);
                return i == json.Length ? value : null;
            }
            catch (FormatException) { return null; }
        }

        private static void Skip(string s, ref int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n')) i++;
        }

        private static object Value(string s, ref int i, int depth)
        {
            if (depth > 16) throw new FormatException();
            Skip(s, ref i);
            if (i >= s.Length) throw new FormatException();
            char c = s[i];
            if (c == '{')
            {
                var map = new Dictionary<string, object>(StringComparer.Ordinal);
                i++;
                Skip(s, ref i);
                if (i < s.Length && s[i] == '}') { i++; return map; }
                while (true)
                {
                    Skip(s, ref i);
                    string key = Text(s, ref i);
                    Skip(s, ref i);
                    if (i >= s.Length || s[i] != ':') throw new FormatException();
                    i++;
                    if (map.ContainsKey(key)) throw new FormatException();
                    map[key] = Value(s, ref i, depth + 1);
                    Skip(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == '}') { i++; return map; }
                    throw new FormatException();
                }
            }
            if (c == '[')
            {
                var list = new List<object>();
                i++;
                Skip(s, ref i);
                if (i < s.Length && s[i] == ']') { i++; return list; }
                while (true)
                {
                    list.Add(Value(s, ref i, depth + 1));
                    Skip(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == ']') { i++; return list; }
                    throw new FormatException();
                }
            }
            if (c == '"') return Text(s, ref i);
            if (String.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (String.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (String.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int start = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            double number;
            if (i == start || !Double.TryParse(s.Substring(start, i - start), NumberStyles.Float,
                                               CultureInfo.InvariantCulture, out number)) throw new FormatException();
            return number;
        }

        private static string Text(string s, ref int i)
        {
            if (i >= s.Length || s[i] != '"') throw new FormatException();
            var text = new StringBuilder();
            for (i++; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"') { i++; return text.ToString(); }
                if (c < ' ') throw new FormatException();
                if (c != '\\') { text.Append(c); continue; }
                if (++i >= s.Length) throw new FormatException();
                switch (s[i])
                {
                    case '"': text.Append('"'); break;
                    case '\\': text.Append('\\'); break;
                    case '/': text.Append('/'); break;
                    case 'b': text.Append('\b'); break;
                    case 'f': text.Append('\f'); break;
                    case 'n': text.Append('\n'); break;
                    case 'r': text.Append('\r'); break;
                    case 't': text.Append('\t'); break;
                    case 'u':
                        int code;
                        if (i + 4 >= s.Length || !Int32.TryParse(s.Substring(i + 1, 4), NumberStyles.AllowHexSpecifier,
                            CultureInfo.InvariantCulture, out code)) throw new FormatException();
                        text.Append((char)code);
                        i += 4;
                        break;
                    default: throw new FormatException();
                }
            }
            throw new FormatException();
        }
    }

    // The OCR built into Windows 10/11 (Windows.Media.Ocr): no download, no Python, works offline with
    // the OCR language features Windows installs with its display languages. Reached through
    // reflection on the WinRT projection of .NET Framework 4.8, so build.cmd needs no Windows SDK or
    // .winmd reference and Lucy still compiles and runs where WinRT is unavailable (then this returns
    // null and Lucy falls back to the optional Python OCR). Call on an MTA worker thread.
    internal static class WindowsOcr
    {
        private const string Winrt = ", Windows, ContentType=WindowsRuntime";
        private const string Interop = "System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089";
        private const int BitmapBgra8 = 87; // Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8
        private static readonly object gate = new object();
        private static bool loaded;
        private static Type engineType, bitmapType, formatType, resultType;
        private static MethodInfo asBuffer, asTask;

        // WinRT types resolve by namespace; the assembly part is a hint, so try the usual spellings.
        private static Type WinRT(string name)
        {
            var type = Type.GetType(name + Winrt, false);
            if (type != null) return type;
            string[] parts = name.Split('.');
            return parts.Length < 3 ? null :
                Type.GetType(name + ", " + parts[0] + "." + parts[1] + ", ContentType=WindowsRuntime", false);
        }

        private static bool Load()
        {
            lock (gate)
            {
                if (loaded) return engineType != null;
                loaded = true;
                try
                {
                    var interop = Assembly.Load(Interop);
                    var buffers = interop.GetType("System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions");
                    var tasks = interop.GetType("System.WindowsRuntimeSystemExtensions");
                    if (buffers == null || tasks == null) return false;
                    asBuffer = buffers.GetMethod("AsBuffer", new[] { typeof(byte[]) });
                    foreach (var method in tasks.GetMethods(BindingFlags.Public | BindingFlags.Static))
                    {
                        var parameters = method.GetParameters();
                        if (method.Name == "AsTask" && method.IsGenericMethodDefinition && parameters.Length == 1 &&
                            parameters[0].ParameterType.Name == "IAsyncOperation`1") { asTask = method; break; }
                    }
                    var engine = WinRT("Windows.Media.Ocr.OcrEngine");
                    bitmapType = WinRT("Windows.Graphics.Imaging.SoftwareBitmap");
                    formatType = WinRT("Windows.Graphics.Imaging.BitmapPixelFormat");
                    resultType = WinRT("Windows.Media.Ocr.OcrResult");
                    if (asBuffer == null || asTask == null || bitmapType == null || formatType == null || resultType == null)
                        return false;
                    engineType = engine;
                }
                catch (Exception) { engineType = null; }
                return engineType != null;
            }
        }

        internal static bool Available { get { return Load(); } }

        private static object Static(Type type, string property)
        {
            var info = type.GetProperty(property, BindingFlags.Public | BindingFlags.Static);
            return info == null ? null : info.GetValue(null, null);
        }

        private static object Get(object target, string property)
        {
            if (target == null) return null;
            var info = target.GetType().GetProperty(property, BindingFlags.Public | BindingFlags.Instance);
            return info == null ? null : info.GetValue(target, null);
        }

        // An engine for "it" or "en" when Windows has that OCR language, else one for the user's profile
        // languages (Latin-script recognizers also read the other language well), else null.
        private static object Engine(string lang)
        {
            var languages = Static(engineType, "AvailableRecognizerLanguages") as IEnumerable;
            if (languages != null)
                foreach (object language in languages)
                {
                    string tag = Get(language, "LanguageTag") as string ?? "";
                    if (tag.Equals(lang, StringComparison.OrdinalIgnoreCase) ||
                        tag.StartsWith(lang + "-", StringComparison.OrdinalIgnoreCase))
                    {
                        var create = engineType.GetMethod("TryCreateFromLanguage", BindingFlags.Public | BindingFlags.Static);
                        object engine = create == null ? null : create.Invoke(null, new[] { language });
                        if (engine != null) return engine;
                    }
                }
            var profile = engineType.GetMethod("TryCreateFromUserProfileLanguages", BindingFlags.Public | BindingFlags.Static);
            return profile == null ? null : profile.Invoke(null, null);
        }

        private static object Await(object operation, Type result, int milliseconds)
        {
            var task = (Task)asTask.MakeGenericMethod(result).Invoke(null, new[] { operation });
            if (!task.Wait(milliseconds)) throw new TimeoutException();
            return task.GetType().GetProperty("Result").GetValue(task, null);
        }

        private static Rectangle Box(object rect, double scale)
        {
            double x = Convert.ToDouble(Get(rect, "X"), CultureInfo.InvariantCulture);
            double y = Convert.ToDouble(Get(rect, "Y"), CultureInfo.InvariantCulture);
            double w = Convert.ToDouble(Get(rect, "Width"), CultureInfo.InvariantCulture);
            double h = Convert.ToDouble(Get(rect, "Height"), CultureInfo.InvariantCulture);
            return Rectangle.FromLTRB((int)Math.Floor(x * scale), (int)Math.Floor(y * scale),
                                      (int)Math.Ceiling((x + w) * scale), (int)Math.Ceiling((y + h) * scale));
        }

        // Lines (boxes in bitmap pixels), an empty list when there is no text, or null when Windows OCR
        // is unavailable (no WinRT, no OCR language) or fails.
        internal static List<OcrLine> Recognize(Bitmap bitmap, string lang)
        {
            if (bitmap == null || !Load()) return null;
            object engine = null, software = null;
            Bitmap scaled = null;
            try
            {
                engine = Engine(lang == "en" ? "en" : "it");
                if (engine == null) return null;
                int side = Capture.OcrSide;
                try { side = Math.Max(256, Convert.ToInt32(Static(engineType, "MaxImageDimension"), CultureInfo.InvariantCulture)); }
                catch (Exception) { }
                scaled = Capture.Shrink(bitmap, side);
                double back = (double)bitmap.Width / scaled.Width;
                var area = new Rectangle(0, 0, scaled.Width, scaled.Height);
                var data = scaled.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                byte[] pixels;
                try
                {
                    pixels = new byte[data.Stride * data.Height];
                    Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
                }
                finally { scaled.UnlockBits(data); }
                object buffer = asBuffer.Invoke(null, new object[] { pixels });
                MethodInfo copy = null;
                foreach (var method in bitmapType.GetMethods(BindingFlags.Public | BindingFlags.Static))
                    if (method.Name == "CreateCopyFromBuffer" && method.GetParameters().Length == 4) { copy = method; break; }
                if (copy == null) return null;
                software = copy.Invoke(null, new[] { buffer, Enum.ToObject(formatType, BitmapBgra8), (object)scaled.Width, (object)scaled.Height });
                var recognize = engineType.GetMethod("RecognizeAsync", BindingFlags.Public | BindingFlags.Instance);
                if (recognize == null) return null;
                object result = Await(recognize.Invoke(engine, new[] { software }), resultType, 10000);
                var lines = new List<OcrLine>();
                var found = Get(result, "Lines") as IEnumerable;
                if (found == null) return lines;
                foreach (object item in found)
                {
                    if (lines.Count >= OcrText.MaxLines) break;
                    var line = new OcrLine { Text = Target.Clean(Get(item, "Text") as string), Conf = 1 };
                    var words = Get(item, "Words") as IEnumerable;
                    if (words != null)
                        foreach (object word in words)
                        {
                            var box = Box(Get(word, "BoundingRect"), back);
                            line.Words.Add(new OcrWord { Text = Target.Clean(Get(word, "Text") as string), Box = box });
                            line.Box = line.Box.IsEmpty ? box : Rectangle.Union(line.Box, box);
                        }
                    if (line.Text.Length > OcrText.MaxText) line.Text = line.Text.Substring(0, OcrText.MaxText);
                    if (line.Text.Length > 0 && !line.Box.IsEmpty) lines.Add(line);
                }
                return lines;
            }
            catch (Exception) { return null; } // Reflection, COM and timeout errors all mean "not available".
            finally
            {
                var closable = software as IDisposable;
                if (closable != null) closable.Dispose();
                if (scaled != null && scaled != bitmap) scaled.Dispose();
            }
        }
    }
}
