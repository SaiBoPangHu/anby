using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

[assembly: AssemblyTitle("AnbyPet")]
[assembly: AssemblyProduct("AnbyPet")]
[assembly: AssemblyDescription("Windows tray monitor and desktop pet")]
[assembly: AssemblyVersion("1.4.2.0")]
[assembly: AssemblyFileVersion("1.4.2.0")]
[assembly: AssemblyInformationalVersion("1.4.2")]

namespace AnbyPet
{
    internal static class Program
    {
        internal const string ControlWindowName = "AnbyPet.RunningInstance.1";
        internal const int ShowDashboard = 0x8001;
        internal const int ShowDesktopPet = 0x8002;

        [STAThread]
        private static int Main(string[] args)
        {
            string exe = Application.ExecutablePath;
            var store = new LocalStore(exe);
            if (args.Length == 1 && args[0] == "--antigravity-statusline")
                return AntigravitySnapshots.Capture(store);
            if (args.Length == 1 && args[0] == "--antigravity-usage-worker")
                return AntigravityCli.RunUsageWorker(store);

            bool startedAtLogon = args.Length == 1 && args[0] == "--startup";
            bool first;
            using (var instance = new Mutex(true, @"Local\AnbyPet.RunningInstance.1", out first))
            {
                if (!first)
                {
                    if (!startedAtLogon)
                    {
                        for (int attempt = 0; attempt < 20; attempt++)
                        {
                            var window = FindWindow(null, ControlWindowName);
                            if (window != IntPtr.Zero)
                            {
                                PostMessage(window, ShowDesktopPet, IntPtr.Zero, IntPtr.Zero);
                                break;
                            }
                            Thread.Sleep(50);
                        }
                    }
                    return 0;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var context = new TrayApp(exe, store, startedAtLogon))
                {
                    context.Start();
                    Application.Run(context);
                }
                return 0;
            }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    }

    internal sealed class TrayApp : ApplicationContext
    {
        private const int QuietInterval = 5000;
        private const int OpenInterval = 1000;
        private const int MouseBatteryInterval = 60000;
        private const int QuotaSpacing = 30000;
        private int quotaInterval;
        private const int AntigravityRetryDelay = 15000;
        private static readonly TimeSpan ResetAnnouncementAge = TimeSpan.FromDays(2);
        private const string SettingsFile = "settings.json";
        private readonly string exe;
        private readonly LocalStore store;
        private readonly Icon icon;
        private readonly Dashboard dashboard;
        private readonly NotifyIcon tray;
        private readonly ContextMenuStrip menu;
        private readonly ContextMenuStrip applicationMenu;
        private readonly PanelMenu petActionMenu, panelAnnouncementMenu;
        private readonly ToolStripMenuItem startupMenu, petMenu;
        private readonly ToolStripMenuItem resetAnnouncementMenu;
        private readonly ControlWindow control;
        private readonly AiTaskMonitor aiTasks = new AiTaskMonitor();
        private readonly FrameRateMonitor frameRate;
        private readonly FrameDiagnostics frameDiagnostics;
        private readonly Timer timer;
        private readonly Timer fullscreenTimer;
        private readonly int ownProcess;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly PanelData readings = new PanelData();
        private readonly CodexSnapshots codex = new CodexSnapshots();
        private readonly CodexAccount codexAccount = new CodexAccount();
        private readonly AntigravityCli antigravityCli = new AntigravityCli();
        private readonly QuotaPoll codexPoll = new QuotaPoll();
        private readonly QuotaPoll antigravityCachePoll = new QuotaPoll();
        private readonly QuotaPoll antigravityCliPoll = new QuotaPoll();
        private readonly QuotaResetAnnouncements quotaResetAnnouncements;
        private readonly Queue<QuotaResetAnnouncement> pendingResetNotices = new Queue<QuotaResetAnnouncement>();
        private long nextResetNotice;
        private bool resetAnnouncementPending, resetNoticeActive;
        private readonly HashSet<DesktopApp> appActions = new HashSet<DesktopApp>();
        private string codexIssue;
        private AntigravityReadResult antigravityAttempt;
        private long nextProcesses, nextAiTasks, nextMouseBattery;
        private bool disposed, monitoringVisible, mouseBatteryPending, aiTasksPending, autoPatrol;
        private DesktopPet pet;
        private AiTaskToast taskToast;
        private readonly HashSet<string> dismissedWaiting = new HashSet<string>(StringComparer.Ordinal);
        private string[] toastWaitingKeys = new string[0];
        private string shownWaiting = "";

        internal TrayApp(string exe, LocalStore store, bool startedAtLogon)
        {
            this.exe = exe;
            this.store = store;
            quotaResetAnnouncements = new QuotaResetAnnouncements(store);
            using (var process = Process.GetCurrentProcess()) ownProcess = process.Id;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("AnbyPet.Tray.ico"))
            using (var original = new Icon(stream))
                icon = (Icon)original.Clone();

