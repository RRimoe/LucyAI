using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace LucyAI
{
    // 1.9.2: the character and the chat in one place, and the menu on the character.
    internal static class PerchTests
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string name, string title);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern bool EndMenu();

        internal static void Run(Action<bool, string> check)
        {
            foreach (var area in new[] { new Rectangle(0, 0, 1920, 1040), new Rectangle(0, 0, 1366, 728), new Rectangle(-1280, 200, 1280, 680), new Rectangle(0, 0, 1024, 560) })
                foreach (double scale in new[] { 1, 1.5 })
                {
                    var figure = new Size((int)(134 * scale), (int)(178 * scale));
                    var most = Side.Largest(area, figure, scale);
                    var chat = new Size(Math.Min((int)(400 * scale), most.Width), Math.Min((int)(480 * scale), most.Height));
                    var loose = Side.Loose(area, scale);
                    bool inside = true, together = true;
                    for (int x = area.Left - 50; x < area.Right + 50; x += 37)
                        for (int y = area.Top - 50; y < area.Bottom + 50; y += 31)
                            foreach (bool start in new[] { true, false })
                            {
                                bool above = start, right = start;
                                var body = Side.Settle(area, new Rectangle(new Point(x, y), figure), chat, ref above, ref right, scale);
                                var box = Side.Chat(body, chat, above, right, scale);
                                inside &= area.Contains(body) && loose.Contains(box);
                                together &= Rectangle.Inflate(body, 1, 1).IntersectsWith(box) && Side.Body(box, figure, above, right, scale) == body;
                            }
                    check(inside, "chat and character stay on the screen (" + area + " x" + scale + ")");
                    check(together, "chat and character stay attached (" + area + " x" + scale + ")");
                }
            var screen = new Rectangle(0, 0, 1920, 1040);
            var size = new Size(134, 178);
            var talk = new Size(400, 480);
            bool up = true, side = true;
            var corner = new Rectangle(1774, 850, 134, 178);
            check(Side.Settle(screen, corner, talk, ref up, ref side, 1) == corner && up && side, "chat opens above the character in its corner");
            var high = new Rectangle(1774, 12, 134, 178);
            check(Side.Settle(screen, high, talk, ref up, ref side, 1) == high && !up && side, "chat opens below the character at the top");
            up = side = true;
            var left = new Rectangle(10, 850, 134, 178);
            check(Side.Settle(screen, left, talk, ref up, ref side, 1) == left && up && !side, "chat opens towards the free side");
            check(Side.Parse("-12,40") == new Point(-12, 40) && Side.Parse("") == null && Side.Parse("1") == null && Side.Parse("1,b") == null &&
                  Side.Parse("999999999,1") == null && Side.Text(new Point(-12, 40)) == "-12,40" && Side.Text(null) == "", "saved place");
        }

        internal static void Pump(int milliseconds)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
            timer.Tick += delegate { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }

        // Windows only: the two real windows move together.
        internal static void Smoke(Action<bool, string> check)
        {
            var lucy = new Overlay();
            var chat = new ChatBox();
            var perch = new Perch(lucy, chat, false, "");
            int saved = 0;
            perch.Moved += delegate { saved++; };
            lucy.Update("Prova", false);
            perch.Follow(IntPtr.Zero);
            var area = Forms.Screen.PrimaryScreen.WorkingArea;
            var loose = Side.Loose(area, 1);
            Func<Rectangle> body = delegate { return Capture.WindowRect(lucy.Handle); };
            Func<Rectangle> box = delegate { return Capture.WindowRect(new System.Windows.Interop.WindowInteropHelper(chat).Handle); };
            Action<string> joined = delegate(string when) {
                Pump(80);
                Console.WriteLine("{0}: Lucy {1}, chat {2}, screen {3}", when, body(), box(), area);
                check(body() == perch.Body && area.Contains(body()) && loose.Contains(box()) && body().IntersectsWith(box()), "one place on the screen: " + when);
            };
            chat.ShowQuietly();
            joined("first opening");
            check(Math.Abs(box().Right - body().Right) < 20 && box().Top < body().Top, "chat above the character");
            perch.DragTo(new Point(area.Left - 30, area.Top - 30), new Point(area.Left + 5, area.Top + 5));
            check(body().IntersectsWith(box()), "the chat follows the character while it is dragged");
            perch.Drop();
            joined("dragged to the top left");
            check(box().Bottom > body().Bottom && saved == 1 && perch.Home.Length > 0, "chat below the character, place saved");
            string home = perch.Home;
            chat.Hide();
            chat.ShowQuietly();
            joined("reopened");
            check(perch.Home == home, "reopening keeps the place");
            perch.Reset(true);
            joined("top right");
            perch.Reset(false);
            joined("bottom right");
            check(perch.Home == "", "the corner forgets the dragged place");
            chat.Quitting = true;
            chat.Close();
            lucy.Close();
        }

        // Windows only: the menu of the tray icon opens at the pointer, and closes.
        internal static void Menu(Program desktop, Action<bool, string> check)
        {
            bool opened = false;
            int ticks = 0;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            timer.Tick += delegate {
                IntPtr menu = FindWindow("#32768", null);
                if (menu != IntPtr.Zero && IsWindowVisible(menu)) opened = true;
                if (!opened && ++ticks < 50) return;
                timer.Stop();
                EndMenu();
            };
            timer.Start();
            desktop.ShowMenu();
            timer.Stop();
            check(opened, "the menu opens from the character");
        }

        // Tests.exe --shots <folder>: pictures of Lucy with the chat, for a person to look at.
        internal static void Shots(string folder)
        {
            System.IO.Directory.CreateDirectory(folder);
            Lang.English = false;
            var paper = new Forms.Form { BackColor = Color.FromArgb(226, 232, 240), FormBorderStyle = Forms.FormBorderStyle.None, WindowState = Forms.FormWindowState.Maximized };
            paper.Show();
            var lucy = new Overlay();
            var chat = new ChatBox();
            var perch = new Perch(lucy, chat, false, "");
            var area = Forms.Screen.PrimaryScreen.WorkingArea;
            lucy.Update("Chrome", false);
            perch.Follow(IntPtr.Zero);
            lucy.Message("LUCYAI  /  1.12.0", "Ciao, sono Lucy!", "Cliccami per scrivermi, clic destro per il menu.", "Prova «Cosa puoi fare?»", 60);
            Shot(folder, "1-chiusa");
            chat.SetMode("Agisci");
            chat.Add(true, "apri chrome e cerca modelli AI per uso locale");
            chat.Add(false, "Cerco «modelli ai per uso locale» nel browser.");
            chat.ShowQuietly();
            Shot(folder, "2-aperta");
            perch.DragTo(new Point(area.Left + 5, area.Top + 5), area.Location);
            perch.Drop();
            Shot(folder, "3-in-alto-a-sinistra");
            chat.Hide();
            chat.Quitting = true;
            chat.Close();
            lucy.Close();
            paper.WindowState = Forms.FormWindowState.Minimized;
            using (var notes = System.Diagnostics.Process.Start("notepad.exe"))
            {
                Pump(2500); // Lucy follows windows of other programs, not her own.
                try { Real(folder); }
                finally { if (!notes.HasExited) notes.Kill(); }
            }
            paper.Close();
        }

        // The whole app under a real pointer: right click, click, drag.
        private static void Real(string folder)
        {
            using (var desktop = new Program())
            {
                Pump(800);
                IntPtr window = Native.GetForegroundWindow();
                var body = Side.Parse(desktop.Spot).Value;
                var paw = new Point(body.X + 66, body.Y + 100);
                Console.WriteLine("active {0}, Lucy at {1}, on top at the pointer: {2}", Desktop.AppName(window), body,
                    Desktop.ProcessId(Input.RootAt(paw.X, paw.Y)) == Input.Self);
                Forms.Cursor.Position = paw;
                Pump(200);
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
                timer.Tick += delegate {
                    timer.Stop();
                    IntPtr menu = FindWindow("#32768", null);
                    Console.WriteLine("right click opens the menu: {0}", menu != IntPtr.Zero && IsWindowVisible(menu));
                    Grab(folder, "4-menu");
                    EndMenu();
                };
                timer.Start();
                Click(0x0008);
                Click(0x0010);
                Pump(1800);
                Console.WriteLine("the active window has the keyboard back: {0}", Native.GetForegroundWindow() == window);
                Click(0x0002);
                Click(0x0004);
                Shot(folder, "5-clic-apre-la-chat");
                Click(0x0002);
                for (int i = 1; i <= 10; i++) { Forms.Cursor.Position = new Point(paw.X - 40 * i, paw.Y - 12 * i); Pump(30); }
                Click(0x0004);
                var after = Side.Parse(desktop.Spot).Value;
                Console.WriteLine("dragged by {0},{1} (expected -400,-120)", after.X - body.X, after.Y - body.Y);
                Shot(folder, "6-trascinata");
            }
        }

        // The microphone icon under a real pointer, in its three states.
        internal static void Mic(string folder, Action<bool, string> check)
        {
            System.IO.Directory.CreateDirectory(folder);
            var lucy = new Overlay();
            int clicks = 0, others = 0;
            lucy.MicClicked += delegate { clicks++; };
            lucy.Clicked += delegate { others++; };
            var area = Forms.Screen.PrimaryScreen.WorkingArea;
            double scale;
            var size = lucy.Measure(area, out scale);
            var body = new Rectangle(new Point(area.Right - size.Width - 12, area.Bottom - size.Height - 12), size);
            lucy.Update("Chrome", false);
            lucy.Place(body, true);
            for (int state = 0; state < 3; state++)
            {
                lucy.Mic(state > 0, state > 1, "");
                Pump(400);
                using (var image = new Bitmap(size.Width, size.Height))
                {
                    using (var canvas = Graphics.FromImage(image)) canvas.CopyFromScreen(body.Location, Point.Empty, size);
                    image.Save(System.IO.Path.Combine(folder, "mic-" + state + ".png"));
                }
            }
            Forms.Cursor.Position = new Point(body.Right - (int)(17 * scale), body.Bottom - (int)(48 * scale));
            Pump(200);
            Click(0x0002); Click(0x0004);
            check(clicks == 1 && others == 0, "a click on the icon is only for the microphone");
            Forms.Cursor.Position = new Point(body.X + (int)(66 * scale), body.Y + (int)(80 * scale));
            Pump(200);
            Click(0x0002); Click(0x0004);
            check(clicks == 1 && others == 1, "a click on the character still opens the chat");
            lucy.Close();
        }

        [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int x, int y, int data, IntPtr extra);
        private static void Click(uint flag) { mouse_event(flag, 0, 0, 0, IntPtr.Zero); Pump(60); }

        private static void Shot(string folder, string name) { Pump(700); Grab(folder, name); }

        private static void Grab(string folder, string name)
        {
            var bounds = Forms.Screen.PrimaryScreen.Bounds;
            using (var image = new Bitmap(bounds.Width, bounds.Height))
            {
                using (var canvas = Graphics.FromImage(image)) canvas.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
                image.Save(System.IO.Path.Combine(folder, name + ".png"));
            }
        }
    }
}
