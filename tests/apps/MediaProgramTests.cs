using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LucyAI.Apps.Media;

namespace LucyAI
{
    // The checks of src\apps\media. Owned by that program's thread. Run alone with: Tests.exe --app media
    internal static class MediaProgramTests
    {
        internal static void Run(Action<bool, string> check)
        {
            Rules(check);
            Words(check);
            // Not in the temporary folder: that is in AppData, where Lucy does not go.
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "lucy-media-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var context = SynchronizationContext.Current;
            // As in Lucy, where actions start on the desktop thread's queue and come back to it.
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            try { Shown(folder, check); }
            finally {
                SynchronizationContext.SetSynchronizationContext(context);
                try { Directory.Delete(folder, true); } catch (IOException) { check(false, "media: every file is released"); }
            }
        }

        private static void Rules(Action<bool, string> check)
        {
            var names = new[] { "foto10.jpg", "Foto2.jpg", "foto1.jpg", "alba.png", "foto02.jpg" }.ToList();
            names.Sort(MediaFolder.Compare);
            check(names[0] == "alba.png" && names[1] == "foto1.jpg" && names[4] == "foto10.jpg", "media: foto2 comes before foto10");
            check(MediaTypes.KindOf(@"C:\a\B.JPG") == MediaKind.Image && MediaTypes.KindOf("a.mp4") == MediaKind.Video && MediaTypes.KindOf("a.txt") == MediaKind.None, "media: kinds of file");
            check(MediaTypes.Refusal("a.psd").Contains("PSD") && MediaTypes.Refusal("a.jpg") == null && MediaTypes.Failure("a.heic").Contains("HEVC"), "media: unsupported formats are named");
            check(ViewMath.Fit(4000, 3000, 1000, 1000, 0) == .25 && ViewMath.Fit(32, 32, 1000, 1000, 0) == 1 && Math.Abs(ViewMath.Fit(4000, 2000, 1000, 1000, 1) - .25) < .001 &&
                  ViewMath.Fit(100, 100, 400, 400, 0, true) == 4, "media: fits the window");
            check(ViewMath.Keep(0, 100, 1, 2) == -100 && ViewMath.Hold(500, 1200, 1000) == 100 && ViewMath.Hold(500, 800, 1000) == 0, "media: zoom stays under the pointer");
            check(Picture.DecodeWidth(8000, 6000, 1920) == 1920 && Picture.DecodeWidth(800, 600, 1920) == 0 && Picture.DecodeWidth(20000, 10000, 0) == 10000, "media: large photos are decoded small");
            check(ViewMath.Clock(TimeSpan.FromSeconds(75)) == "1:15" && ViewMath.Clock(TimeSpan.FromSeconds(3675)) == "1:01:15", "media: clock");
        }