            applicationMenu = new ContextMenuStrip { ShowImageMargin = false };
            applicationMenu.Items.AddRange(ApplicationCommands());
            petActionMenu = new PanelMenu("桌宠动作") { ShowCheckMargin = true };
            Action updatePanelActions;
            petActionMenu.Items.AddRange(PetActionCommands(true, out updatePanelActions));
            petActionMenu.Opening += delegate { updatePanelActions(); };
            panelAnnouncementMenu = new PanelMenu("额度重置公告");
            panelAnnouncementMenu.Opening += delegate(object sender, System.ComponentModel.CancelEventArgs args)
            {
                PopulateResetAnnouncementMenu(panelAnnouncementMenu.Items);
                args.Cancel = false;
            };
            dashboard = new Dashboard(icon, applicationMenu, petActionMenu, panelAnnouncementMenu, PetBounds);
            frameRate = new FrameRateMonitor(store);
            frameDiagnostics = FrameDiagnostics.ForStartup(startedAtLogon);
            control = new ControlWindow(ShowPanel, ShowPet);
            startupMenu = new ToolStripMenuItem("登录时启动", null, delegate { ToggleStartup(); });
            petMenu = new ToolStripMenuItem("显示安比", null, delegate { TogglePet(); });
            menu = new ContextMenuStrip();
            menu.Items.Add(new ToolStripMenuItem("打开监测面板", null, delegate { ShowPanel(); }));
            var applications = new ToolStripMenuItem("应用管理");
            applications.DropDownItems.AddRange(ApplicationCommands());
            menu.Items.Add(applications);
            menu.Items.Add(petMenu);
            var motionMenu = new ToolStripMenuItem("桌宠动作");
            Action updateTrayActions;
            motionMenu.DropDownItems.AddRange(PetActionCommands(false, out updateTrayActions));
            motionMenu.DropDownOpening += delegate { updateTrayActions(); };
            menu.Items.Add(motionMenu);
            resetAnnouncementMenu = new ToolStripMenuItem("额度重置公告");
            resetAnnouncementMenu.DropDownItems.Add(new ToolStripMenuItem("正在检查公开公告…") { Enabled = false });
            resetAnnouncementMenu.DropDownOpening += delegate { PopulateResetAnnouncementMenu(resetAnnouncementMenu.DropDownItems); };
            menu.Items.Add(resetAnnouncementMenu);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(startupMenu);
            menu.Items.Add(new ToolStripMenuItem("设置 Antigravity 同步", null, delegate { AntigravitySetup(); }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("退出", null, delegate { ExitThread(); }));

            tray = new NotifyIcon { Icon = icon, Text = "AnbyPet", ContextMenuStrip = menu, Visible = true };
            tray.MouseClick += delegate(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Left) ShowPet(); };
            tray.BalloonTipClicked += delegate
            {
                if (resetNoticeActive)
                {
                    PopulateResetAnnouncementMenu(resetAnnouncementMenu.DropDownItems);
                    resetAnnouncementMenu.DropDown.Show(Cursor.Position);
                }
                else ShowPanel();
            };

            LoadStartupPreference(startedAtLogon);
            timer = new Timer { Interval = QuietInterval };
            timer.Tick += delegate { Sample(); };
            fullscreenTimer = new Timer { Interval = 1000 };
            fullscreenTimer.Tick += delegate { PlaceFullscreenWindows(); };
            dashboard.VisibleChanged += MonitorVisibilityChanged;
            dashboard.MonitoringSuspended += SuspendFrames;
            QueueResetNotices(quotaResetAnnouncements.Latest, DateTimeOffset.UtcNow);
            timer.Start();
        }

        private void LoadStartupPreference(bool startedAtLogon)
        {
            var settings = Json.Parse(store.Read(SettingsFile));
            autoPatrol = Json.Flag(settings, "autoPatrol");
            var registered = Startup.RegisteredCommand();
            bool wanted = Json.Flag(settings, "launchAtLogon", true);
            var previousExe = Json.Text(settings, "executable");
            bool relocated = settings != null && !string.Equals(previousExe, exe, StringComparison.OrdinalIgnoreCase);
            if (!startedAtLogon && (settings == null || relocated))
            {
                if (SaveStartup(wanted))
                    Startup.Apply(exe, wanted);
                registered = Startup.RegisteredCommand();
            }
            startupMenu.Checked = string.Equals(registered, Startup.Command(exe), StringComparison.OrdinalIgnoreCase);
        }

        private bool SaveStartup(bool enabled)
        {
            return SavePreferences(enabled, autoPatrol);
        }

        private bool SavePreferences(bool launchAtLogon, bool autoPatrol)
        {
            bool result = store.Write(SettingsFile, Json.Serialize(new { launchAtLogon, executable = exe, autoPatrol }));
            readings.StorageError = store.Error;
            return result;
        }

