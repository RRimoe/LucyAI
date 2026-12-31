using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace LucyAI.Apps.Media
{
    // 1.12.0 viewer: one decoded picture. A phone photo of 48 megapixels takes 190 MB when decoded whole,
    // so it is first decoded about as large as the screen; the whole of it only when the user zooms in.
    internal sealed class Picture
    {
        internal const long MostPixels = 50L * 1000 * 1000;

        internal BitmapSource Source;
        internal int Width, Height;     // Of the file, before Turn.
        internal int Turn;              // Quarter turns clockwise from the camera's orientation tag, after Mirror.
        internal bool Mirror;
        internal bool Partial { get { return Source != null && Source.PixelWidth < Width; } }
        internal byte[] Animation;      // The GIF file when it has more than one frame.

        // Any thread. longest 0 decodes the whole picture (up to MostPixels). Throws what the decoder throws.
        internal static Picture Load(string path, int longest)
        {
            var picture = new Picture();
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                BitmapFrame frame = decoder.Frames[0];
                bool icon = decoder is IconBitmapDecoder;
                if (icon) foreach (var other in decoder.Frames) if (other.PixelWidth > frame.PixelWidth) frame = other;
                picture.Width = frame.PixelWidth;
                picture.Height = frame.PixelHeight;
                Orient(picture, Orientation(frame));
                if (decoder is GifBitmapDecoder && decoder.Frames.Count > 1 && stream.Length <= 64 * 1024 * 1024)
                {
                    picture.Animation = new byte[stream.Length];
                    stream.Position = 0;
                    for (int read = 0, got; read < picture.Animation.Length; read += got)
                        if ((got = stream.Read(picture.Animation, read, picture.Animation.Length - read)) == 0) throw new EndOfStreamException();
                }
                if (icon) { picture.Source = new CachedBitmap(frame, BitmapCreateOptions.None, BitmapCacheOption.OnLoad); picture.Source.Freeze(); return picture; }
                int width = DecodeWidth(picture.Width, picture.Height, longest);
                try { picture.Source = Decode(stream, width, BitmapCreateOptions.None); }
                catch (Exception error)
                {
                    // Some cameras and scanners write a colour profile Windows rejects: the picture itself is fine.
                    if (!(error is ArgumentException || error is FileFormatException || error is NotSupportedException || error is OverflowException)) throw;
                    picture.Source = Decode(stream, width, BitmapCreateOptions.IgnoreColorProfile);
                }
            }
            return picture;
        }

        // The width to decode, or 0 for the whole picture.
        internal static int DecodeWidth(int width, int height, int longest)
        {
            double scale = Math.Min(1, Math.Sqrt(MostPixels / Math.Max(1.0, (double)width * height)));
            if (longest > 0) scale = Math.Min(scale, longest / (double)Math.Max(width, height));
            return scale >= 1 ? 0 : Math.Max(1, (int)(width * scale));
        }

        private static BitmapSource Decode(Stream stream, int width, BitmapCreateOptions options)
        {
            stream.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad; // Nothing keeps the file open: it can be renamed while shown.
            image.CreateOptions = options;
            if (width > 0) image.DecodePixelWidth = width;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }

        private static int Orientation(BitmapFrame frame)
        {
            try
            {
                var data = frame.Metadata as BitmapMetadata;
                object value = data == null ? null : data.GetQuery("System.Photo.Orientation");
                return value == null ? 1 : Convert.ToInt32(value);
            }
            catch (Exception) { return 1; } // No or damaged metadata.
        }

        // EXIF 1–8 as "mirror left to right, then turn clockwise".
        internal static void Orient(Picture picture, int exif)
        {
            picture.Mirror = exif == 2 || exif == 4 || exif == 5 || exif == 7;
            picture.Turn = exif == 3 || exif == 4 ? 2 : exif == 6 || exif == 7 ? 1 : exif == 5 || exif == 8 ? 3 : 0;
        }
    }

    // Plays a GIF one frame at a time on a single canvas: long GIFs never sit decoded in memory.
    internal sealed class GifPlayer
    {
        private readonly BitmapDecoder decoder;
        private readonly DispatcherTimer timer = new DispatcherTimer();
        private readonly int width, height;
        private readonly byte[] canvas;
        private byte[] saved;
        private int next, disposal;
        private Int32Rect last;

        internal readonly WriteableBitmap Source;
        internal int Shown { get; private set; }
        internal bool Playing { get { return timer.IsEnabled; } }

        internal GifPlayer(byte[] file, int width, int height)
        {
            decoder = BitmapDecoder.Create(new MemoryStream(file), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand);
            var screen = decoder.Metadata as BitmapMetadata;
            this.width = Math.Max(width, Number(screen, "/logscrdesc/Width", width));
            this.height = Math.Max(height, Number(screen, "/logscrdesc/Height", height));
            if ((long)this.width * this.height > Picture.MostPixels) throw new NotSupportedException();
            canvas = new byte[this.width * this.height * 4];
            Source = new WriteableBitmap(this.width, this.height, 96, 96, PixelFormats.Bgra32, null);
            timer.Tick += delegate { Step(); };
        }

        internal void Play() { Step(); timer.Start(); }
        internal void Pause() { timer.Stop(); }

        // Draws the next frame over what the previous one leaves behind.
        internal void Step()
        {
            try
            {
                if (next == 0) { Array.Clear(canvas, 0, canvas.Length); disposal = 0; }
                if (disposal == 2) Wipe(last);
                else if (disposal == 3 && saved != null) Buffer.BlockCopy(saved, 0, canvas, 0, canvas.Length);
                var frame = decoder.Frames[next];
                var data = frame.Metadata as BitmapMetadata;
                int left = Number(data, "/imgdesc/Left", 0), top = Number(data, "/imgdesc/Top", 0);
                int delay = Number(data, "/grctlext/Delay", 10);
                disposal = Number(data, "/grctlext/Disposal", 0);
                if (disposal == 3) saved = (byte[])canvas.Clone();
                last = new Int32Rect(left, top, Math.Max(0, Math.Min(frame.PixelWidth, width - left)), Math.Max(0, Math.Min(frame.PixelHeight, height - top)));
                Draw(frame);
                Source.WritePixels(new Int32Rect(0, 0, width, height), canvas, width * 4, 0);
                Shown = next;
                next = (next + 1) % decoder.Frames.Count;
                timer.Interval = TimeSpan.FromMilliseconds(delay < 2 ? 100 : delay * 10); // As browsers do for "no delay".
            }
            catch (Exception) { timer.Stop(); } // A damaged frame: the last good one stays.
        }

        private void Draw(BitmapSource frame)
        {
            if (last.Width <= 0 || last.Height <= 0) return;
            var pixels = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            int stride = pixels.PixelWidth * 4;
            var bytes = new byte[stride * pixels.PixelHeight];
            pixels.CopyPixels(bytes, stride, 0);
            for (int y = 0; y < last.Height; y++)
                for (int x = 0; x < last.Width; x++)
                {
                    int from = y * stride + x * 4;
                    if (bytes[from + 3] == 0) continue;
                    Buffer.BlockCopy(bytes, from, canvas, ((last.Y + y) * width + last.X + x) * 4, 4);
                }
        }

        private void Wipe(Int32Rect area)
        {
            for (int y = 0; y < area.Height; y++) Array.Clear(canvas, ((area.Y + y) * width + area.X) * 4, area.Width * 4);
        }

        private static int Number(BitmapMetadata data, string query, int fallback)
        {
            try
            {
                object value = data == null ? null : data.GetQuery(query);
                return value == null ? fallback : Convert.ToInt32(value);
            }
            catch (Exception) { return fallback; }
        }
    }
}
