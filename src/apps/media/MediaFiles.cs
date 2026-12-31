using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace LucyAI.Apps.Media
{
    // 1.12.0 image and video viewer, the part without windows: which files it opens, their order in the
    // folder, zoom geometry. The phrases are in MediaWords.cs. MediaPicture.cs decodes, MediaPane.cs shows.
    internal enum MediaKind { None, Image, Video }

    internal static class MediaTypes
    {
        // Decoded by the image codecs of Windows. The second list needs a free extension from the Microsoft Store.
        private static readonly string[] Images = { ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".bmp", ".dib", ".gif", ".tif", ".tiff", ".ico", ".jxr", ".wdp" };
        private static readonly string[] Extra = { ".webp", ".heic", ".heif", ".avif", ".dng", ".cr2", ".cr3", ".nef", ".arw", ".orf", ".rw2", ".raf" };
        private static readonly string[] Videos = { ".mp4", ".m4v", ".mov", ".avi", ".wmv", ".asf", ".mkv", ".webm", ".mpg", ".mpeg", ".3gp", ".3g2", ".ts", ".m2ts", ".mts" };
        // Pictures and videos no part of Windows decodes: said by name instead of "damaged file".
        private static readonly string[] Never = { ".svg", ".psd", ".ai", ".eps", ".xcf", ".flv", ".swf", ".ogv", ".rm", ".rmvb", ".vob", ".jxl", ".jp2" };

        internal static string Extension(string path)
        {
            try { return Path.GetExtension(path ?? "").ToLowerInvariant(); }
            catch (ArgumentException) { return ""; }
        }

        internal static MediaKind KindOf(string path)
        {
            string ext = Extension(path);
            if (Array.IndexOf(Images, ext) >= 0 || Array.IndexOf(Extra, ext) >= 0) return MediaKind.Image;
            return Array.IndexOf(Videos, ext) >= 0 ? MediaKind.Video : MediaKind.None;
        }

        internal static string[] All
        {
            get
            {
                var all = new List<string>();
                foreach (var group in new[] { Images, Extra, Videos }) all.AddRange(group);
                return all.ToArray();
            }
        }

        // For the "open" dialog: "*.jpg;*.png;…".
        internal static string Pattern
        {
            get { return "*" + String.Join(";*", All); }
        }

        // Why a file is not shown before even trying, or null when it is worth trying.
        internal static string Refusal(string path)
        {
            if (KindOf(path) != MediaKind.None) return null;
            string ext = Extension(path);
            if (Array.IndexOf(Never, ext) >= 0)
                return Lang.T("Il formato " + Name(ext) + " non è supportato dal visualizzatore.", "The viewer doesn’t support the " + Name(ext) + " format.");
            return Lang.T("Questo file non è un’immagine o un video che so aprire.", "This file isn’t an image or a video I can open.");
        }

        // Why the decoder of Windows refused a file with a known extension.
        internal static string Failure(string path)
        {
            string ext = Extension(path), name = Name(ext);
            if (ext == ".avif")
                return Lang.T("Non riesco ad aprire questo file AVIF. Di solito manca «AV1 Video Extension», gratuita nel Microsoft Store.",
                              "I can’t open this AVIF file. Usually “AV1 Video Extension”, free in the Microsoft Store, is missing.");
            if (ext == ".heic" || ext == ".heif")
                return Lang.T("Non riesco ad aprire questa foto HEIC. Servono «Estensioni per immagini HEIF» ed «Estensioni video HEVC» dal Microsoft Store.",
                              "I can’t open this HEIC photo. It needs “HEIF Image Extensions” and “HEVC Video Extensions” from the Microsoft Store.");
            if (ext == ".webp")
                return Lang.T("Non riesco ad aprire questo file WEBP. È danneggiato o manca «Estensioni per immagini Webp», gratuita nel Microsoft Store.",
                              "I can’t open this WEBP file. It is damaged or “Webp Image Extensions”, free in the Microsoft Store, is missing.");
            if (Array.IndexOf(Extra, ext) >= 0)
                return Lang.T("Non riesco ad aprire questa foto " + name + ". Serve «Raw Image Extension», gratuita nel Microsoft Store.",
                              "I can’t open this " + name + " photo. It needs “Raw Image Extension”, free in the Microsoft Store.");
            if (KindOf(path) == MediaKind.Video)
                return Lang.T("Windows non riesce a riprodurre questo video " + name + ". Il file è danneggiato o usa un formato interno non supportato, per esempio HEVC.",
                              "Windows can’t play this " + name + " video. The file is damaged or uses an unsupported inner format, such as HEVC.");
            return Lang.T("Non riesco ad aprire questa immagine: il file sembra danneggiato.", "I can’t open this image: the file looks damaged.");
        }

        private static string Name(string ext) { return ext.TrimStart('.').ToUpperInvariant(); }
    }

    // The images and videos of one folder, in the order Explorer uses for names ("foto2" before "foto10").
    internal sealed class MediaFolder
    {
        private readonly List<string> files;
        private int index;

        internal MediaFolder(string path)
        {
            path = Path.GetFullPath(path);
            files = Files(Path.GetDirectoryName(path));
            index = files.FindIndex(delegate(string f) { return String.Equals(f, path, StringComparison.OrdinalIgnoreCase); });
            if (index < 0) { files.Add(path); files.Sort(Compare); index = files.IndexOf(path); }
        }

        internal int Count { get { return files.Count; } }
        internal int Index { get { return index; } }
        internal string Current { get { return files[index]; } }

        // False at either end: it never wraps around, so "next" on the last photo says it is the last.
        internal bool Move(int step) { return Go(index + step); }
        internal bool Go(int target)
        {
            if (target < 0 || target >= files.Count || target == index) return false;
            index = target;
            return true;
        }

        // In order; empty when there is nothing to show or the folder cannot be read.
        internal static List<string> Files(string folder)
        {
            var files = new List<string>();
            try
            {
                foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
                    if (MediaTypes.KindOf(file.Name) != MediaKind.None && (file.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0) files.Add(file.FullName);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            files.Sort(Compare);
            return files;
        }

        internal static int Compare(string a, string b)
        {
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (Digit(a[i]) && Digit(b[j]))
                {
                    int si = i, sj = j;
                    while (i < a.Length && Digit(a[i])) i++;
                    while (j < b.Length && Digit(b[j])) j++;
                    string x = a.Substring(si, i - si).TrimStart('0'), y = b.Substring(sj, j - sj).TrimStart('0');
                    int order = x.Length != y.Length ? x.Length.CompareTo(y.Length) : String.CompareOrdinal(x, y);
                    if (order != 0) return order;
                    continue;
                }
                int letter = String.Compare(a, i, b, j, 1, StringComparison.CurrentCultureIgnoreCase);
                if (letter != 0) return letter;
                i++; j++;
            }
            int rest = (a.Length - i).CompareTo(b.Length - j);
            return rest != 0 ? rest : String.CompareOrdinal(a, b);
        }

        private static bool Digit(char c) { return c >= '0' && c <= '9'; }
    }

    // Zoom and position. Sizes are in screen units; 1 shows one image pixel per screen pixel.
    internal static class ViewMath
    {
        internal const double Least = .02, Most = 16, Step = 1.25;

        // The whole picture, not enlarged (a small icon stays small) unless asked, as for videos. turn is in quarter turns.
        internal static double Fit(double width, double height, double areaWidth, double areaHeight, int turn, bool enlarge = false)
        {
            if (turn % 2 != 0) { double t = width; width = height; height = t; }
            if (width <= 0 || height <= 0 || areaWidth <= 0 || areaHeight <= 0) return 1;
            return Math.Max(Least, Math.Min(enlarge ? Most : 1, Math.Min(areaWidth / width, areaHeight / height)));
        }

        internal static double Clamp(double scale, double fit) { return Math.Max(Math.Min(fit, 1), Math.Min(Most, scale)); }

        // The offset of the centre that keeps the point under the pointer still. pointer is measured from the area's centre.
        internal static double Keep(double offset, double pointer, double before, double after)
        {
            return before <= 0 ? offset : pointer - (pointer - offset) * after / before;
        }

        // No empty gap beside a picture larger than the area; a smaller one stays centred.
        internal static double Hold(double offset, double shown, double area)
        {
            double spare = Math.Max(0, (shown - area) / 2);
            return Math.Max(-spare, Math.Min(spare, offset));
        }

        internal static int Turn(int turn, int step) { return ((turn + step) % 4 + 4) % 4; }

        internal static string Clock(TimeSpan time)
        {
            if (time < TimeSpan.Zero) time = TimeSpan.Zero;
            return time.TotalHours >= 1 ? String.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", (int)time.TotalHours, time.Minutes, time.Seconds)
                                        : String.Format(CultureInfo.InvariantCulture, "{0}:{1:00}", time.Minutes, time.Seconds);
        }
    }
}
