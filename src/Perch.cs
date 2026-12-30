using System;
using System.Drawing;
using System.Globalization;
using Forms = System.Windows.Forms;

namespace LucyAI
{
    // 1.9.2: the character and the written chat share one place on the screen. The chat opens right
    // above the character (below it near the top edge) and dragging either one moves both.

    // Pure geometry in physical pixels; scale is 1 at 96 dpi. Tested on any OS.
    internal static class Side
    {
        // The character's window is empty above its star, the chat's window all around its card.
        private const int Under = 20, Over = 6, Edge = 4, Slack = 10;

        private static int Px(int value, double scale) { return (int)Math.Round(value * scale); }

        // The free space around a window that is transparent and may leave the screen.
        internal static Rectangle Loose(Rectangle area, double scale)
        {
            return Rectangle.Inflate(area, Px(Slack, scale), Px(Slack, scale));
        }

        internal static Rectangle Chat(Rectangle body, Size chat, bool above, bool right, double scale)
        {
            return new Rectangle(right ? body.Right + Px(Edge, scale) - chat.Width : body.Left - Px(Edge, scale),
                above ? body.Top + Px(Under, scale) - chat.Height : body.Bottom - Px(Over, scale), chat.Width, chat.Height);
        }

        internal static Rectangle Body(Rectangle chat, Size body, bool above, bool right, double scale)
        {
            return new Rectangle(right ? chat.Right - Px(Edge, scale) - body.Width : chat.Left + Px(Edge, scale),
                above ? chat.Bottom - Px(Under, scale) : chat.Top + Px(Over, scale) - body.Height, body.Width, body.Height);
        }

        internal static Rectangle Clamp(Rectangle box, Rectangle area)
        {
            box.X = Math.Max(area.Left, Math.Min(box.X, area.Right - box.Width));
            box.Y = Math.Max(area.Top, Math.Min(box.Y, area.Bottom - box.Height));
            return box;
        }

        // The largest chat that fits on this side of a character that does not move.
        internal static Size Room(Rectangle area, Rectangle body, bool above, bool right, double scale)
        {
            var loose = Loose(area, scale);
            return new Size(right ? body.Right + Px(Edge, scale) - loose.Left : loose.Right - body.Left + Px(Edge, scale),
                above ? body.Top + Px(Under, scale) - loose.Top : loose.Bottom - body.Bottom + Px(Over, scale));
        }

        // The largest chat that fits on the screen together with the character, wherever they are.
        internal static Size Largest(Rectangle area, Size body, double scale)
        {
            return new Size(area.Width, area.Height - body.Height + Px(Over, scale));
        }

        // Keeps the current side when the chat fits there, else the opposite one, else moves the
        // character just enough. The chat must not be larger than Largest.
        internal static Rectangle Settle(Rectangle area, Rectangle body, Size chat, ref bool above, ref bool right, double scale)
        {
            body = Clamp(body, area);
            var loose = Loose(area, scale);
            if (Room(area, body, above, right, scale).Height < chat.Height)
                above = Room(area, body, !above, right, scale).Height >= chat.Height ? !above : body.Top + body.Height / 2 >= area.Top + area.Height / 2;
            if (Room(area, body, above, right, scale).Width < chat.Width)
                right = Room(area, body, above, !right, scale).Width >= chat.Width ? !right : body.Left + body.Width / 2 >= area.Left + area.Width / 2;
            return Clamp(Body(Clamp(Chat(body, chat, above, right, scale), loose), body.Size, above, right, scale), area);
        }

        // "x,y" of the character's top left corner, as saved in the settings; null: never moved.
        internal static Point? Parse(string text)
        {
            var parts = (text ?? "").Split(',');
            int x, y;
            if (parts.Length != 2 || !Int32.TryParse(parts[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out x) ||
                !Int32.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out y) ||
                Math.Abs((long)x) > 100000 || Math.Abs((long)y) > 100000) return null;
            return new Point(x, y);
        }

        internal static string Text(Point? point)
        {
            return point == null ? "" : point.Value.X.ToString(CultureInfo.InvariantCulture) + "," + point.Value.Y.ToString(CultureInfo.InvariantCulture);
        }
    }

    internal sealed class Perch
    {
        private readonly Overlay lucy;
        private readonly ChatBox chat;
        private Rectangle body, area;
        private Point? home;              // Where the user dragged Lucy; null: the corner of the active window's screen.
        private bool top, above = true, right = true, moving, moved, placing;
        private Point grabbed, start;

        // The user chose another place: worth saving.
        internal event Action Moved;
        internal string Home { get { return Side.Text(home); } }
        internal Rectangle Body { get { return body; } }

