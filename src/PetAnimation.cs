using System;
using System.Diagnostics;
using System.Windows.Forms;

namespace AnbyPet
{
    internal sealed class PetAnimation : IDisposable
    {
        private static readonly Frame[] Blink =
        {
            new Frame(120, PetExpression.BlinkHalf),
            new Frame(80, PetExpression.BlinkClosed),
            new Frame(180, PetExpression.BlinkHalf)
        };
        private static readonly Frame[] Bite =
        {
            new Frame(120, PetExpression.BlinkHalf, 0.30f),
            new Frame(100, PetExpression.BlinkClosed, 0.95f),
            new Frame(120, PetExpression.BlinkHalf, 0.55f),
            new Frame(100, PetExpression.BlinkHalf, 0.18f)
        };

        private readonly Timer timer = new Timer();
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly Random random = new Random();
        private readonly Action redraw;
        private Frame[] frames;
        private int frameIndex;
        private long deadline, nextBite;
        private bool active, foodAvailable;

        internal PetExpression Expression { get; private set; }
        internal float BiteDip { get; private set; }

        internal PetAnimation(Action redraw)
        {
            this.redraw = redraw;
            timer.Tick += OnTick;
        }

        internal void SetActive(bool value)
        {
            if (active == value) return;
            active = value;
            if (active)
            {
                ScheduleBite();
                ScheduleBlink();
            }
            else
            {
                timer.Stop();
                frames = null;
                SetPose(default(Frame));
            }
        }

        internal void SetFoodAvailable(bool value)
        {
            if (foodAvailable == value) return;
            foodAvailable = value;
            if (value) ScheduleBite();
            else if (frames == Bite) ScheduleBlink();
        }

        private void ScheduleBite()
        {
            nextBite = clock.ElapsedMilliseconds + random.Next(23000, 38001);
        }

        private void Begin(Frame[] sequence)
        {
            frames = sequence;
            frameIndex = 0;
            deadline = clock.ElapsedMilliseconds + frames[0].Duration;
            Arm();
            SetPose(frames[0]);
        }

        private void ScheduleBlink()
        {
            frames = null;
            deadline = clock.ElapsedMilliseconds + random.Next(4000, 9001);
            Arm();
            SetPose(default(Frame));
        }

        private void OnTick(object sender, EventArgs e)
        {
            timer.Stop();
            if (!active) return;
            long now = clock.ElapsedMilliseconds;
            if (frames == null)
            {
                if (now < deadline) Arm();
                else if (foodAvailable && now >= nextBite)
                {
                    ScheduleBite();
                    Begin(Bite);
                }
                else Begin(Blink);
                return;
            }

            // Skip expired frames after a busy UI or resume instead of stretching a blink.
            while (now >= deadline)
            {
                if (++frameIndex == frames.Length)
                {
                    ScheduleBlink();
                    return;
                }
                deadline += frames[frameIndex].Duration;
            }
            Arm();
            SetPose(frames[frameIndex]);
        }

        private void Arm()
        {
            timer.Stop();
            timer.Interval = (int)Math.Max(1L, deadline - clock.ElapsedMilliseconds);
            timer.Start();
        }

        private void SetPose(Frame frame)
        {
            if (Expression == frame.Expression && BiteDip == frame.Dip) return;
            Expression = frame.Expression;
            BiteDip = frame.Dip;
            redraw();
        }

        public void Dispose()
        {
            active = false;
            timer.Dispose();
        }

        private struct Frame
        {
            internal readonly int Duration;
            internal readonly PetExpression Expression;
            internal readonly float Dip;

            internal Frame(int duration, PetExpression expression, float dip = 0)
            {
                Duration = duration;
                Expression = expression;
                Dip = dip;
            }
        }
    }
}