        private static void Words(Action<bool, string> check)
        {
            foreach (string row in new[] {
                "foto successiva|next|", "Lucy, vai alla prossima foto|next|", "avanti|next|", "next picture|next|", "ultima foto|next|to_end=True",
                "torna alla foto precedente|previous|", "indietro|previous|", "go back|previous|", "vai alla prima foto|previous|to_end=True",
                "ingrandisci|zoom|change=in", "zoom in|zoom|change=in", "ingrandisci la foto|zoom|change=in", "rimpicciolisci|zoom|change=out", "zoom al 200%|zoom|percent=200", "adatta alla finestra|zoom|change=fit",
                "ruota la foto|rotate|direction=right", "ruotala a sinistra|rotate|direction=left", "gira a destra|rotate|direction=right", "rotate left|rotate|direction=left",
                "metti a schermo intero|full_screen|on=True", "esci da schermo intero|full_screen|on=False", "full screen|full_screen|on=True",
                "fai partire il video|play|", "metti in pausa il video|pause|", "ferma il video|pause|", "pause the video|pause|",
                "vai al minuto 2|seek|seconds=120", "vai a 1:30|seek|seconds=90", "vai al minuto due e trenta|seek|seconds=150", "torna all'inizio|seek|seconds=0",
                "avanti di 10 secondi|skip|seconds=10", "vai indietro di trenta secondi|skip|seconds=-30", "avanti 2 minuti|skip|seconds=120",
                "alza il volume|volume|change=up", "abbassa il volume|volume|change=down", "volume al 50%|volume|percent=50", "metti il volume al massimo|volume|percent=100", "togli l'audio|volume|change=off", "riattiva l'audio|volume|change=on" })
            {
                var part = row.Split('|');
                check(Said(MediaWords.Parse(part[0], true, false, false)) == part[1] + "|" + part[2], "media: «" + part[0] + "»");
                check(MediaWords.Parse(part[0], false, false, false) == null, "media: closed, leaves alone «" + part[0] + "»");
            }
            foreach (string other in new[] { "pausa", "ferma", "stop", "basta", "continua", "silenzio", "sì", "apri Excel", "riduci la finestra", "apri la foto mare", "cerca foto del mare su internet", "crea una tabella", "che ore sono", "avanti di molto tempo" })
                check(MediaWords.Parse(other, true, false, false) == null, "media: open, leaves alone «" + other + "»");
            check(Said(MediaWords.Parse("pausa", true, true, false)) == "pause|" && Said(MediaWords.Parse("continua", true, false, true)) == "play|", "media: a bare «pausa» only while a video plays");
            check(Said(MediaWords.Parse("sfoglia le foto", false, false, false)) == "browse_folder|" && MediaWords.Parse("sfoglia le foto nei download", false, false, false).Args.Count == 1 &&
                  Said(MediaWords.Parse("apri il visualizzatore di foto", false, false, false)) == "browse_folder|", "media: starts from a folder");
            check(Said(MediaWords.Parse(@"apri C:\Users\Anna\Pictures\Mare 1.JPG", false, false, false)) == @"open_file|path=C:\Users\Anna\Pictures\Mare 1.JPG" &&
                  MediaWords.Parse(@"apri C:\Users\Anna\conti.xlsx", false, false, false) == null, "media: a full path");
        }

        private static string Said(MiniCommand command)
        {
            return command == null ? "" : command.Action + "|" + String.Join(",", command.Args.Select(a => a.Key + "=" + a.Value));
        }

