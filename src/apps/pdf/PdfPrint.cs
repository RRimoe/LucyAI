using System;
using System.Drawing;
using System.Drawing.Printing;
using System.Threading;
using Forms = System.Windows.Forms;

namespace LucyAI.Apps.Pdf
{
    // Prints from its own copy of the document, so the window can close or open another one meanwhile.
    internal static class PdfPrint
    {
        private sealed class Owner : Forms.IWin32Window { public IntPtr Handle { get; set; } }

        // True when the user pressed Print. done runs later, on another thread.
        internal static bool Ask(string path, string key, int pages, int current, IntPtr owner, Action<bool> done)
        {
            var settings = new PrinterSettings { MinimumPage = 1, MaximumPage = pages, FromPage = 1, ToPage = pages };
            using (var dialog = new Forms.PrintDialog { PrinterSettings = settings, AllowSomePages = pages > 1, AllowCurrentPage = pages > 1, UseEXDialog = true })
                if (dialog.ShowDialog(new Owner { Handle = owner }) != Forms.DialogResult.OK) return false;
            int first = settings.PrintRange == PrintRange.CurrentPage ? current : settings.PrintRange == PrintRange.SomePages ? settings.FromPage - 1 : 0;
            int last = settings.PrintRange == PrintRange.CurrentPage ? current : settings.PrintRange == PrintRange.SomePages ? settings.ToPage - 1 : pages - 1;
            // Not a background thread: closing Lucy must not cut a print in half.
            new Thread(() => {
                bool good = true;
                try { using (var file = new PdfFile(path, key)) Run(file, settings, first, last); }
                catch (Exception) { good = false; } // Drivers fail in every way.
                done(good);
            }).Start();
            return true;
        }

        // Pages from 0. As big as in the document, smaller only when the paper is.
        internal static void Run(PdfFile file, PrinterSettings settings, int first, int last)
        {
            int page = Math.Max(0, Math.Min(first, last));
            last = Math.Min(file.Pages - 1, Math.Max(first, last));
            using (var document = new PrintDocument { PrinterSettings = settings, PrintController = new StandardPrintController(), DocumentName = System.IO.Path.GetFileName(file.Path) })
            {
                document.QueryPageSettings += (s, e) => { if (page <= last) e.PageSettings.Landscape = file.Width(page) > file.Height(page); };
                document.PrintPage += (s, e) => {
                    var room = e.PageSettings.PrintableArea; // Hundredths of an inch, always as portrait.
                    float w = e.PageSettings.Landscape ? room.Height : room.Width, h = e.PageSettings.Landscape ? room.Width : room.Height;
                    float wide = file.Width(page) / 72 * 100, high = file.Height(page) / 72 * 100;
                    float fit = Math.Min(1, Math.Min(w / wide, h / high));
                    wide *= fit; high *= fit;
                    double dots = Math.Min(300, Math.Max(150, e.Graphics.DpiX));
                    // Strips, so that a big sheet does not need hundreds of megabytes.
                    int across = Math.Max(1, (int)(wide / 100 * dots)), down = Math.Max(1, (int)(high / 100 * dots)), strip = Math.Max(1, Math.Min(down, 8000000 / across));
                    float left = (w - wide) / 2, top = (h - high) / 2;
                    e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                    e.Graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                    for (int at = 0; at < down; at += strip)
                    {
                        int tall = Math.Min(strip, down - at), from = at;
                        bool drawn = file.Render(page, across, down, 0, from, across, tall, true, (pixels, stride) => {
                            using (var picture = new Bitmap(across, tall, stride, System.Drawing.Imaging.PixelFormat.Format32bppRgb, pixels))
                                e.Graphics.DrawImage(picture, new RectangleF(left, top + high * from / down, wide, high * tall / down), new RectangleF(0, 0, across, tall), GraphicsUnit.Pixel);
                        });
                        if (!drawn) throw new OutOfMemoryException();
                    }
                    e.HasMorePages = ++page <= last;
                };
                document.Print();
            }
        }
    }
}