        private void ToggleAutoPatrol()
        {
            bool wanted = !autoPatrol;
            var settings = Json.Parse(store.Read(SettingsFile));
            bool launchAtLogon = Json.Flag(settings, "launchAtLogon", startupMenu.Checked);
            if (!SavePreferences(launchAtLogon, wanted))
            {
                MessageBox.Show("无法写入 EXE 旁边的同名数据目录。", "安比桌宠", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            autoPatrol = wanted;
            if (pet != null) pet.SetAutoPatrol(wanted);
        }

        private void ToggleStartup()
        {
            bool wanted = !startupMenu.Checked;
            if (!SaveStartup(wanted))
            {
                MessageBox.Show("无法写入 EXE 旁边的同名数据目录。", "安比桌宠", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!Startup.Apply(exe, wanted))
            {
                SaveStartup(!wanted);
                MessageBox.Show("Windows 未能更新登录启动项。", "安比桌宠", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            startupMenu.Checked = wanted;
        }

        private void AntigravitySetup()
        {
            string configuration = AntigravitySnapshots.StatusLineSettings(exe);
            try { Clipboard.SetText(configuration); }
            catch (ExternalException)
            {
                MessageBox.Show("剪贴板暂时不可用，请重试。", "Antigravity 同步", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string cli = antigravityCli.FindExecutable(store);
            if (antigravityCliPoll.Active)
            {
                antigravityCliPoll.Next = 0;
                Sample();
            }
            string message = !string.IsNullOrEmpty(cli)
                ? "已检测到本机 Antigravity CLI，启动 Antigravity 后会自动通过 /usage 同步额度。\n\n" +
                  "同时已复制 statusLine 配置，若在终端中使用 agy，可将其合并到 ~/.gemini/antigravity-cli/settings.json 以开启实时推送。"
                : "请将 Windows 版 agy.exe 放入以下位置：\n" +
                  Path.Combine(store.Folder, AntigravityCli.RelativeExecutable) + "\n\n" +
                  "同时也已复制 statusLine 配置，可合并到 ~/.gemini/antigravity-cli/settings.json。";
            MessageBox.Show(message, "Antigravity 同步", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void TogglePet()
        {
            if (pet != null && pet.Visible) pet.Hide();
            else ShowPet();
        }

        internal void Start()
        {
            ShowPet();
            if (frameDiagnostics == null) return;
            dashboard.Open(readings, default(PetDisplays.Display), false);
            Sample();
        }

        private void ShowPet()
        {
            if (disposed) return;
            if (pet == null || pet.IsDisposed)
            {
                pet = new DesktopPet(ShowPanel);
                pet.SetAutoPatrol(autoPatrol);
                pet.SetPanelOpen(dashboard.Visible);
                pet.VisibleChanged += MonitorVisibilityChanged;
                pet.PlacementChanged += delegate
                {
                    dashboard.AvoidPet();
                    RepositionTaskToast();
                };
            }
            bool alreadyVisible = pet.Visible;
            if (!alreadyVisible) pet.UpdateReadings(readings);
            pet.Open();
            if (alreadyVisible)
            {
                SampleResetAnnouncements();
                return;
            }
            Sample();
        }

        private ToolStripItem[] PetActionCommands(bool fromPanel, out Action update)
        {
            var previewPatrol = PetPreviewItem("预览桌面巡游", desktop => desktop.PreviewPatrol());
            var automatic = new ToolStripMenuItem("自动桌面巡游", null, delegate { ToggleAutoPatrol(); });
            var returnToLane = PetPreviewItem("回到任务栏上方", desktop => desktop.ReturnToPatrolLane());
            var lounge = new ToolStripMenuItem("沙发动作预览");
            lounge.DropDownItems.AddRange(new ToolStripItem[]
            {
                PetPreviewItem("落座回弹", desktop => desktop.PreviewLoungeAction(PetLoungeAction.Settle)),
                PetPreviewItem("伸腿换姿势", desktop => desktop.PreviewLoungeAction(PetLoungeAction.Stretch)),
                PetPreviewItem("扶耳罩侧听", desktop => desktop.PreviewLoungeAction(PetLoungeAction.Listen)),
                PetPreviewItem("收脚让位", desktop => desktop.PreviewLoungeAction(PetLoungeAction.Tuck)),
                PetPreviewItem("汉堡补给", desktop => desktop.PreviewLoungeAction(PetLoungeAction.Restock)),
                PetPreviewItem("拉毯子打盹", desktop => desktop.PreviewLoungeAction(PetLoungeAction.Blanket))
            });
            var vignettes = new ToolStripMenuItem("桌面演出");
            vignettes.DropDownItems.AddRange(new ToolStripItem[]
            {
                PetPreviewItem("轻型飞行器", desktop => desktop.PreviewVignette(PetVignetteKind.Plane)),
                PetPreviewItem("空艇巡航", desktop => desktop.PreviewVignette(PetVignetteKind.Airship)),
                PetPreviewItem("以骸遭遇", desktop => desktop.PreviewVignette(PetVignetteKind.Encounter))
            });
            if (fromPanel)
            {
                foreach (var group in new[] { lounge, vignettes })
                {
                    group.DropDown.Renderer = petActionMenu.Renderer;
                    group.DropDown.ForeColor = Board.Ink;
                    group.DropDown.BackColor = Board.Canvas;
                    ((ToolStripDropDownMenu)group.DropDown).ShowImageMargin = false;
                }
            }
            update = delegate
            {
                automatic.Checked = autoPatrol;
                bool previewAvailable = fromPanel || !dashboard.Visible;
                previewPatrol.Enabled = returnToLane.Enabled = previewAvailable;
                lounge.Enabled = vignettes.Enabled = previewAvailable;
            };
            return new ToolStripItem[] { previewPatrol, automatic, returnToLane, lounge, vignettes };
        }

        private ToolStripMenuItem PetPreviewItem(string label, Action<DesktopPet> preview)
        {
            return new ToolStripMenuItem(label, null, delegate
            {
                if (disposed) return;
                if (dashboard.Visible) dashboard.Hide();
                if (pet == null || !pet.Visible) ShowPet();
                pet.CloseQuotaHint();
                preview(pet);
            });
        }

        private ToolStripItem[] ApplicationCommands()
        {
            return new ToolStripItem[]
            {
                new ToolStripMenuItem("启动 Codex", null, delegate { ControlApp(DesktopApp.Codex, true); }),
                new ToolStripMenuItem("退出 Codex", null, delegate { ControlApp(DesktopApp.Codex, false); }),
                new ToolStripSeparator(),
                new ToolStripMenuItem("启动 Antigravity", null, delegate { ControlApp(DesktopApp.Antigravity, true); }),
                new ToolStripMenuItem("退出 Antigravity", null, delegate { ControlApp(DesktopApp.Antigravity, false); })
            };
        }

        private async void ControlApp(DesktopApp app, bool launch)
        {
            if (disposed || !appActions.Add(app)) return;
            string name = DesktopApps.Name(app);
            try
            {
                if (launch)
                {
                    DesktopApps.Launch(app);
                    return;
                }
                string executable = app == DesktopApp.Antigravity ? DesktopApps.AntigravityExecutable() : null;
                var exit = await Task.Run(() => DesktopExit.Capture(app, executable));
                if (disposed) return;
                if (exit.Count == 0)
                {
                    ShowSystemNotice(1800, "安比桌宠", name + " 桌面端当前未运行。", ToolTipIcon.Info);
                    return;
                }
                if (app == DesktopApp.Codex &&
                    !ConfirmAppExit("退出 Codex 也会关闭本机的 ChatGPT 桌面端。要继续吗？", name))
                    return;
                if (app == DesktopApp.Codex)
                {
                    if (codexPoll.Request != null) codexPoll.Request.Cancel();
                }
                else
                {
                    if (antigravityCachePoll.Request != null) antigravityCachePoll.Request.Cancel();
                    if (antigravityCliPoll.Request != null) antigravityCliPoll.Request.Cancel();
                }
                int remaining = await Task.Run(() => exit.RequestClose());
                if (disposed) return;
                if (remaining != 0)
                {
                    if (!ConfirmAppExit(name + " 仍有 " + remaining + " 个所属进程在运行。强制结束会中断任务，并可能丢失未保存的内容。要继续吗？", name))
                        return;
                    remaining = await Task.Run(() => exit.ForceClose());
                }
                if (remaining == 0 && !disposed)
                    remaining = await Task.Run(() => DesktopExit.Capture(app, executable).Count);
                if (disposed) return;
                if (remaining == 0) ShowSystemNotice(1800, "安比桌宠", name + " 桌面端已退出。", ToolTipIcon.Info);
                else AppMessage(name + " 仍有 " + remaining + " 个所属进程在运行。", MessageBoxIcon.Warning);
            }
            catch (Exception error)
            {
                if (!disposed) AppMessage(name + " 操作失败。\n" + error.GetBaseException().Message, MessageBoxIcon.Warning);
            }
            finally
            {
                appActions.Remove(app);
                nextProcesses = 0;
                if (!disposed) Sample();
            }
        }

        private bool ConfirmAppExit(string message, string app)
        {
            return MessageBox.Show(dashboard.Visible ? dashboard : null, message, "退出 " + app,
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        private void AppMessage(string message, MessageBoxIcon icon)
        {
            MessageBox.Show(dashboard.Visible ? dashboard : null, message, "应用管理", MessageBoxButtons.OK, icon);
        }

        private void ShowPanel()
        {
            ShowPanel(default(PetDisplays.Display));
        }

        private void ShowPanel(PetDisplays.Display display)
        {
            if (disposed) return;
            if (pet != null) pet.CloseQuotaHint();
            if (!dashboard.Visible) frameRate.RememberForeground();
            dashboard.Open(readings, display, true);
            Sample();
        }

        private Rectangle PetBounds()
        {
            return pet != null && pet.Visible && pet.IsHandleCreated
                ? PetDisplays.WindowBounds(pet.Handle) : Rectangle.Empty;
        }

        private void MonitorVisibilityChanged(object sender, EventArgs e)
        {
            if (disposed) return;
            bool petVisible = pet != null && pet.Visible;
            petMenu.Text = petVisible ? "隐藏安比" : "显示安比";
            if (pet != null) pet.SetPanelOpen(dashboard.Visible);
            bool visible = dashboard.Visible || petVisible;
            if (monitoringVisible != visible)
            {
                monitoringVisible = visible;
                timer.Interval = visible ? OpenInterval : QuietInterval;
            }
            UpdateFullscreenTimer();
        }

        private void UpdateFullscreenTimer()
        {
            if (disposed) return;
            fullscreenTimer.Enabled = dashboard.Visible || (pet != null && pet.Visible) ||
                (taskToast != null && taskToast.Visible);
            if (fullscreenTimer.Enabled) PlaceFullscreenWindows();
        }

        private void PlaceFullscreenWindows()
        {
            using (PetDisplays.PhysicalCoordinates.Enter())
            {
                var primary = PetDisplays.Primary();
                if (primary.Handle == IntPtr.Zero) return;
                bool fullscreen = PetDisplays.PrimaryIsFullscreen(primary, ownProcess);
                var secondary = fullscreen ? PetDisplays.Secondary(primary) : new PetDisplays.Display();
                dashboard.PlaceForFullscreen(secondary);
                if (pet != null && pet.Visible)
                {
                    pet.SetFullscreenActive(fullscreen);
                    var occupied = secondary.Handle != IntPtr.Zero && dashboard.Visible
                        ? PetDisplays.WindowBounds(dashboard.Handle) : Rectangle.Empty;
                    if (!secondary.WorkArea.IntersectsWith(occupied)) occupied = Rectangle.Empty;
                    pet.PlaceForFullscreen(secondary, occupied);
                    if (!fullscreen || secondary.Handle != IntPtr.Zero) pet.RestoreIfCovered(ownProcess);
                }
                RepositionTaskToast();
            }
        }

        private void SuspendFrames()
        {
            readings.Fps = null;
            frameRate.Release();
        }

        private void Sample()
        {
            long time = clock.ElapsedMilliseconds;
            bool panelOpen = dashboard.MonitoringVisible;
            int interval = QuotaInterval(panelOpen, pet != null && pet.Visible);
            if (interval != quotaInterval)
            {
                quotaInterval = interval;
                codexPoll.Reschedule(time, interval, panelOpen);
                antigravityCliPoll.Reschedule(time, interval, panelOpen);
                if (panelOpen) nextProcesses = nextAiTasks = 0;
            }
            AnbyShared.FrameSample frame;
            readings.Fps = frameRate.Sample(dashboard.MonitoringVisible, out frame);
            if (time >= nextProcesses)
            {
                var previous = readings.Providers;
                readings.Providers = ProviderProcesses.Read(antigravityCli.ActivePid, codexAccount.ActivePid);
                if (previous == null || previous.Codex != readings.Providers.Codex ||
                    previous.Antigravity != readings.Providers.Antigravity) nextAiTasks = 0;
                codexPoll.Observe(readings.Providers.Codex);
                antigravityCachePoll.Observe(readings.Providers.Antigravity);
                antigravityCliPoll.Observe(readings.Providers.Antigravity);
                if (!readings.Providers.Codex) codexIssue = null;
                if (!readings.Providers.Antigravity) antigravityAttempt = null;
                nextProcesses = time + AiTaskMonitor.ProcessIntervalMs(readings.TaskRows, panelOpen);
            }
            if (time >= nextAiTasks && !aiTasksPending)
            {
                nextAiTasks = time + QuietInterval;
                SampleAiTasks();
            }
            bool allowAgy = !appActions.Contains(DesktopApp.Antigravity);
            if (allowAgy)
                ReadQuota(antigravityCachePoll, time, QuietInterval, delegate { return AntigravitySnapshots.Read(store); });
            switch (NextQuota(time, codexPoll, antigravityCliPoll, !appActions.Contains(DesktopApp.Codex), allowAgy))
            {
                case 1: ReadCodexQuota(time); break;
                case 2: ReadAntigravityQuota(time); break;
            }
            SampleResetAnnouncements();
            ShowNextResetNotice(time);
            if (dashboard.Visible) SampleMouseBattery(time);
            UpdateUi();
            if (frameDiagnostics != null) frameDiagnostics.Record(frame, dashboard.MonitoringVisible, dashboard.FrameDisplay);
        }

        private async void SampleResetAnnouncements()
        {
            if (resetAnnouncementPending || !quotaResetAnnouncements.BeginCheck(DateTimeOffset.UtcNow)) return;
            resetAnnouncementPending = true;
            QuotaResetAnnouncement[] announcements;
            try { announcements = await Task.Run(() => QuotaResetAnnouncements.Read()); }
            finally { resetAnnouncementPending = false; }
            if (disposed || announcements == null) return;
            quotaResetAnnouncements.Remember(announcements);
            QueueResetNotices(announcements, DateTimeOffset.UtcNow);
            ShowNextResetNotice(clock.ElapsedMilliseconds);
        }

        private void QueueResetNotices(QuotaResetAnnouncement[] announcements, DateTimeOffset now)
        {
            if (announcements == null) return;
            var cutoff = now - ResetAnnouncementAge;
            foreach (var item in announcements)
            {
                if (item.Time >= cutoff && item.Time <= now && !quotaResetAnnouncements.WasNotified(item) &&
                    !pendingResetNotices.Any(pending => pending.PostId == item.PostId))
                    pendingResetNotices.Enqueue(item);
            }
        }

        private void ShowNextResetNotice(long time)
        {
            if (time < nextResetNotice || pendingResetNotices.Count == 0) return;
            var item = pendingResetNotices.Dequeue();
            if (DateTimeOffset.UtcNow - item.Time > ResetAnnouncementAge) return;
            var text = item.DateLabel + " · " + item.Scope;
            if (item.Reason.Length != 0) text += "\n" + item.Reason;
            ShowSystemNotice(15000, item.Provider + " · " + item.Kind + "公告",
                text + "\n在监测面板「额度重置公告」查看 X 原帖", ToolTipIcon.Info, true);
            quotaResetAnnouncements.MarkNotified(item);
        }

        private void ShowSystemNotice(int timeout, string title, string text, ToolTipIcon type,
            bool resetAnnouncement = false)
        {
            resetNoticeActive = resetAnnouncement;
            nextResetNotice = clock.ElapsedMilliseconds + (resetAnnouncement ? 20000 : 10000);
            tray.ShowBalloonTip(timeout, title, text, type);
        }

        private void PopulateResetAnnouncementMenu(ToolStripItemCollection menuItems)
        {
            foreach (var oldItem in menuItems.Cast<ToolStripItem>().ToArray())
            {
                menuItems.Remove(oldItem);
                oldItem.Dispose();
            }
            var announcements = quotaResetAnnouncements.Latest;
            if (announcements != null)
            {
                foreach (var provider in new[] { "Codex", "Antigravity" })
                {
                    foreach (var item in announcements.Where(entry => entry.Provider == provider).Take(3))
                        menuItems.Add(new ToolStripMenuItem(item.Provider + " · " + item.DateLabel + " · " + item.Kind,
                            null, delegate { OpenResetAnnouncement(item); }) { ToolTipText = item.Scope + " · " + item.Reason });
                }
            }
            if (menuItems.Count == 0)
                menuItems.Add(new ToolStripMenuItem(resetAnnouncementPending || !quotaResetAnnouncements.LastChecked.HasValue
                    ? "正在检查公开公告…" : announcements == null ? "上次检查未取得公告" : "暂无公告") { Enabled = false });
        }

        private void OpenResetAnnouncement(QuotaResetAnnouncement item)
        {
            try
            {
                using (Process.Start(new ProcessStartInfo(item.Post.AbsoluteUri) { UseShellExecute = true })) { }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                AppMessage("无法打开 X 原帖。\n" + item.Post.AbsoluteUri, MessageBoxIcon.Information);
            }
        }

        private async void SampleMouseBattery(long time)
        {
            if (mouseBatteryPending || time < nextMouseBattery) return;
            nextMouseBattery = time + MouseBatteryInterval;
            mouseBatteryPending = true;
            MouseBatteryReading reading;
            try { reading = await Task.Run(() => MouseBattery.Read()); }
            finally { mouseBatteryPending = false; }
            if (disposed) return;
            readings.MouseBattery = reading;
            if (dashboard.Visible) dashboard.UpdateReadings(readings);
        }

        private async void SampleAiTasks()
        {
            if (aiTasksPending) return;
            aiTasksPending = true;
            var providers = readings.Providers;
            AiTaskUpdate result;
            try
            {
                result = await Task.Run(() => aiTasks.Poll(providers.Codex, providers.Antigravity, DateTimeOffset.UtcNow));
            }
            catch (Exception) { return; }
            finally { aiTasksPending = false; }
            if (disposed) return;
            if (readings.Providers.Codex != providers.Codex || readings.Providers.Antigravity != providers.Antigravity)
            {
                nextAiTasks = 0;
                return;
            }
            if (!readings.TaskRows.SequenceEqual(result.Rows))
            {
                readings.TaskRows = result.Rows;
                nextProcesses = Math.Min(nextProcesses, clock.ElapsedMilliseconds +
                    AiTaskMonitor.ProcessIntervalMs(result.Rows,
                        dashboard.MonitoringVisible));
                UpdateUi();
            }
            UpdateTaskToast(result.Notices, result.Waiting);
            if (pet != null)
            {
                if (result.Failed) pet.NotifyTaskFailed();
                else if (result.Notices.Length != 0) pet.NotifyTaskCompleted();
            }
        }

        private void UpdateTaskToast(string[] notices, AiTaskWaiting[] waiting)
        {
            // Waiting reminders stay up until the agent resumes; a click hides the current set
            // until a new prompt appears.
            var current = new HashSet<string>(waiting.Select(item => item.Key), StringComparer.Ordinal);
            dismissedWaiting.IntersectWith(current);
            var visible = waiting.Where(item => !dismissedWaiting.Contains(item.Key)).ToArray();
            string signature = string.Join("\n", visible.Select(item => item.Key));
            bool waitingChanged = signature != shownWaiting;
            shownWaiting = signature;
            if (notices.Length == 0 && !waitingChanged) return;
            if (notices.Length == 0 && visible.Length == 0 && (taskToast == null || !taskToast.HasContent)) return;
            ShowTaskToast(notices, visible.Select(item => item.Text).ToArray(), visible.Select(item => item.Key).ToArray());
        }

        private void ShowTaskToast(string[] notices, string[] waiting, string[] waitingKeys)
        {
            using (PetDisplays.PhysicalCoordinates.Enter())
            {
                bool showByPet = pet != null && pet.Visible;
                var anchor = showByPet ? PetDisplays.WindowBounds(pet.Handle) : Rectangle.Empty;
                var display = anchor.IsEmpty ? PetDisplays.AtCursor() : PetDisplays.ForBounds(anchor);
                if (anchor.IsEmpty)
                {
                    var primary = PetDisplays.Primary();
                    if (display.Handle == primary.Handle && PetDisplays.PrimaryIsFullscreen(primary, ownProcess))
                    {
                        var secondary = PetDisplays.Secondary(primary);
                        if (secondary.Handle != IntPtr.Zero) display = secondary;
                    }
                }
                if (display.Handle == IntPtr.Zero) return;
                if (taskToast == null)
                {
                    taskToast = new AiTaskToast();
                    taskToast.Dismissed += delegate
                    {
                        dismissedWaiting.UnionWith(toastWaitingKeys);
                        shownWaiting = "";
                    };
                    taskToast.VisibleChanged += delegate { UpdateFullscreenTimer(); };
                }
                toastWaitingKeys = waitingKeys;
                taskToast.Present(notices, waiting, display, anchor, showByPet ? pet.TaskNoticeObstacle : Rectangle.Empty);
            }
        }

        private void RepositionTaskToast()
        {
            if (disposed || taskToast == null || !taskToast.Visible) return;
            using (PetDisplays.PhysicalCoordinates.Enter())
            {
                bool showByPet = pet != null && pet.Visible;
                var anchor = showByPet ? PetDisplays.WindowBounds(pet.Handle) : Rectangle.Empty;
                var display = showByPet
                    ? PetDisplays.ForBounds(anchor)
                    : PetDisplays.ForBounds(PetDisplays.WindowBounds(taskToast.Handle));
                if (anchor.IsEmpty)
                {
                    var primary = PetDisplays.Primary();
                    if (display.Handle == primary.Handle && PetDisplays.PrimaryIsFullscreen(primary, ownProcess))
                    {
                        var secondary = PetDisplays.Secondary(primary);
                        if (secondary.Handle != IntPtr.Zero) display = secondary;
                    }
                }
                if (display.Handle == IntPtr.Zero) return;
                taskToast.Reposition(display, anchor, showByPet ? pet.TaskNoticeObstacle : Rectangle.Empty);
            }
        }

        private static int QuotaInterval(bool panel, bool petVisible)
        {
            return panel ? 60000 : petVisible ? 180000 : 300000;
        }

        // Local cached status is independent of the two expensive CLI requests.
        // Dispatch one at a time. If a slow provider overruns the 30 s offset,
        // the other waits for it to finish. Prefer the oldest deadline on a tie in demand.
        private static int NextQuota(long now, QuotaPoll codex, QuotaPoll agy, bool allowCodex, bool allowAgy)
        {
            if (codex.Request != null || agy.Request != null) return 0;
            bool first = allowCodex && codex.CanRead(now) &&
                (agy.LastAttempt < 0 || now - agy.LastAttempt >= QuotaSpacing);
            bool second = allowAgy && agy.CanRead(now) &&
                (codex.LastAttempt < 0 || now - codex.LastAttempt >= QuotaSpacing);
            if (first && second && codex.Next == agy.Next)
                return codex.LastAttempt <= agy.LastAttempt ? 1 : 2;
            if (first && (!second || codex.Next < agy.Next)) return 1;
            return second ? 2 : 0;
        }

        private void ReadCodexQuota(long time)
        {
            if (!codexPoll.CanRead(time)) return;
            var executable = readings.Providers.CodexExecutable;
            var previous = codexPoll.Latest;
            string issue = null;
            ReadQuota(codexPoll, time, quotaInterval,
                delegate(CancellationToken token)
                {
                    return codexAccount.Read(store, executable, token, out issue) ??
                        NewestSnapshot(previous, codex.Read(token));
                },
                delegate
                {
                    codexIssue = issue == null ? null : issue + " · " + Board.QuotaTime(DateTimeOffset.UtcNow);
                });
        }

        private void ReadAntigravityQuota(long time)
        {
            var poll = antigravityCliPoll;
            if (!poll.CanRead(time)) return;
            AntigravityReadResult attempt = null;
            ReadQuota(poll, time, quotaInterval,
                delegate(CancellationToken token)
                {
                    attempt = antigravityCli.Query(store, token);
                    return attempt.Snapshot;
                },
                delegate
                {
                    antigravityAttempt = attempt ?? new AntigravityReadResult
                    {
                        Error = AntigravityReadError.Unavailable,
                        Finished = DateTimeOffset.UtcNow
                    };
                    if (antigravityAttempt.Snapshot != null)
                        poll.ResetRetry();
                    else if (antigravityAttempt.CanRetry)
                        poll.ScheduleRetry(clock.ElapsedMilliseconds, AntigravityRetryDelay);
                });
        }

        private async void ReadQuota(QuotaPoll poll, long time, int interval,
            Func<CancellationToken, QuotaSnapshot> reader, Action onComplete = null)
        {
            if (!poll.CanRead(time)) return;
            var request = new CancellationTokenSource();
            var token = request.Token;
            poll.Request = request;
            poll.Started(time, interval);
            QuotaSnapshot result = null;
            try { result = await Task.Run(() => reader(token), token); }
            catch (OperationCanceledException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            finally
            {
                poll.Request = null;
                bool canceled = request.IsCancellationRequested;
                request.Dispose();
                if (!disposed && poll.Active && !canceled)
                {
                    if (result != null) poll.Latest = result;
                    if (onComplete != null) onComplete();
                    UpdateUi();
                }
            }
        }

        private static QuotaSnapshot NewestSnapshot(QuotaSnapshot first, QuotaSnapshot second)
        {
            if (first == null) return second;
            if (second == null) return first;
            return second.Captured >= first.Captured ? second : first;
        }

        private void UpdateUi()
        {
            readings.Codex = codexPoll.Latest;
            readings.CodexStatus = codexIssue;
            if (readings.Codex == null && codexPoll.Request != null && codexIssue == null)
                readings.CodexStatus = "正在查询额度";
            readings.Antigravity = NewestSnapshot(antigravityCachePoll.Latest, antigravityCliPoll.Latest);
            readings.AntigravityStatus = null;
            if (antigravityAttempt != null && antigravityAttempt.Error != AntigravityReadError.None &&
                (readings.Antigravity == null || readings.Antigravity.Captured < antigravityAttempt.Finished))
                readings.AntigravityStatus = antigravityAttempt.Message + " · " + Board.QuotaTime(antigravityAttempt.Finished);
            else if (readings.Antigravity == null && antigravityCliPoll.Request != null)
                readings.AntigravityStatus = "正在获取额度";
            readings.StorageError = store.Error;
            string tooltip = "安比桌宠";
            if (readings.StorageError != null) tooltip += "\n同名数据目录不可写";
            if (tooltip.Length > 63) tooltip = tooltip.Substring(0, 63);
            if (!string.Equals(tooltip, tray.Text, StringComparison.Ordinal))
                tray.Text = tooltip;
            if (dashboard.Visible) dashboard.UpdateReadings(readings);
            if (pet != null && pet.Visible) pet.UpdateReadings(readings);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !disposed)
            {
                disposed = true;
                if (codexPoll.Request != null) codexPoll.Request.Cancel();
                if (antigravityCachePoll.Request != null) antigravityCachePoll.Request.Cancel();
                if (antigravityCliPoll.Request != null) antigravityCliPoll.Request.Cancel();
                timer.Dispose();
                fullscreenTimer.Dispose();
                dashboard.VisibleChanged -= MonitorVisibilityChanged;
                dashboard.MonitoringSuspended -= SuspendFrames;
                tray.Visible = false;
                tray.Dispose();
                menu.Dispose();
                applicationMenu.Dispose();
                control.DestroyHandle();
                if (taskToast != null) taskToast.Dispose();
                frameRate.Dispose();
                if (pet != null)
                {
                    pet.VisibleChanged -= MonitorVisibilityChanged;
                    pet.Dispose();
                }
                dashboard.Dispose();
                petActionMenu.Dispose();
                panelAnnouncementMenu.Dispose();
                icon.Dispose();
            }
            base.Dispose(disposing);
        }

        private sealed class QuotaPoll
        {
            internal bool Active;
            internal long Next;
            internal long LastAttempt = -1;
            internal CancellationTokenSource Request;
            internal QuotaSnapshot Latest;
            private bool retryUsed;
            private long retryDue;

            internal bool CanRead(long now) { return Active && Request == null && now >= Next; }

            internal void Started(long now, int interval)
            {
                LastAttempt = now;
                Next = now + interval;
                retryDue = 0;
            }

            internal void ScheduleRetry(long now, int delay)
            {
                if (retryUsed || now + delay >= Next) return;
                retryUsed = true;
                retryDue = now + delay;
                Next = retryDue;
            }

            internal void ResetRetry()
            {
                retryUsed = false;
                retryDue = 0;
            }

            internal void Reschedule(long now, int interval, bool refreshOnOpen)
            {
                if (!Active) return;
                bool dueOnOpen = refreshOnOpen && Request == null && now - LastAttempt >= QuotaSpacing;
                Next = LastAttempt < 0 || dueOnOpen ? now : LastAttempt + interval;
                if (retryDue != 0) Next = retryDue;
            }

            internal void Observe(bool active)
            {
                if (Active == active) return;
                Active = active;
                if (!active)
                {
                    Latest = null;
                    LastAttempt = -1;
                    ResetRetry();
                    if (Request != null) Request.Cancel();
                }
                Next = 0;
            }
        }

        private sealed class ControlWindow : NativeWindow
        {
            private readonly Action showPanel, showPet;

            internal ControlWindow(Action showPanel, Action showPet)
            {
                this.showPanel = showPanel;
                this.showPet = showPet;
                CreateHandle(new CreateParams { Caption = Program.ControlWindowName });
            }

            protected override void WndProc(ref Message message)
            {
                if (message.Msg == Program.ShowDashboard) showPanel();
                if (message.Msg == Program.ShowDesktopPet) showPet();
                if (message.Msg == 0x0010)
                {
                    Application.ExitThread();
                    return;
                }
                base.WndProc(ref message);
            }
        }
    }
}