        private static void Shown(string folder, Action<bool, string> check)
        {
            Paint(Path.Combine(folder, "1.png"), 60, 40, 1);
            Paint(Path.Combine(folder, "2.jpg"), 3000, 2000, 6);
            File.WriteAllText(Path.Combine(folder, "3.jpg"), "not a picture");
            string assets = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\tests\apps");
            File.Copy(Path.Combine(assets, "Media.gif"), Path.Combine(folder, "4.gif"));
            File.Copy(Path.Combine(assets, "Media.mp4"), Path.Combine(folder, "5.mp4"));
            byte[] before = File.ReadAllBytes(Path.Combine(folder, "2.jpg"));

            var program = new MediaProgram();
            var host = new FakeHost();
            host.Allowed.Add(folder);
            var view = (MediaView)program.Create(host);
            var window = new Window { Width = 700, Height = 520, Left = 0, Top = 0, Content = view.Body, ShowActivated = false };
            window.Show();
            try
            {
                var pane = view.Pane;
                check(!AppTests.Do(program, view, "next").Ok && !AppTests.Do(program, view, "open_file", "path", @"\\server\x\a.jpg").Ok &&
                      !AppTests.Do(program, view, "open_file", "path", Path.Combine(folder, "none.png")).Ok, "media: nothing open, network and missing files");
                var result = AppTests.Do(program, view, "browse_folder", "folder", folder);
                check(result.Ok && result.Say.StartsWith("1.png") && view.Title == "1.png" && pane.Scale == 1, "media: browsing starts from the first file, a small picture is not enlarged (" + result.Say + ")");
                var shared = program.Share(view.Save());
                check(shared.Count == 1 && shared[0].Kind == MiniKind.File && shared[0].Name == "1.png" && (string)shared[0].Value == Path.Combine(folder, "1.png") &&
                      program.Share(MiniJson.Map("file", Path.Combine(folder, "5.mp4"))).Count == 0, "media: offers the open picture to the other programs");
                check(!AppTests.Do(program, view, "previous").Ok, "media: says it is the first file");
                check(!AppTests.Do(program, view, "play").Ok, "media: a picture does not play");
                check(AppTests.Do(program, view, "next").Ok && pane.Turned == 1 && pane.Shown.PixelWidth < 3000 && pane.Scale < 1, "media: a phone photo is upright and decoded small");
                check(AppTests.Do(program, view, "zoom", "percent", 200).Ok && pane.Scale == 2, "media: zoom to 200%");
                for (int i = 0; i < 100 && pane.Shown.PixelWidth < 3000; i++) AppTests.Pump(50);
                check(pane.Shown.PixelWidth == 3000, "media: the whole photo is decoded when zooming in");
                check(AppTests.Do(program, view, "rotate").Ok && pane.Turned == 2 && AppTests.Do(program, view, "rotate", "direction", "left").Ok && pane.Turned == 1, "media: rotates");
                check(File.ReadAllBytes(Path.Combine(folder, "2.jpg")).SequenceEqual(before), "media: the file is unchanged");
                result = AppTests.Do(program, view, "next");
                check(!result.Ok && result.Say.Length > 0 && pane.Message == result.Say, "media: a damaged picture is said, not hidden");
                check(AppTests.Do(program, view, "next").Ok && pane.Playing && Said(program.Read("pausa", true)) == "pause|", "media: a GIF moves");
                check(AppTests.Do(program, view, "pause").Ok && !pane.Playing, "media: a GIF stops");
                AppTests.Do(program, view, "full_screen", "on", true);
                AppTests.Pump(200);
                check(pane.IsFull && window.WindowStyle == WindowStyle.None && window.WindowState == WindowState.Maximized, "media: full screen");
                AppTests.Do(program, view, "full_screen", "on", false);
                check(!pane.IsFull && window.WindowStyle == WindowStyle.SingleBorderWindow && window.WindowState == WindowState.Normal, "media: back to the window");

                result = AppTests.Do(program, view, "next", "to_end", true);
                Console.WriteLine("    video on this Windows: " + result.Say);
                check(pane.IsVideo && (result.Ok || pane.Message == result.Say), "media: a video opens or says why not");
                if (result.Ok && pane.Ready)
                {
                    check(pane.Playing && AppTests.Do(program, view, "pause").Ok && !pane.Playing, "media: a video plays and pauses");
                    check(AppTests.Do(program, view, "seek", "seconds", 2).Say.Contains("0:02") && !AppTests.Do(program, view, "seek", "seconds", 500).Ok, "media: moves in the video");
                    check(AppTests.Do(program, view, "volume", "percent", 40).Say.Contains("40%") && AppTests.Do(program, view, "volume", "change", "off").Ok && view.State().Contains("volume off"), "media: volume");
                    Console.WriteLine("    " + view.State().Replace("\n", " / "));
                }
            }
            finally { window.Close(); view.Dispose(); }
            AppTests.Pump(500); // The video player lets go of its file a moment later.
        }

        private static void Paint(string path, int width, int height, int orientation)
        {
            var pixels = new byte[width * height * 3];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = (byte)(i / 97);
            var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, pixels, width * 3);
            BitmapEncoder encoder = path.EndsWith(".png") ? (BitmapEncoder)new PngBitmapEncoder() : new JpegBitmapEncoder();
            BitmapMetadata data = null;
            if (orientation != 1) { data = new BitmapMetadata("jpg"); data.SetQuery("/app1/ifd/{ushort=274}", (ushort)orientation); }
            encoder.Frames.Add(BitmapFrame.Create(bitmap, null, data, null));
            using (var file = File.Create(path)) encoder.Save(file);
        }
    }
}
