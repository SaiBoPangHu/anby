using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace AnbyPet
{
    internal sealed class PanelClock : UserControl
    {
        private readonly Panel content, timerCard;
        private readonly Button back, stopwatchMode, countdownMode, startPause, reset;
        private readonly Label wallClock, timerValue, timerStatus, hoursLabel, minutesLabel, secondsLabel;
        private readonly NumericUpDown hours, minutes, seconds;
        private readonly Font clockFont = new Font("Consolas", 42, FontStyle.Bold);
        private readonly Font valueFont = new Font("Consolas", 32, FontStyle.Bold);
        private readonly Font labelFont = new Font("Microsoft YaHei UI", 9);
        private readonly Timer refreshTimer = new Timer { Interval = 200 };
        private readonly Stopwatch time = Stopwatch.StartNew();
        private readonly TimerState stopwatch = new TimerState();
        private readonly TimerState countdown = new TimerState { Duration = 300000 };
        private bool showCountdown;

        internal event Action BackRequested;
        internal int ContentHeight { get { return Pixels(346); } }

        internal PanelClock()
        {
            BackColor = Board.Canvas;
            AutoScroll = true;
            content = new Panel { Dock = DockStyle.Top, Height = ContentHeight, BackColor = Board.Canvas };
            Controls.Add(content);
            back = MakeButton("clockBack", "‹ 返回监测", Board.Canvas, Board.Muted);
            back.Click += delegate
            {
                var handler = BackRequested;
                if (handler != null) handler();
            };
            wallClock = MakeLabel("wallClock", "", clockFont, Board.Ink);
            wallClock.AccessibleName = "当前时间";
            timerCard = new Panel { BackColor = Board.Surface };
            content.Controls.AddRange(new Control[] { back, wallClock, timerCard });

            stopwatchMode = MakeButton("stopwatchMode", "秒表", Board.Surface, Board.Ink);
            countdownMode = MakeButton("countdownMode", "倒计时", Board.Surface, Board.Ink);
            stopwatchMode.Click += delegate { SelectMode(false); };
            countdownMode.Click += delegate { SelectMode(true); };
            timerValue = MakeLabel("timerValue", "", valueFont, Board.Lime);
            timerStatus = MakeLabel("timerStatus", "", labelFont, Board.Muted);
            hours = MakeDuration("durationHours", "小时", 99, 0);
            minutes = MakeDuration("durationMinutes", "分钟", 59, 5);
            seconds = MakeDuration("durationSeconds", "秒", 59, 0);
            hoursLabel = MakeLabel("", "时", labelFont, Board.Muted);
            minutesLabel = MakeLabel("", "分", labelFont, Board.Muted);
            secondsLabel = MakeLabel("", "秒", labelFont, Board.Muted);
            startPause = MakeButton("timerStartPause", "开始", Board.Lime, Board.Canvas);
            startPause.FlatAppearance.MouseOverBackColor = Color.FromArgb(228, 255, 150);
            startPause.FlatAppearance.MouseDownBackColor = Color.FromArgb(184, 227, 85);
            reset = MakeButton("timerReset", "重置", Board.Surface, Board.Ink);
            startPause.Click += delegate { StartOrPause(); };
            reset.Click += delegate { ResetTimer(); };
            timerCard.Controls.AddRange(new Control[] { stopwatchMode, countdownMode, timerValue, timerStatus,
                hours, minutes, seconds, hoursLabel, minutesLabel, secondsLabel, startPause, reset });
            refreshTimer.Tick += delegate { UpdateDisplay(); };
            content.Resize += delegate { PositionControls(); };
            SelectMode(false);
        }

        private Button MakeButton(string name, string text, Color background, Color foreground)
        {
            var button = new Button
            {
                Name = name, Text = text, Font = labelFont, UseVisualStyleBackColor = false,
                BackColor = background, ForeColor = foreground, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand
            };
            button.FlatAppearance.BorderColor = Board.Divider;
            button.FlatAppearance.MouseOverBackColor = Board.Divider;
            button.FlatAppearance.MouseDownBackColor = Board.Canvas;
            return button;
        }

        private static Label MakeLabel(string name, string text, Font font, Color color)
        {
            return new Label { Name = name, Text = text, Font = font, ForeColor = color, TextAlign = ContentAlignment.MiddleCenter };
        }

        private NumericUpDown MakeDuration(string name, string label, int maximum, int value)
        {
            var field = new NumericUpDown
            {
                Name = name, AccessibleName = label, Font = labelFont, Maximum = maximum, Value = value,
                TextAlign = HorizontalAlignment.Center, BackColor = Board.Canvas, ForeColor = Board.Ink
            };
            field.ValueChanged += delegate { SetDuration(); };
            return field;
        }

        private void SelectMode(bool useCountdown)
        {
            showCountdown = useCountdown;
            stopwatchMode.BackColor = useCountdown ? Board.Surface : Board.Divider;
            countdownMode.BackColor = useCountdown ? Board.Divider : Board.Surface;
            hours.Visible = minutes.Visible = seconds.Visible = useCountdown;
            hoursLabel.Visible = minutesLabel.Visible = secondsLabel.Visible = useCountdown;
            PositionControls();
            UpdateDisplay();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (reset == null) return;
            if (content.Height != ContentHeight) content.Height = ContentHeight;
            PositionControls();
        }

        private void PositionControls()
        {
            int inset = Pixels(16);
            int width = Math.Max(1, content.ClientSize.Width - 2 * inset);
            back.SetBounds(inset, Pixels(10), Pixels(96), Pixels(28));
            wallClock.SetBounds(inset, Pixels(42), width, Pixels(66));
            timerCard.SetBounds(inset, Pixels(116), width, Pixels(214));

            int gap = Pixels(8);
            int half = Math.Max(1, (width - 2 * inset - gap) / 2);
            stopwatchMode.SetBounds(inset, Pixels(10), half, Pixels(28));
            countdownMode.SetBounds(inset + half + gap, Pixels(10), half, Pixels(28));
            timerValue.SetBounds(gap, Pixels(42), Math.Max(1, width - 2 * gap), Pixels(61));
            timerStatus.SetBounds(gap, Pixels(101), Math.Max(1, width - 2 * gap), Pixels(21));

            int fieldWidth = Pixels(64), unitWidth = Pixels(25);
            int x = Math.Max(inset, (width - 3 * (fieldWidth + unitWidth)) / 2);
            hours.SetBounds(x, Pixels(128), fieldWidth, Pixels(27));
            hoursLabel.SetBounds(hours.Right, hours.Top, unitWidth, hours.Height);
            minutes.SetBounds(hoursLabel.Right, hours.Top, fieldWidth, hours.Height);
            minutesLabel.SetBounds(minutes.Right, hours.Top, unitWidth, hours.Height);
            seconds.SetBounds(minutesLabel.Right, hours.Top, fieldWidth, hours.Height);
            secondsLabel.SetBounds(seconds.Right, hours.Top, unitWidth, hours.Height);

            int actionTop = Pixels(showCountdown ? 166 : 149);
            startPause.SetBounds(inset, actionTop, half, Pixels(33));
            reset.SetBounds(inset + half + gap, actionTop, half, startPause.Height);
        }

        internal void SetActive(bool active)
        {
            if (IsDisposed) return;
            refreshTimer.Enabled = active;
            if (active) UpdateDisplay();
        }

        private TimerState Selected { get { return showCountdown ? countdown : stopwatch; } }

        private void StartOrPause()
        {
            var state = Selected;
            long now = time.ElapsedMilliseconds;
            bool wasRunning = state.Running;
            CheckCountdown(now);
            if (wasRunning)
            {
                if (state.Running)
                {
                    state.Accumulated = state.Elapsed(now);
                    state.Running = false;
                }
            }
            else if (!showCountdown || state.Duration > 0)
            {
                if (state.Finished) state.Reset();
                state.StartedAt = now;
                state.Running = true;
            }
            UpdateDisplay();
        }

        private void ResetTimer()
        {
            Selected.Reset();
            UpdateDisplay();
        }

        private void SetDuration()
        {
            countdown.Duration = (long)(hours.Value * 3600 + minutes.Value * 60 + seconds.Value) * 1000;
            countdown.Reset();
            UpdateDisplay();
        }

        private void CheckCountdown(long now)
        {
            if (!countdown.Running || countdown.Elapsed(now) < countdown.Duration) return;
            countdown.Accumulated = countdown.Duration;
            countdown.Running = false;
            countdown.Finished = true;
        }

        private void UpdateDisplay()
        {
            string localTime = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            if (wallClock.Text != localTime) wallClock.Text = localTime;
            long now = time.ElapsedMilliseconds;
            CheckCountdown(now);
            var state = Selected;
            long elapsed = state.Elapsed(now);
            long displaySeconds = showCountdown ? (Math.Max(0, state.Duration - elapsed) + 999) / 1000 : elapsed / 1000;
            string value = string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}",
                displaySeconds / 3600, displaySeconds / 60 % 60, displaySeconds % 60);
            if (timerValue.Text != value) timerValue.Text = value;

            string status = state.Finished ? "倒计时结束" : state.Running ? "计时中" : elapsed > 0 ? "已暂停" : "";
            if (timerStatus.Text != status) timerStatus.Text = status;
            timerStatus.ForeColor = state.Finished ? Board.Amber : Board.Muted;
            string action = state.Running ? "暂停" : state.Finished ? "重新开始" : elapsed > 0 ? "继续" : "开始";
            if (startPause.Text != action) startPause.Text = action;
            startPause.Enabled = !showCountdown || state.Duration > 0;
            hours.Enabled = minutes.Enabled = seconds.Enabled = !countdown.Running &&
                (countdown.Accumulated == 0 || countdown.Finished);
        }

        private int Pixels(int logical)
        {
            return (int)Math.Round(logical * (double)DeviceDpi / 96, MidpointRounding.AwayFromZero);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                refreshTimer.Dispose();
                clockFont.Dispose();
                valueFont.Dispose();
                labelFont.Dispose();
            }
            base.Dispose(disposing);
        }

        private sealed class TimerState
        {
            internal long Duration, Accumulated, StartedAt;
            internal bool Running, Finished;

            internal long Elapsed(long now) { return Accumulated + (Running ? now - StartedAt : 0); }

            internal void Reset()
            {
                Accumulated = 0;
                Running = Finished = false;
            }
        }
    }
}
