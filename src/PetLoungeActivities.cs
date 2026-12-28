using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AnbyPet
{
    internal enum PetLoungeAction
    {
        None, Settle, Stretch, Listen, Tuck, Restock, Blanket
    }

    internal sealed class PetLoungeActivities : IDisposable
    {
        private const int SampleInterval = 40, BlanketDuration = 500, RestockGrace = 10000;
        private const int FootCooldown = 9000;
        private static readonly Lazy<Bitmap> StretchArt = Frame("LoungeStretch");
        private static readonly Lazy<Bitmap> ListenArt = Frame("LoungeListen");
        private static readonly Lazy<Bitmap> TuckArt = Frame("LoungeTuck");
        private static readonly Lazy<Bitmap> RestockArt = Frame("LoungeRestock");
        private static readonly Lazy<Bitmap> BlanketArt = Frame("LoungeBlanket");
        // Keep the hand and burger outside the replacement, then follow the jacket hem down to the hip.
        private static readonly Point[] LowerBodyRegion =
        {
            new Point(755, 610), new Point(1312, 610), new Point(1312, 1199),
            new Point(494, 1199), new Point(494, 820), new Point(616, 820),
            new Point(649, 728), new Point(706, 703)
        };

        private readonly Timer timer = new Timer();
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly Random random = new Random();
        private readonly Action redraw;
        private bool active, waiting, working, listened, footInside, preview;
        private PetFullBodyPose pose;
        private PetLoungeAction current;
        private long start, end, nextFrame, footAt, restockUntil;
        private long stretchAt = long.MaxValue, armedAt = long.MaxValue;
        private float blanketFrom, blanketTo;
        private double pendingRestockPercent, restockPercent;

        internal bool IsPlaying { get { return current != PetLoungeAction.None; } }
        internal PetLoungeAction Current { get { return current; } }
        internal bool RestingFace { get { return preview && current == PetLoungeAction.Blanket; } }
        private bool IsIdle { get { return active && pose == PetFullBodyPose.None; } }
        private bool CanStretch { get { return IsIdle && !waiting && !working; } }

        internal PetLoungeActivities(Action redraw)
        {
            this.redraw = redraw;
            timer.Tick += OnTick;
        }

        internal void UpdateEnvironment(bool active, PetFullBodyPose pose, bool waiting, bool working)
        {
            bool couldStretch = CanStretch;
            var previousPose = this.pose;
            this.active = active;
            this.pose = pose;
            this.waiting = waiting;
            this.working = working;
            if (!waiting) listened = false;

            long now = clock.ElapsedMilliseconds;
            bool changed = false;
            if (!active)
            {
                listened = waiting;
                restockUntil = 0;
                changed = Clear();
            }
            else if (pose == PetFullBodyPose.Sleep)
            {
                if (previousPose != PetFullBodyPose.Sleep || current != PetLoungeAction.Blanket || preview)
                {
                    BeginBlanket(now, 0, 1);
                    changed = true;
                }
            }
            else if (pose == PetFullBodyPose.Wake)
            {
                if (previousPose == PetFullBodyPose.Sleep && current == PetLoungeAction.Blanket)
                {
                    BeginBlanket(now, BlanketAmount(now), 0);
                    changed = true;
                }
                else if (current != PetLoungeAction.Blanket || preview)
                    changed = Clear();
            }
            else if (!IsIdle || (current == PetLoungeAction.Blanket && !preview) ||
                (!preview && ((current == PetLoungeAction.Listen && !waiting) ||
                    (current == PetLoungeAction.Stretch && (waiting || working)))))
            {
                changed = Clear();
            }

            if (!CanStretch) stretchAt = long.MaxValue;
            else if (!couldStretch) ScheduleStretch(now);
            FinishUpdate(now, changed);
        }

        internal void FootNear(bool inside)
        {
            bool entered = inside && !footInside;
            footInside = inside;
            if (!entered || !IsIdle || IsPlaying || waiting) return;
            long now = clock.ElapsedMilliseconds;
            if (now < footAt) return;

            footAt = now + FootCooldown;
            if (CanStretch) ScheduleStretch(now);
            Begin(PetLoungeAction.Tuck, now, 620);
            FinishUpdate(now, true);
        }

        internal void NotifySettled()
        {
            if (!IsIdle || IsPlaying || waiting) return;
            long now = clock.ElapsedMilliseconds;
            Begin(PetLoungeAction.Settle, now, 400);
            FinishUpdate(now, true);
        }

        internal void NotifyRestock(double? percent = null)
        {
            if (!active) return;
            long now = clock.ElapsedMilliseconds;
            restockUntil = now + RestockGrace;
            pendingRestockPercent = percent.GetValueOrDefault();
            FinishUpdate(now, false);
        }

        internal void Interrupt()
        {
            long now = clock.ElapsedMilliseconds;
            if (CanStretch) ScheduleStretch(now);
            // Invalidate pending one-shots instead of replaying them after user input.
            if (waiting) listened = true;
            restockUntil = 0;
            bool changed = pose != PetFullBodyPose.Sleep && pose != PetFullBodyPose.Wake && Clear();
            FinishUpdate(now, changed);
        }

        internal bool Preview(PetLoungeAction action, double? percent = null)
        {
            if (!IsIdle || action == PetLoungeAction.None) return false;
            long now = clock.ElapsedMilliseconds;
            Begin(action, now, action == PetLoungeAction.Blanket ? 1640 : Duration(action));
            if (action == PetLoungeAction.Restock)
                restockPercent = percent.GetValueOrDefault() > 0 ? percent.Value : 22;
            preview = true;
            FinishUpdate(now, true);
            return true;
        }

        private void OnTick(object sender, EventArgs e)
        {
            timer.Stop();
            armedAt = long.MaxValue;
            long now = clock.ElapsedMilliseconds;
            bool changed = false;
            if (IsPlaying && now >= end)
            {
                if (current == PetLoungeAction.Blanket && pose == PetFullBodyPose.Sleep && !preview)
                {
                    // The tucked-in view is now static until an actual wake-up.
                    end = nextFrame = long.MaxValue;
                }
                else Clear();
                changed = true;
            }
            else if (IsPlaying && now >= nextFrame)
            {
                nextFrame = now + SampleInterval;
                changed = true;
            }

            FinishUpdate(now, changed);
        }

        private void FinishUpdate(long now, bool changed)
        {
            if (TryQueuedAction(now)) changed = true;
            Arm(now);
            if (changed) redraw();
        }

        private bool TryQueuedAction(long now)
        {
            if (!IsIdle || preview) return false;
            if (restockUntil != 0 && now >= restockUntil) restockUntil = 0;
            if (waiting)
            {
                if (listened || current == PetLoungeAction.Restock) return false;
                listened = true;
                Begin(PetLoungeAction.Listen, now, Duration(PetLoungeAction.Listen));
                return true;
            }
            if (IsPlaying) return false;
            if (restockUntil > now)
            {
                restockUntil = 0;
                Begin(PetLoungeAction.Restock, now, Duration(PetLoungeAction.Restock));
                restockPercent = pendingRestockPercent;
                return true;
            }
            if (CanStretch && now >= stretchAt)
            {
                ScheduleStretch(now);
                Begin(PetLoungeAction.Stretch, now, Duration(PetLoungeAction.Stretch));
                return true;
            }
            return false;
        }

        private void Begin(PetLoungeAction action, long now, int duration)
        {
            current = action;
            start = now;
            end = now + duration;
            nextFrame = now + SampleInterval;
            preview = false;
        }

        private void BeginBlanket(long now, float from, float to)
        {
            Begin(PetLoungeAction.Blanket, now, BlanketDuration);
            blanketFrom = from;
            blanketTo = to;
        }

        private static int Duration(PetLoungeAction action)
        {
            switch (action)
            {
                case PetLoungeAction.Settle: return 400;
                case PetLoungeAction.Stretch: return 1230;
                case PetLoungeAction.Listen: return 940;
                case PetLoungeAction.Tuck: return 620;
                case PetLoungeAction.Restock: return 1160;
                default: return BlanketDuration;
            }
        }

        private bool Clear()
        {
            if (current == PetLoungeAction.None) return false;
            current = PetLoungeAction.None;
            preview = false;
            return true;
        }

        private void ScheduleStretch(long now)
        {
            stretchAt = now + random.Next(65000, 110001);
        }

        private void Arm(long now)
        {
            long next = long.MaxValue;
            if (active && IsPlaying) next = Math.Min(end, nextFrame);
            else if (CanStretch) next = stretchAt;
            if (timer.Enabled && next == armedAt) return;
            timer.Stop();
            armedAt = next;
            if (next == long.MaxValue) return;
            timer.Interval = (int)Math.Max(1L, Math.Min(int.MaxValue, next - now));
            timer.Start();
        }

        internal bool Draw(Graphics graphics, int edge, Action<Graphics> drawIdle)
        {
            if (!IsPlaying) return false;
            long now = clock.ElapsedMilliseconds;
            float fraction = Progress(now);
            if (current == PetLoungeAction.Settle)
            {
                DrawSettle(graphics, edge, fraction, drawIdle);
                return true;
            }
            if (current == PetLoungeAction.Blanket)
            {
                var blanket = BlanketArt.Value;
                if (blanket == null) return false;
                float amount = BlanketAmount(now);
                drawIdle(graphics);
                if (amount > 0)
                {
                    float top = 1185 - 584 * amount;
                    PetLoungeArtwork.DrawActivityFrame(graphics, edge, blanket, LowerBodyRegion, top);
                }
                return true;
            }

            // A held middle drawing reads as one clear pose at tray-pet size.
            if (current == PetLoungeAction.Listen || current == PetLoungeAction.Restock)
            {
                var frame = current == PetLoungeAction.Listen ? ListenArt.Value : RestockArt.Value;
                if (frame == null || fraction < .12f || fraction > .89f) return false;
                PetLoungeArtwork.DrawActivityFrame(graphics, edge, frame, null, 0);
                if (current == PetLoungeAction.Restock && restockPercent > 0)
                    PetArtwork.DrawLoungeRestockBurger(graphics, edge, restockPercent, Ease((fraction - .36f) / .45f));
                return true;
            }

            var legs = current == PetLoungeAction.Stretch ? StretchArt.Value : TuckArt.Value;
            if (legs == null) return false;
            drawIdle(graphics);
            // Move the lower-only pose boundary along the direction of the feet during the change.
            float ease = Ease(fraction < .23f ? fraction / .23f : (1 - fraction) / .20f);
            if (ease > 0)
                PetLoungeArtwork.DrawActivityFrame(graphics, edge, legs, LowerBodyRegion, 1199 - 624 * ease);
            return true;
        }

        private float BlanketAmount(long now)
        {
            if (end == long.MaxValue) return blanketTo;
            float fraction = Progress(now);
            if (preview)
                return Ease(fraction < .29f ? fraction / .29f : (1 - fraction) / .29f);
            return blanketFrom + (blanketTo - blanketFrom) * Ease(fraction);
        }

        private float Progress(long now)
        {
            if (end == long.MaxValue) return 1;
            return Math.Max(0, Math.Min(1, (float)(now - start) / (end - start)));
        }

        private static float Ease(float x)
        {
            x = Math.Max(0, Math.Min(1, x));
            return x * x * (3 - 2 * x);
        }

        private static void DrawSettle(Graphics graphics, int edge, float fraction, Action<Graphics> drawIdle)
        {
            drawIdle(graphics);
            float force = fraction < .24f ? Ease(fraction / .24f) :
                (float)Math.Pow((1 - fraction) / .76f, 2);
            if (force <= .02f) return;

            // Keep the floor contact and face steady while only the soft lower silhouette compresses.
            float bottom = edge * (203f / 210f), seam = edge * .71f;
            float dip = edge * (.014f * force);
            var state = graphics.Save();
            try
            {
                graphics.SetClip(new RectangleF(0, seam + dip, edge, edge - seam - dip), CombineMode.Intersect);
                graphics.CompositingMode = CompositingMode.SourceCopy;
                graphics.TranslateTransform(0, bottom);
                graphics.ScaleTransform(1, 1 - dip / (bottom - seam));
                graphics.TranslateTransform(0, -bottom);
                drawIdle(graphics);
            }
            finally { graphics.Restore(state); }
        }

        private static Lazy<Bitmap> Frame(string name)
        {
            return new Lazy<Bitmap>(() => PetLoungeArtwork.LoadActivityFrame(name));
        }

        public void Dispose()
        {
            timer.Dispose();
        }
    }
}
