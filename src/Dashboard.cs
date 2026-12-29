using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Windows.Forms;

namespace AnbyPet
{
    internal sealed class PanelData
    {
        internal AiTaskRow[] TaskRows = AiTaskMonitor.InitialRows;
        internal RunningProviders Providers = new RunningProviders();
        internal QuotaSnapshot Codex, Antigravity;
        internal string CodexStatus;
        internal string AntigravityStatus;
        internal string StorageError;
    }

    internal sealed class Dashboard : Form
    {
        private const int CaptionHeight = 43;
        private const int FooterHeight = 54;
        private const int PanelWidth = 408;
        private const int MaximumBoardHeight = 470;
        private const int ScrollBarWidth = 16;
        private const int ScrollLineHeight = 24;
        private readonly Panel viewport;
        private readonly Board board;
        private readonly TableLayoutPanel footer;
        private readonly DashboardScrollBar scrollBar;
        private readonly Button close;
        private readonly PanelMenu applicationMenu, petActionMenu, announcementMenu;
        private readonly Func<Rectangle> petBounds;
        private Font closeFont, commandFont;
        private double layoutScale;
        private Rectangle? returnBounds;
        private bool dragging, watchingMouse;
        private int wheelRemainder;

        internal Dashboard(Icon icon, PanelMenu applicationMenu, PanelMenu petActionMenu,
            PanelMenu announcementMenu, Func<Rectangle> petBounds)
        {
            this.applicationMenu = applicationMenu;
            this.petActionMenu = petActionMenu;
            this.announcementMenu = announcementMenu;
            this.petBounds = petBounds;
            Text = "安比桌宠";
            Icon = icon;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            MaximizeBox = false;
            MinimizeBox = false;
            TopMost = true;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Board.Canvas;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
            ClientSize = new Size(PanelWidth, MaximumBoardHeight + CaptionHeight + FooterHeight + 2);
            viewport = new Panel { Dock = DockStyle.Fill, BackColor = Board.Canvas };
            board = new Board();
            scrollBar = new DashboardScrollBar();
            viewport.Controls.Add(board);
            viewport.Controls.Add(scrollBar);
            scrollBar.BringToFront();
            Controls.Add(viewport);
            footer = new TableLayoutPanel
            {
                Dock = DockStyle.Bottom,
                BackColor = Board.Canvas,
                ColumnCount = 3,
                RowCount = 1
            };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 31));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 31));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
            footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            footer.Controls.Add(MenuButton("desktopActions", "桌宠动作", petActionMenu), 0, 0);
            footer.Controls.Add(MenuButton("appManagement", "应用管理", applicationMenu), 1, 0);
            footer.Controls.Add(MenuButton("quotaAnnouncements", "额度重置公告", announcementMenu), 2, 0);
            footer.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (var pen = new Pen(Board.Divider)) e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
            };
            Controls.Add(footer);
            close = new Button
            {
                Text = "×",
                AccessibleName = "关闭安比面板",
                FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false,
                ForeColor = Board.Muted,
                BackColor = Board.Canvas,
                Cursor = Cursors.Hand,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                TabIndex = 1
            };
            close.FlatAppearance.BorderSize = 0;
            close.FlatAppearance.MouseOverBackColor = Board.Divider;
            close.FlatAppearance.MouseDownBackColor = Board.Surface;
            close.Click += delegate { Hide(); };
            Controls.Add(close);
            SetLayoutScale(1);
            viewport.Resize += delegate { FitBoard(); };
            scrollBar.ValueChanged += delegate { board.Top = -scrollBar.Value; };
        }

        private Button MenuButton(string name, string label, PanelMenu menu)
        {
            var button = new ActionButton(menu)
            {
                Name = name,
                Text = label + "  ▾",
                AccessibleName = label,
                FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false,
                ForeColor = Board.Ink,
                BackColor = Board.Canvas,
                Cursor = Cursors.Hand,
                Dock = DockStyle.Fill
            };
            button.Click += delegate { menu.ShowFrom(button); };
            return button;
        }

        private bool passiveOpening;
        protected override bool ShowWithoutActivation { get { return passiveOpening || base.ShowWithoutActivation; } }

        internal void Open(PanelData data, PetDisplays.Display display, bool activate = true)
        {
            UpdateReadings(data);
            using (PetDisplays.PhysicalCoordinates.Enter())
            {
                bool fromPet = display.Handle != IntPtr.Zero;
                if (!fromPet && !Visible)
                    display = returnBounds.HasValue ? PetDisplays.ForBounds(PetDisplays.WindowBounds(Handle)) : PetDisplays.AtCursor();
                if (display.Handle != IntPtr.Zero)
                {
                    var bounds = PetDisplays.WindowBounds(Handle);
                    var occupied = petBounds();
                    Point? restore = !fromPet && returnBounds.HasValue ? (Point?)bounds.Location : null;
                    bool reposition = !Visible || !display.WorkArea.Contains(bounds) ||
                        (!occupied.IsEmpty && bounds.IntersectsWith(occupied));
                    if (reposition && MoveToDisplay(display, bounds, restore, alignRight: true, occupied: occupied))
                    {
                        if (fromPet) returnBounds = null;
                    }
                }
                if (!Visible)
                {
                    passiveOpening = !activate;
                    try { Show(); }
                    finally { passiveOpening = false; }
                }
            }
            FitBoard();
            FitContentHeight();
            if (activate) Activate();
        }

        internal void UpdateReadings(PanelData data)
        {
            int previousHeight = board.Height;
            board.UpdateReadings(data);
            FitBoard();
            if (Visible && board.Height != previousHeight) FitContentHeight();
        }

        private void FitContentHeight()
        {
            using (PetDisplays.PhysicalCoordinates.Enter())
            {
                var bounds = PetDisplays.WindowBounds(Handle);
                var area = PetDisplays.ForBounds(bounds).WorkArea;
                if (area.IsEmpty) return;
                int height = PanelHeight(area);
                int top = Math.Max(area.Top, Math.Min(bounds.Bottom, area.Bottom) - height);
                if (bounds.Height != height || bounds.Top != top) SetBounds(bounds.Left, top, bounds.Width, height);
            }
            AvoidPet();
        }

        private int PanelHeight(Rectangle area)
        {
            int content = Math.Min(board.Height, board.Pixels(MaximumBoardHeight));
            return Math.Min(Padding.Vertical + footer.Height + content, Math.Max(1, area.Height - board.Pixels(24)));
        }

        private void SetLayoutScale(double scale)
        {
            if (layoutScale == scale) return;
            layoutScale = scale;
            board.SetScale(scale);
            Padding = new Padding(1, board.Pixels(CaptionHeight) + 1, 1, 1);
            footer.Height = board.Pixels(FooterHeight);
            footer.Padding = new Padding(board.Pixels(12), board.Pixels(7), board.Pixels(12), board.Pixels(8));
            var oldCloseFont = closeFont;
            var oldCommandFont = commandFont;
            closeFont = new Font("Segoe UI", board.Pixels(17), FontStyle.Regular, GraphicsUnit.Pixel);
            commandFont = PetTheme.Font(board.Pixels(12), FontStyle.Regular);
            close.Font = closeFont;
            footer.Font = commandFont;
            foreach (Control button in footer.Controls)
                button.Margin = new Padding(board.Pixels(3), board.Pixels(2), board.Pixels(3), board.Pixels(2));
            close.SetBounds(ClientSize.Width - board.Pixels(41), board.Pixels(6), board.Pixels(33), board.Pixels(30));
            if (oldCloseFont != null) oldCloseFont.Dispose();
            if (oldCommandFont != null) oldCommandFont.Dispose();
            UpdateWindowShape();
        }

        internal void PlaceForFullscreen(PetDisplays.Display secondary)
        {
            if (!Visible || dragging) return;
            var bounds = PetDisplays.WindowBounds(Handle);
            if (bounds.IsEmpty) return;
            if (secondary.Handle != IntPtr.Zero)
            {
                if (secondary.WorkArea.Contains(bounds)) return;
                if (MoveToDisplay(secondary, bounds, null, occupied: petBounds()) && !returnBounds.HasValue) returnBounds = bounds;
            }
            else if (returnBounds.HasValue)
            {
                var previous = returnBounds.Value;
                var display = PetDisplays.ForBounds(previous);
                if (display.Handle != IntPtr.Zero && MoveToDisplay(display, bounds, previous.Location, occupied: petBounds()))
                    returnBounds = null;
            }
        }

        internal void AvoidPet()
        {
            if (!Visible || dragging) return;
            using (PetDisplays.PhysicalCoordinates.Enter())
            {
                var occupied = petBounds();
                if (occupied.IsEmpty) return;
                var bounds = PetDisplays.WindowBounds(Handle);
                if (!bounds.IntersectsWith(occupied)) return;
                var display = PetDisplays.ForBounds(bounds);
                if (display.Handle != IntPtr.Zero)
                    MoveToDisplay(display, bounds, bounds.Location, occupied: occupied);
            }
        }

        private bool MoveToDisplay(PetDisplays.Display display, Rectangle current, Point? restore,
            bool alignRight = false, Rectangle occupied = default(Rectangle))
        {
            var work = display.WorkArea;
            if (work.IsEmpty) return false;
            SetLayoutScale(display.Scale());
            var size = new Size(Math.Min(work.Width, board.Pixels(PanelWidth)), PanelHeight(work));
            var point = Placement(work, size, board.Pixels(16), restore, alignRight, occupied);
            var target = new Rectangle(point, size);
            if (target != current) SetBounds(point.X, point.Y, size.Width, size.Height);
            return PetDisplays.WindowBounds(Handle) == target;
        }

        private static Point Placement(Rectangle work, Size size, int inset, Point? restore, bool alignRight,
            Rectangle occupied)
        {
            var point = restore ?? new Point(alignRight ? work.Right - size.Width - inset : work.Left + inset,
                work.Bottom - size.Height - inset);
            var preferred = PetDisplays.Fit(work, point, size);
            var pet = Rectangle.Intersect(work, occupied);
            bool openBesidePet = alignRight && !restore.HasValue;
            if (pet.Width <= 0 || pet.Height <= 0 || (!openBesidePet && !preferred.IntersectsWith(pet)))
                return preferred.Location;

            Point beside;
            return FindBeside(work, pet, size, inset, out beside) || FindBeside(work, pet, size, 0, out beside)
                ? beside : preferred.Location;
        }

        private static bool FindBeside(Rectangle work, Rectangle pet, Size size, int gap, out Point position)
        {
            pet.Inflate(gap, gap);
            var candidates = new[]
            {
                new Point(pet.Left - size.Width, pet.Bottom - gap - size.Height),
                new Point(pet.Right, pet.Bottom - gap - size.Height),
                new Point(pet.Right - gap - size.Width, pet.Top - size.Height),
                new Point(pet.Right - gap - size.Width, pet.Bottom)
            };
            foreach (var candidate in candidates)
            {
                var bounds = PetDisplays.Fit(work, candidate, size);
                if (!work.Contains(bounds) || bounds.IntersectsWith(pet)) continue;
                position = bounds.Location;
                return true;
            }
            position = Point.Empty;
            return false;
        }

        private void FitBoard()
        {
            int height = viewport.ClientSize.Height;
            int width = viewport.ClientSize.Width;
            bool overflow = board.Height > height;
            int railWidth = overflow ? Math.Min(board.Pixels(ScrollBarWidth), width) : 0;
            board.Width = Math.Max(1, width - railWidth);
            scrollBar.SetBounds(width - railWidth, 0, railWidth, height);
            scrollBar.SetRange(board.Height, height);
            scrollBar.Visible = overflow;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var bounds = new Rectangle(0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Board.Divider))
            using (var outline = PetTheme.RoundedRectangle(bounds, board.Pixels(13)))
            {
                e.Graphics.DrawPath(pen, outline);
                e.Graphics.DrawLine(pen, 1, Padding.Top - 1, ClientSize.Width - 2, Padding.Top - 1);
            }
            int titleInset = board.Pixels(16);
            int iconSize = board.Pixels(22);
            Rectangle iconBounds = new Rectangle(titleInset, (Padding.Top - iconSize) / 2, iconSize, iconSize);
            e.Graphics.DrawIcon(Icon, iconBounds);
            int labelLeft = iconBounds.Right + board.Pixels(9);
            Board.Draw(e.Graphics, Text, board.LabelFont, Board.Ink,
                new Rectangle(labelLeft, 1, Math.Max(0, close.Left - labelLeft - board.Pixels(4)), Padding.Top - 1));
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            UpdateWindowShape();
        }

        private void UpdateWindowShape()
        {
            if (board == null || ClientSize.Width <= 1 || ClientSize.Height <= 1) return;
            using (var outline = PetTheme.RoundedRectangle(ClientRectangle, board.Pixels(13)))
            {
                var old = Region;
                Region = new Region(outline);
                if (old != null) old.Dispose();
            }
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == RawMouse.InputMessage)
            {
                bool pressed = watchingMouse && RawMouse.IsButtonPress(message.LParam);
                base.WndProc(ref message);
                if (pressed)
                {
                    using (PetDisplays.PhysicalCoordinates.Enter())
                        DismissAt(Cursor.Position);
                }
                return;
            }
            const int hitTest = 0x0084;
            const int client = 1;
            const int caption = 2;
            if (message.Msg == 0x0231) dragging = true;
            if (message.Msg == 0x0232)
            {
                dragging = false;
                using (PetDisplays.PhysicalCoordinates.Enter())
                {
                    var bounds = PetDisplays.WindowBounds(Handle);
                    var display = PetDisplays.ForBounds(bounds);
                    if (display.Handle != IntPtr.Zero)
                        MoveToDisplay(display, bounds, bounds.Location, occupied: petBounds());
                }
            }
            base.WndProc(ref message);
            if (message.Msg != hitTest || message.Result != (IntPtr)client || close == null) return;
            long position = message.LParam.ToInt64();
            var point = PointToClient(new Point(unchecked((short)position), unchecked((short)(position >> 16))));
            if (point.Y >= 0 && point.Y < Padding.Top && point.X >= 0 && point.X < close.Left)
                message.Result = (IntPtr)caption;
        }

        private void DismissAt(Point point)
        {
            if (!Visible || dragging || PetDisplays.WindowBounds(Handle).Contains(point) || petBounds().Contains(point) ||
                PetDisplays.RootOwnerAt(point) == Handle) return;
            if (MenuContains(applicationMenu, point) || MenuContains(announcementMenu, point) ||
                MenuContains(petActionMenu, point)) return;
            Hide();
        }

        private static bool MenuContains(ToolStripDropDown menu, Point point)
        {
            if (menu == null || !menu.Visible) return false;
            if (PetDisplays.WindowBounds(menu.Handle).Contains(point)) return true;
            foreach (ToolStripItem item in menu.Items)
            {
                var group = item as ToolStripDropDownItem;
                if (group != null && group.HasDropDownItems && MenuContains(group.DropDown, point)) return true;
            }
            return false;
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            if (Visible)
            {
                if (!watchingMouse) watchingMouse = RawMouse.Listen(Handle);
            }
            else
            {
                StopListening();
                if (applicationMenu != null && applicationMenu.Visible) applicationMenu.Close();
                if (announcementMenu != null && announcementMenu.Visible) announcementMenu.Close();
                if (petActionMenu != null && petActionMenu.Visible) petActionMenu.Close();
            }
            base.OnVisibleChanged(e);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            StopListening();
            base.OnHandleDestroyed(e);
        }

        private void StopListening()
        {
            if (!watchingMouse) return;
            RawMouse.Listen(IntPtr.Zero);
            watchingMouse = false;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            int lines = SystemInformation.MouseWheelScrollLines;
            if (scrollBar.Maximum > 0 && lines != 0)
            {
                const int deltaPerNotch = 120;
                int step = lines < 0 ? viewport.ClientSize.Height : lines * board.Pixels(ScrollLineHeight);
                int delta = e.Delta * step + wheelRemainder;
                wheelRemainder = delta % deltaPerNotch;
                scrollBar.ScrollTo(scrollBar.Value - delta / deltaPerNotch);
                var handled = e as HandledMouseEventArgs;
                if (handled != null) handled.Handled = true;
            }
            base.OnMouseWheel(e);
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                Hide();
                return true;
            }
            if (scrollBar.Maximum == 0) return base.ProcessCmdKey(ref message, keyData);
            int line = board.Pixels(ScrollLineHeight);
            int page = Math.Max(line, viewport.ClientSize.Height - line);
            switch (keyData)
            {
                case Keys.Up: scrollBar.ScrollTo(scrollBar.Value - line); break;
                case Keys.Down: scrollBar.ScrollTo(scrollBar.Value + line); break;
                case Keys.PageUp: scrollBar.ScrollTo(scrollBar.Value - page); break;
                case Keys.PageDown: scrollBar.ScrollTo(scrollBar.Value + page); break;
                case Keys.Home: scrollBar.ScrollTo(0); break;
                case Keys.End: scrollBar.ScrollTo(scrollBar.Maximum); break;
                default: return base.ProcessCmdKey(ref message, keyData);
            }
            return true;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // WinForms classifies a direct WM_CLOSE as TaskManagerClosing.
            if (e.CloseReason == CloseReason.UserClosing || e.CloseReason == CloseReason.TaskManagerClosing)
            {
                e.Cancel = true;
                Hide();
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                closeFont.Dispose();
                commandFont.Dispose();
            }
            base.Dispose(disposing);
        }

        private sealed class ActionButton : Button
        {
            private readonly PanelMenu menu;
            private bool hovering;

            internal ActionButton(PanelMenu menu)
            {
                this.menu = menu;
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                menu.Opened += MenuChanged;
                menu.Closed += MenuClosed;
            }

            private void MenuChanged(object sender, EventArgs e) { Invalidate(); }
            private void MenuClosed(object sender, ToolStripDropDownClosedEventArgs e) { Invalidate(); }

            protected override void OnMouseEnter(EventArgs e)
            {
                base.OnMouseEnter(e);
                hovering = true;
                Invalidate();
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                hovering = false;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                int radius = Math.Max(1, ClientSize.Height / 4);
                bool active = menu.Visible;
                Color fill = hovering || active ? PetTheme.Raised : Board.Surface;
                Color border = active || (Focused && ShowFocusCues) ? Board.Lime : Board.Divider;
                e.Graphics.Clear(Board.Canvas);
                PetTheme.DrawCard(e.Graphics, ClientRectangle, radius, fill, border);
                TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Enabled ? ForeColor : Board.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    menu.Opened -= MenuChanged;
                    menu.Closed -= MenuClosed;
                }
                base.Dispose(disposing);
            }
        }
    }

    internal sealed class DashboardScrollBar : Control
    {
        private const int TrackInset = 8;
        private const int MinimumThumbHeight = 24;
        private static readonly Color ThumbColor = Color.FromArgb(95, 114, 101);
        private int contentHeight;
        private int viewportHeight;
        private int dragOffset = -1;

        internal int Value { get; private set; }
        internal int Maximum { get { return Math.Max(0, contentHeight - viewportHeight); } }
        internal event EventHandler ValueChanged;

        internal DashboardScrollBar()
        {
            BackColor = Board.Canvas;
            TabStop = false;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        }

        internal void SetRange(int content, int viewport)
        {
            if (content == contentHeight && viewport == viewportHeight) return;
            contentHeight = content;
            viewportHeight = viewport;
            ScrollTo(Value);
            Invalidate();
        }

        internal void ScrollTo(int position)
        {
            int next = Math.Max(0, Math.Min(Maximum, position));
            if (next == Value) return;
            Value = next;
            if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
            Invalidate();
        }

        private int TrackHeight { get { return Math.Max(0, Height - 2 * TrackInset); } }

        private Rectangle ThumbBounds()
        {
            if (Maximum == 0 || TrackHeight == 0) return Rectangle.Empty;
            int length = Math.Max(MinimumThumbHeight, (int)Math.Round(TrackHeight * (double)viewportHeight / contentHeight));
            int height = Math.Min(TrackHeight, length);
            int top = TrackInset + (int)Math.Round((TrackHeight - height) * (double)Value / Maximum);
            return new Rectangle(0, top, Width, height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var thumb = ThumbBounds();
            if (thumb.IsEmpty || Width < 5) return;
            bool active = dragOffset >= 0 || ClientRectangle.Contains(PointToClient(Cursor.Position));
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            FillPill(e.Graphics, (Width - 5) / 2, TrackInset, 5, TrackHeight, Board.Surface);
            FillPill(e.Graphics, (Width - 5) / 2, thumb.Top, 5, thumb.Height, active ? Board.Muted : ThumbColor);
        }

        private static void FillPill(Graphics graphics, int x, int y, int width, int height, Color color)
        {
            int diameter = Math.Min(width, height);
            using (var brush = new SolidBrush(color))
            {
                graphics.FillEllipse(brush, x, y, width, diameter);
                graphics.FillRectangle(brush, x, y + diameter / 2, width, height - diameter + 1);
                graphics.FillEllipse(brush, x, y + height - diameter, width, diameter);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || Maximum == 0) return;
            var thumb = ThumbBounds();
            if (thumb.Contains(e.Location))
            {
                dragOffset = e.Y - thumb.Top;
                Capture = true;
                Invalidate();
            }
            else
            {
                ScrollTo(Value + (e.Y < thumb.Top ? -viewportHeight : viewportHeight));
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragOffset < 0) return;
            int travel = TrackHeight - ThumbBounds().Height;
            if (travel > 0)
                ScrollTo((int)Math.Round((e.Y - dragOffset - TrackInset) * (double)Maximum / travel));
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left && dragOffset >= 0) Capture = false;
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (Capture) return;
            dragOffset = -1;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            Invalidate();
        }
    }

    internal sealed class Board : Control
    {
        internal static readonly Color Canvas = PetTheme.Canvas;
        internal static readonly Color Surface = PetTheme.Surface;
        internal static readonly Color Ink = PetTheme.Ink;
        internal static readonly Color Muted = PetTheme.Muted;
        internal static readonly Color Lime = PetTheme.Lime;
        internal static readonly Color Amber = PetTheme.Amber;
        internal static readonly Color Divider = PetTheme.Divider;
        private const int Inset = 16;
        private const int SectionHeight = 39;
        private const int CardGap = 10;
        private const int ProviderHeaderHeight = 39;
        private const int NoteHeight = 27;
        private const int QuotaRowHeight = 40;
        private const int CardBottom = 8;
        private static readonly TextFormatFlags CellFlags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        private Font title, label, value, note;
        private double scale;
        private PanelData data = new PanelData();

        internal Font LabelFont { get { return label; } }

        internal Board()
        {
            BackColor = Canvas;
            AccessibleName = "AI 额度";
            AccessibleRole = AccessibleRole.Pane;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
            SetScale(1);
        }

        internal int Pixels(int size) { return (int)Math.Round(size * scale, MidpointRounding.AwayFromZero); }

        internal void SetScale(double next)
        {
            if (scale == next) return;
            scale = next;
            DisposeFonts();
            title = PetTheme.Font(Pixels(21), FontStyle.Bold);
            label = PetTheme.Font(Pixels(14), FontStyle.Bold);
            value = new Font("Segoe UI", Pixels(17), FontStyle.Bold, GraphicsUnit.Pixel);
            note = PetTheme.Font(Pixels(12), FontStyle.Regular);
            FitContent();
        }

        internal static string QuotaTime(DateTimeOffset time)
        {
            var local = time.LocalDateTime;
            return local.ToString(local.Date == DateTime.Today ? "HH:mm" : "MM/dd HH:mm");
        }

        internal void UpdateReadings(PanelData readings)
        {
            data = readings;
            FitContent();
            var now = DateTimeOffset.UtcNow;
            var description = new StringBuilder();
            DescribeProvider(description, "Codex", data.Providers.Codex, data.CodexStatus, data.Codex, now);
            DescribeProvider(description, "Antigravity", data.Providers.Antigravity, data.AntigravityStatus, data.Antigravity, now);
            if (data.StorageError != null) description.AppendLine(data.StorageError);
            string text = description.ToString();
            if (AccessibleDescription != text) AccessibleDescription = text;
        }

        private void FitContent()
        {
            Height = Pixels(8) + Pixels(SectionHeight) + Pixels(CardGap) + Pixels(12) +
                ProviderHeight(data.Providers.Codex, data.CodexStatus, data.Codex) +
                ProviderHeight(data.Providers.Antigravity, data.AntigravityStatus, data.Antigravity) +
                (data.StorageError != null ? Pixels(NoteHeight) : 0);
            Invalidate();
        }

        private int ProviderHeight(bool active, string pending, QuotaSnapshot snapshot)
        {
            int height = Pixels(ProviderHeaderHeight);
            if (!active || snapshot == null) return height;
            if (!string.IsNullOrWhiteSpace(pending)) height += Pixels(NoteHeight);
            return height + snapshot.Windows.Count * Pixels(QuotaRowHeight) +
                (snapshot.Windows.Count > 0 ? Pixels(CardBottom) : 0);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            int left = Pixels(Inset);
            int width = Math.Max(1, ClientSize.Width - 2 * left);
            int y = Pixels(8);
            Draw(g, "AI 额度", title, Ink, new Rectangle(left, y, width, Pixels(SectionHeight)));
            y += Pixels(SectionHeight);
            var now = DateTimeOffset.UtcNow;
            Provider(g, "Codex", data.Providers.Codex, data.CodexStatus, data.Codex, left, width, now, ref y);
            y += Pixels(CardGap);
            Provider(g, "Antigravity", data.Providers.Antigravity, data.AntigravityStatus, data.Antigravity, left, width, now, ref y);
            if (data.StorageError != null)
                Draw(g, data.StorageError, note, Amber, new Rectangle(left, y + Pixels(4), width, Pixels(NoteHeight)));
        }

        private void Provider(Graphics g, string name, bool active, string pending, QuotaSnapshot snapshot,
            int left, int width, DateTimeOffset now, ref int y)
        {
            int height = ProviderHeight(active, pending, snapshot);
            PetTheme.DrawCard(g, new Rectangle(left, y, width, height), Pixels(11), Surface, Divider);
            int inset = Pixels(13);
            int innerWidth = Math.Max(1, width - 2 * inset);
            int x = left + inset;
            int headingHeight = Pixels(ProviderHeaderHeight);
            int dot = Pixels(6);
            var stateColor = !active ? Muted : snapshot == null || !string.IsNullOrWhiteSpace(pending) ? Amber : Lime;
            PetTheme.FillRounded(g, new Rectangle(x, y + (headingHeight - dot) / 2, dot, dot), dot, stateColor);
            int nameInset = Pixels(13);
            int nameWidth = Math.Min(innerWidth / 2, Pixels(124));
            Draw(g, name, label, Ink, new Rectangle(x + nameInset, y, nameWidth - nameInset, headingHeight));
            Draw(g, ProviderStatus(active, pending, snapshot), note, active && snapshot == null ? Amber : Muted,
                new Rectangle(x + nameWidth, y, innerWidth - nameWidth, headingHeight), true);
            y += headingHeight;
            if (!active || snapshot == null) return;

            if (!string.IsNullOrWhiteSpace(pending))
            {
                int noteHeight = Pixels(NoteHeight - 4);
                PetTheme.FillRounded(g, new Rectangle(x, y, innerWidth, noteHeight), Pixels(5), PetTheme.Raised);
                Draw(g, "旧读数 · " + pending, note, Amber,
                    new Rectangle(x + Pixels(6), y, Math.Max(0, innerWidth - Pixels(12)), noteHeight));
                y += Pixels(NoteHeight);
            }

            foreach (var item in snapshot.Windows)
            {
                DrawQuota(g, item, x, y, innerWidth, now);
                y += Pixels(QuotaRowHeight);
            }
            if (snapshot.Windows.Count > 0) y += Pixels(CardBottom);
        }

        private void DrawQuota(Graphics g, QuotaWindow quota, int x, int y, int width, DateTimeOffset now)
        {
            using (var divider = new Pen(Divider)) g.DrawLine(divider, x, y, x + width - 1, y);
            string reset = ResetLabel(quota, now);
            bool expired = HasExpired(quota, now);
            string remaining = Remaining(quota, expired);
            int valueWidth = Math.Min(width / 2, TextRenderer.MeasureText(g, remaining, value).Width + Pixels(4));
            int lineHeight = Pixels(22);
            int top = y + Pixels(3);
            Draw(g, quota.Name, note, Ink, new Rectangle(x, top, width - valueWidth - Pixels(4), lineHeight));
            Draw(g, remaining, value, expired ? Muted : Lime, new Rectangle(x + width - valueWidth, top, valueWidth, lineHeight), true);
            int resetWidth = Math.Min(width / 2, Pixels(118));
            if (!string.IsNullOrEmpty(reset))
                Draw(g, reset, note, Muted, new Rectangle(x + width - resetWidth, y + Pixels(21), resetWidth, Pixels(17)), true);

            if (expired || !quota.RemainingPercent.HasValue) return;
            double percent = quota.RemainingPercent.Value;
            if (double.IsNaN(percent) || double.IsInfinity(percent)) return;
            int track = Math.Max(0, width - resetWidth - Pixels(10));
            int filled = (int)Math.Round(track * Math.Min(100, Math.Max(0, percent)) / 100);
            var meter = new Rectangle(x, y + Pixels(30), track, Pixels(4));
            PetTheme.FillRounded(g, meter, Pixels(2), Divider);
            meter.Width = filled;
            PetTheme.FillRounded(g, meter, Pixels(2), Lime);
        }

        private static string ProviderStatus(bool active, string pending, QuotaSnapshot snapshot)
        {
            if (!active) return "未运行";
            if (snapshot == null) return string.IsNullOrWhiteSpace(pending) ? "等待额度" : pending;
            return (string.IsNullOrWhiteSpace(snapshot.Source) ? "采集于" : snapshot.Source + " ·") +
                " " + QuotaTime(snapshot.Captured);
        }

        private static bool HasExpired(QuotaWindow quota, DateTimeOffset now)
        {
            return quota.Reset.HasValue && quota.Reset.Value.Year > 1970 && quota.Reset.Value <= now;
        }

        private static string ResetLabel(QuotaWindow quota, DateTimeOffset now)
        {
            return quota.Reset.HasValue && quota.Reset.Value > now ? QuotaTime(quota.Reset.Value) + " 重置" : "";
        }

        private static string Remaining(QuotaWindow quota, bool expired)
        {
            return expired ? "待更新" : PetQuotaDisplay.Amount(quota);
        }

        private static void DescribeProvider(StringBuilder description, string name, bool active, string pending,
            QuotaSnapshot snapshot, DateTimeOffset now)
        {
            description.Append(name).Append(" · ").AppendLine(ProviderStatus(active, pending, snapshot));
            if (!active || snapshot == null) return;
            if (!string.IsNullOrWhiteSpace(pending)) description.Append("旧读数 · ").AppendLine(pending);
            foreach (var quota in snapshot.Windows)
            {
                description.Append(quota.Name).Append(' ').Append(Remaining(quota, HasExpired(quota, now)));
                description.Append(' ').AppendLine(ResetLabel(quota, now));
            }
        }

        internal static void Draw(Graphics g, string text, Font font, Color color, Rectangle rectangle, bool right = false)
        {
            TextRenderer.DrawText(g, text, font, rectangle, color, right ? CellFlags | TextFormatFlags.Right : CellFlags);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) DisposeFonts();
            base.Dispose(disposing);
        }

        private void DisposeFonts()
        {
            if (title == null) return;
            title.Dispose();
            label.Dispose();
            value.Dispose();
            note.Dispose();
        }
    }
}
