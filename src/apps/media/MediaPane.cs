using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace LucyAI.Apps.Media
{
    // 1.12.0: Lucy's image and video viewer. Buttons, keys, voice and chat all go through Run, which answers with a
    // sentence. It only reads files. Video uses the player of Windows, created with the first video.
    internal sealed class MediaPane : Grid
    {
        private static readonly FontFamily Icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        private static double volume = .8; // Kept between files and windows until Lucy closes.
        private static bool muted;

        private readonly Canvas stage = new Canvas { ClipToBounds = true, Background = MiniUi.Dark, Focusable = true, FocusVisualStyle = null };
        private readonly Image image = new Image { Stretch = Stretch.Fill };
        private readonly TextBlock message, count, percent, clock;
        private readonly Border notice;
        private readonly WrapPanel tools;
        private readonly DockPanel player;
        private readonly Button previous, next, play, sound, full;
        private readonly Slider position, loudness;
        private readonly DispatcherTimer tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        private readonly DispatcherTimer idle = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        private readonly SemaphoreSlim decoding = new SemaphoreSlim(1, 1);
        private readonly ScaleTransform flip = new ScaleTransform(), size = new ScaleTransform();
        private readonly RotateTransform rotate = new RotateTransform();
        private readonly TranslateTransform place = new TranslateTransform();

        private MediaFolder folder;
        private Picture picture;
        private GifPlayer gif;
        private MediaElement video;
        private int ticket;             // Of the file shown: late results of an earlier one are dropped.
        private bool whole;             // The whole picture has been asked for.
        private int width, height, turn; // Pixels before turn; turn includes the camera's.
        private double scale = 1, fit = 1, x, y;
        private bool fitted = true, playing, ended, ready, updating, isFull, closed, silent;
        private TaskCompletionSource<string> opening; // Ends with null when the file shows, or with the reason why not.
        private Point? grip;
        private Point rested;
        private WindowState state;
        private WindowStyle style;
        private ResizeMode resize;

        internal MediaPane()
        {
            Background = MiniUi.Back;
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var group = new TransformGroup();
            group.Children.Add(flip);
            group.Children.Add(rotate);
            group.Children.Add(size);
            group.Children.Add(place);
            image.RenderTransform = group;
            image.RenderTransformOrigin = new Point(.5, .5);
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            stage.Children.Add(image);
            AutomationProperties.SetName(stage, Lang.T("Foto o video", "Photo or video"));
            Grid.SetRow(stage, 1);
            Children.Add(stage);

            message = new TextBlock { Foreground = MiniUi.White, FontSize = 15, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
            notice = new Border { Child = message, Background = MiniUi.Panel, CornerRadius = new CornerRadius(14), Padding = new Thickness(22, 16, 22, 16), MaxWidth = 460,
                                  Margin = new Thickness(24), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                                  IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            Grid.SetRow(notice, 1);
            Children.Add(notice);

            clock = MiniUi.Text("", 12, MiniUi.Muted);
            position = Track(Lang.T("Posizione", "Position"));
            loudness = Track(Lang.T("Volume", "Volume"));
            loudness.Maximum = 100;
            loudness.Width = 90;
            play = Tool("\uE769", Lang.T("Pausa (Spazio)", "Pause (Space)"), delegate { Act(playing ? "pause" : "play"); });
            sound = Tool("\uE767", Lang.T("Audio (M)", "Sound (M)"), delegate { Act("volume", "change", muted ? "on" : "off"); });
            player = new DockPanel { Background = MiniUi.Panel, Visibility = Visibility.Collapsed };
            foreach (UIElement item in new UIElement[] { play, loudness, sound, clock })
            {
                DockPanel.SetDock(item, item == play ? Dock.Left : Dock.Right);
                player.Children.Add(item);
            }
            player.Children.Add(position);
            Grid.SetRow(player, 2);

            count = MiniUi.Text("", 12, MiniUi.Muted);
            percent = MiniUi.Text("", 12, MiniUi.Muted);
            percent.Width = 40;
            percent.TextAlignment = TextAlignment.Center;
            previous = Tool("\uE76B", Lang.T("Precedente (←)", "Previous (←)"), delegate { Act("previous"); });
            next = Tool("\uE76C", Lang.T("Successivo (→)", "Next (→)"), delegate { Act("next"); });
            full = Tool("\uE740", Lang.T("Schermo intero (F11)", "Full screen (F11)"), delegate { Act("full_screen", "on", !isFull); });
            var left = Tool("\uE7AD", Lang.T("Ruota a sinistra (Maiusc+R)", "Rotate left (Shift+R)"), delegate { Act("rotate", "direction", "left"); });
            left.Content = new TextBlock { Text = "\uE7AD", RenderTransformOrigin = new Point(.5, .5), RenderTransform = new ScaleTransform(-1, 1) };
            tools = MiniUi.Bar(
                Tool("\uE8E5", Lang.T("Apri un file (Ctrl+O)", "Open a file (Ctrl+O)"), Browse), previous, next, count,
                Tool("\uE71F", Lang.T("Riduci (−)", "Zoom out (−)"), delegate { Act("zoom", "change", "out"); }), percent,
                Tool("\uE8A3", Lang.T("Ingrandisci (+)", "Zoom in (+)"), delegate { Act("zoom", "change", "in"); }),
                Tool("\uE9A6", Lang.T("Adatta alla finestra (0)", "Fit to window (0)"), delegate { Act("zoom", "change", "fit"); }),
                left, Tool("\uE7AD", Lang.T("Ruota a destra (R)", "Rotate right (R)"), delegate { Act("rotate", "direction", "right"); }), full);
            Children.Add(tools);
            Children.Add(player);
            foreach (UIElement item in tools.Children) if (item is Button) ((Button)item).Tag = this;
            play.Tag = sound.Tag = this;

            stage.SizeChanged += delegate { Arrange(); };
            stage.MouseWheel += delegate(object sender, MouseWheelEventArgs e) { ZoomTo(scale * Math.Pow(ViewMath.Step, e.Delta / 120.0), e.GetPosition(stage)); e.Handled = true; };
            stage.MouseLeftButtonDown += Press;
            stage.MouseMove += Drag;
            stage.MouseLeftButtonUp += delegate { stage.ReleaseMouseCapture(); };
            stage.LostMouseCapture += delegate { grip = null; };
            // Hiding the bars makes WPF report a move of a mouse that did not move.
            MouseMove += delegate(object sender, MouseEventArgs e) { var at = e.GetPosition(this); if (at != rested) { rested = at; Wake(); } };
            PreviewKeyDown += Key;
            AllowDrop = true;
            Drop += delegate(object sender, DragEventArgs e) {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0) Pick(files[0]);
            };
            position.ValueChanged += delegate { if (!updating && ready) MoveTo(TimeSpan.FromSeconds(position.Value)); };
            loudness.ValueChanged += delegate { if (!updating) { volume = loudness.Value / 100; muted = false; Sound(); } };
            tick.Tick += delegate { Progress(); };
            idle.Tick += delegate { idle.Stop(); if (isFull && !tools.IsMouseOver && !player.IsMouseOver) { Bars(false); Cursor = Cursors.None; } };
            Sound();
            Tell(Lang.T("Trascina qui una foto o un video, oppure premi Ctrl+O.", "Drop a photo or a video here, or press Ctrl+O."));
            Refresh();
        }

        internal event Action Changed; // Another file on screen.

        internal string Current { get { return folder == null ? null : folder.Current; } }
        internal bool IsFull { get { return isFull; } }
        internal bool IsVideo { get { return folder != null && MediaTypes.KindOf(folder.Current) == MediaKind.Video; } }
        internal bool Ready { get { return ready; } }
        internal bool Moves { get { return ready && (gif != null || IsVideo); } } // A video or an animation is on screen.
        internal bool Playing { get { return playing || gif != null && gif.Playing; } }
        internal double Scale { get { return scale; } }
        internal int Turned { get { return turn; } }
        internal string Message { get { return notice.Visibility == Visibility.Visible ? message.Text : ""; } }
        internal BitmapSource Shown { get { return image.Source as BitmapSource; } }

        // Null when the file shows, otherwise why not. A refusal here keeps what is already on screen.
        // still: a video waits on its first frame instead of playing.
        internal Task<string> Open(string path, bool still = false)
        {
            string refusal;
            try
            {
                refusal = MediaTypes.Refusal(path) ?? (File.Exists(path) ? null : Lang.T("Non trovo questo file.", "I can’t find this file."));
                if (refusal == null) folder = new MediaFolder(path);
            }
            catch (Exception error)
            {
                if (!(error is ArgumentException || error is NotSupportedException || error is IOException || error is UnauthorizedAccessException)) throw;
                refusal = Lang.T("Non riesco ad aprire questo file.", "I can’t open this file.");
            }
            if (refusal == null) return Show(still);
            if (folder == null) Tell(refusal);
            return Task.FromResult(refusal);
        }

        // From the dialog or dropped on the window: a refusal has no chat to appear in.
        private async void Pick(string path)
        {
            string refusal = await Open(path);
            if (refusal != null && ready) MessageBox.Show(Window.GetWindow(this), refusal, "Lucy", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private async void Act(string action, params object[] pairs) { await Run(action, MiniJson.Map(pairs), CancellationToken.None); }

        internal async Task<MiniResult> Run(string action, Map args, CancellationToken token)
        {
            if (action == "full_screen")
            {
                object on;
                SetFull(!args.TryGetValue("on", out on) || !(on is bool) || (bool)on);
                return MiniResult.Done(isFull ? Lang.T("Schermo intero.", "Full screen.") : Lang.T("Sono tornata alla finestra.", "Back to the window."));
            }
            if (folder == null) return MiniResult.No(Lang.T("Non c’è ancora nessun file aperto.", "No file is open yet."));
            if (action == "next" || action == "previous")
            {
                object end;
                bool far = args.TryGetValue("to_end", out end) && end is bool && (bool)end;
                return await Step(action == "next" ? (far ? folder.Count - 1 : folder.Index + 1) : (far ? 0 : folder.Index - 1), token);
            }
            if (!ready) return MiniResult.No(Message.Length != 0 ? Message : Lang.T("Il file si sta ancora aprendo.", "The file is still opening."));
            string change = MiniJson.Str(args, "change") ?? "";
            double? percentage = Number(args, "percent");
            switch (action)
            {
                case "zoom":
                    if (percentage == null && change == "fit") { fitted = true; Arrange(); return MiniResult.Done(Lang.T("Adattato alla finestra.", "Fitted to the window.")); }
                    ZoomTo(percentage != null ? percentage.Value / 100 : change == "out" ? scale / ViewMath.Step : scale * ViewMath.Step, new Point(stage.ActualWidth / 2, stage.ActualHeight / 2));
                    return MiniResult.Done("Zoom " + percent.Text + ".");
                case "rotate":
                    bool left = MiniJson.Str(args, "direction") == "left";
                    turn = ViewMath.Turn(turn, left ? -1 : 1);
                    fitted = true;
                    Arrange();
                    return MiniResult.Done(left ? Lang.T("Ruotato a sinistra. Il file non cambia.", "Rotated left. The file is unchanged.")
                                                : Lang.T("Ruotato a destra. Il file non cambia.", "Rotated right. The file is unchanged."));
            }
            if (gif != null && action == "play") { if (!gif.Playing) gif.Play(); return MiniResult.Done(Lang.T("Animazione avviata.", "Animation playing.")); }
            if (gif != null && action == "pause") { gif.Pause(); return MiniResult.Done(Lang.T("Animazione ferma.", "Animation paused.")); }
            if (!IsVideo) return MiniResult.No(Lang.T("Questa è un’immagine, non un video.", "This is an image, not a video."));
            switch (action)
            {
                case "play":
                    if (ended) MoveTo(TimeSpan.Zero);
                    video.Play();
                    playing = true;
                    PlayIcon();
                    return MiniResult.Done(Lang.T("Riproduco il video.", "Playing."));
                case "pause":
                    video.Pause();
                    playing = false;
                    PlayIcon();
                    return MiniResult.Done(Lang.T("Video in pausa.", "Paused."));
                case "seek":
                case "skip":
                    if (!position.IsEnabled) return MiniResult.No(Lang.T("In questo video non posso spostarmi.", "I can’t move around in this video."));
                    double target = (Number(args, "seconds") ?? 0) + (action == "skip" ? video.Position.TotalSeconds : 0);
                    if (action == "seek" && target > position.Maximum)
                        return MiniResult.No(Lang.T("Il video dura solo ", "The video only lasts ") + ViewMath.Clock(TimeSpan.FromSeconds(position.Maximum)) + ".");
                    var time = TimeSpan.FromSeconds(Math.Max(0, Math.Min(position.Maximum, target)));
                    MoveTo(time);
                    return MiniResult.Done(Lang.T("Sono a ", "Now at ") + ViewMath.Clock(time) + ".");
                case "volume":
                    if (percentage == null && change == "off") { muted = true; Sound(); return MiniResult.Done(Lang.T("Audio spento.", "Sound off.")); }
                    if (percentage == null && change == "on") { muted = false; if (volume <= 0) volume = .5; Sound(); return MiniResult.Done(Lang.T("Audio acceso.", "Sound on.")); }
                    volume = Math.Max(0, Math.Min(1, percentage != null ? percentage.Value / 100 : volume + (change == "down" ? -.1 : .1)));
                    muted = false;
                    Sound();
                    return MiniResult.Done("Volume " + Math.Round(volume * 100) + "%.");
            }
            return MiniResult.No(Lang.T("Questo il visualizzatore non lo sa fare.", "The viewer can’t do that."));
        }

        private static double? Number(Map args, string name)
        {
            object value;
            return args.TryGetValue(name, out value) && value != null ? Convert.ToDouble(value) : (double?)null;
        }

        // What an action that opened a file answers. Some videos take long to start: it does not wait for ever.
        internal async Task<MiniResult> Answer(Task<string> task, CancellationToken token)
        {
            if (await Task.WhenAny(task, Task.Delay(12000, token)) != task) return MiniResult.Done(Lang.T("Il file si sta ancora aprendo.", "The file is still opening."));
            return task.Result == null ? MiniResult.Done(Place()) : MiniResult.No(task.Result);
        }

        internal string State()
        {
            if (folder == null) return "No file open.";
            string text = (IsVideo ? "Video: " : "Picture: ") + Path.GetFileName(folder.Current) + "\nFile " + (folder.Index + 1) + " of " + folder.Count + " in the folder";
            if (!ready) return text + "\n" + (Message.Length != 0 ? "Not shown: " + Message : "Opening");
            text += "\nSize " + width + " x " + height + ", zoom " + percent.Text + (isFull ? ", full screen" : "");
            if (IsVideo) text += "\n" + (playing ? "Playing" : "Paused") + " at " + clock.Text + ", volume " + (muted ? "off" : Math.Round(volume * 100) + "%");
            return text;
        }

        internal void Shut()
        {
            closed = true;
            ticket++;
            Clear();
            idle.Stop();
        }

        // --- files --------------------------------------------------------------------------------

        private async Task<MiniResult> Step(int target, CancellationToken token)
        {
            if (!folder.Go(target))
                return MiniResult.No(folder.Count == 1 ? Lang.T("In questa cartella c’è solo questo file.", "This is the only file in the folder.")
                     : folder.Index == 0 ? Lang.T("Questo è il primo file della cartella.", "This is the first file in the folder.")
                                         : Lang.T("Questo è l’ultimo file della cartella.", "This is the last file in the folder."));
            return await Answer(Show(false), token);
        }

        internal string Place()
        {
            return Path.GetFileName(folder.Current) + Lang.T(", " + (folder.Index + 1) + " di " + folder.Count + ".", ", " + (folder.Index + 1) + " of " + folder.Count + ".");
        }

        private void Browse()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = Lang.T("Immagini e video", "Images and videos") + "|" + MediaTypes.Pattern };
            if (folder != null) dialog.InitialDirectory = Path.GetDirectoryName(folder.Current);
            if (dialog.ShowDialog(Window.GetWindow(this)) == true) Pick(dialog.FileName);
        }

        private void Clear()
        {
            ready = playing = ended = whole = false;
            tick.Stop();
            if (gif != null) { gif.Pause(); gif = null; }
            picture = null;
            image.Source = null;
            if (video != null)
            {
                // A new element for each video: the old one lets go of its file and memory.
                video.MediaOpened -= VideoOpened;
                video.MediaFailed -= VideoFailed;
                video.MediaEnded -= VideoEnded;
                video.Close();
                video.Source = null;
                stage.Children.Remove(video);
                video = null;
            }
        }

        private Task<string> Show(bool still)
        {
            Finish(null); // Whoever waited for the file before this one.
            opening = new TaskCompletionSource<string>();
            var task = opening.Task;
            silent = still;
            int mine = ++ticket;
            Clear();
            turn = 0;
            flip.ScaleX = 1;
            fitted = true;
            Tell("");
            Bars(tools.Visibility == Visibility.Visible);
            Refresh();
            if (IsVideo) StartVideo(); else Decode(folder.Current, mine, Longest());
            var changed = Changed;
            if (changed != null) changed();
            return task;
        }

        private int Longest()
        {
            double dpi = Dpi();
            return Math.Max(1920, (int)(Math.Max(SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight) * dpi));
        }

        // The result comes back through the window's own queue, whoever asked for the file.
        private void Decode(string path, int mine, int longest)
        {
            Task.Run(delegate {
                Picture result = null;
                Exception error = null;
                decoding.Wait(); // One at a time: holding down "next" must not decode ten photos together.
                try { if (mine == Volatile.Read(ref ticket)) result = Picture.Load(path, longest); }
                catch (Exception caught) { error = caught; } // Codecs throw almost anything on a damaged file.
                finally { decoding.Release(); }
                if (result != null || error != null) Dispatcher.BeginInvoke(new Action(delegate { Decoded(path, mine, result, error); }));
            });
        }

        private void Decoded(string path, int mine, Picture result, Exception error)
        {
            if (mine != ticket || closed) return;
            if (error != null)
            {
                if (picture != null) return; // Only the larger copy failed: the smaller one stays.
                Fail(error is UnauthorizedAccessException ? Lang.T("Windows non mi permette di leggere questo file.", "Windows doesn’t let me read this file.")
                   : error is FileNotFoundException || error is DirectoryNotFoundException ? Lang.T("Questo file non c’è più.", "This file is gone.")
                   : error is OutOfMemoryException || error is InsufficientMemoryException ? Lang.T("Questa immagine è troppo grande per la memoria libera.", "This image is too large for the free memory.")
                   : MediaTypes.Failure(path));
                return;
            }
            bool first = picture == null;
            picture = result;
            image.Source = result.Source;
            if (!first) return;
            Begin(result.Width, result.Height, image);
            turn = result.Turn;
            flip.ScaleX = result.Mirror ? -1 : 1;
            if (result.Animation != null)
            {
                try
                {
                    var movie = new GifPlayer(result.Animation, result.Width, result.Height);
                    result.Animation = null;
                    Begin(movie.Source.PixelWidth, movie.Source.PixelHeight, image);
                    image.Source = movie.Source;
                    gif = movie;
                    gif.Play();
                }
                catch (Exception) { gif = null; image.Source = result.Source; } // The first frame is still a picture.
            }
            Arrange();
            Finish(null);
        }

        private void Begin(int pixelsWide, int pixelsHigh, FrameworkElement element)
        {
            width = pixelsWide;
            height = pixelsHigh;
            element.Width = width;
            element.Height = height;
            Canvas.SetLeft(element, -width / 2.0);
            Canvas.SetTop(element, -height / 2.0);
            ready = true;
        }

        private void Finish(string reason)
        {
            var waiting = opening;
            opening = null;
            if (waiting != null) waiting.TrySetResult(reason);
        }

        private void Fail(string reason)
        {
            Clear();
            player.Visibility = Visibility.Collapsed;
            Tell(reason);
            Refresh();
            Finish(reason);
        }

        private void Tell(string text)
        {
            message.Text = text;
            notice.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private void Refresh()
        {
            count.Text = folder == null ? "" : (folder.Index + 1) + " / " + folder.Count;
            previous.IsEnabled = folder != null && folder.Index > 0;
            next.IsEnabled = folder != null && folder.Index < folder.Count - 1;
            percent.Text = ready ? Math.Round(scale * 100) + "%" : "";
        }

        // --- zoom and position ---------------------------------------------------------------------

        private double Dpi()
        {
            var source = PresentationSource.FromVisual(this);
            return source == null || source.CompositionTarget == null ? 1 : source.CompositionTarget.TransformToDevice.M11;
        }

        private void Arrange()
        {
            if (!ready) return;
            double dpi = Dpi(), wide = stage.ActualWidth * dpi, high = stage.ActualHeight * dpi;
            fit = ViewMath.Fit(width, height, wide, high, turn, IsVideo);
            if (fitted) { scale = fit; x = y = 0; }
            double w = (turn % 2 == 0 ? width : height) * scale, h = (turn % 2 == 0 ? height : width) * scale;
            x = ViewMath.Hold(x, w, wide);
            y = ViewMath.Hold(y, h, high);
            rotate.Angle = turn * 90;
            size.ScaleX = size.ScaleY = scale / dpi;
            place.X = stage.ActualWidth / 2 + x / dpi;
            place.Y = stage.ActualHeight / 2 + y / dpi;
            RenderOptions.SetBitmapScalingMode(image, scale >= 3 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
            stage.Cursor = w > wide + 1 || h > high + 1 ? Cursors.SizeAll : null;
            Refresh();
            if (picture != null && gif == null && !whole && picture.Partial && width * scale > picture.Source.PixelWidth * 1.1)
            {
                whole = true;
                Decode(folder.Current, ticket, 0);
            }
        }

        private void ZoomTo(double wanted, Point pointer)
        {
            if (!ready) return;
            double dpi = Dpi(), before = scale;
            scale = ViewMath.Clamp(wanted, fit);
            x = ViewMath.Keep(x, (pointer.X - stage.ActualWidth / 2) * dpi, before, scale);
            y = ViewMath.Keep(y, (pointer.Y - stage.ActualHeight / 2) * dpi, before, scale);
            fitted = Math.Abs(scale - fit) < .0001;
            Arrange();
        }

        private void Press(object sender, MouseButtonEventArgs e)
        {
            stage.Focus();
            if (e.ClickCount == 2) { SetFull(!isFull); return; }
            if (!ready) return;
            grip = e.GetPosition(stage);
            stage.CaptureMouse();
        }

        private void Drag(object sender, MouseEventArgs e)
        {
            if (grip == null) return;
            var now = e.GetPosition(stage);
            double dpi = Dpi();
            x += (now.X - grip.Value.X) * dpi;
            y += (now.Y - grip.Value.Y) * dpi;
            grip = now;
            Arrange();
        }

        // --- video -----------------------------------------------------------------------------------

        private void StartVideo()
        {
            try
            {
                video = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, ScrubbingEnabled = true, Stretch = Stretch.Fill,
                                           RenderTransform = image.RenderTransform, RenderTransformOrigin = new Point(.5, .5) };
                video.MediaOpened += VideoOpened;
                video.MediaFailed += VideoFailed;
                video.MediaEnded += VideoEnded;
                stage.Children.Add(video);
                Sound();
                video.Source = new Uri(folder.Current);
                if (silent) video.Pause(); else video.Play();
                playing = !silent;
                PlayIcon();
            }
            catch (Exception error) { Fail(Reason(error)); } // Windows without its media player throws here or in MediaFailed.
        }

        private string Reason(Exception error)
        {
            if (error != null && error.GetType().Name == "InvalidWmpVersionException")
                return Lang.T("In questo Windows manca il componente multimediale. Aggiungi «Windows Media Player» dalle funzionalità facoltative di Windows.",
                              "This Windows has no media component. Add “Windows Media Player” from the optional features of Windows.");
            return MediaTypes.Failure(folder.Current);
        }

        private void VideoOpened(object sender, RoutedEventArgs e)
        {
            if (sender != video) return;
            bool sees = video.HasVideo && video.NaturalVideoWidth > 0;
            Begin(sees ? video.NaturalVideoWidth : 640, sees ? video.NaturalVideoHeight : 360, video);
            if (!sees) Tell(Lang.T("Di questo file si sente solo l’audio: Windows non trova una parte video che sa mostrare.",
                                   "Only the sound of this file plays: Windows finds no video part it can show."));
            updating = true;
            position.Maximum = video.NaturalDuration.HasTimeSpan ? Math.Max(.1, video.NaturalDuration.TimeSpan.TotalSeconds) : .1;
            position.IsEnabled = video.NaturalDuration.HasTimeSpan;
            updating = false;
            tick.Start();
            Progress();
            Arrange();
            Finish(null);
        }

        private void VideoFailed(object sender, ExceptionRoutedEventArgs e) { if (sender == video) Fail(Reason(e.ErrorException)); }

        private void VideoEnded(object sender, RoutedEventArgs e)
        {
            if (sender != video) return;
            video.Pause();
            playing = false;
            ended = true;
            Progress();
            PlayIcon();
        }

        private void MoveTo(TimeSpan time)
        {
            if (video == null) return;
            ended = false;
            video.Position = time;
            Progress(time);
        }

        private void Progress(TimeSpan? at = null)
        {
            if (video == null || !ready) return;
            var now = at ?? video.Position;
            updating = true;
            if (!position.IsMouseCaptureWithin) position.Value = now.TotalSeconds;
            updating = false;
            clock.Text = ViewMath.Clock(now) + (position.IsEnabled ? " / " + ViewMath.Clock(TimeSpan.FromSeconds(position.Maximum)) : "");
        }

        private void Sound()
        {
            if (video != null) { video.Volume = volume; video.IsMuted = muted; }
            updating = true;
            loudness.Value = volume * 100;
            updating = false;
            sound.Content = muted || volume <= 0 ? "\uE74F" : "\uE767";
        }

        private void PlayIcon()
        {
            play.Content = playing ? "\uE769" : "\uE768";
            Label(play, playing ? Lang.T("Pausa (Spazio)", "Pause (Space)") : Lang.T("Riproduci (Spazio)", "Play (Space)"));
        }

        // --- full screen and keys -----------------------------------------------------------------

        internal void SetFull(bool on)
        {
            if (isFull == on) return;
            isFull = on;
            full.Content = on ? "\uE73F" : "\uE740";
            Label(full, on ? Lang.T("Esci da schermo intero (Esc)", "Leave full screen (Esc)") : Lang.T("Schermo intero (F11)", "Full screen (F11)"));
            // In full screen the bars lie over the picture, which stays still when they come and go.
            Grid.SetRow(stage, on ? 0 : 1);
            Grid.SetRowSpan(stage, on ? 3 : 1);
            Host(on);
            Wake();
        }

        // Lucy's window without its frame, over the taskbar; then as it was.
        private void Host(bool on)
        {
            var window = Window.GetWindow(this);
            if (window == null) return;
            if (on)
            {
                state = window.WindowState;
                style = window.WindowStyle;
                resize = window.ResizeMode;
                window.WindowState = WindowState.Normal; // From maximized, Windows would keep the taskbar in front.
                window.WindowStyle = WindowStyle.None;
                window.ResizeMode = ResizeMode.NoResize;
                window.WindowState = WindowState.Maximized;
                stage.Focus();
            }
            else
            {
                window.WindowState = WindowState.Normal;
                window.WindowStyle = style;
                window.ResizeMode = resize;
                window.WindowState = state;
            }
        }

        private void Bars(bool show)
        {
            tools.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            player.Visibility = show && IsVideo && (ready || Message.Length == 0) ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Wake()
        {
            idle.Stop();
            if (tools.Visibility != Visibility.Visible) Bars(true);
            Cursor = null;
            if (isFull) idle.Start();
        }

        private void Key(object sender, KeyEventArgs e)
        {
            bool control = (Keyboard.Modifiers & ModifierKeys.Control) != 0, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) return;
            // On a button reached with Tab, Space presses that button.
            if (e.Key == System.Windows.Input.Key.Space && Keyboard.FocusedElement is Button) return;
            switch (e.Key)
            {
                case System.Windows.Input.Key.Right: if (control) Act("skip", "seconds", 10.0); else Act("next"); break;
                case System.Windows.Input.Key.Left: if (control) Act("skip", "seconds", -10.0); else Act("previous"); break;
                case System.Windows.Input.Key.Home: Act("previous", "to_end", true); break;
                case System.Windows.Input.Key.End: Act("next", "to_end", true); break;
                case System.Windows.Input.Key.Up: Act("volume", "change", "up"); break;
                case System.Windows.Input.Key.Down: Act("volume", "change", "down"); break;
                case System.Windows.Input.Key.Space: Act(playing || gif != null && gif.Playing ? "pause" : "play"); break;
                case System.Windows.Input.Key.Add: case System.Windows.Input.Key.OemPlus: Act("zoom", "change", "in"); break;
                case System.Windows.Input.Key.Subtract: case System.Windows.Input.Key.OemMinus: Act("zoom", "change", "out"); break;
                case System.Windows.Input.Key.D0: case System.Windows.Input.Key.NumPad0: Act("zoom", "change", "fit"); break;
                case System.Windows.Input.Key.D1: case System.Windows.Input.Key.NumPad1: Act("zoom", "percent", 100.0); break;
                case System.Windows.Input.Key.R: Act("rotate", "direction", shift ? "left" : "right"); break;
                case System.Windows.Input.Key.M: Act("volume", "change", muted ? "on" : "off"); break;
                case System.Windows.Input.Key.F11: Act("full_screen", "on", !isFull); break;
                case System.Windows.Input.Key.Escape: if (!isFull) return; Act("full_screen", "on", false); break;
                case System.Windows.Input.Key.O: if (!control) return; Browse(); break;
                default: return;
            }
            e.Handled = true;
        }

        // --- look -----------------------------------------------------------------------------------

        private static void Label(Button button, string text) { button.ToolTip = text; AutomationProperties.SetName(button, text); }

        private static Button Tool(string icon, string label, Action click)
        {
            var button = MiniUi.Button(icon, label, click);
            button.FontFamily = Icons;
            button.FontSize = 15;
            button.Padding = new Thickness(6, 0, 6, 0);
            button.Margin = new Thickness(3);
            // After a click the keys go back to the picture; reached with Tab, the button keeps them.
            button.Click += delegate(object sender, RoutedEventArgs e) {
                var pane = button.Tag as MediaPane;
                if (pane != null && InputManager.Current.MostRecentInputDevice is MouseDevice) pane.stage.Focus();
            };
            return button;
        }

        // A thin line with a round thumb, in Lucy's colours: the standard one is grey on dark blue.
        private static Slider Track(string label)
        {
            var template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Slider'>" +
                "<Grid Background='Transparent'><Border Height='4' CornerRadius='2' Background='#3E4774'/><Track x:Name='PART_Track'><Track.Thumb><Thumb>" +
                "<Thumb.Template><ControlTemplate TargetType='Thumb'><Ellipse Width='12' Height='12' Fill='#4AF6D6'/></ControlTemplate></Thumb.Template>" +
                "</Thumb></Track.Thumb></Track></Grid></ControlTemplate>");
            var slider = new Slider { Template = template, IsMoveToPointEnabled = true, Focusable = false, Height = 24, Margin = new Thickness(4, 0, 4, 0),
                                      Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(slider, label);
            slider.ToolTip = label;
            return slider;
        }

    }
}
