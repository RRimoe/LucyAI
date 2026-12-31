using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace LucyAI.Apps.Media
{
    // 1.12.0: photos and videos. It shows files and never changes them, so every action is Read.
    internal sealed class MediaProgram : MiniProgram
    {
        private static readonly MiniParam Percent = new MiniParam { Name = "percent", About = "exact percentage", Kind = MiniKind.Integer };
        private static readonly MiniAction[] All = {
            new MiniAction { Id = MiniApps.OpenFile, It = "Apre una foto o un video", En = "Open one photo or video file", Risk = MiniRisk.Read, Opens = true,
                Params = new[] { new MiniParam { Name = "path", About = "full path of the file", Required = true } } },
            new MiniAction { Id = "browse_folder", It = "Sfoglia le foto e i video di una cartella", En = "Look through the photos and videos of a folder", Risk = MiniRisk.Read, Opens = true,
                Params = new[] { new MiniParam { Name = "folder", About = "Pictures, Videos, Downloads, Desktop, Documents or a full path; Pictures when absent" } } },
            new MiniAction { Id = "next", It = "Passa al file successivo", En = "Go to the next photo or video", Risk = MiniRisk.Read,
                Params = new[] { new MiniParam { Name = "to_end", About = "true for the last file of the folder", Kind = MiniKind.Flag } } },
            new MiniAction { Id = "previous", It = "Torna al file precedente", En = "Go back to the previous photo or video", Risk = MiniRisk.Read,
                Params = new[] { new MiniParam { Name = "to_end", About = "true for the first file of the folder", Kind = MiniKind.Flag } } },
            new MiniAction { Id = "zoom", It = "Ingrandisce o riduce", En = "Zoom the picture in or out", Risk = MiniRisk.Read,
                Params = new[] { new MiniParam { Name = "change", About = "in, out, or fit to show all of it", Choices = new[] { "in", "out", "fit" } }, Percent } },
            new MiniAction { Id = "rotate", It = "Ruota ciò che si vede", En = "Rotate the picture on screen", Risk = MiniRisk.Read,
                Params = new[] { new MiniParam { Name = "direction", About = "right unless the user says left", Choices = new[] { "right", "left" } } } },
            new MiniAction { Id = "full_screen", It = "Apre o chiude lo schermo intero", En = "Enter or leave full screen", Risk = MiniRisk.Read,
                Params = new[] { new MiniParam { Name = "on", About = "false to leave full screen", Kind = MiniKind.Flag } } },
            new MiniAction { Id = "play", It = "Riproduce il video", En = "Play the video", Risk = MiniRisk.Read },
            new MiniAction { Id = "pause", It = "Mette in pausa il video", En = "Pause the video", Risk = MiniRisk.Read },
            new MiniAction { Id = "seek", It = "Va a un punto del video", En = "Jump to a time of the video, counted from its start", Risk = MiniRisk.Read,
                Params = new[] { new MiniParam { Name = "seconds", About = "seconds from the start", Kind = MiniKind.Number, Required = true } } },
            new MiniAction { Id = "skip", It = "Va avanti o indietro nel video", En = "Move the video some seconds forward or back", Risk = MiniRisk.Read,
                Params = new[] { new MiniParam { Name = "seconds", About = "seconds, negative to go back", Kind = MiniKind.Number, Required = true } } },
            new MiniAction { Id = "volume", It = "Cambia il volume del video", En = "Change the sound volume of the video", Risk = MiniRisk.Read,
                Params = new[] { new MiniParam { Name = "change", About = "up, down, off to mute, on to unmute", Choices = new[] { "up", "down", "off", "on" } }, Percent } }
        };

        private WeakReference<MediaView> shown = new WeakReference<MediaView>(null);

        internal override string Id { get { return "media"; } }
        internal override string Name { get { return Lang.T("Foto e video", "Photos and videos"); } }
        internal override string[] Words { get { return new[] { "foto", "immagini", "video", "photos", "pictures", "videos" }; } }
        internal override string About { get { return "pictures and videos on this PC"; } }
        internal override string[] Extensions { get { return MediaTypes.All; } }
        internal override MiniAction[] Actions { get { return All; } }
        internal override string[] Examples
        {
            get { return Lang.English ? new[] { "Browse my photos", "Next photo", "Go to minute 2" } : new[] { "Sfoglia le foto", "Foto successiva", "Vai al minuto 2" }; }
        }

        internal override MiniCommand Read(string text, bool open)
        {
            MediaView view;
            if (!open || !shown.TryGetTarget(out view) || !view.Pane.Moves) return MediaWords.Parse(text, open, false, false);
            return MediaWords.Parse(text, true, view.Pane.Playing, !view.Pane.Playing);
        }

        // The open picture, for a document to use. A video has no place in one.
        internal override IList<MiniShared> Share(Map saved)
        {
            string file = MiniJson.Str(saved, "file");
            if (file == null || MediaTypes.KindOf(file) != MediaKind.Image || !File.Exists(file)) return new MiniShared[0];
            return new[] { new MiniShared { Part = "main", Kind = MiniKind.File, Name = Path.GetFileName(file), Value = file } };
        }

        internal override MiniView Create(IMiniHost host)
        {
            var view = new MediaView(host);
            shown = new WeakReference<MediaView>(view);
            return view;
        }
    }

    internal sealed class MediaView : MiniView
    {
        private readonly IMiniHost host;
        private string sample;

        internal readonly MediaPane Pane = new MediaPane();

        internal MediaView(IMiniHost host) { this.host = host; Pane.Changed += OnChanged; }

        internal override FrameworkElement Body { get { return Pane; } }
        internal override string Title { get { return Pane.Current == null ? "" : Path.GetFileName(Pane.Current); } }
        internal override string State() { return Pane.State(); }

        internal override async Task<MiniResult> Run(string action, Map args, CancellationToken token)
        {
            string path, error;
            if (action == MiniApps.OpenFile)
            {
                path = Allowed(MiniJson.Str(args, "path"), out error);
                return path == null ? MiniResult.No(error) : await Pane.Answer(Pane.Open(path), token);
            }
            if (action != "browse_folder") return await Pane.Run(action, args, token);
            string said = MiniJson.Str(args, "folder") ?? "", key = said.Trim().Length == 0 ? "pictures" : Folders.KeyOf(said);
            path = Allowed(key == null ? said : Folders.PathOf(key), out error);
            if (path == null) return MiniResult.No(error);
            string first = await Task.Run(() => MediaFolder.Files(path).FirstOrDefault());
            if (first == null) return MiniResult.No(Lang.T("In questa cartella non ci sono foto o video.", "There are no photos or videos in this folder."));
            return await Pane.Answer(Pane.Open(first), token);
        }

        // The path may come from a model or another assistant: the same limits as Lucy's other work on files.
        // A file the user picks in the dialog or drops here does not pass through this.
        private string Allowed(string path, out string error)
        {
            return FileSafety.Allowed(path, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), host.Roots, out error);
        }

        internal override Map Save() { return Pane.Current == null ? null : MiniJson.Map("file", Pane.Current); }

        // A video comes back paused: Lucy must not start making noise by herself.
        internal override void Load(Map saved)
        {
            string file = MiniJson.Str(saved, "file");
            if (file != null && MediaTypes.KindOf(file) != MediaKind.None && File.Exists(file)) Pane.Open(file, true);
        }

        internal override void Sample()
        {
            sample = Path.Combine(Path.GetTempPath(), "lucy-media-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(sample);
            foreach (string name in new[] { "tramonto 1.png", "tramonto 2.png", "tramonto 10.png" }) Landscape(Path.Combine(sample, name));
            Pane.Open(Path.Combine(sample, "tramonto 2.png"));
        }

        private static void Landscape(string path)
        {
            var visual = new DrawingVisual();
            using (var draw = visual.RenderOpen())
            {
                draw.DrawRectangle(new LinearGradientBrush(Color.FromRgb(52, 40, 110), Color.FromRgb(255, 150, 90), 90), null, new Rect(0, 0, 1600, 1000));
                draw.DrawEllipse(new SolidColorBrush(Color.FromRgb(255, 226, 150)), null, new Point(1080, 610), 120, 120);
                draw.DrawGeometry(new SolidColorBrush(Color.FromRgb(38, 32, 74)), null, Geometry.Parse("M0,1000 L0,720 L330,470 L620,760 L900,560 L1250,800 L1600,600 L1600,1000 Z"));
            }
            var bitmap = new RenderTargetBitmap(1600, 1000, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file = File.Create(path)) encoder.Save(file);
        }

        public override void Dispose()
        {
            Pane.Changed -= OnChanged;
            Pane.Shut();
            try { if (sample != null) Directory.Delete(sample, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
