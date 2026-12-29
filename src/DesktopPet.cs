using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AnbyPet
{
    internal sealed class DesktopPet : Form
    {
        private static readonly Size BaseSize = new Size(210, 236);
        private readonly Action<PetDisplays.Display> showDetails;
        private readonly PetAnimation animation;
        private readonly PetFullBodyMotion motion;
        private readonly PetGaze gaze;
        private readonly PetDragMotion dragMotion;
        private readonly PetLoungeActivities loungeActivities;
        private readonly PetVignette vignette;
        private readonly Dictionary<PetExpression, Bitmap> artFrames = new Dictionary<PetExpression, Bitmap>();
        private readonly Dictionary<PetFullBodyPose, Bitmap> bodyFrames = new Dictionary<PetFullBodyPose, Bitmap>();
        private Rectangle? returnBounds;
        private Rectangle destinationArea, destinationObstacle;
        private Rectangle dragStart, gazeBounds;
        private Point? mouseDown;
        private PointF? dragGrip;
        private PetQuotaDisplay quotas;
        private readonly Dictionary<string, BurgerReading> currentBurgers = new Dictionary<string, BurgerReading>();
        private AiTaskRow[] taskRows = AiTaskMonitor.InitialRows;
        private double? burgerPercent, cachedBurgerPercent;
        private int cachedEdge, cachedBodyEdge;
        private readonly Random motionRandom = new Random();
        private Rectangle patrolOrigin;
        private IntPtr patrolMonitor;
        private int patrolHeading, homeWalkDistance, homeWalkPixels;
        private Rectangle vignetteOrigin;
        private IntPtr vignetteMonitor;
        private LayeredSurface surface;
        private QuotaPopup quotaPopup;
        private bool quotaPinned, hoverDismissed;
        private bool dragging, dragCanceled, rightPressed, drawingSprite, resourcesDisposed;
        private bool panelOpen, fullscreenActive, taskWaiting, taskWorking;

        internal event EventHandler PlacementChanged;

        internal DesktopPet(Action<PetDisplays.Display> showDetails)
        {
            this.showDetails = showDetails;
            gaze = new PetGaze(SampleGaze, RefreshPose);
            dragMotion = new PetDragMotion(DragPointer, DragPoseChanged);
            animation = new PetAnimation(AnimationPoseChanged);
            loungeActivities = new PetLoungeActivities(LoungeActivityChanged);
            vignette = new PetVignette(VignetteChanged);
            motion = new PetFullBodyMotion(MotionPoseChanged, PlanPatrol, PointerIsNear);
            motion.SettledOnLounge += loungeActivities.NotifySettled;
            Text = "安比";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = BaseSize;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var parameters = base.CreateParams;
                parameters.ExStyle |= 0x80000 | 0x80 | 0x8000000;
                return parameters;
            }
        }

        internal void Open()
        {
            using (PetDisplays.PhysicalCoordinates.Enter())
            {
                if (!IsHandleCreated)
                {
                    var display = PetDisplays.Primary();
                    if (display.Handle != IntPtr.Zero) Bounds = BottomLeftCorner(display, Rectangle.Empty);
                }
                if (Visible)
                {
                    ReconcileCanvas(true);
                    RefreshPose();
                }
                else Show();
                PetDisplays.RaiseWithoutActivation(Handle);
            }
        }

        internal void RestoreIfCovered(int ownProcess)
        {
            if (!Visible || !IsHandleCreated || dragging || drawingSprite || surface == null) return;
            var bounds = PetDisplays.WindowBounds(Handle);
            if (bounds.IsEmpty || surface.Size != bounds.Size) return;

            // Check opaque points on the head and body so the transparent margins do not count as occlusion.
            int x = bounds.Width / 2;
            for (int height = 4; height <= 7; height++)
            {
                int y = bounds.Height * height / 10;
                if (surface.Bitmap.GetPixel(x, y).A < 224) continue;
                var point = new Point(bounds.Left + x, bounds.Top + y);
                if (!PetDisplays.CoveredByNormalWindow(point, ownProcess)) continue;
                PetDisplays.RaiseWithoutActivation(Handle);
                return;
            }
        }

        internal void NotifyTaskCompleted()
        {
            vignette.Cancel();
            motion.Complete();
        }

        internal void NotifyTaskFailed()
        {
            vignette.Cancel();
            motion.Fail();
        }

        internal void SetAutoPatrol(bool enabled)
        {
            motion.SetPatrolEnabled(enabled);
        }

        internal void SetPanelOpen(bool value)
        {
            if (panelOpen == value) return;
            panelOpen = value;
            SyncMotion();
        }

        internal void SetFullscreenActive(bool value)
        {
            if (fullscreenActive == value) return;
            fullscreenActive = value;
            SyncMotion();
        }

        internal bool PreviewPatrol()
        {
            vignette.Cancel();
            return motion.StartPatrol();
        }

        internal bool PreviewLoungeAction(PetLoungeAction action)
        {
            vignette.Cancel();
            return !MotionBlocked && motion.PrepareLoungePreview() && loungeActivities.Preview(action, burgerPercent);
        }

        internal bool PreviewVignette(PetVignetteKind kind)
        {
            return PreviewVignetteCore(kind, null);
        }

        private bool PreviewVignetteCore(PetVignetteKind kind, bool? crash)
        {
            if (!Visible || !IsHandleCreated || InteractionBlocked || taskWaiting || resourcesDisposed)
                return false;
            vignette.Cancel();
            using (PetDisplays.PhysicalCoordinates.Enter())
            {
                var bounds = PetDisplays.WindowBounds(Handle);
                var display = PetDisplays.ForBounds(bounds);
                var work = display.WorkArea;
                if (display.Handle == IntPtr.Zero || bounds.IsEmpty || !work.Contains(bounds)) return false;

                if (kind == PetVignetteKind.Encounter)
                {
                    vignette.Start(kind);
                    return vignette.Active;
                }
                vignetteOrigin = bounds;
                vignetteMonitor = display.Handle;
                double scale = (double)bounds.Width / BaseSize.Width;
                return vignette.TryStartFlight(kind, bounds, work, scale, crash ?? motionRandom.Next(16) == 0);
            }
        }

        internal bool ReturnToPatrolLane()
        {
            vignette.Cancel();
            if (MotionBlocked || !Visible || !IsHandleCreated) return false;
            motion.Interact();
            using (PetDisplays.PhysicalCoordinates.Enter())
            {
                var bounds = PetDisplays.WindowBounds(Handle);
                var display = PetDisplays.ForBounds(bounds);
                if (bounds.IsEmpty || display.Handle == IntPtr.Zero) return false;
                int inset = Scaled(16, (double)bounds.Width / BaseSize.Width);
                var position = new Point(bounds.Left, display.WorkArea.Bottom - bounds.Height - inset);
                return DrawSprite(PetDisplays.Fit(display.WorkArea, position, bounds.Size));
            }
        }

        private bool InteractionBlocked
        {
            get
            {
                return dragging || dragMotion.Active || mouseDown.HasValue || rightPressed || panelOpen || fullscreenActive ||
                    (quotaPopup != null && quotaPopup.Visible);
            }
        }

        private bool MotionBlocked { get { return InteractionBlocked || vignette.Active; } }

        private void SyncMotion()
        {
            if (resourcesDisposed) return;
            if (InteractionBlocked && vignette.Active) vignette.Cancel();
            motion.SetInteractionBlocked(MotionBlocked);
            SyncLoungeActivities();
            SyncLocalAnimation();
            if (SyncGaze()) RefreshPose();
        }

        private void SyncLocalAnimation()
        {
            animation.SetActive(Visible && IsHandleCreated && !MotionBlocked && !loungeActivities.IsPlaying &&
                motion.Pose == PetFullBodyPose.None);
        }

        private void SyncLoungeActivities()
        {
            loungeActivities.UpdateEnvironment(Visible && IsHandleCreated && !MotionBlocked,
                motion.Pose, taskWaiting, taskWorking);
        }

        private bool PointerIsNear()
        {
            if (!Visible || !IsHandleCreated) return false;
            using (PetDisplays.PhysicalCoordinates.Enter())
            {
                var bounds = PetDisplays.WindowBounds(Handle);
                var work = PetDisplays.ForBounds(bounds).WorkArea;
                int margin = Scaled(10, (double)bounds.Width / BaseSize.Width);
                bounds.Inflate(margin, margin);
                return Rectangle.Intersect(bounds, work).Contains(Cursor.Position);
            }
        }

        private int[] PlanPatrol()
        {
            if (MotionBlocked || !Visible || !IsHandleCreated) return null;
            using (PetDisplays.PhysicalCoordinates.Enter())
            {
                var bounds = PetDisplays.WindowBounds(Handle);
                var display = PetDisplays.ForBounds(bounds);
                var work = display.WorkArea;
                if (display.Handle == IntPtr.Zero || bounds.IsEmpty || !work.Contains(bounds)) return null;
                double scale = (double)bounds.Width / BaseSize.Width;
                if (work.Bottom - bounds.Bottom > Scaled(34, scale)) return null;
                int reach = Scaled(480, scale);
                int left = Math.Max(work.Left, bounds.Left - reach);
                int right = Math.Min(work.Right - bounds.Width, bounds.Left + reach);
                Point pointer = Cursor.Position;
                int margin = Scaled(10, scale);
                if (work.Contains(pointer) && pointer.Y >= bounds.Top - margin && pointer.Y < bounds.Bottom + margin)
                {
                    if (pointer.X < bounds.Left - margin) left = Math.Max(left, pointer.X + margin + 1);
                    else if (pointer.X >= bounds.Right + margin) right = Math.Min(right, pointer.X - bounds.Width - margin);
                    else return null;
                }

                int leftRoom = (int)Math.Floor((bounds.Left - left) / scale);
                int rightRoom = (int)Math.Floor((right - bounds.Left) / scale);
                int direction = patrolHeading;
                if (direction == 0 || (direction < 0 ? leftRoom : rightRoom) < 160)
                    direction = rightRoom >= leftRoom ? 1 : -1;
                int room = direction < 0 ? leftRoom : rightRoom;
                if (room < 24) return null;
                int furthest = motionRandom.Next(Math.Min(160, room), room + 1);
                const int stopSpacing = 46;
                int stops = Math.Min(motionRandom.Next(1, 4), Math.Max(1, furthest / stopSpacing));
                var route = new int[stops + 1];
                int previous = 0;
                for (int i = 0; i < stops - 1; i++)
                {
                    previous = motionRandom.Next(previous + stopSpacing, furthest - (stops - i - 1) * stopSpacing + 1);
                    route[i] = direction * previous;
                }
                route[stops - 1] = direction * furthest;
                route[stops] = 0;

                patrolOrigin = bounds;
                patrolMonitor = display.Handle;
                patrolHeading = -direction;
                homeWalkDistance = homeWalkPixels = 0;
                return route;
            }
        }

        private void MotionPoseChanged()
        {
            if (resourcesDisposed || !Visible || !IsHandleCreated) return;
            SyncLoungeActivities();
            SyncLocalAnimation();
            SyncGaze();
            using (PetDisplays.PhysicalCoordinates.Enter())
            {
                var bounds = PetDisplays.WindowBounds(Handle);
                if (motion.IsWalking)
                {
                    var display = PetDisplays.ForBounds(bounds);
                    double scale = (double)patrolOrigin.Width / BaseSize.Width;
                    double travel = homeWalkDistance != 0
                        ? homeWalkPixels * ((double)motion.Travel / homeWalkDistance) : motion.Travel * scale;
                    var destination = patrolOrigin;
                    destination.X += (int)Math.Round(travel, MidpointRounding.AwayFromZero);
                    if (display.Handle != patrolMonitor || bounds.Size != patrolOrigin.Size ||
                        !display.WorkArea.Contains(patrolOrigin) || !display.WorkArea.Contains(destination))
                    {
                        motion.Interact();
                        return;
                    }
                    bounds = destination;
                }
                DrawSprite(bounds);
            }
        }

        private void AnimationPoseChanged()
        {
            SyncGaze();
            RefreshPose();
        }

        private void LoungeActivityChanged()
        {
            if (resourcesDisposed || !Visible || !IsHandleCreated) return;
            SyncLocalAnimation();
            SyncGaze();
            RefreshPose();
        }

        private void VignetteChanged()
        {
            if (resourcesDisposed || !Visible || !IsHandleCreated) return;
            SyncMotion();
            bool landed = !vignette.Active && vignette.Progress >= 1f && !InteractionBlocked && !taskWaiting;
            if (vignette.Kind == PetVignetteKind.Encounter || (!vignette.Active && !landed))
            {
                RefreshPose();
                return;
            }

            using (PetDisplays.PhysicalCoordinates.Enter())
            {
                var bounds = PetDisplays.WindowBounds(Handle);
                var display = PetDisplays.ForBounds(bounds);
                var target = vignetteOrigin;
                var offset = vignette.FlightOffset;
                target.Offset(offset.X, offset.Y);
                if (display.Handle != vignetteMonitor || bounds.Size != vignetteOrigin.Size ||
                    !display.WorkArea.Contains(vignetteOrigin) || !display.WorkArea.Contains(target))
                {
                    vignette.Cancel();
                    if (landed) RefreshPose();
                    return;
                }

                if (landed && vignette.EndedInCrash && (bounds == target || DrawSprite(target)) &&
                    BeginCrashWalk(target, display.Handle)) return;
                DrawSprite(target);
            }
        }

        private bool BeginCrashWalk(Rectangle landing, IntPtr monitor)
        {
            int displacement = vignetteOrigin.X - landing.X;
            if (displacement == 0) return false;
            patrolOrigin = landing;
            patrolMonitor = monitor;
            homeWalkPixels = displacement;
            double scale = (double)landing.Width / BaseSize.Width;
            homeWalkDistance = Math.Sign(displacement) * Math.Max(1, (int)Math.Round(Math.Abs(displacement) / scale));
            return motion.StartWalkHome(homeWalkDistance);
        }

        private static Point DragPointer()
        {
            using (PetDisplays.PhysicalCoordinates.Enter()) return Cursor.Position;
        }

        private void DragPoseChanged()
        {
            if (!dragMotion.Active) SyncMotion();
            RefreshPose();
        }

        private bool SyncGaze()
        {
            if (!Visible || !IsHandleCreated || dragging || dragMotion.Active || rightPressed || panelOpen ||
                vignette.Active || loungeActivities.IsPlaying ||
                motion.Pose != PetFullBodyPose.None)
                return gaze.SetActive(false);
            if (animation.Expression == PetExpression.Neutral) return gaze.SetActive(true);

            gaze.PauseForExpression();
            return false;
        }

        private PointF SampleGaze()
        {
            using (PetDisplays.PhysicalCoordinates.Enter())
            {
                gazeBounds = PetDisplays.WindowBounds(Handle);
                var monitor = PetDisplays.ForBounds(gazeBounds);
                var pointer = Cursor.Position;
                var relative = new Point(pointer.X - gazeBounds.Left, pointer.Y - gazeBounds.Top);
                loungeActivities.FootNear(monitor.Bounds.Contains(pointer) && AtLoungeFoot(relative, gazeBounds.Size));
                return loungeActivities.IsPlaying ? PointF.Empty : PetGaze.TargetFor(gazeBounds, monitor.Bounds, pointer);
            }
        }

        private static bool AtLoungeFoot(Point position, Size size)
        {
            int edge = Math.Min(size.Width, size.Height);
            if (edge <= 0) return false;
            double x = (position.X - (size.Width - edge) / 2) / (double)edge;
            double y = position.Y / (double)edge;
            return x >= 0.74 && x < 1d && y >= 0.70 && y < 0.97;
        }

        private void RefreshPose()
        {
            if (resourcesDisposed || drawingSprite || !Visible || !IsHandleCreated) return;
            using (PetDisplays.PhysicalCoordinates.Enter())
                DrawSprite(PetDisplays.WindowBounds(Handle), !dragging);
        }

        internal void UpdateReadings(PanelData readings)
        {
            var now = DateTimeOffset.Now;
            var lastQuota = quotas;
            quotas = new PetQuotaDisplay(readings, now);
            bool taskStatusChanged = !taskRows.SequenceEqual(readings.TaskRows);
            taskRows = readings.TaskRows;
            if (quotaPopup != null && quotaPopup.Visible &&
                (taskStatusChanged || lastQuota == null || !lastQuota.FiveHourRows.SequenceEqual(quotas.FiveHourRows)))
                ShowQuotaHint();

            var nextBurgerPercent = quotas.BurgerPercent;
            bool changed = burgerPercent != nextBurgerPercent;
            burgerPercent = nextBurgerPercent;
            animation.SetFoodAvailable(burgerPercent.GetValueOrDefault() > 0);
            bool previousWaiting = taskWaiting;
            taskWorking = taskRows.Any(row => row.Active);
            taskWaiting = taskRows.Any(row => row.Attention);
            if (taskWaiting && !previousWaiting) vignette.Cancel();
            motion.SetStatus(taskWorking, taskWaiting);
            SyncLoungeActivities();
            var burger = quotas.Burger;
            if (burger.Current)
            {
                BurgerReading previous;
                if (!currentBurgers.TryGetValue(burger.Name, out previous) || burger.Captured > previous.Captured)
                {
                    currentBurgers[burger.Name] = burger;
                    if (burger.Replenishes(previous)) loungeActivities.NotifyRestock(burger.Percent);
                }
            }
            if (changed) RefreshPose();
        }

        internal void PlaceForFullscreen(PetDisplays.Display secondary, Rectangle occupied)
        {
            if (!Visible || dragging) return;
            if (secondary.Handle != IntPtr.Zero)
            {
                if (returnBounds.HasValue && destinationArea == secondary.WorkArea && destinationObstacle == occupied) return;
                var previous = returnBounds ?? PetDisplays.WindowBounds(Handle);
                if (!previous.IsEmpty && DrawSprite(BottomLeftCorner(secondary, occupied)))
                {
                    returnBounds = previous;
                    destinationArea = secondary.WorkArea;
                    destinationObstacle = occupied;
                }
            }
            else if (returnBounds.HasValue)
            {
                var previous = returnBounds.Value;
                var display = PetDisplays.ForBounds(previous);
                if (display.Handle != IntPtr.Zero &&
                    DrawSprite(PetDisplays.Fit(display.WorkArea, previous.Location, SpriteSize(display.WorkArea, display.Scale()))))
                    returnBounds = null;
            }
        }

        private static Rectangle BottomLeftCorner(PetDisplays.Display display, Rectangle occupied)
        {
            var work = display.WorkArea;
            double scale = display.Scale();
            var size = SpriteSize(work, scale);
            int inset = Scaled(16, scale);
            return PetDisplays.BottomLeft(work, size, inset, occupied);
        }

        private static Size SpriteSize(Rectangle work, double scale)
        {
            scale = Math.Min(scale, Math.Min((double)work.Width / BaseSize.Width, (double)work.Height / BaseSize.Height));
            return new Size(Scaled(BaseSize.Width, scale), Scaled(BaseSize.Height, scale));
        }

        private void ReconcileCanvas(bool fitAfterDrag = false)
        {
            if (!IsHandleCreated || !Visible || WindowState == FormWindowState.Minimized ||
                drawingSprite || dragging || resourcesDisposed) return;
            using (PetDisplays.PhysicalCoordinates.Enter())
            {
                var bounds = PetDisplays.WindowBounds(Handle);
                var display = PetDisplays.ForBounds(bounds);
                if (bounds.IsEmpty || display.Handle == IntPtr.Zero) return;

                var size = SpriteSize(display.WorkArea, PetDisplays.WindowScale(Handle));
                if (bounds.Size != size || (fitAfterDrag && !display.WorkArea.Contains(bounds)))
                    DrawSprite(PetDisplays.Fit(display.WorkArea, bounds.Location, size));
            }
        }

        private static int Scaled(int value, double scale)
        {
            return Math.Max(1, (int)Math.Round(value * scale, MidpointRounding.AwayFromZero));
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            DrawSprite(PetDisplays.WindowBounds(Handle));
            if (motion != null && !resourcesDisposed)
            {
                motion.SetActive(Visible);
                SyncMotion();
            }
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (dragMotion != null && !resourcesDisposed) ResetDrag();
            if (motion != null && !resourcesDisposed) motion.SetActive(false);
            if (vignette != null && !resourcesDisposed) vignette.Cancel();
            if (loungeActivities != null && !resourcesDisposed)
                loungeActivities.UpdateEnvironment(false, PetFullBodyPose.None, taskWaiting, taskWorking);
            if (gaze != null && !resourcesDisposed) gaze.SetActive(false);
            base.OnHandleDestroyed(e);
        }

        private bool DrawSprite(Rectangle bounds, bool moveWindow = true)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0 || resourcesDisposed || drawingSprite) return false;
            drawingSprite = true;
            try
            {
                bool gazePositionCurrent = bounds == gazeBounds;
                if (!gazePositionCurrent && !gaze.Offset.IsEmpty) gaze.Clear();
                int edge = Math.Min(bounds.Width, bounds.Height);
                int left = (bounds.Width - edge) / 2;
                var pose = motion.Pose;
                PointF turn = gazePositionCurrent ? gaze.Offset : PointF.Empty;
                if (pose == PetFullBodyPose.None) turn.Y += animation.BiteDip;
                if (surface == null || surface.Size != bounds.Size)
                {
                    var next = LayeredSurface.Create(bounds.Size);
                    if (next == null) return false;
                    if (surface != null) surface.Dispose();
                    surface = next;
                }
                using (var paint = Graphics.FromImage(surface.Bitmap))
                {
                    paint.Clear(Color.Transparent);
                    bool seated = pose == PetFullBodyPose.None || pose == PetFullBodyPose.Sleep || pose == PetFullBodyPose.Wake;
                    var body = seated ? null : FullBodyForFrame(edge, pose);
                    if (dragMotion.Active)
                        DrawDraggedArtwork(paint, edge, left);
                    else if (vignette.Active)
                    {
                        var state = paint.Save();
                        try
                        {
                            paint.SetClip(new Rectangle(left, 0, edge, edge), CombineMode.Intersect);
                            paint.TranslateTransform(left, 0);
                            vignette.Draw(paint, edge);
                        }
                        finally { paint.Restore(state); }
                    }
                    else if (body != null)
                    {
                        float cushionOpacity = motion.LoungeCushionOpacity;
                        if (cushionOpacity > 0)
                        {
                            var state = paint.Save();
                            try
                            {
                                paint.TranslateTransform(left, 0);
                                PetArtwork.DrawLoungeCushion(paint, edge, cushionOpacity);
                            }
                            finally { paint.Restore(state); }
                        }
                        if (motion.FacingLeft)
                        {
                            var state = paint.Save();
                            try
                            {
                                paint.TranslateTransform(left + edge, 0);
                                paint.ScaleTransform(-1, 1);
                                paint.DrawImageUnscaled(body, 0, 0);
                            }
                            finally { paint.Restore(state); }
                        }
                        else paint.DrawImageUnscaled(body, left, 0);
                    }
                    else
                    {
                        var state = paint.Save();
                        try
                        {
                            paint.SetClip(new Rectangle(left, 0, edge, edge), CombineMode.Intersect);
                            paint.TranslateTransform(left, 0);
                            if (!loungeActivities.IsPlaying ||
                                !loungeActivities.Draw(paint, edge, graphics => DrawLoungeIdle(graphics, edge, turn)))
                                DrawLoungeIdle(paint, edge, turn);
                        }
                        finally { paint.Restore(state); }
                    }
                }
                return surface.Update(Handle, bounds.Location, moveWindow);
            }
            finally { drawingSprite = false; }
        }

        private void DrawLoungeIdle(Graphics paint, int edge, PointF turn)
        {
            if (motion.Pose == PetFullBodyPose.None && !loungeActivities.RestingFace && !turn.IsEmpty)
                PetArtwork.DrawSeated(paint, edge, burgerPercent, animation.Expression, turn);
            else paint.DrawImageUnscaled(ArtworkForFrame(edge), 0, 0);
        }

        private void DrawDraggedArtwork(Graphics paint, int edge, int left)
        {
            float x = dragMotion.Grip.X * edge;
            float y = dragMotion.Grip.Y * edge;
            float lift = dragMotion.Lift;
            float scale = 1 - Math.Max(0f, lift) * 0.025f;
            var saved = paint.Save();
            try
            {
                paint.SetClip(new Rectangle(left, 0, edge, edge), CombineMode.Intersect);
                paint.InterpolationMode = InterpolationMode.HighQualityBicubic;
                paint.PixelOffsetMode = PixelOffsetMode.Half;
                paint.TranslateTransform(left + x, y - edge * 0.022f * lift);
                paint.RotateTransform(dragMotion.Lean);
                paint.ScaleTransform(scale, scale);
                paint.TranslateTransform(-x, -y);
                paint.DrawImage(ArtworkForFrame(edge), new Rectangle(0, 0, edge, edge));
            }
            finally { paint.Restore(saved); }
        }

        private Bitmap ArtworkForFrame(int edge)
        {
            bool sleeping = motion.Pose == PetFullBodyPose.Sleep || loungeActivities.RestingFace;
            double? percent = sleeping ? 0d : burgerPercent;
            if (cachedEdge != edge || cachedBurgerPercent != percent)
            {
                ClearArtFrames();
                cachedEdge = edge;
                cachedBurgerPercent = percent;
            }
            PetExpression expression = sleeping ? PetExpression.BlinkClosed : animation.Expression;
            Bitmap artwork;
            if (!artFrames.TryGetValue(expression, out artwork))
            {
                artwork = PetArtwork.Render(edge, percent, expression);
                artFrames.Add(expression, artwork);
            }
            return artwork;
        }

        private Bitmap FullBodyForFrame(int edge, PetFullBodyPose pose)
        {
            if (cachedBodyEdge != edge)
            {
                ClearBodyFrames();
                cachedBodyEdge = edge;
            }
            Bitmap artwork;
            if (!bodyFrames.TryGetValue(pose, out artwork))
            {
                artwork = PetArtwork.RenderFullBody(edge, pose);
                bodyFrames.Add(pose, artwork);
            }
            return artwork;
        }

        private void ClearBodyFrames()
        {
            foreach (var frame in bodyFrames.Values)
                if (frame != null) frame.Dispose();
            bodyFrames.Clear();
        }

        private void ClearArtFrames()
        {
            foreach (var artwork in artFrames.Values) artwork.Dispose();
            artFrames.Clear();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            bool interruptedSettle = !dragging && dragMotion.Active;
            if (interruptedSettle) dragMotion.Reset();
            if (e.Button == MouseButtons.Left) mouseDown = e.Location;
            if (e.Button == MouseButtons.Right) rightPressed = true;
            motion.Interact();
            SyncMotion();
            if (interruptedSettle) RefreshPose();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (Capture || !rightPressed || resourcesDisposed) return;
            rightPressed = false;
            SyncMotion();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            if (!vignette.Active && !motion.IsWalkingHome) motion.Interact();
        }

        protected override void OnMouseHover(EventArgs e)
        {
            base.OnMouseHover(e);
            if (!vignette.Active && !motion.IsWalkingHome && !hoverDismissed && !dragging && !mouseDown.HasValue)
                ShowQuotaHint();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            loungeActivities.FootNear(false);
            hoverDismissed = false;
            if (!quotaPinned) CloseQuotaHint();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (e.Button == MouseButtons.None) loungeActivities.FootNear(AtLoungeFoot(e.Location, ClientSize));
            if (e.Button != MouseButtons.Left || !mouseDown.HasValue) return;
            var press = mouseDown.Value;
            var drag = SystemInformation.DragSize;
            if (Math.Abs(press.X - e.X) < drag.Width / 2 && Math.Abs(press.Y - e.Y) < drag.Height / 2) return;
            mouseDown = null;
            CloseQuotaHint();
            Capture = false;
            var screen = PointToScreen(e.Location);
            int position = (screen.Y & 0xffff) << 16 | (screen.X & 0xffff);
            const int nonClientLeftDown = 0x00A1;
            const int caption = 2;
            int edge = Math.Max(1, Math.Min(ClientSize.Width, ClientSize.Height));
            int artLeft = (ClientSize.Width - edge) / 2;
            dragGrip = new PointF((float)(press.X - artLeft) / edge, (float)press.Y / edge);
            try { SendMessage(Handle, nonClientLeftDown, new IntPtr(caption), new IntPtr(position)); }
            finally { dragGrip = null; }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Right)
            {
                try
                {
                    if (!dragging && ClientRectangle.Contains(e.Location))
                    {
                        PetDisplays.Display display;
                        using (PetDisplays.PhysicalCoordinates.Enter())
                            display = PetDisplays.ForBounds(PetDisplays.WindowBounds(Handle));
                        hoverDismissed = true;
                        showDetails(display);
                    }
                }
                finally
                {
                    rightPressed = false;
                    SyncMotion();
                }
                return;
            }
            if (e.Button != MouseButtons.Left || !mouseDown.HasValue) return;
            mouseDown = null;
            if (!ClientRectangle.Contains(e.Location))
            {
                SyncMotion();
                return;
            }
            if (quotaPinned)
            {
                CloseQuotaHint();
                hoverDismissed = ClientRectangle.Contains(PointToClient(Cursor.Position));
            }
            else
            {
                quotaPinned = true;
                ShowQuotaHint();
            }
            SyncMotion();
        }

        private void ShowQuotaHint()
        {
            if (!Visible || quotas == null) return;
            using (PetDisplays.PhysicalCoordinates.Enter())
            {
                var bounds = PetDisplays.WindowBounds(Handle);
                var display = PetDisplays.ForBounds(bounds);
                if (display.Handle == IntPtr.Zero || bounds.IsEmpty) return;
                if (quotaPopup == null) quotaPopup = new QuotaPopup();
                var before = TaskNoticeObstacle;
                quotaPopup.ShowNear(this, bounds, display.WorkArea, (double)bounds.Width / BaseSize.Width,
                    taskRows, quotas.FiveHourRows, quotaPinned);
                SyncMotion();
                if (TaskNoticeObstacle != before) NotifyPlacementChanged();
            }
        }

        internal Rectangle TaskNoticeObstacle
        {
            get { return quotaPopup != null && quotaPopup.Visible ? PetDisplays.WindowBounds(quotaPopup.Handle) : Rectangle.Empty; }
        }

        internal void CloseQuotaHint()
        {
            quotaPinned = false;
            if (quotaPopup != null && quotaPopup.Visible)
            {
                quotaPopup.Hide();
                SyncMotion();
                NotifyPlacementChanged();
            }
        }

        private void NotifyPlacementChanged()
        {
            var handler = PlacementChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            if (!Visible)
            {
                if (dragMotion != null && !resourcesDisposed) ResetDrag();
                if (vignette != null && !resourcesDisposed) vignette.Cancel();
                CloseQuotaHint();
                hoverDismissed = false;
                mouseDown = null;
                rightPressed = false;
            }
            base.OnVisibleChanged(e);
            if (motion != null && !resourcesDisposed)
            {
                motion.SetActive(Visible && IsHandleCreated);
                SyncMotion();
                if (Visible)
                {
                    ReconcileCanvas();
                    RefreshPose();
                }
            }
            NotifyPlacementChanged();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (motion != null) ReconcileCanvas();
        }

        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);
            if (gaze != null && !resourcesDisposed && !drawingSprite && gaze.Clear()) RefreshPose();
            if (quotaPopup != null && quotaPopup.Visible)
            {
                if (quotaPinned) ShowQuotaHint();
                else CloseQuotaHint();
            }
            NotifyPlacementChanged();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !resourcesDisposed)
            {
                resourcesDisposed = true;
                motion.Dispose();
                animation.Dispose();
                gaze.Dispose();
                dragMotion.Dispose();
                loungeActivities.Dispose();
                vignette.Dispose();
                if (quotaPopup != null) quotaPopup.Dispose();
                ClearArtFrames();
                ClearBodyFrames();
                if (surface != null) surface.Dispose();
            }
            base.Dispose(disposing);
        }

        private sealed class QuotaPopup : Form
        {
            private const int HeaderHeight = 38;
            private const int TaskLineHeight = 25;
            private const int QuotaHeadingHeight = 30;
            private AiTaskRow[] tasks = AiTaskMonitor.InitialRows;
            private FiveHourQuota[] rows = new FiveHourQuota[0];
            private double scale = 1;
            private bool pinned;

            internal QuotaPopup()
            {
                Text = "安比任务与额度";
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                ShowInTaskbar = false;
                AutoScaleMode = AutoScaleMode.None;
                TopMost = true;
                BackColor = Board.Canvas;
                AccessibleName = Text;
                DoubleBuffered = true;
            }

            protected override bool ShowWithoutActivation { get { return true; } }

            protected override CreateParams CreateParams
            {
                get
                {
                    var parameters = base.CreateParams;
                    parameters.ExStyle |= 0x80 | 0x8000000;
                    return parameters;
                }
            }

            internal void ShowNear(Form owner, Rectangle ownerBounds, Rectangle work, double newScale,
                AiTaskRow[] taskValues, FiveHourQuota[] values, bool fixedOpen)
            {
                bool scaleChanged = scale != newScale;
                scale = newScale;
                tasks = taskValues;
                rows = values;
                pinned = fixedOpen;
                AccessibleDescription = string.Join("\n", tasks.Select(task => task.Name + " " + task.Status)
                    .Concat(rows.Select(row => row.Name + " " + row.Remaining + " " + row.Note)));
                int gap = Pixels(8);
                int height = Pixels(HeaderHeight) + tasks.Length * Pixels(TaskLineHeight) + Pixels(QuotaHeadingHeight) +
                    rows.Sum(row => Pixels(RowHeight(row))) + Pixels(9);
                var size = new Size(Math.Min(Pixels(288), work.Width), Math.Min(height, work.Height));
                if (scaleChanged || size != Size || Region == null)
                {
                    using (var outline = CardOutline(new Rectangle(Point.Empty, size)))
                    {
                        var old = Region;
                        Region = new Region(outline);
                        if (old != null) old.Dispose();
                    }
                }

                int x = ownerBounds.Right + gap;
                int y = ownerBounds.Top + gap;
                if (x + size.Width > work.Right) x = ownerBounds.Left - size.Width - gap;
                if (x < work.Left)
                {
                    x = ownerBounds.Left;
                    y = ownerBounds.Top - size.Height - gap;
                    if (y < work.Top) y = ownerBounds.Bottom + gap;
                }
                Bounds = PetDisplays.Fit(work, new Point(x, y), size);
                if (!Visible) Show(owner);
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                var paint = e.Graphics;
                paint.SmoothingMode = SmoothingMode.AntiAlias;
                int side = Pixels(13);
                int width = ClientSize.Width - 2 * side;
                if (width <= 0) return;
                using (var outline = CardOutline(new Rectangle(0, 0, ClientSize.Width - 1, ClientSize.Height - 1)))
                using (var border = new Pen(Board.Divider))
                using (var accent = new SolidBrush(Board.Lime))
                using (var track = new SolidBrush(Board.Surface))
                using (var title = PopupFont(15, FontStyle.Bold))
                using (var name = PopupFont(13, FontStyle.Regular))
                using (var note = PopupFont(11, FontStyle.Regular))
                using (var amount = PopupFont(18, FontStyle.Bold))
                {
                    paint.DrawPath(border, outline);
                    paint.FillRectangle(accent, side, Pixels(13), Pixels(3), Pixels(12));
                    var header = new Rectangle(side + Pixels(10), 0, width - Pixels(10), Pixels(HeaderHeight));
                    Board.Draw(paint, "任务状态", title, Board.Ink, header);
                    if (pinned) Board.Draw(paint, "已固定", note, Board.Muted, header, true);
                    paint.DrawLine(border, side, Pixels(HeaderHeight) - 1, side + width, Pixels(HeaderHeight) - 1);

                    int top = Pixels(HeaderHeight);
                    foreach (var task in tasks)
                    {
                        int line = Pixels(TaskLineHeight);
                        var taskArea = new Rectangle(side, top, width, line);
                        Board.Draw(paint, task.Name, name, Board.Ink, taskArea);
                        Board.Draw(paint, task.Status, name,
                            task.Attention ? Board.Amber : task.Active ? Board.Lime : Board.Muted, taskArea, true);
                        top += line;
                    }
                    paint.DrawLine(border, side, top, side + width, top);
                    Board.Draw(paint, "5 小时额度", title, Board.Ink, new Rectangle(side, top, width, Pixels(QuotaHeadingHeight)));
                    top += Pixels(QuotaHeadingHeight);
                    foreach (var row in rows)
                    {
                        int rowHeight = Pixels(RowHeight(row));
                        int valueWidth = Pixels(85);
                        Board.Draw(paint, row.Name, name, Board.Ink,
                            new Rectangle(side, top + Pixels(6), width - valueWidth, Pixels(22)));
                        Board.Draw(paint, row.Remaining, row.Percent.HasValue ? amount : name,
                            row.Percent.HasValue ? Board.Lime : Board.Muted,
                            new Rectangle(side + width - valueWidth, top + Pixels(4), valueWidth, Pixels(26)), true);
                        if (!string.IsNullOrEmpty(row.Note))
                            Board.Draw(paint, row.Note, note, Board.Muted,
                                new Rectangle(side, top + Pixels(28), width, Pixels(13)));
                        if (row.Percent.HasValue)
                        {
                            int line = top + rowHeight - Pixels(4);
                            paint.FillRectangle(track, side, line, width, Pixels(2));
                            int fill = (int)Math.Round(width * Math.Max(0, Math.Min(100, row.Percent.Value)) / 100);
                            paint.FillRectangle(accent, side, line, fill, Pixels(2));
                        }
                        top += rowHeight;
                    }
                }
            }

            private static int RowHeight(FiveHourQuota row)
            {
                return row.Percent.HasValue ? 51 : string.IsNullOrEmpty(row.Note) ? 34 : 44;
            }

            private int Pixels(int value) { return Scaled(value, scale); }

            private Font PopupFont(int size, FontStyle style)
            {
                return new Font("Segoe UI", (float)(size * scale), style, GraphicsUnit.Pixel);
            }

            private GraphicsPath CardOutline(Rectangle bounds)
            {
                int arc = Math.Max(1, Math.Min(Pixels(24), Math.Min(bounds.Width, bounds.Height)));
                var path = new GraphicsPath();
                path.AddArc(bounds.Left, bounds.Top, arc, arc, 180, 90);
                path.AddArc(bounds.Right - arc, bounds.Top, arc, arc, 270, 90);
                path.AddArc(bounds.Right - arc, bounds.Bottom - arc, arc, arc, 0, 90);
                path.AddArc(bounds.Left, bounds.Bottom - arc, arc, arc, 90, 90);
                path.CloseFigure();
                return path;
            }
        }

        protected override void WndProc(ref Message message)
        {
            const int cancelMode = 0x001F;
            const int dpiChanged = 0x02E0;
            const int enterSizeMove = 0x0231;
            const int exitSizeMove = 0x0232;
            if (message.Msg == dpiChanged)
            {
                if (!drawingSprite && !resourcesDisposed && IsHandleCreated && message.LParam != IntPtr.Zero)
                {
                    using (PetDisplays.PhysicalCoordinates.Enter())
                    {
                        var suggested = (PetDisplays.NativeRect)Marshal.PtrToStructure(message.LParam, typeof(PetDisplays.NativeRect));
                        var bounds = suggested.ToRectangle();
                        var display = PetDisplays.ForBounds(bounds);
                        if (display.Handle != IntPtr.Zero)
                        {
                            int dpi = (int)(message.WParam.ToInt64() & 0xffff);
                            double scale = dpi == 0 ? PetDisplays.WindowScale(Handle) : dpi / 96.0;
                            // The suggested size is relative to the old HWND and can carry forward a stale scale.
                            var size = SpriteSize(display.WorkArea, scale);
                            gaze.Clear();
                            if (dragging)
                            {
                                dragMotion.SetScale((double)size.Width / BaseSize.Width);
                                DrawSprite(new Rectangle(bounds.Location, size));
                            }
                            else DrawSprite(PetDisplays.Fit(display.WorkArea, bounds.Location, size));
                        }
                    }
                }
                return;
            }
            if (message.Msg == enterSizeMove && !dragging && Visible && !resourcesDisposed)
            {
                dragging = true;
                dragCanceled = false;
                using (PetDisplays.PhysicalCoordinates.Enter())
                    dragStart = PetDisplays.WindowBounds(Handle);
                var grip = dragGrip ?? new PointF(0.52f, 0.43f);
                grip.X = Math.Max(0.16f, Math.Min(0.84f, grip.X));
                grip.Y = Math.Max(0.16f, Math.Min(0.84f, grip.Y));
                dragMotion.Begin(grip, (double)dragStart.Width / BaseSize.Width);
                SyncMotion();
                RefreshPose();
            }
            if (message.Msg == cancelMode)
            {
                if (dragging)
                {
                    dragCanceled = true;
                    dragMotion.Reset();
                    RefreshPose();
                }
                mouseDown = null;
                rightPressed = false;
                SyncMotion();
            }
            bool finishedDrag = message.Msg == exitSizeMove && dragging;
            if (finishedDrag) dragging = false;
            base.WndProc(ref message);
            if (finishedDrag && Visible && !resourcesDisposed) FinishDrag();
        }

        private void FinishDrag()
        {
            bool moved;
            using (PetDisplays.PhysicalCoordinates.Enter())
            {
                var end = PetDisplays.WindowBounds(Handle);
                moved = !dragCanceled && !dragStart.IsEmpty && !end.IsEmpty && dragStart.Location != end.Location;
            }
            if (moved) dragMotion.Release();
            else dragMotion.Reset();
            dragStart = Rectangle.Empty;
            dragCanceled = false;
            ReconcileCanvas(moved);
            SyncMotion();
            RefreshPose();
        }

        private void ResetDrag()
        {
            dragMotion.Reset();
            dragging = dragCanceled = false;
            dragStart = Rectangle.Empty;
            dragGrip = null;
        }

        // Reuse the premultiplied BGRA buffer and its selected device context between frames.
        private sealed class LayeredSurface : IDisposable
        {
            internal readonly Bitmap Bitmap;
            private readonly IntPtr dc, dib, previous;

            private LayeredSurface(Bitmap bitmap, IntPtr dc, IntPtr dib, IntPtr previous)
            {
                Bitmap = bitmap;
                this.dc = dc;
                this.dib = dib;
                this.previous = previous;
            }

            internal Size Size { get { return Bitmap.Size; } }

            internal static LayeredSurface Create(Size size)
            {
                var dc = CreateCompatibleDC(IntPtr.Zero);
                if (dc == IntPtr.Zero) return null;
                IntPtr dib = IntPtr.Zero, previous = IntPtr.Zero;
                Bitmap bitmap = null;
                try
                {
                    var header = new DibHeader
                    {
                        Size = (uint)Marshal.SizeOf(typeof(DibHeader)),
                        Width = size.Width,
                        Height = -size.Height,
                        Planes = 1,
                        BitCount = 32
                    };
                    IntPtr pixels;
                    dib = CreateDIBSection(dc, ref header, 0, out pixels, IntPtr.Zero, 0);
                    if (dib == IntPtr.Zero || pixels == IntPtr.Zero) return null;
                    previous = SelectObject(dc, dib);
                    if (previous == IntPtr.Zero || previous == new IntPtr(-1)) return null;
                    bitmap = new Bitmap(size.Width, size.Height, size.Width * 4, PixelFormat.Format32bppPArgb, pixels);
                    return new LayeredSurface(bitmap, dc, dib, previous);
                }
                finally
                {
                    if (bitmap == null)
                    {
                        if (previous != IntPtr.Zero && previous != new IntPtr(-1)) SelectObject(dc, previous);
                        if (dib != IntPtr.Zero) DeleteObject(dib);
                        DeleteDC(dc);
                    }
                }
            }

            internal bool Update(IntPtr hwnd, Point target, bool moveWindow)
            {
                var source = Point.Empty;
                var dimensions = Size;
                var blend = new Blend { Alpha = 255, Format = 1 };
                // Native dragging owns the position even while an animation frame is being painted.
                return moveWindow
                    ? UpdateLayeredWindow(hwnd, IntPtr.Zero, ref target, ref dimensions, dc, ref source, 0, ref blend, 2)
                    : UpdateLayeredWindowInPlace(hwnd, IntPtr.Zero, IntPtr.Zero, ref dimensions, dc, ref source, 0, ref blend, 2);
            }

            public void Dispose()
            {
                Bitmap.Dispose();
                SelectObject(dc, previous);
                DeleteObject(dib);
                DeleteDC(dc);
            }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct Blend { internal byte Op, Flags, Alpha, Format; }
        [StructLayout(LayoutKind.Sequential)]
        private struct DibHeader
        {
            internal uint Size;
            internal int Width, Height;
            internal ushort Planes, BitCount;
            internal uint Compression, SizeImage;
            internal int XPelsPerMeter, YPelsPerMeter;
            internal uint ClrUsed, ClrImportant;
        }
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref DibHeader header, uint usage,
            out IntPtr pixels, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr item);
        [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr dstDc, ref Point dst,
            ref Size dimensions, IntPtr srcDc, ref Point src, int key, ref Blend blend, uint flags);
        [DllImport("user32.dll", EntryPoint = "UpdateLayeredWindow")]
        private static extern bool UpdateLayeredWindowInPlace(IntPtr hwnd, IntPtr dstDc, IntPtr dst,
            ref Size dimensions, IntPtr srcDc, ref Point src, int key, ref Blend blend, uint flags);
    }
}
