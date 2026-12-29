using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace AnbyPet
{
    internal sealed class PanelData
    {
        internal double? Fps;
        internal MouseBatteryReading? MouseBattery;
        internal AiTaskRow[] TaskRows = AiTaskMonitor.InitialRows;
        internal RunningProviders Providers = new RunningProviders();
        internal QuotaSnapshot Codex, Antigravity;
        internal string CodexStatus;
        internal string AntigravityStatus;
        internal string StorageError;
    }

    internal sealed class Dashboard : Form
    {
        private const int CaptionHeight = 32;
        private const int MaximumBoardHeight = 510;
        private const int ScrollBarWidth = 16;
        private const int ScrollLineHeight = 24;
        private readonly Panel viewport;
        private readonly Board board;
        private readonly PanelClock clockView;
        private readonly DashboardScrollBar scrollBar;
        private readonly Button close;
        private readonly Button actions;
        private readonly ContextMenuStrip applicationMenu;
        private readonly PanelMenu petActionMenu, announcementMenu;
        private readonly Func<Rectangle> petBounds;
        private readonly Font closeFont = new Font("Segoe UI", 13);
        private Rectangle? returnBounds;
        private bool dragging, watchingMouse, showingClock;
        private int wheelRemainder;
        private bool passiveOpening;

        internal Dashboard(Icon icon, ContextMenuStrip applicationMenu, PanelMenu petActionMenu,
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
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Board.Canvas;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
            ClientSize = new Size(420, MaximumBoardHeight + CaptionHeight + 2);
            Padding = new Padding(1, CaptionHeight + 1, 1, 1);
            viewport = new Panel { Dock = DockStyle.Fill, BackColor = Board.Canvas };
            board = new Board(icon, announcementMenu, delegate { SetClockPage(true); });
            scrollBar = new DashboardScrollBar();
            viewport.Controls.Add(board);
            viewport.Controls.Add(scrollBar);
            scrollBar.BringToFront();
            Controls.Add(viewport);
            clockView = new PanelClock { Dock = DockStyle.Fill, Visible = false };
            clockView.BackRequested += delegate { SetClockPage(false); };
            Controls.Add(clockView);
            close = new Button
            {
                Text = "×",
                AccessibleName = "关闭监测面板",
                Font = closeFont,
                FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false,
                ForeColor = Board.Muted,
                BackColor = Board.Canvas,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Bounds = new Rectangle(ClientSize.Width - 38, 3, 34, 26)
            };
            close.FlatAppearance.BorderSize = 0;
            close.FlatAppearance.MouseOverBackColor = Board.Divider;
            close.FlatAppearance.MouseDownBackColor = Board.Surface;
            close.Click += delegate { Hide(); };
            Controls.Add(close);
            var applications = CaptionMenuButton("应用管理", close.Left, button => applicationMenu.Show(button,
                new Point(button.Width, button.Height), ToolStripDropDownDirection.BelowLeft));
            actions = CaptionMenuButton("桌宠动作", applications.Left, petActionMenu.ShowFrom);
            viewport.Resize += delegate { FitBoard(); };
            viewport.VisibleChanged += CheckMonitoring;
            Resize += CheckMonitoring;
            scrollBar.ValueChanged += delegate { board.Top = -scrollBar.Value; };
        }

        private Button CaptionMenuButton(string label, int right, Action<Button> onClick)
        {
            var button = new Button
            {
                Text = label,
                Font = board.LabelFont,
                FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false,
                ForeColor = Board.Muted,
                BackColor = Board.Canvas,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Bounds = new Rectangle(right - 78, 4, 74, 24)
            };
            button.FlatAppearance.BorderColor = Board.Divider;
            button.FlatAppearance.MouseOverBackColor = Board.Divider;
            button.FlatAppearance.MouseDownBackColor = Board.Surface;
            button.Click += delegate { onClick(button); };
            Controls.Add(button);
            return button;
        }

        protected override bool ShowWithoutActivation { get { return passiveOpening || base.ShowWithoutActivation; } }
        internal void Open(PanelData data, PetDisplays.Display display, bool activate = true)
        {
            SetClockPage(false);
            UpdateReadings(data);
            using (PetDisplays.PhysicalCoordinates.Enter())
            {
                bool fromPet = display.Handle != IntPtr.Zero;
                if (!fromPet && !Visible)
                    display = returnBounds.HasValue ? PetDisplays.ForBounds(PetDisplays.WindowBounds(Handle)) : PetDisplays.AtCursor();
                if (display.Handle != IntPtr.Zero)
                {
                    if (!Visible) Height = PanelHeight(display.WorkArea);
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
            if (activate) Activate();
        }

        internal void UpdateReadings(PanelData data)
        {
            int previousHeight = board.Height;
            board.UpdateReadings(data);
            if (Visible && !showingClock && board.Height != previousHeight) FitContentHeight();
            FitBoard();
        }

        internal bool MonitoringVisible { get { return viewport.Visible && WindowState != FormWindowState.Minimized; } }
        internal string FrameDisplay { get { return board.FrameDisplay; } }
        internal event Action MonitoringSuspended;

        private void CheckMonitoring(object sender, EventArgs e)
        {
            var suspended = MonitoringSuspended;
            if (!MonitoringVisible && suspended != null) suspended();
        }

        private void SetClockPage(bool show)
        {
            if (showingClock == show) return;
            showingClock = show;
            viewport.Visible = !show;
            clockView.Visible = show;
            clockView.SetActive(Visible && show);
            if (Visible) FitContentHeight();
            if (!show && Visible) board.FocusClock();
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
            int content = showingClock ? clockView.ContentHeight : Math.Min(board.Height, MaximumBoardHeight);
            return Math.Min(Padding.Vertical + content, Math.Max(180, area.Height - 24));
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
            var source = PetDisplays.ForBounds(current);
            var size = current.Size;
            double scale = display.Scale();
            if (source.Handle != IntPtr.Zero && source.Handle != display.Handle)
            {
                // Windows rescales this panel when it crosses displays. Measure its new bounds after the move.
                double ratio = scale / source.Scale();
                size = new Size((int)Math.Round(size.Width * ratio), (int)Math.Round(size.Height * ratio));
            }
            int inset = (int)Math.Round(16 * scale, MidpointRounding.AwayFromZero);
            var work = display.WorkArea;
            var point = Placement(work, size, inset, restore, alignRight, occupied);
            if (point != current.Location && !PetDisplays.MoveWindow(Handle, point)) return false;
            var placed = PetDisplays.WindowBounds(Handle);
            if (placed.IsEmpty) return false;
            var adjusted = Placement(work, placed.Size, inset, restore, alignRight, occupied);
            return adjusted == placed.Location || PetDisplays.MoveWindow(Handle, adjusted);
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
            int railWidth = overflow ? Math.Min(ScrollBarWidth, width) : 0;
            board.Width = Math.Max(1, width - railWidth);
            scrollBar.SetBounds(width - railWidth, 0, railWidth, height);
            scrollBar.SetRange(board.Height, height);
            scrollBar.Visible = overflow;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(Board.Divider))
            {
                e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
                e.Graphics.DrawLine(pen, 1, Padding.Top - 1, ClientSize.Width - 2, Padding.Top - 1);
            }
            Board.Draw(e.Graphics, Text, board.LabelFont, Board.Muted,
                new Rectangle(16, 1, Math.Max(0, actions.Left - 20), Padding.Top - 1));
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
                AvoidPet();
            }
            base.WndProc(ref message);
            if (message.Msg != hitTest || message.Result != (IntPtr)client || actions == null) return;
            long position = message.LParam.ToInt64();
            var point = PointToClient(new Point(unchecked((short)position), unchecked((short)(position >> 16))));
            if (point.Y >= 0 && point.Y < Padding.Top && point.X >= 0 && point.X < actions.Left)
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
            if (clockView != null) clockView.SetActive(Visible && showingClock);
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
            if (!showingClock && scrollBar.Maximum > 0 && lines != 0)
            {
                const int deltaPerNotch = 120;
                int step = lines < 0 ? viewport.ClientSize.Height : lines * ScrollLineHeight;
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
            if (showingClock)
            {
                if (keyData != Keys.Escape) return base.ProcessCmdKey(ref message, keyData);
                SetClockPage(false);
                return true;
            }
            if (scrollBar.Maximum == 0) return base.ProcessCmdKey(ref message, keyData);
            int page = Math.Max(ScrollLineHeight, viewport.ClientSize.Height - ScrollLineHeight);
            switch (keyData)
            {
                case Keys.Up: scrollBar.ScrollTo(scrollBar.Value - ScrollLineHeight); break;
                case Keys.Down: scrollBar.ScrollTo(scrollBar.Value + ScrollLineHeight); break;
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
            if (disposing) closeFont.Dispose();
            base.Dispose(disposing);
        }
    }

    internal sealed class PanelMenu : ContextMenuStrip
    {
        private Control anchor;

        internal PanelMenu(string label)
        {
            AccessibleName = label;
            ShowImageMargin = false;
            BackColor = Board.Canvas;
            ForeColor = Board.Ink;
            Renderer = new MenuRenderer();
        }

        internal void ShowFrom(Control button)
        {
            anchor = button;
            using (PetDisplays.PhysicalCoordinates.Enter())
                Show(button, new Point(button.Width, button.Height), ToolStripDropDownDirection.BelowLeft);
        }

        protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified)
        {
            if (anchor != null && anchor.IsHandleCreated)
            {
                using (PetDisplays.PhysicalCoordinates.Enter())
                {
                    var button = PetDisplays.WindowBounds(anchor.Handle);
                    var work = PetDisplays.ForBounds(button).WorkArea;
                    if (!work.IsEmpty)
                    {
                        var size = new Size(Math.Min(width, work.Width), Math.Min(height, work.Height));
                        const int gap = 3;
                        int top = button.Bottom + gap;
                        if (top + size.Height > work.Bottom) top = button.Top - gap - size.Height;
                        var bounds = PetDisplays.Fit(work, new Point(button.Right - size.Width, top), size);
                        base.SetBoundsCore(bounds.X, bounds.Y, bounds.Width, bounds.Height, specified);
                        return;
                    }
                }
            }
            base.SetBoundsCore(x, y, width, height, specified);
        }

        protected override void OnClosed(ToolStripDropDownClosedEventArgs e)
        {
            anchor = null;
            base.OnClosed(e);
        }

        private sealed class MenuRenderer : ToolStripProfessionalRenderer
        {
            internal MenuRenderer() : base(new MenuColors()) { RoundedEdges = false; }

            protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
            {
                using (var fill = new SolidBrush(Board.Canvas)) e.Graphics.FillRectangle(fill, e.AffectedBounds);
            }

            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
            {
                e.ArrowColor = Board.Muted;
                base.OnRenderArrow(e);
            }
        }

        private sealed class MenuColors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Board.Canvas; } }
            public override Color MenuBorder { get { return Board.Divider; } }
            public override Color MenuItemBorder { get { return Board.Divider; } }
            public override Color MenuItemSelected { get { return Board.Surface; } }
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
        internal static readonly Color Canvas = Color.FromArgb(21, 26, 24);
        internal static readonly Color Surface = Color.FromArgb(34, 41, 37);
        internal static readonly Color Ink = Color.FromArgb(244, 248, 242);
        internal static readonly Color Muted = Color.FromArgb(168, 185, 171);
        internal static readonly Color Lime = Color.FromArgb(211, 250, 111);
        internal static readonly Color Amber = Color.FromArgb(255, 204, 129);
        internal static readonly Color Divider = Color.FromArgb(54, 65, 57);
        private const int Inset = 16;
        private const int CardGap = 8;
        private const int QuotaHeadingTop = 149;
        private const TextFormatFlags CellFlags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        private readonly Font title = new Font("Microsoft YaHei UI", 16, FontStyle.Bold);
        private readonly Font heading = new Font("Microsoft YaHei UI", 10, FontStyle.Bold);
        private readonly Font number = new Font("Segoe UI", 18, FontStyle.Bold);
        private readonly Font small = new Font("Microsoft YaHei UI", 9);
        private readonly Icon idleAnby;
        private readonly Button announcements, monitorClock;
        private PanelData data = new PanelData();

        private string BatteryStatus
        {
            get
            {
                if (!data.MouseBattery.HasValue) return "读取中";
                var reading = data.MouseBattery.Value;
                if (reading.Percent.HasValue) return reading.Percent.Value.ToString(CultureInfo.CurrentCulture) + "%";
                return reading.Detected ? "暂无读数" : "未检测到";
            }
        }

        internal Font LabelFont { get { return small; } }

        internal Board(Icon icon, PanelMenu announcementMenu, Action showClock)
        {
            idleAnby = new Icon(icon, 48, 48);
            BackColor = Canvas;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
            monitorClock = new Button
            {
                Name = "monitorClock",
                AccessibleName = "打开时钟与计时器",
                TextAlign = ContentAlignment.MiddleRight,
                Cursor = Cursors.Hand,
                Font = title,
                FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false,
                ForeColor = Muted,
                BackColor = Canvas
            };
            monitorClock.FlatAppearance.BorderSize = 0;
            monitorClock.FlatAppearance.MouseOverBackColor = Surface;
            monitorClock.FlatAppearance.MouseDownBackColor = Divider;
            monitorClock.Click += delegate { showClock(); };
            UpdateClock();
            Controls.Add(monitorClock);
            announcements = new Button
            {
                Text = "额度重置公告",
                Font = small,
                FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false,
                ForeColor = Lime,
                BackColor = Surface,
                Size = new Size(104, 23)
            };
            announcements.FlatAppearance.BorderColor = Divider;
            announcements.FlatAppearance.MouseOverBackColor = Divider;
            announcements.FlatAppearance.MouseDownBackColor = Canvas;
            announcements.Click += delegate { announcementMenu.ShowFrom(announcements); };
            Controls.Add(announcements);
            PositionButtons();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (announcements != null) PositionButtons();
        }

        private void PositionButtons()
        {
            int clockWidth = Math.Max(0, (ClientSize.Width - 2 * Inset) * 2 / 5);
            monitorClock.SetBounds(ClientSize.Width - Inset - clockWidth, 10, clockWidth, 37);
            announcements.Location = new Point(Math.Max(Inset, ClientSize.Width - Inset - announcements.Width), QuotaHeadingTop);
        }

        private void UpdateClock()
        {
            string text = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " ›";
            if (monitorClock.Text != text) monitorClock.Text = text;
        }

        internal void FocusClock()
        {
            monitorClock.Focus();
        }

        internal static string Percentage(double? value)
        {
            return value.HasValue ? value.Value.ToString("0", CultureInfo.CurrentCulture) + "%" : "—";
        }

        internal string FrameDisplay { get; private set; }
        internal static string FrameRate(double? value)
        {
            if (!value.HasValue || !(value.Value > 0) || double.IsInfinity(value.Value)) return "—";
            if (value.Value < 1) return "<1 FPS";
            return Math.Floor(value.Value + 0.5).ToString("0", CultureInfo.CurrentCulture) + " FPS";
        }

        internal static string QuotaTime(DateTimeOffset time)
        {
            var local = time.LocalDateTime;
            return local.ToString(local.Date == DateTime.Today ? "HH:mm" : "MM/dd HH:mm");
        }

        internal void UpdateReadings(PanelData readings)
        {
            data = readings;
            UpdateClock();
            FrameDisplay = FrameRate(data.Fps);
            string description = "游戏帧率 " + (FrameDisplay == "—" ? "暂无读数" : FrameDisplay) + "\n鼠标电量 " + BatteryStatus;
            if (data.MouseBattery.GetValueOrDefault().Charging) description += " 充电中";
            if (AccessibleDescription != description) AccessibleDescription = description;
            int codexRows = data.Codex == null ? 0 : data.Codex.Windows.Count;
            int antigravityRows = data.Antigravity == null ? 0 : data.Antigravity.Windows.Count;
            if (data.Providers.Codex && data.Codex != null && !string.IsNullOrWhiteSpace(data.CodexStatus))
                codexRows++;
            if (data.Providers.Antigravity && data.Antigravity != null && !string.IsNullOrWhiteSpace(data.AntigravityStatus))
                antigravityRows++;
            Height = 240 + 24 * (codexRows + antigravityRows) +
                (data.StorageError == null ? 0 : 33);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            int left = Inset, width = ClientSize.Width - 2 * left;
            var header = new Rectangle(left, 12, width, 33);
            Draw(g, "系统监测", title, Ink, header);

            int fpsWidth = (width - CardGap) / 2;
            var fpsCard = new Rectangle(left, 55, fpsWidth, 76);
            var fps = MetricCard(g, fpsCard, "游戏帧率");
            if (FrameDisplay != null && FrameDisplay != "—") Draw(g, FrameDisplay, number, Ink, fps);
            else g.DrawIcon(idleAnby, new Rectangle(fps.X, fps.Y + 3, 42, 42));

            var batteryCard = new Rectangle(fpsCard.Right + CardGap, fpsCard.Top,
                width - fpsWidth - CardGap, fpsCard.Height);
            var battery = MetricCard(g, batteryCard, "鼠标电量");
            var mouse = data.MouseBattery.GetValueOrDefault();
            Draw(g, BatteryStatus, mouse.Percent.HasValue ? number : heading,
                mouse.Percent.HasValue ? Lime : Muted, battery);
            if (mouse.Charging)
                Draw(g, "充电中", small, Muted, new Rectangle(battery.X, battery.Bottom, battery.Width, 14));

            int y = QuotaHeadingTop;
            Section(g, "AI 额度", left, width, ref y);
            Provider(g, "Codex", data.Providers.Codex, "会话快照", data.CodexStatus, data.Codex, left, width, ref y);
            Provider(g, "Antigravity", data.Providers.Antigravity, "CLI 同步", data.AntigravityStatus, data.Antigravity, left, width, ref y);
            if (data.StorageError != null)
                Draw(g, data.StorageError, small, Amber, new Rectangle(left, y + 9, width, 24));
        }

        private Rectangle MetricCard(Graphics g, Rectangle bounds, string label)
        {
            using (var fill = new SolidBrush(Surface)) g.FillRectangle(fill, bounds);
            Draw(g, label, small, Muted, new Rectangle(bounds.X + 9, bounds.Y + 8, bounds.Width - 18, 19));
            return new Rectangle(bounds.X + 9, bounds.Y + 24, bounds.Width - 18, 36);
        }

        private void Section(Graphics g, string label, int left, int width, ref int y)
        {
            Draw(g, label, heading, Ink, new Rectangle(left, y, width, 23));
            y += 26;
            using (var pen = new Pen(Divider)) g.DrawLine(pen, left, y, left + width - 1, y);
            y += 3;
        }

        private void Row(Graphics g, string label, string value, int left, int width, ref int y, Color? valueColor = null)
        {
            int rightWidth = Math.Min(width / 2 + 45, TextRenderer.MeasureText(g, value, small).Width + 4);
            Draw(g, label, small, Muted, new Rectangle(left, y, width - rightWidth - 5, 24));
            Draw(g, value, small, valueColor ?? Ink, new Rectangle(left + width - rightWidth, y, rightWidth, 24), true);
            y += 24;
        }

        private void Provider(Graphics g, string name, bool active, string source, string pendingStatus, QuotaSnapshot snapshot,
            int left, int width, ref int y)
        {
            string labelSource = snapshot != null && !string.IsNullOrWhiteSpace(snapshot.Source) ? snapshot.Source : source;
            string waiting = string.IsNullOrWhiteSpace(pendingStatus) ? "等待额度" : pendingStatus;
            string status = !active ? "未运行" : snapshot == null ? waiting :
                labelSource + " · " + QuotaTime(snapshot.Captured);
            Row(g, name, status, left, width, ref y, active && snapshot == null ? (Color?)Amber : Muted);
            if (!active || snapshot == null) return;
            if (!string.IsNullOrWhiteSpace(pendingStatus))
                Row(g, "旧读数 · 最近查询失败", pendingStatus, left + 10, width - 10, ref y, Amber);
            foreach (var item in snapshot.Windows)
            {
                var now = DateTimeOffset.UtcNow;
                bool hasReset = item.Reset.HasValue && item.Reset.Value.Year > 1970;
                bool expired = hasReset && item.Reset.Value <= now;
                string value = expired ? "待更新" :
                    item.RemainingPercent.HasValue ? "剩 " + Percentage(item.RemainingPercent) :
                    "剩 " + item.RemainingAmount.GetValueOrDefault().ToString("0.##");
                if (hasReset && !expired)
                {
                    var reset = item.Reset.Value.LocalDateTime;
                    value += " · " + reset.ToString(reset.Date == DateTime.Today ? "HH:mm" : "MM/dd HH:mm") + " 重置";
                }
                Row(g, item.Name, value, left + 10, width - 10, ref y, Lime);
            }
        }

        internal static void Draw(Graphics g, string text, Font font, Color color, Rectangle rectangle, bool right = false)
        {
            TextRenderer.DrawText(g, text, font, rectangle, color, right ? CellFlags | TextFormatFlags.Right : CellFlags);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                title.Dispose();
                heading.Dispose();
                number.Dispose();
                small.Dispose();
                idleAnby.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
