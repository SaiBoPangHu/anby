using System;
using System.Drawing;
using System.Windows.Forms;

namespace AnbyPet
{
    /// <summary>
    /// Non-activating reminder card. Completion notices hide after a few seconds; waiting notices stay
    /// until the agent resumes or the user clicks the card.
    /// </summary>
    internal sealed class AiTaskToast : Form
    {
        private const int PaddingSize = 12;
        private const int Radius = 12;
        private const int SymbolSize = 24;
        private const int RowGap = 8;
        private const int RowHeight = 26;
        private const int DetailHeight = 18;
        private const int CloseWidth = 23;
        private const string DetailSeparator = " · ";
        private readonly Timer hideTimer = new Timer { Interval = 6500 };
        private string[] notices = new string[0];
        private string[] waiting = new string[0];
        private PetDisplays.Display display;
        private Rectangle anchor, obstacle;
        private Size cardSize;
        private double scale;
        private Font titleFont, detailFont;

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
            SetScale(1);
            hideTimer.Tick += delegate
            {
                hideTimer.Stop();
                notices = new string[0];
                Redraw();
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
            Redraw();
        }

        internal void Reposition(PetDisplays.Display target, Rectangle anchorBounds, Rectangle obstacleBounds)
        {
            if (!Visible || !HasContent) return;
            bool displayChanged = display.Handle != target.Handle || display.WorkArea != target.WorkArea;
            if (!displayChanged && anchor == anchorBounds && obstacle == obstacleBounds) return;
            display = target;
            anchor = anchorBounds;
            obstacle = obstacleBounds;
            if (displayChanged) MeasureLayout();
            Place();
            if (displayChanged) Invalidate();
        }

        private void Redraw()
        {
            if (!HasContent || display.WorkArea.IsEmpty)
            {
                Hide();
                return;
            }
            AccessibleDescription = string.Join("\n", waiting) + (waiting.Length != 0 && notices.Length != 0 ? "\n" : "") +
                string.Join("\n", notices);
            MeasureLayout();
            Place();
            if (!Visible) Show();
            Invalidate();
        }

        private void MeasureLayout()
        {
            var work = display.WorkArea;
            if (work.IsEmpty) return;
            SetScale(display.Scale());
            int contentWidth = 0;
            int height = 2 * Pixels(PaddingSize);
            int gap = Pixels(RowGap);
            foreach (string reminder in waiting)
            {
                string title, detail;
                ReadReminder(reminder, out title, out detail);
                contentWidth = Math.Max(contentWidth, Math.Max(MeasureLine(title, titleFont), MeasureLine(detail, detailFont)));
                height += Pixels(RowHeight) + gap;
                if (!string.IsNullOrEmpty(detail)) height += Pixels(DetailHeight);
            }
            foreach (string notice in notices)
            {
                contentWidth = Math.Max(contentWidth, MeasureLine(notice, titleFont));
                height += Pixels(RowHeight) + gap;
            }
            int width = contentWidth + 2 * Pixels(PaddingSize) + Pixels(SymbolSize + RowGap + CloseWidth) + Pixels(4);
            cardSize = new Size(Math.Min(work.Width, Math.Min(Pixels(352), Math.Max(Pixels(236), width))),
                Math.Min(work.Height, height - gap));
        }

        private void Place()
        {
            var work = display.WorkArea;
            var size = cardSize;
            if (work.IsEmpty || size.IsEmpty) return;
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

        private void SetScale(double nextScale)
        {
            if (scale == nextScale) return;
            scale = nextScale;
            if (titleFont != null) titleFont.Dispose();
            if (detailFont != null) detailFont.Dispose();
            titleFont = PetTheme.Font(Pixels(14), FontStyle.Bold);
            detailFont = PetTheme.Font(Pixels(12), FontStyle.Regular);
            UpdateOutline();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            UpdateOutline();
        }

        private void UpdateOutline()
        {
            if (scale <= 0 || ClientSize.Width < 2 || ClientSize.Height < 2) return;
            using (var outline = PetTheme.RoundedRectangle(ClientRectangle, Pixels(Radius)))
            {
                var old = Region;
                Region = new Region(outline);
                if (old != null) old.Dispose();
            }
        }

        private static void ReadReminder(string text, out string title, out string detail)
        {
            int separator = text.IndexOf(DetailSeparator, StringComparison.Ordinal);
            title = separator < 0 ? text : text.Substring(0, separator);
            detail = separator < 0 ? "" : text.Substring(separator + DetailSeparator.Length);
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
            if (titleFont == null || detailFont == null) return;
            int inset = Pixels(PaddingSize);
            int closeWidth = Pixels(CloseWidth);
            int textLeft = inset + Pixels(SymbolSize + RowGap);
            int closeLeft = ClientSize.Width - inset - closeWidth;
            int width = Math.Max(1, closeLeft - textLeft);
            PetTheme.DrawCard(paint, ClientRectangle, Pixels(Radius), Board.Canvas, Board.Divider);
            Board.Draw(paint, "×", titleFont, Board.Muted, new Rectangle(closeLeft, inset, closeWidth, Pixels(RowHeight)), true);

            int top = inset;
            foreach (string reminder in waiting)
            {
                string title, detail;
                ReadReminder(reminder, out title, out detail);
                DrawNotice(paint, title, detail, true, textLeft, top, width);
                top += Pixels(RowHeight) + Pixels(RowGap);
                if (!string.IsNullOrEmpty(detail)) top += Pixels(DetailHeight);
            }
            foreach (string notice in notices)
            {
                DrawNotice(paint, notice, "", false, textLeft, top, width);
                top += Pixels(RowHeight) + Pixels(RowGap);
            }
        }

        private void DrawNotice(Graphics paint, string title, string detail, bool needsAttention, int left, int top, int width)
        {
            int mark = Pixels(SymbolSize);
            var accent = needsAttention ? Board.Amber : Board.Lime;
            var symbol = new Rectangle(Pixels(PaddingSize), top + (Pixels(RowHeight) - mark) / 2, mark, mark);
            PetTheme.FillRounded(paint, symbol, mark / 2, Board.Surface);
            TextRenderer.DrawText(paint, needsAttention ? "!" : "✓", titleFont, symbol, accent,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            Board.Draw(paint, title, titleFont, needsAttention ? Board.Amber : Board.Ink,
                new Rectangle(left, top, width, Pixels(RowHeight)));
            if (!string.IsNullOrEmpty(detail))
                Board.Draw(paint, detail, detailFont, Board.Muted,
                    new Rectangle(left, top + Pixels(RowHeight), width, Pixels(DetailHeight)));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                hideTimer.Dispose();
                if (titleFont != null) titleFont.Dispose();
                if (detailFont != null) detailFont.Dispose();
            }
            base.Dispose(disposing);
        }

        private int Pixels(int value) { return Math.Max(1, (int)Math.Round(value * scale, MidpointRounding.AwayFromZero)); }
    }
}
