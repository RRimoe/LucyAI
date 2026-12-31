using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace LucyAI.Apps.Pdf
{
    internal enum PdfProblem { Missing, Damaged, Password, Protected, Library }

    internal sealed class PdfException : Exception
    {
        internal readonly PdfProblem Problem;
        internal PdfException(PdfProblem problem) : base(problem.ToString()) { Problem = problem; }
    }

    // 1.12: PDF documents through PDFium (Apache-2.0 / BSD-3), the library Chrome uses, in a build without JavaScript.
    // The library is loaded with the first document and released with the last one. It is not thread safe: every call
    // goes through one lock, so slow work belongs on a background thread. Points are 1/72 inch from the page's top left.
    internal sealed class PdfFile : IDisposable
    {
        internal const string Library = "pdfium.dll";
        private const long InMemory = 32 << 20;

        private const string Dll = "pdfium";
        private const CallingConvention C = CallingConvention.Cdecl;
        private const DllImportSearchPath Where = DllImportSearchPath.AssemblyDirectory;
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr LoadLibraryEx(string path, IntPtr zero, uint flags);
        [StructLayout(LayoutKind.Sequential)] private struct FileAccess { internal uint Length; internal IntPtr Read, Param; }
        [StructLayout(LayoutKind.Sequential)] private struct RectF { internal float Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct SizeF { internal float Width, Height; }
        [UnmanagedFunctionPointer(C)] private delegate int ReadBlock(IntPtr param, uint position, IntPtr buffer, uint size);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern void FPDF_InitLibrary();
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern void FPDF_DestroyLibrary();
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern uint FPDF_GetLastError();
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern IntPtr FPDF_LoadCustomDocument(IntPtr access, byte[] password);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern void FPDF_CloseDocument(IntPtr document);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern int FPDF_GetPageCount(IntPtr document);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern uint FPDF_GetDocPermissions(IntPtr document);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern int FPDF_GetPageSizeByIndexF(IntPtr document, int page, out SizeF size);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern IntPtr FPDF_LoadPage(IntPtr document, int page);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern void FPDF_ClosePage(IntPtr page);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern int FPDF_PageToDevice(IntPtr page, int x, int y, int width, int height, int rotate, double px, double py, out int dx, out int dy);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern IntPtr FPDFBitmap_Create(int width, int height, int alpha);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern void FPDFBitmap_Destroy(IntPtr bitmap);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern int FPDFBitmap_FillRect(IntPtr bitmap, int left, int top, int width, int height, uint color);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern IntPtr FPDFBitmap_GetBuffer(IntPtr bitmap);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern int FPDFBitmap_GetStride(IntPtr bitmap);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern void FPDF_RenderPageBitmap(IntPtr bitmap, IntPtr page, int x, int y, int width, int height, int rotate, int flags);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern IntPtr FPDFDOC_InitFormFillEnvironment(IntPtr document, IntPtr info);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern void FPDFDOC_ExitFormFillEnvironment(IntPtr form);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern void FPDF_SetFormFieldHighlightAlpha(IntPtr form, byte alpha);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern void FORM_OnAfterLoadPage(IntPtr page, IntPtr form);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern void FORM_OnBeforeClosePage(IntPtr page, IntPtr form);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern void FPDF_FFLDraw(IntPtr form, IntPtr bitmap, IntPtr page, int x, int y, int width, int height, int rotate, int flags);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern IntPtr FPDFText_LoadPage(IntPtr page);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern void FPDFText_ClosePage(IntPtr text);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern int FPDFText_CountChars(IntPtr text);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern uint FPDFText_GetUnicode(IntPtr text, int index);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern int FPDFText_IsHyphen(IntPtr text, int index);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern int FPDFText_GetLooseCharBox(IntPtr text, int index, out RectF box);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern int FPDFLink_Enumerate(IntPtr page, ref int position, out IntPtr link);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern int FPDFLink_GetAnnotRect(IntPtr link, out RectF box);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern IntPtr FPDFLink_GetDest(IntPtr document, IntPtr link);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern IntPtr FPDFLink_GetAction(IntPtr link);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern uint FPDFAction_GetURIPath(IntPtr document, IntPtr action, byte[] buffer, uint size);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(Where)] private static extern int FPDFDest_GetDestPageIndex(IntPtr document, IntPtr destination);

        private static readonly object Gate = new object();
        private static int users;

        private readonly Stream stream;
        private readonly ReadBlock read; // Kept: the library calls it for as long as the document is open.
        private readonly bool counted;
        private IntPtr access, document, form, formInfo, page;
        private int pageAt = -1;
        private SizeF[] sizes;
        private uint permissions;

        internal string Path { get; private set; }
        internal int Pages { get { return sizes.Length; } }
        internal bool MayPrint { get { return (permissions & 0x4) != 0; } }
        internal bool MayCopy { get { return (permissions & 0x10) != 0; } }
        internal bool MayRead { get { return (permissions & 0x210) != 0; } } // Copying, or reading for accessibility.
        internal float Width(int index) { return sizes[index].Width; }
        internal float Height(int index) { return sizes[index].Height; }

        // The library travels inside LucyAI.exe. Once this copy is loaded, Windows finds it by name.
        private static bool loaded;
        internal static void Prepare()
        {
            lock (Gate)
            {
                if (loaded) return;
                try
                {
                    if (IntPtr.Size != 8 || LoadLibraryEx(MiniLibrary.Extract("pdfium.gz", Library, true), IntPtr.Zero, 0x8) == IntPtr.Zero) throw new PdfException(PdfProblem.Library);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException) { throw new PdfException(PdfProblem.Library); }
                loaded = true;
            }
        }

        // Throws PdfException. Slow for big documents: not on the window's thread.
        internal PdfFile(string path, string password = null)
        {
            Path = path;
            try
            {
                // Small files are read at once, so that other programs can still save or move them.
                stream = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (stream.Length > UInt32.MaxValue) throw new PdfException(PdfProblem.Damaged);
                if (stream.Length <= InMemory)
                {
                    var copy = new MemoryStream((int)stream.Length);
                    using (stream) stream.CopyTo(copy);
                    stream = copy;
                }
                read = Read;
                lock (Gate)
                {
                    if (users == 0) FPDF_InitLibrary();
                    users++;
                    counted = true;
                    access = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(FileAccess)));
                    Marshal.StructureToPtr(new FileAccess { Length = (uint)stream.Length, Read = Marshal.GetFunctionPointerForDelegate(read) }, access, false);
                    document = FPDF_LoadCustomDocument(access, password == null ? null : Encoding.UTF8.GetBytes(password + "\0"));
                    if (document == IntPtr.Zero)
                    {
                        uint error = FPDF_GetLastError();
                        throw new PdfException(error == 4 ? PdfProblem.Password : error == 5 ? PdfProblem.Protected : PdfProblem.Damaged);
                    }
                    int count = FPDF_GetPageCount(document);
                    if (count <= 0) throw new PdfException(PdfProblem.Damaged);
                    permissions = FPDF_GetDocPermissions(document);
                    sizes = new SizeF[count];
                    for (int i = 0; i < count; i++)
                    {
                        SizeF size;
                        // A broken page keeps its place, blank.
                        bool good = FPDF_GetPageSizeByIndexF(document, i, out size) != 0 && size.Width >= 1 && size.Height >= 1;
                        sizes[i] = good ? size : new SizeF { Width = 595, Height = 842 };
                    }
                    // Without this the fields people filled in stay invisible. No callbacks: nothing here is interactive.
                    formInfo = Marshal.AllocHGlobal(512);
                    Marshal.Copy(new byte[512], 0, formInfo, 512);
                    Marshal.WriteInt32(formInfo, 1);
                    form = FPDFDOC_InitFormFillEnvironment(document, formInfo);
                    if (form != IntPtr.Zero) FPDF_SetFormFieldHighlightAlpha(form, 0);
                }
            }
            catch (Exception e)
            {
                Dispose();
                if (e is PdfException) throw;
                if (e is DllNotFoundException || e is BadImageFormatException || e is EntryPointNotFoundException) throw new PdfException(PdfProblem.Library);
                if (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException) throw new PdfException(PdfProblem.Missing);
                throw;
            }
        }

        private int Read(IntPtr param, uint position, IntPtr buffer, uint size)
        {
            try
            {
                var part = new byte[Math.Min(size, 65536)];
                stream.Position = position;
                for (uint done = 0; done < size;)
                {
                    int n = stream.Read(part, 0, (int)Math.Min(size - done, (uint)part.Length));
                    if (n == 0) return 0;
                    Marshal.Copy(part, 0, new IntPtr(buffer.ToInt64() + done), n);
                    done += (uint)n;
                }
                return 1;
            }
            catch (Exception) { return 0; } // It must not cross native code.
        }

        // Draws a part of the page, given in pixels of the whole page at width x height. use gets 32-bit BGRX pixels
        // (address, stride) that are valid only during the call. False when closed or out of memory.
        internal bool Render(int index, int width, int height, int x, int y, int w, int h, bool print, Action<IntPtr, int> use)
        {
            lock (Gate)
            {
                if (document == IntPtr.Zero || index < 0 || index >= Pages || w <= 0 || h <= 0) return false;
                IntPtr bitmap = FPDFBitmap_Create(w, h, 0);
                if (bitmap == IntPtr.Zero) return false;
                try
                {
                    FPDFBitmap_FillRect(bitmap, 0, 0, w, h, 0xFFFFFFFF);
                    if (Turn(index))
                    {
                        int flags = 0x01 | (print ? 0x800 : 0); // Annotations; how the page prints.
                        FPDF_RenderPageBitmap(bitmap, page, -x, -y, width, height, 0, flags);
                        if (form != IntPtr.Zero) FPDF_FFLDraw(form, bitmap, page, -x, -y, width, height, 0, flags);
                    }
                    use(FPDFBitmap_GetBuffer(bitmap), FPDFBitmap_GetStride(bitmap));
                    return true;
                }
                finally { FPDFBitmap_Destroy(bitmap); }
            }
        }

        // The last drawn page stays open: zooming in would read it again at every step.
        private bool Turn(int index)
        {
            if (index == pageAt && page != IntPtr.Zero) return true;
            CloseLast();
            page = FPDF_LoadPage(document, index);
            if (page == IntPtr.Zero) return false;
            pageAt = index;
            if (form != IntPtr.Zero) FORM_OnAfterLoadPage(page, form);
            return true;
        }

        private void CloseLast()
        {
            if (page == IntPtr.Zero) return;
            if (form != IntPtr.Zero) FORM_OnBeforeClosePage(page, form);
            FPDF_ClosePage(page);
            page = IntPtr.Zero;
            pageAt = -1;
        }

        // The characters of a page with their places, and its links. Never null.
        internal PdfPageText Text(int index)
        {
            var result = new PdfPageText();
            lock (Gate)
            {
                if (document == IntPtr.Zero || index < 0 || index >= Pages) return result;
                IntPtr one = index == pageAt && page != IntPtr.Zero ? page : FPDF_LoadPage(document, index);
                if (one == IntPtr.Zero) return result;
                try
                {
                    var place = new Place(one, sizes[index]);
                    IntPtr text = FPDFText_LoadPage(one);
                    if (text != IntPtr.Zero)
                        try
                        {
                            int count = FPDFText_CountChars(text);
                            for (int i = 0; i < count; i++)
                            {
                                uint code = FPDFText_IsHyphen(text, i) == 1 ? PdfPageText.Hyphen : FPDFText_GetUnicode(text, i);
                                RectF box;
                                bool boxed = FPDFText_GetLooseCharBox(text, i, out box) != 0;
                                result.Add(code, boxed ? place.Of(box) : new PdfBox());
                            }
                        }
                        finally { FPDFText_ClosePage(text); }
                    int at = 0;
                    IntPtr link;
                    while (result.Links.Count < 2000 && FPDFLink_Enumerate(one, ref at, out link) != 0)
                    {
                        RectF box;
                        if (FPDFLink_GetAnnotRect(link, out box) == 0) continue;
                        IntPtr action = FPDFLink_GetAction(link), goal = FPDFLink_GetDest(document, link);
                        var found = new PdfLink { Box = place.Of(box), Page = goal == IntPtr.Zero ? -1 : FPDFDest_GetDestPageIndex(document, goal) };
                        if (found.Page < 0 && action != IntPtr.Zero)
                        {
                            uint size = FPDFAction_GetURIPath(document, action, null, 0);
                            if (size < 2 || size > 4096) continue;
                            var bytes = new byte[size];
                            FPDFAction_GetURIPath(document, action, bytes, size);
                            found.Address = PdfLink.Safe(Encoding.UTF8.GetString(bytes, 0, (int)size - 1));
                        }
                        if (found.Page >= 0 || found.Address != null) result.Links.Add(found);
                    }
                }
                finally { if (one != page) FPDF_ClosePage(one); }
            }
            return result;
        }

        // From the page's own coordinates (origin anywhere, maybe rotated) to points from the top left as displayed.
        private sealed class Place
        {
            private const int Scale = 1 << 20;
            private readonly double x0, y0, xx, xy, yx, yy;
            internal Place(IntPtr page, SizeF size)
            {
                int ax, ay, bx, by, cx, cy;
                FPDF_PageToDevice(page, 0, 0, Scale, Scale, 0, 0, 0, out ax, out ay);
                FPDF_PageToDevice(page, 0, 0, Scale, Scale, 0, 100, 0, out bx, out by);
                FPDF_PageToDevice(page, 0, 0, Scale, Scale, 0, 0, 100, out cx, out cy);
                double w = (double)size.Width / Scale, h = (double)size.Height / Scale;
                x0 = ax * w; y0 = ay * h;
                xx = (bx - ax) * w / 100; xy = (cx - ax) * w / 100;
                yx = (by - ay) * h / 100; yy = (cy - ay) * h / 100;
            }

            internal PdfBox Of(RectF box)
            {
                double x1 = x0 + xx * box.Left + xy * box.Top, y1 = y0 + yx * box.Left + yy * box.Top;
                double x2 = x0 + xx * box.Right + xy * box.Bottom, y2 = y0 + yx * box.Right + yy * box.Bottom;
                return new PdfBox((float)Math.Min(x1, x2), (float)Math.Min(y1, y2), (float)Math.Max(x1, x2), (float)Math.Max(y1, y2));
            }
        }

        public void Dispose()
        {
            lock (Gate)
            {
                if (document != IntPtr.Zero)
                {
                    CloseLast();
                    if (form != IntPtr.Zero) FPDFDOC_ExitFormFillEnvironment(form);
                    FPDF_CloseDocument(document);
                    document = form = IntPtr.Zero;
                }
                if (access != IntPtr.Zero) Marshal.FreeHGlobal(access);
                if (formInfo != IntPtr.Zero) Marshal.FreeHGlobal(formInfo);
                access = formInfo = IntPtr.Zero;
                if (counted && !released)
                {
                    released = true;
                    if (--users == 0) FPDF_DestroyLibrary();
                }
            }
            if (stream != null) stream.Dispose();
        }
        private bool released;
    }
}
