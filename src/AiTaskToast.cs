using System;
using System.Drawing;
using System.Windows.Forms;

namespace AnbyPet
{
    /// <summary>
    /// Non-activating reminder card. Completion notices fade after a few seconds; waiting notices stay
    /// until the agent resumes or the user clicks the card.
    /// </summary>
    internal sealed class AiTaskToast : Form
    {
        private const int LineHeight = 25;
        private readonly Timer hideTimer = new Timer { Interval = 6500 };
        private string[] notices = new string[0];
        private string[] waiting = new string[0];
        private PetDisplays.Display display;
        private Rectangle anchor, obstacle;
        private double scale = 1;

        internal event EventHandler Dismissed;

        internal AiTaskToast()
        {
            Text = "安比任务提醒";
            AccessibleName = Text;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.None;
            TopMost = true;
            DoubleBuffered = true;
            BackColor = Board.Canvas;
            Cursor = Cursors.Hand;
            hideTimer.Tick += delegate
            {
                hideTimer.Stop();
                notices = new string[0];
                Redraw(true);
            };
        }

        internal bool HasContent { get { return notices.Length + waiting.Length != 0; } }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var settings = base.CreateParams;
                settings.ExStyle |= 0x80 | 0x8000000;
                return settings;
            }
        }

        /// <summary>Shows new transient notices (may be empty) and replaces the waiting list.</summary>
        internal void Present(string[] messages, string[] waitingMessages, PetDisplays.Display target, Rectangle anchorBounds,
            Rectangle obstacleBounds)
        {
            display = target;
            anchor = anchorBounds;
            obstacle = obstacleBounds;
            waiting = waitingMessages ?? new string[0];
            if (messages != null && messages.Length != 0)
            {
                notices = messages;
                hideTimer.Stop();
                hideTimer.Start();
            }
            Redraw(true);
        }

        internal void Reposition(PetDisplays.Display target, Rectangle anchorBounds, Rectangle obstacleBounds)
        {
            if (!Visible || !HasContent) return;
            if (display.Handle == target.Handle && display.WorkArea == target.WorkArea &&
                anchor == anchorBounds && obstacle == obstacleBounds) return;
            display = target;
            anchor = anchorBounds;
            obstacle = obstacleBounds;
            Place();
            Invalidate();
        }

        private void Redraw(bool place)
        {
            if (!HasContent)
            {
                Hide();
                return;
            }
            AccessibleDescription = string.Join("\n", waiting) + (waiting.Length != 0 && notices.Length != 0 ? "\n" : "") +
                string.Join("\n", notices);
            if (place || !Visible) Place();
            if (!Visible) Show();
            Invalidate();
        }

        private void Place()
        {
            var work = display.WorkArea;
            if (work.IsEmpty) return;
            scale = display.Scale();
            int lines = notices.Length + waiting.Length;
            int closeSpace = waiting.Length != 0 ? Pixels(20) : 0;
            int desiredWidth = Pixels(244);
            using (var font = ToastFont())
            {
                foreach (string line in waiting)
                    desiredWidth = Math.Max(desiredWidth, MeasureLine(line, font) + Pixels(40) + closeSpace);
                foreach (string line in notices)
                    desiredWidth = Math.Max(desiredWidth, MeasureLine(line, font) + Pixels(40) + closeSpace);
            }
            int width = Math.Min(Math.Min(desiredWidth, Pixels(356)), work.Width);
            int height = Math.Min(Pixels(22 + lines * LineHeight), work.Height);
            var size = new Size(width, height);

            int gap = Pixels(10), inset = Pixels(16);
            int x = anchor.IsEmpty ? work.Right - size.Width - inset : anchor.Left + (anchor.Width - size.Width) / 2;
            int y = anchor.IsEmpty ? work.Bottom - size.Height - inset : anchor.Top - size.Height - gap;
            if (!anchor.IsEmpty && y < work.Top) y = anchor.Bottom + gap;
            var bounds = PetDisplays.Fit(work, new Point(x, y), size);
            if (!obstacle.IsEmpty && bounds.IntersectsWith(obstacle))
            {
                if (obstacle.Top - gap - size.Height >= work.Top)
                    bounds.Y = obstacle.Top - gap - size.Height;
                else if (Math.Max(anchor.Bottom, obstacle.Bottom) + gap + size.Height <= work.Bottom)
                    bounds.Y = Math.Max(anchor.Bottom, obstacle.Bottom) + gap;
                else if (obstacle.Left - gap - size.Width >= work.Left)
                    bounds.X = obstacle.Left - gap - size.Width;
                else if (obstacle.Right + gap + size.Width <= work.Right)
                    bounds.X = obstacle.Right + gap;
                bounds = PetDisplays.Fit(work, bounds.Location, size);
            }
            Bounds = bounds;
        }

        private static int MeasureLine(string line, Font font)
        {
            if (string.IsNullOrEmpty(line)) return 0;
            return TextRenderer.MeasureText(line, font, new Size(2000, 200),
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            hideTimer.Stop();
            notices = new string[0];
            waiting = new string[0];
            Hide();
            var handler = Dismissed;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var paint = e.Graphics;
            int left = Pixels(12);
            int closeSpace = waiting.Length != 0 ? Pixels(18) : 0;
            using (var border = new Pen(Board.Divider))
            using (var accent = new SolidBrush(waiting.Length != 0 ? Board.Amber : Board.Lime))
            using (var text = ToastFont())
            {
                paint.DrawRectangle(border, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
                paint.FillRectangle(accent, left, Pixels(13), Pixels(3), ClientSize.Height - Pixels(26));
                int top = Pixels(11), body = left + Pixels(13);
                int textWidth = Math.Max(1, ClientSize.Width - body - left - closeSpace);
                if (waiting.Length != 0)
                    Board.Draw(paint, "×", text, Board.Muted,
                        new Rectangle(ClientSize.Width - left - closeSpace, top, closeSpace, Pixels(LineHeight)), true);
                foreach (string notice in waiting)
                {
                    Board.Draw(paint, notice, text, Board.Amber, new Rectangle(body, top, textWidth, Pixels(LineHeight)));
                    top += Pixels(LineHeight);
                }
                foreach (string notice in notices)
                {
                    Board.Draw(paint, notice, text, Board.Ink, new Rectangle(body, top, textWidth, Pixels(LineHeight)));
                    top += Pixels(LineHeight);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) hideTimer.Dispose();
            base.Dispose(disposing);
        }

        private Font ToastFont() { return new Font("Segoe UI", (float)(15 * scale), FontStyle.Bold, GraphicsUnit.Pixel); }
        private int Pixels(int value) { return Math.Max(1, (int)Math.Round(value * scale)); }
    }
}
