using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace LucyAI
{
    // The look the programs share, so that they read as one.
    internal static class MiniUi
    {
        internal static readonly Brush Back = Paint(19, 23, 45), Panel = Paint(32, 38, 70), Line = Paint(62, 71, 116),
            Mint = Paint(74, 246, 214), White = Paint(238, 242, 255), Muted = Paint(184, 197, 224), Dark = Paint(16, 20, 38),
            Paper = Paint(255, 255, 255), Ink = Paint(24, 28, 48);

        private static Brush Paint(byte r, byte g, byte b) { var brush = new SolidColorBrush(Color.FromRgb(r, g, b)); brush.Freeze(); return brush; }

        // The strip of commands at the top of a program. It wraps when the window is narrow.
        internal static WrapPanel Bar(params UIElement[] items)
        {
            var bar = new WrapPanel { Background = Panel, Margin = new Thickness(0) };
            foreach (var item in items) bar.Children.Add(item);
            return bar;
        }

        // caption: a word or a glyph; tip: what it does, also read by screen readers.
        internal static Button Button(string caption, string tip, Action handler, bool main = false)
        {
            var button = new Button {
                Content = caption, ToolTip = tip, MinWidth = 32, Height = 30, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(4),
                Background = main ? Mint : Back, Foreground = main ? Dark : White, BorderBrush = Line, BorderThickness = new Thickness(main ? 0 : 1),
                FontFamily = new FontFamily("Segoe UI, Segoe UI Symbol"), FontSize = 13, Cursor = System.Windows.Input.Cursors.Hand, Template = Rounded()
            };
            System.Windows.Automation.AutomationProperties.SetName(button, tip ?? caption);
            button.Click += delegate { handler(); };
            return button;
        }

        internal static TextBox Box(string name, double width)
        {
            var box = new TextBox { Width = width, Height = 30, Margin = new Thickness(4), Padding = new Thickness(6, 0, 6, 0), VerticalContentAlignment = VerticalAlignment.Center,
                Background = Dark, Foreground = White, CaretBrush = White, BorderBrush = Line, FontSize = 13 };
            System.Windows.Automation.AutomationProperties.SetName(box, name);
            return box;
        }

        internal static TextBlock Text(string text, double size = 13, Brush color = null)
        {
            return new TextBlock { Text = text, FontSize = size, Foreground = color ?? White, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6), VerticalAlignment = VerticalAlignment.Center };
        }

        private static ControlTemplate rounded;
        private static ControlTemplate Rounded()
        {
            if (rounded != null) return rounded;
            return rounded = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>" +
                "<Border x:Name='b' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='6'>" +
                "<ContentPresenter Margin='{TemplateBinding Padding}' HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>" +
                "<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.82'/></Trigger>" +
                "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='#4AF6D6'/><Setter TargetName='b' Property='BorderThickness' Value='2'/></Trigger>" +
                "<Trigger Property='IsEnabled' Value='False'><Setter TargetName='b' Property='Opacity' Value='0.4'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
        }
    }

    // A saved document of a program: %APPDATA%\LucyAI\apps\<program>\<id>.json. Lucy never deletes one.
    internal sealed class MiniDocument
    {
        internal string Id = "", Name = "";
        internal DateTime Saved; // UTC
        internal int Version;    // How many times it was saved with changes.
        internal Map Data;       // Only after Load.
    }

    internal static class MiniStore
    {
        internal const int MaxBytes = 32 * 1024 * 1024, MaxName = 80;
        internal static string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LucyAI", "apps");

        internal static string NewId() { return Guid.NewGuid().ToString("N"); }

        // null: names that are not Lucy's, never a path from outside.
        private static string FileOf(string program, string id)
        {
            return Regex.IsMatch(program ?? "", @"\A[a-z]{2,20}\z") && Regex.IsMatch(id ?? "", @"\A(?:[0-9a-f]{32}|last)\z") ? Path.Combine(Root, program, id + ".json") : null;
        }

        internal static bool Save(string program, MiniDocument document)
        {
            string path = FileOf(program, document.Id), temp = null;
            if (path == null || document.Data == null) return false;
            try
            {
                document.Saved = DateTime.UtcNow;
                string name = (document.Name ?? "").Trim();
                var bytes = new UTF8Encoding(false).GetBytes(MiniJson.Write(MiniJson.Map("version", 1, "changes", document.Version + 1, "name", name.Length > MaxName ? name.Substring(0, MaxName) : name,
                    "saved", document.Saved.ToString("o", CultureInfo.InvariantCulture), "data", document.Data)));
                if (bytes.Length > MaxBytes) return false;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                temp = path + "." + NewId() + ".tmp";
                File.WriteAllBytes(temp, bytes);
                if (File.Exists(path)) File.Replace(temp, path, null, true); else File.Move(temp, path);
                temp = null;
                document.Version++;
                return true;
            }
            catch (Exception) { return false; }
            finally { try { if (temp != null) File.Delete(temp); } catch (Exception) { } }
        }

        internal static MiniDocument Load(string program, string id)
        {
            string path = FileOf(program, id);
            try
            {
                var file = path == null ? null : new FileInfo(path);
                if (file == null || !file.Exists || file.Length > MaxBytes) return null;
                var map = MiniJson.Parse(File.ReadAllText(path)) as Map;
                var data = MiniJson.Obj(map, "data");
                DateTime saved;
                if (data == null) return null;
                if (!DateTime.TryParse(MiniJson.Str(map, "saved"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out saved)) saved = file.LastWriteTimeUtc;
                return new MiniDocument { Id = id, Name = MiniJson.Str(map, "name") ?? "", Saved = saved, Version = (int)Math.Max(0, Math.Min(Int32.MaxValue - 1, Number(map, "changes"))), Data = data };
            }
            catch (Exception) { return null; }
        }

        private static double Number(Map map, string key) { object value; return map.TryGetValue(key, out value) && value is double ? (double)value : 0; }

        // Most recent first, without their content.
        internal static List<MiniDocument> List(string program)
        {
            var list = new List<MiniDocument>();
            try
            {
                foreach (var file in new DirectoryInfo(Path.Combine(Root, program)).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc).Take(200))
                {
                    var found = file.Name == "last.json" ? null : Load(program, Path.GetFileNameWithoutExtension(file.Name));
                    if (found != null) { found.Data = null; list.Add(found); }
                }
            }
            catch (Exception) { }
            return list;
        }
    }

    // The window around a program: one for each program, beside Lucy. Closing it frees the program.
    internal sealed class MiniWindow : Window
    {
        internal readonly MiniProgram Program;
        internal readonly MiniView View;
        internal MiniDocument Document { get; private set; }
        private readonly DispatcherTimer save = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        private bool dirty, loading, warned;
        internal event Action SaveFailed;

        internal MiniWindow(MiniProgram program, IMiniHost host)
        {
            Program = program;
            View = program.Create(host);
            Background = MiniUi.Back;
            Foreground = MiniUi.White;
            FontFamily = new FontFamily("Segoe UI");
            WindowStartupLocation = WindowStartupLocation.Manual;
            MinWidth = 420;
            MinHeight = 320;
            Content = View.Body;
            Document = Fresh();
            save.Tick += delegate { Flush(); };
            View.Changed += OnViewChanged;
            Rename();
        }

        private MiniDocument Fresh() { return new MiniDocument { Id = Program.Documents ? MiniStore.NewId() : "last" }; }

        private void OnViewChanged()
        {
            Rename();
            if (loading) return;
            dirty = true;
            save.Stop();
            save.Start();
        }

        private void Rename()
        {
            string title = View.Title ?? "";
            Title = "Lucy · " + Program.Name + (title.Length > 0 ? " · " + title : "");
        }

        // Another document in the same window: the one on screen is saved first.
        internal bool Show(MiniDocument document)
        {
            if (!Flush()) return false;
            loading = true;
            try { View.Load(document.Data); Document = document; }
            finally { loading = false; }
            Rename();
            return true;
        }

        // Called before an action that starts a new document, so that it does not replace the one on screen.
        internal bool Renew()
        {
            if (!Flush()) return false;
            if (Program.Documents) Document = Fresh();
            return true;
        }

        internal bool Flush()
        {
            save.Stop();
            if (!dirty) return true;
            var data = View.Save();
            if (data == null) { dirty = false; return true; }
            Document.Data = data;
            Document.Name = View.Title;
            bool ok = MiniStore.Save(Program.Id, Document);
            Document.Data = null; // The program holds it: no second copy in memory.
            if (ok) { dirty = false; warned = false; }
            else if (!warned) { warned = true; var failed = SaveFailed; if (failed != null) failed(); }
            return ok;
        }

        // lucy, in screen pixels, may be empty. The program takes the free side, inside the work area.
        internal void Beside(System.Drawing.Rectangle lucy)
        {
            new WindowInteropHelper(this).EnsureHandle();
            var area = lucy.IsEmpty ? System.Windows.Forms.Screen.PrimaryScreen.WorkingArea : System.Windows.Forms.Screen.FromRectangle(lucy).WorkingArea;
            var source = PresentationSource.FromVisual(this);
            var scale = source == null ? Matrix.Identity : source.CompositionTarget.TransformFromDevice;
            var room = Room(area, lucy);
            var from = scale.Transform(new Point(room.Left, room.Top));
            var to = scale.Transform(new Point(room.Right, room.Bottom));
            Width = Math.Max(MinWidth, Math.Min(1180, to.X - from.X));
            Height = Math.Max(MinHeight, Math.Min(860, to.Y - from.Y));
            // Against Lucy, not against the far edge.
            Left = lucy.Left - area.Left >= area.Right - lucy.Right ? Math.Max(from.X, to.X - Width) : from.X;
            Top = Math.Max(from.Y, to.Y - Height);
        }

        internal static System.Drawing.Rectangle Room(System.Drawing.Rectangle area, System.Drawing.Rectangle lucy)
        {
            const int Gap = 12;
            var all = System.Drawing.Rectangle.Inflate(area, -Gap, -Gap);
            if (lucy.IsEmpty) return all;
            int left = lucy.Left - Gap - all.Left, right = all.Right - lucy.Right - Gap;
            int best = Math.Max(left, right);
            if (best < 640) return all; // A small screen: over Lucy's column rather than unusable. She stays on top.
            return left >= right ? new System.Drawing.Rectangle(all.Left, all.Top, left, all.Height) : new System.Drawing.Rectangle(lucy.Right + Gap, all.Top, right, all.Height);
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            Flush();
            base.OnClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            save.Stop();
            View.Changed -= OnViewChanged;
            Content = null;
            View.Dispose();
            base.OnClosed(e);
        }
    }
}
