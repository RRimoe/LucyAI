using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace LucyAI
{
    // Screen capture for reading (OCR) and the optional vision model. On demand only, one region at a
    // time, in memory: pixels reach the disk only when the optional worker needs them (OCR fallback,
    // vision), as a randomly named PNG in %LOCALAPPDATA%\LucyAI\tmp that both sides delete right after
    // use. Lucy's own windows and password fields are blanked before any reading; private apps
    // (password managers, banking) are refused outright.
    //
    // Coordinates: Lucy is per-monitor DPI aware (PerMonitorV2 in app.manifest), so window rects, the
    // pointer, UI Automation bounds and CopyFromScreen all use physical screen pixels. Only the sizes
    // of the regions around the pointer are given at 96 DPI and scaled with the window's DPI.
    internal static class Capture
    {
        internal static readonly Size ReadSize = new Size(560, 150);  // "leggi qui": a few lines around the pointer
        internal static readonly Size SeeSize = new Size(900, 700);   // "cosa vedi?": the picture under the pointer
        internal const int OcrSide = 2600;     // Windows OCR's MaxImageDimension; the optional fallback uses it too
        internal const int VisionSide = 1024;  // Images for the vision model are downscaled to this
        internal const int MinSide = 8;

        // Window process names (lowercase, no .exe) whose pixels Lucy never reads.
        private static readonly HashSet<string> PrivateApps = new HashSet<string>(StringComparer.Ordinal) {
            "1password", "bitwarden", "keepass", "keepassxc", "keeweb", "lastpass", "dashlane", "keeper",
            "keeperpasswordmanager", "nordpass", "enpass", "roboform", "protonpass", "credentialuibroker",
            "consent", "logonui", "lockapp"
        };

        // Window title words (normalized: lowercase, no accents, punctuation as spaces), Italian and English.
        private static readonly Regex PrivateTitle = new Regex(
            @"\b(?:password\w*|passwort\w*|passcode|parola d ordine|credenziali|credentials?|codice pin|pin code|" +
            @"1password|bitwarden|keepass\w*|lastpass|dashlane|nordpass|enpass|roboform|keeper|" +
            @"bank\w*|banca|banche|bancari\w*|bancoposta|postepay|home banking|conto corrente|conti correnti|" +
            @"carta di credito|credit card|paypal|intesa sanpaolo|unicredit|fineco|revolut|satispay)\b");

        // True when the foreground app or its title says it holds secrets: Lucy refuses to read it.
        internal static bool Private(string title, string process)
        {
            string name = (process ?? "").Trim().ToLowerInvariant();
            if (name.EndsWith(".exe", StringComparison.Ordinal)) name = name.Substring(0, name.Length - 4);
            if (PrivateApps.Contains(name)) return true;
            return PrivateTitle.IsMatch(Intent.Normalize(title));
        }

        // Refusal outcome before any capture, or null. Lucy's own windows are never read either.
        internal static string Refusal(bool own, string title, string process)
        {
            if (own) return "refused:own";
            if (Private(title, process)) return "refused:private";
            return null;
        }

        internal static double Scale(uint dpi)
        {
            return Math.Max(96u, dpi) / 96.0;
        }

        // A region of logical size centred on the pointer, moved (not shrunk) to stay inside bounds
        // where possible, then clipped. Empty when the pointer is outside bounds.
        internal static Rectangle AroundPointer(Point pointer, Size logical, double scale, Rectangle bounds)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0 || !bounds.Contains(pointer)) return Rectangle.Empty;
            int width = Math.Min(bounds.Width, (int)Math.Round(logical.Width * scale));
            int height = Math.Min(bounds.Height, (int)Math.Round(logical.Height * scale));
            int left = pointer.X - width / 2, top = pointer.Y - height / 2;
            left = Math.Max(bounds.Left, Math.Min(left, bounds.Right - width));
            top = Math.Max(bounds.Top, Math.Min(top, bounds.Bottom - height));
            return Clip(new Rectangle(left, top, width, height), bounds);
        }

        internal static Rectangle Clip(Rectangle region, Rectangle bounds)
        {
            var clipped = Rectangle.Intersect(region, bounds);
            return clipped.Width < MinSide || clipped.Height < MinSide ? Rectangle.Empty : clipped;
        }

        // Pixel rect around a UI Automation bounding rectangle (a snapshot element), with a margin.
        internal static Rectangle Around(System.Windows.Rect bounds, int margin)
        {
            if (bounds.IsEmpty || Double.IsNaN(bounds.Width) || Double.IsInfinity(bounds.Width)) return Rectangle.Empty;
            int left = (int)Math.Floor(bounds.Left) - margin, top = (int)Math.Floor(bounds.Top) - margin;
            return Rectangle.FromLTRB(left, top, (int)Math.Ceiling(bounds.Right) + margin,
                                      (int)Math.Ceiling(bounds.Bottom) + margin);
        }

        // Size that fits in maxSide x maxSide, keeping the aspect ratio; never enlarges.
        internal static Size Fit(Size size, int maxSide)
        {
            int longest = Math.Max(size.Width, size.Height);
            if (longest <= maxSide || longest <= 0) return size;
            double factor = (double)maxSide / longest;
            return new Size(Math.Max(1, (int)Math.Round(size.Width * factor)),
                            Math.Max(1, (int)Math.Round(size.Height * factor)));
        }

        // Box found in an image of size image, taken from screen region, back to screen pixels.
        internal static System.Windows.Rect ToScreen(Rectangle box, Rectangle region, Size image)
        {
            if (image.Width <= 0 || image.Height <= 0 || box.Width <= 0 || box.Height <= 0)
                return System.Windows.Rect.Empty;
            double sx = (double)region.Width / image.Width, sy = (double)region.Height / image.Height;
            var screen = new System.Windows.Rect(region.Left + box.Left * sx, region.Top + box.Top * sy,
                                                 box.Width * sx, box.Height * sy);
            screen.Intersect(new System.Windows.Rect(region.Left, region.Top, region.Width, region.Height));
            return screen;
        }

        // Screen point to image coordinates (for "read here": the line under the pointer).
        internal static Point ToImage(Point screen, Rectangle region, Size image)
        {
            if (region.Width <= 0 || region.Height <= 0) return Point.Empty;
            return new Point((int)Math.Round((screen.X - region.Left) * (double)image.Width / region.Width),
                             (int)Math.Round((screen.Y - region.Top) * (double)image.Height / region.Height));
        }

        // Areas to blank, relative to the captured region (Lucy's windows, password fields).
        internal static List<Rectangle> Masks(Rectangle region, IEnumerable<Rectangle> hidden)
        {
            var masks = new List<Rectangle>();
            if (hidden == null) return masks;
            foreach (var rect in hidden)
            {
                var overlap = Rectangle.Intersect(region, rect);
                if (overlap.Width <= 0 || overlap.Height <= 0) continue;
                overlap.Offset(-region.Left, -region.Top);
                masks.Add(overlap);
            }
            return masks;
        }

        // Copies the region from the screen and blanks the masks. Caller disposes.
        internal static Bitmap Grab(Rectangle region, IEnumerable<Rectangle> hidden)
        {
            var bitmap = new Bitmap(region.Width, region.Height, PixelFormat.Format32bppArgb);
            try
            {
                using (var graphics = Graphics.FromImage(bitmap))
                {
                    graphics.CopyFromScreen(region.Location, Point.Empty, region.Size, CopyPixelOperation.SourceCopy);
                    var masks = Masks(region, hidden);
                    if (masks.Count > 0)
                        using (var brush = new SolidBrush(Color.FromArgb(255, 128, 128, 128)))
                            graphics.FillRectangles(brush, masks.ToArray());
                }
                return bitmap;
            }
            catch (Exception) { bitmap.Dispose(); throw; }
        }

        // The same bitmap when it already fits, else a smoothly downscaled copy (caller disposes both).
        internal static Bitmap Shrink(Bitmap source, int maxSide)
        {
            var size = Fit(source.Size, maxSide);
            if (size == source.Size) return source;
            var smaller = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
            using (var graphics = Graphics.FromImage(smaller))
            {
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                graphics.DrawImage(source, new Rectangle(Point.Empty, size));
            }
            return smaller;
        }

        // %LOCALAPPDATA%\LucyAI\tmp: private to the Windows user. the optional component accepts captures only from here.
        internal static string Folder
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"LucyAI\tmp");
            }
        }

        internal static bool IsCaptureName(string name)
        {
            return name != null && Regex.IsMatch(name, @"^cap-[0-9a-f]{32}\.png$");
        }

        // Writes a PNG with a random name that cannot exist yet. Returns its path.
        internal static string Save(Bitmap bitmap)
        {
            Directory.CreateDirectory(Folder);
            string path = Path.Combine(Folder, "cap-" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    bitmap.Save(file, ImageFormat.Png);
            }
            catch (Exception) { Delete(path); throw; }
            return path;
        }

        internal static void Delete(string path)
        {
            if (String.IsNullOrEmpty(path)) return;
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // Removes captures left behind by a crash. Lucy runs once per user (mutex), so any capture
        // older than a minute belongs to no running request.
        internal static void Purge()
        {
            try
            {
                if (!Directory.Exists(Folder)) return;
                foreach (var file in new DirectoryInfo(Folder).GetFiles("cap-*.png"))
                    if (IsCaptureName(file.Name) && (DateTime.UtcNow - file.LastWriteTimeUtc).TotalSeconds > 60)
                        Delete(file.FullName);
            }
            catch (Exception) { }
        }

        // Client area of a window in screen pixels (no title bar or borders), or empty.
        internal static Rectangle ClientRect(IntPtr hwnd)
        {
            Win32.RECT client;
            var origin = new Win32.POINT();
            if (hwnd == IntPtr.Zero || !Win32.GetClientRect(hwnd, out client) || !Win32.ClientToScreen(hwnd, ref origin))
                return Rectangle.Empty;
            return new Rectangle(origin.X, origin.Y, client.Right - client.Left, client.Bottom - client.Top);
        }

        // Whole window (for Lucy's own overlay), or empty when hidden.
        internal static Rectangle WindowRect(IntPtr hwnd)
        {
            Win32.RECT rect;
            if (hwnd == IntPtr.Zero || !Win32.IsWindowVisible(hwnd) || !Win32.GetWindowRect(hwnd, out rect))
                return Rectangle.Empty;
            return Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
        }

        // Bounds of every password field of the window that overlaps region. UI Automation provider
        // calls can block: only call on an MTA worker. When the search fails or runs out of time the
        // whole region counts as unsafe (returns null) and nothing is read.
        internal static List<Rectangle> PasswordFields(IntPtr window, Rectangle region)
        {
            var found = new List<Rectangle>();
            try
            {
                var clock = Stopwatch.StartNew();
                var root = AutomationElement.FromHandle(window);
                var request = new CacheRequest();
                request.TreeScope = TreeScope.Element;
                request.Add(AutomationElement.BoundingRectangleProperty);
                AutomationElementCollection fields;
                using (request.Activate())
                    fields = root.FindAll(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.IsPasswordProperty, true));
                foreach (AutomationElement field in fields)
                {
                    if (clock.ElapsedMilliseconds > 1500) return null;
                    var bounds = Around(field.Cached.BoundingRectangle, 6);
                    if (bounds.IntersectsWith(region)) found.Add(bounds);
                }
                return found;
            }
            catch (ElementNotAvailableException) { return null; }
            catch (InvalidOperationException) { return null; }
            catch (COMException) { return null; }
            catch (ArgumentException) { return null; }
        }

        private static class Win32
        {
            [StructLayout(LayoutKind.Sequential)] internal struct RECT { internal int Left, Top, Right, Bottom; }
            [StructLayout(LayoutKind.Sequential)] internal struct POINT { internal int X, Y; }
            [DllImport("user32.dll")] internal static extern bool GetClientRect(IntPtr hwnd, out RECT rect);
            [DllImport("user32.dll")] internal static extern bool ClientToScreen(IntPtr hwnd, ref POINT point);
            [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
            [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr hwnd);
        }
    }

    // A read or look in progress, kept by Program while the worker answers (OCR fallback, vision).
    internal sealed class ReadRequest
    {
        internal string Kind = "";      // "here", "error", "find", "see"
        internal string Target = "";    // "find": the spoken command name
        internal string Heard = "";
        internal string File;           // Temporary PNG handed to the worker; deleted by both sides
        internal Rectangle Region;      // Captured screen pixels
        internal Size Image;            // Size of the image that was read (may be downscaled)
        internal Point Pointer;         // Screen pixels when the request started
        internal IntPtr Window;
        internal Snapshot Snapshot;     // "find": the UIA snapshot, for the planner fallback
    }
}
