using System;
using System.Drawing;
using System.Windows.Forms;

namespace AnbyPet
{
    internal sealed class PetGaze : IDisposable
    {
        private const int MovingInterval = 100;
        private const int IdleInterval = 400;
        private const double LogicalSpriteWidth = 210;
        private const double DeadZone = 10;
        private const double FullTravel = 70;
        private const double FollowStep = 0.40;
        private const double ReturnStep = 0.27;
        private const double RedrawThreshold = 0.025;

        private readonly Timer timer = new Timer();
        private readonly Func<PointF> sample;
        private readonly Action redraw;

        internal PointF Offset { get; private set; }

        internal PetGaze(Func<PointF> sample, Action redraw)
        {
            this.sample = sample;
            this.redraw = redraw;
            timer.Tick += OnTick;
        }

        internal bool SetActive(bool active)
        {
            if (!active)
            {
                timer.Stop();
                return Clear();
            }
            if (!timer.Enabled)
            {
                SetInterval(MovingInterval);
                timer.Start();
            }
            return false;
        }

        internal void PauseForExpression()
        {
            // Retain the shared pose while the blink or task expression plays.
            timer.Stop();
        }

        internal bool Clear()
        {
            if (timer.Enabled) SetInterval(MovingInterval);
            if (Offset.IsEmpty) return false;
            Offset = PointF.Empty;
            return true;
        }

        internal static PointF TargetFor(Rectangle petBounds, Rectangle monitorBounds, Point pointer)
        {
            int edge = Math.Min(petBounds.Width, petBounds.Height);
            if (edge <= 0 || !monitorBounds.Contains(pointer)) return PointF.Empty;

            // Convert physical coordinates to the same logical size used by the sprite.
            double scale = edge / LogicalSpriteWidth;
            var face = PetLoungeArtwork.Available ? PetLoungeArtwork.LookCenter :
                new PointF(0.5f + 0.12f * PetArtwork.SeatPortraitScale,
                    PetArtwork.SeatPortraitTop + 0.49f * PetArtwork.SeatPortraitScale);
            double faceX = petBounds.Left + (petBounds.Width - edge) / 2 + edge * face.X;
            double faceY = petBounds.Top + edge * face.Y;
            double x = (pointer.X - faceX) / scale;
            double y = (pointer.Y - faceY) / scale;
            double distance = Math.Sqrt(x * x + y * y);
            if (distance <= DeadZone) return PointF.Empty;

            double strength = Math.Min(1, (distance - DeadZone) / (FullTravel - DeadZone));
            return new PointF((float)(x * strength / distance), (float)(y * strength / distance));
        }

        private void OnTick(object sender, EventArgs e)
        {
            var target = sample();
            var next = MoveToward(Offset, target, target.IsEmpty ? ReturnStep : FollowStep);
            if (next == Offset)
            {
                SetInterval(IdleInterval);
                return;
            }

            Offset = next;
            SetInterval(MovingInterval);
            redraw();
        }

        private static PointF MoveToward(PointF current, PointF target, double step)
        {
            double x = target.X - current.X;
            double y = target.Y - current.Y;
            double distance = Math.Sqrt(x * x + y * y);
            if (!target.IsEmpty && distance < RedrawThreshold) return current;
            if (distance <= step) return target;
            return new PointF((float)(current.X + x * step / distance),
                (float)(current.Y + y * step / distance));
        }

        private void SetInterval(int interval)
        {
            if (timer.Interval != interval) timer.Interval = interval;
        }

        public void Dispose()
        {
            timer.Dispose();
        }
    }
}