        internal Perch(Overlay lucy, ChatBox chat, bool top, string home)
        {
            this.lucy = lucy;
            this.chat = chat;
            this.home = Side.Parse(home);
            Corner(top);
            area = Forms.Screen.PrimaryScreen.WorkingArea;
            lucy.Grabbed += delegate { grabbed = Forms.Cursor.Position; start = body.Location; moving = true; moved = false; };
            lucy.Dragged += delegate {
                var cursor = Forms.Cursor.Position;
                DragTo(new Point(start.X + cursor.X - grabbed.X, start.Y + cursor.Y - grabbed.Y), cursor);
            };
            lucy.Dropped += Drop;
            chat.Placing += Arrange;
            chat.Resizing += Resize;
            chat.Grabbed += delegate { moving = true; moved = false; };
            chat.Dropped += Drop;
            chat.LocationChanged += delegate {
                if (!moving || placing) return;
                moved = true;
                double scale;
                var size = lucy.Measure(area, out scale);
                body = Side.Body(chat.Bounds, size, above, right, scale);
                lucy.Place(body, right);
            };
        }

        private void Corner(bool atTop) { top = atTop; above = !atTop; right = true; }

        // "Posiziona in alto a destra": back to a corner, whatever place was chosen by hand.
        internal void Reset(bool atTop)
        {
            home = null;
            Corner(atTop);
            Arrange();
        }

        // Another window is active. With the chat open Lucy stays where the user is writing.
        internal void Follow(IntPtr window)
        {
            if (moving) return;
            if (!chat.IsVisible) area = Forms.Screen.FromHandle(window).WorkingArea;
            Arrange();
        }

        internal void DragTo(Point corner, Point pointer)
        {
            moving = moved = true;
            area = Forms.Screen.FromPoint(pointer).WorkingArea;
            double scale;
            var size = lucy.Measure(area, out scale);
            body = Side.Clamp(new Rectangle(corner, size), area);
            lucy.Place(body, right);
            if (chat.IsVisible) Put(Side.Chat(body, chat.Bounds.Size, above, right, scale));
        }

        internal void Drop()
        {
            if (!moving) return;
            moving = false;
            if (!moved) return;
            area = Forms.Screen.FromRectangle(body).WorkingArea;
            home = body.Location;
            Arrange();
            home = body.Location; // Inside the screen, with the chat beside it.
            var handler = Moved;
            if (handler != null) handler();
        }

        internal void Arrange()
        {
            if (moving) return;
            if (home != null) area = Forms.Screen.FromPoint(new Point(home.Value.X + 40, home.Value.Y + 60)).WorkingArea;
            double scale;
            var size = lucy.Measure(area, out scale);
            int pad = (int)(12 * scale);
            body = Side.Clamp(new Rectangle(home ?? new Point(area.Right - size.Width - pad, top ? area.Top + pad : area.Bottom - size.Height - pad), size), area);
            if (chat.IsVisible || chat.Opening)
            {
                if (home == null) Corner(top);
                var room = Side.Largest(area, size, scale);
                placing = true;
                try { room = chat.FitTo(area, room); }
                finally { placing = false; }
                body = Side.Settle(area, body, room, ref above, ref right, scale);
                chat.GripAt(above, right);
                Put(Side.Chat(body, room, above, right, scale));
            }
            lucy.Place(body, right);
        }

        // The chat grows away from the character, which stays still.
        private void Resize(double width, double height)
        {
            double scale;
            lucy.Measure(area, out scale);
            placing = true;
            Size size;
            try { size = chat.Resize(width, height, Side.Room(area, body, above, right, scale)); }
            finally { placing = false; }
            Put(Side.Chat(body, size, above, right, scale));
        }

        private void Put(Rectangle bounds)
        {
            placing = true;
            try { chat.MoveTo(bounds.Location); }
            finally { placing = false; }
        }
    }

    // A tray menu needs a window of its own to open anywhere else: this one is never seen.
    internal sealed class MenuHost : Forms.Form
    {
        internal MenuHost()
        {
            FormBorderStyle = Forms.FormBorderStyle.None;
            StartPosition = Forms.FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            Opacity = 0;
            Size = new Size(1, 1);
            Text = "LucyAI";
        }

        protected override Forms.CreateParams CreateParams
        {
            get { var made = base.CreateParams; made.ExStyle |= 0x80; return made; } // WS_EX_TOOLWINDOW
        }

        // Blocks, like every menu, until the user chooses or clicks elsewhere. The chosen command runs
        // afterwards, when the window the user was in has the keyboard back.
        internal void Open(Forms.ContextMenu menu, Point at)
        {
            if (Visible) return;
            IntPtr before = Native.GetForegroundWindow();
            Location = at;
            Show();
            Size = new Size(1, 1);
            Activate();
            try { menu.Show(this, Point.Empty); }
            finally
            {
                if (Native.GetForegroundWindow() == Handle && before != IntPtr.Zero) Input.Bring(before);
                Hide();
            }
        }
    }
}
