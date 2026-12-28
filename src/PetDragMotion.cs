using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace AnbyPet
{
    internal sealed class PetDragMotion : IDisposable
    {
        private const int RaiseDuration = 115;
        private const int SettleDuration = 320;
        private const float MaxLean = 5.5f;
        private readonly Timer timer = new Timer { Interval = 40 };
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly Func<Point> readPointer;
        private readonly Action redraw;
        private Point lastPointer;
        private long stageStarted, lastTick;
        private double scale = 1;
        private float releaseLift, releaseLean;
        private bool held;

        internal bool Active { get { return timer.Enabled; } }
        internal PointF Grip { get; private set; }
        internal float Lift { get; private set; }
        internal float Lean { get; private set; }

        internal PetDragMotion(Func<Point> readPointer, Action redraw)
        {
            this.readPointer = readPointer;
            this.redraw = redraw;
            timer.Tick += OnTick;
        }

        internal void Begin(PointF grip, double dpiScale)
        {
            Reset();
            held = true;
            Grip = grip;
            SetScale(dpiScale);
            stageStarted = lastTick = clock.ElapsedMilliseconds;
            lastPointer = readPointer();
            timer.Start();
        }

        internal void SetScale(double dpiScale)
        {
            scale = Math.Max(0.1, dpiScale);
        }

        internal void Release()
        {
            if (!held) return;
            held = false;
            stageStarted = clock.ElapsedMilliseconds;
            releaseLift = Lift;
            releaseLean = Lean;
        }

        internal void Reset()
        {
            timer.Stop();
            held = false;
            Lift = Lean = 0;
        }

        private void OnTick(object sender, EventArgs e)
        {
            long now = clock.ElapsedMilliseconds;
            float previousLift = Lift, previousLean = Lean;
            if (held)
            {
                var pointer = readPointer();
                long elapsed = Math.Max(1, now - lastTick);
                double speed = (pointer.X - lastPointer.X) / (elapsed * scale);
                double targetLean = Math.Max(-MaxLean, Math.Min(MaxLean, speed * 5.0));
                Lean += (float)((targetLean - Lean) * (1 - Math.Exp(-elapsed / 66.0)));
                if (Math.Abs(Lean) < 0.08f) Lean = 0;
                lastPointer = pointer;
                lastTick = now;

                float remaining = Math.Max(0, 1f - (float)(now - stageStarted) / RaiseDuration);
                Lift = 1f - remaining * remaining;
            }
            else
            {
                float progress = (float)(now - stageStarted) / SettleDuration;
                if (progress >= 1)
                {
                    Reset();
                    redraw();
                    return;
                }

                // The sprite drops past its resting point once and damps back to it.
                float spring = (1 - progress) * (float)Math.Cos(progress * Math.PI * 1.55);
                Lift = releaseLift * spring;
                Lean = releaseLean * spring;
            }

            // A held pet stays steady when the pointer is still without repainting identical frames.
            if (Lift != previousLift || Lean != previousLean) redraw();
        }

        public void Dispose()
        {
            timer.Dispose();
        }
    }
}
