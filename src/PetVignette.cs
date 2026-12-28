using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AnbyPet
{
    internal enum PetVignetteKind { Plane, Airship, Encounter }

    internal sealed class PetVignette : IDisposable
    {
        private const int ArtEdge = 210;
        private const int EncounterDuration = 4140;
        private const int DodgeAt = 1430, StrikeAt = 2100, RecoverAt = 2760;
        private const float ActorScale = 0.285f, ActorGround = 203f;
        private static readonly Lazy<Bitmap> Plane = new Lazy<Bitmap>(() => PetArtwork.Load("VignettePlane", Trim));
        private static readonly Lazy<Bitmap> Airship = new Lazy<Bitmap>(() => PetArtwork.Load("VignetteAirship", Trim));
        private static readonly Lazy<Bitmap> Creature = new Lazy<Bitmap>(() => PetArtwork.Load("VignetteCreature", Trim));
        private static readonly Lazy<Bitmap> Ready = EncounterPose("VignetteEncounterReady");
        private static readonly Lazy<Bitmap> Dodge = EncounterPose("VignetteEncounterDodge");
        private static readonly Lazy<Bitmap> Strike = EncounterPose("VignetteEncounterStrike");
        private static readonly Lazy<Bitmap> Recover = EncounterPose("VignetteEncounterRecover");
        private static readonly Lazy<Bitmap> WalkHome = EncounterPose("FullBodyWalk01");
        private static readonly Lazy<Bitmap> Hero = new Lazy<Bitmap>(() => PetArtwork.RenderFullBody(284, PetFullBodyPose.Stand));
        private readonly Timer timer = new Timer { Interval = 40 };
        private readonly Stopwatch clock = new Stopwatch();
        private readonly Action changed;
        private int duration;
        private float phase;
        private PetFlightPath flight;

        internal bool Active { get; private set; }
        internal PetVignetteKind Kind { get; private set; }
        internal float Progress { get { return Ease(phase); } }
        internal Point FlightOffset { get; private set; }
        internal bool EndedInCrash { get; private set; }

        internal PetVignette(Action changed)
        {
            this.changed = changed;
            timer.Tick += delegate { Advance(); };
        }

        internal void Start(PetVignetteKind kind)
        {
            if (kind != PetVignetteKind.Encounter) throw new ArgumentOutOfRangeException("kind");
            flight = null;
            Begin(kind, EncounterDuration);
        }

        internal bool TryStartFlight(PetVignetteKind kind, Rectangle launchBounds, Rectangle workArea,
            double scale, bool crash)
        {
            var route = PetFlightPath.TryCreate(kind, launchBounds, workArea, scale, crash);
            if (route == null) return false;
            flight = route;
            Begin(kind, route.Duration);
            return Active;
        }

        private void Begin(PetVignetteKind kind, int length)
        {
            Kind = kind;
            duration = length;
            phase = 0;
            FlightOffset = Point.Empty;
            EndedInCrash = false;
            Active = true;
            clock.Restart();
            timer.Start();
            changed();
        }

        internal void Cancel()
        {
            if (!Active) return;
            Stop();
            changed();
        }

        private void Advance()
        {
            if (!Active) return;
            phase = Clamp((float)clock.ElapsedMilliseconds / duration);
            if (flight != null) FlightOffset = flight.Sample(phase);
            if (phase >= 1)
            {
                EndedInCrash = flight != null && flight.Crash;
                Stop();
            }
            changed();
        }

        private void Stop()
        {
            Active = false;
            timer.Stop();
            clock.Stop();
        }

        internal void Draw(Graphics paint, int edge)
        {
            if (!Active || edge < 1) return;
            var state = paint.Save();
            try
            {
                paint.SetClip(new Rectangle(0, 0, edge, edge), CombineMode.Intersect);
                paint.ScaleTransform(edge / (float)ArtEdge, edge / (float)ArtEdge);
                paint.SmoothingMode = SmoothingMode.AntiAlias;
                paint.InterpolationMode = InterpolationMode.HighQualityBicubic;
                paint.PixelOffsetMode = PixelOffsetMode.Half;
                if (Kind == PetVignetteKind.Encounter) DrawEncounter(paint);
                else DrawFlight(paint, Kind == PetVignetteKind.Plane);
            }
            finally { paint.Restore(state); }
        }

        private void DrawFlight(Graphics paint, bool airplane)
        {
            float turnSpan = airplane ? .080f : .105f;
            float turn = flight.Crash ? 0 : Ramp(phase, flight.Turn - turnSpan, flight.Turn + turnSpan);
            float bank = (float)Math.Sin(Math.PI * turn);
            bool left = flight.OutboundLeft != (turn > .5f);
            float fadeVehicle = flight.Crash ? 1 - Ramp(phase, flight.Stop + .006f, .916f) : 1;
            if (fadeVehicle > 0) DrawVehicle(paint, airplane, left, bank, fadeVehicle);
            if (flight.Crash && phase >= flight.Impact) DrawMishap(paint, left);
        }

        private void DrawVehicle(Graphics paint, bool airplane, bool left, float bank, float opacity)
        {
            var sprite = airplane ? Plane.Value : Airship.Value;
            if (sprite == null) return;
            float cruise = Ramp(phase, airplane ? .085f : .045f, .24f)
                * (1 - Ramp(phase, flight.Crash ? .48f : .80f, flight.Crash ? flight.Impact : .98f));
            float rocking = (float)Math.Sin(phase * (airplane ? 23 : 41)) * cruise;
            float departure = flight.UsesLowerAirspace ? -1 : 1;
            float nose = airplane ? departure * (-7.5f * Pulse(phase, .122f, .355f)
                + 4.5f * Pulse(phase, .67f, .87f)) : rocking * 2.2f;
            if (airplane && !flight.Crash) nose -= 4.8f * Pulse(phase, .855f, .94f);
            float tilt = (left ? -nose : nose) * (1 - bank) + (flight.OutboundLeft ? -1 : 1) * bank * (airplane ? 13 : 5);
            float skid = flight.Crash ? Ramp(phase, flight.Impact, flight.Stop) : 0;
            if (flight.Crash)
                tilt += (left ? -1 : 1) * (Pulse(phase, .425f, flight.Impact + .025f) * (airplane ? 17 : 10) - skid * 5);

            var fit = Fit(sprite, airplane ? 183 : 176, airplane ? 153 : 166);
            float baseline = 200 - Math.Abs(tilt) * .91f + rocking * (airplane ? 1 : 2.5f);
            float width = fit.Width * (1 - bank * (airplane ? .57f : .46f)) * (1 - skid * .14f);
            float height = fit.Height * (1 - skid * (airplane ? .26f : .34f));
            float localCenter = 105 + (left ? -1 : 1) * skid * 9;
            float pivotY = baseline - height * .42f;
            var state = paint.Save();
            try
            {
                if (opacity >= 1) DrawBreeze(paint, left, cruise * (1 - bank), airplane);
                paint.TranslateTransform(localCenter, pivotY);
                paint.RotateTransform(tilt);
                if (left) paint.ScaleTransform(-1f, 1f);
                DrawSprite(paint, sprite, -width * .5f, -height * .58f, width, height, opacity);
                if (airplane && opacity >= 1)
                {
                    float speed = (.28f + .72f * cruise) * (1 - skid);
                    var propeller = new RectangleF(width * .34f, -height * .16f, width * .12f, height * .42f);
                    using (var blur = new Pen(Color.FromArgb((int)(158 * speed), 255, 239, 197), 1.35f))
                    {
                        float angle = Math.Min(phase, flight.Crash ? flight.Stop : 1) * 7560;
                        paint.DrawArc(blur, propeller, angle, 78);
                        paint.DrawArc(blur, propeller, angle + 180, 48);
                    }
                }
            }
            finally { paint.Restore(state); }
        }

        private void DrawBreeze(Graphics paint, bool left, float amount, bool airplane)
        {
            if (amount < .05f) return;
            using (var breeze = new Pen(Color.FromArgb((int)(amount * 144), 255, 228, 171), 1.8f))
            {
                breeze.StartCap = breeze.EndCap = LineCap.Round;
                float offset = phase * (airplane ? 151 : 77) % 14;
                float rear = left ? ArtEdge - 5 : 5;
                float direction = left ? -1 : 1;
                paint.DrawLine(breeze, rear + direction * (5 + offset), 143, rear + direction * (20 + offset), 140);
                paint.DrawLine(breeze, rear + direction * offset, 151, rear + direction * (10 + offset), 149);
            }
        }

        private void DrawMishap(Graphics paint, bool left)
        {
            float dust = Clamp((phase - flight.Impact) / .148f);
            float riseStart = flight.Stop + .009f;
            float riseEnd = riseStart + .070f;
            bool crouched = phase < riseEnd - .020f;
            bool brushing = phase >= riseEnd - .020f && phase < .947f;
            float actorOpacity = Ramp(phase, flight.Stop - .016f, riseStart + .023f);
            if (actorOpacity > 0)
            {
                float rise = Ramp(phase, riseStart, riseEnd);
                float tilt = brushing ? 3.5f * (float)Math.Sin((phase - riseEnd) * 220) * Pulse(phase, riseEnd - .020f, .947f) : 0;
                float turn = Ramp(phase, .938f, .991f);
                bool faceHome = turn >= .5f;
                float standScale = ArtEdge / 480f;
                float growth = Ramp(phase, riseStart, .959f);
                float scale = ActorScale + (standScale - ActorScale) * growth;
                float ground = ActorGround + (466 * standScale - ActorGround) * growth;
                var pose = faceHome ? WalkHome.Value : crouched ? Dodge.Value : brushing ? Ready.Value : Recover.Value;
                if (pose == null) pose = Recover.Value;
                var state = paint.Save();
                try
                {
                    paint.TranslateTransform(105, ground);
                    float width = 1 - .21f * (float)Math.Sin(Math.PI * turn);
                    paint.ScaleTransform(left == faceHome ? width : -width, .83f + .17f * rise);
                    paint.RotateTransform(tilt);
                    if (pose != null)
                        DrawSprite(paint, pose, -160 * scale, -466 * scale, 320 * scale, 480 * scale, actorOpacity);
                    if (brushing)
                    {
                        DrawSleeveDust(paint, 89 * scale, -175 * scale, 1,
                            Pulse(phase, riseEnd - .012f, riseEnd + .043f));
                        DrawSleeveDust(paint, -40 * scale, -136 * scale, -1,
                            Pulse(phase, riseEnd + .022f, .958f));
                    }
                }
                finally { paint.Restore(state); }
            }

            if (dust > 0 && dust < 1)
            {
                float drift = dust * (2 - dust);
                float direction = left ? 1 : -1;
                using (var cloud = new SolidBrush(Color.FromArgb((int)(159 * Pulse(dust, 0, 1)), 218, 193, 151)))
                {
                    for (int i = 0; i < 5; i++)
                    {
                        float size = (8 + i % 3 * 2) * (.65f + drift * .55f);
                        float x = 104 + direction * i * (5 + 8 * drift);
                        float y = 202 - (7 + i % 3 * 4) * drift;
                        paint.FillEllipse(cloud, x - size / 2, y - size / 2, size, size * .64f);
                    }
                }
            }

        }

        private static void DrawSleeveDust(Graphics paint, float x, float y, int direction, float flick)
        {
            if (flick <= .01f) return;
            using (var puff = new SolidBrush(Color.FromArgb((int)(151 * flick), 227, 206, 167)))
            {
                x += direction * (4 + 13 * flick);
                paint.FillEllipse(puff, x - 2.5f, y - 5 * flick, 5, 3.5f);
                paint.FillEllipse(puff, x + direction * 7 - 2, y - 5 - 8 * flick, 4, 3);
            }
        }

        private void DrawEncounter(Graphics paint)
        {
            float time = phase * EncounterDuration;
            float arrive = Ramp(time, 205, 690);
            float windup = Ramp(time, 670, 1210) * (1 - Ramp(time, 1280, 1430));
            float lunge = Ramp(time, 1280, 1650);
            float withdraw = Ramp(time, 1690, 2070);
            float stepBack = Ramp(time, DodgeAt, 1655);
            float counterStep = Ramp(time, StrikeAt, 2390);
            float settle = Ramp(time, RecoverAt, 3390);
            float recoil = Ramp(time, 2420, RecoverAt);
            float dissolve = Ramp(time, 2630, 2880);
            float actorX = 61 - 14 * stepBack + 32 * counterStep - 18 * settle;
            float foeX = 166 + 10 * windup - 48 * lunge + 32 * withdraw + 14 * recoil;
            float foeY = 141 + (float)Math.Sin(time / 202f) * 2.8f + 10 * lunge - 8 * withdraw - 12 * recoil;

            DrawRift(paint, 166, 146, Pulse(time, 110, 850));
            var creature = Creature.Value;
            if (creature != null && dissolve < 1)
            {
                DrawLungeTrail(paint, foeX, foeY, Pulse(time, 1300, 1710));
                var size = Fit(creature, 57, 66);
                float pop = (0.60f + arrive * 0.40f) * (1 - 0.27f * dissolve);
                float width = size.Width * pop * (1 - windup * 0.08f);
                float height = size.Height * pop * (1 + windup * 0.08f);
                DrawSprite(paint, creature, foeX - width / 2, foeY - height / 2,
                    width, height, arrive * (1 - dissolve));
                if (windup > 0.02f)
                {
                    using (var eye = new SolidBrush(Color.FromArgb((int)(183 * windup), 255, 224, 132)))
                        DrawDiamond(paint, eye, foeX - 9, foeY + 8, 5, 3.5f);
                }
            }

            var pose = time < DodgeAt ? Ready : time < StrikeAt ? Dodge : time < RecoverAt ? Strike : Recover;
            using (var ground = new SolidBrush(Color.FromArgb(40, 38, 28, 37)))
                paint.FillEllipse(ground, actorX - 23, ActorGround - 2, 46, 4);
            DrawEncounterActor(paint, pose.Value, actorX);
            if (time >= StrikeAt && time < RecoverAt)
            {
                // The contact originates at the palm in the registered strike drawing.
                var palm = new PointF(actorX + (296 - 160) * ActorScale, ActorGround + (260 - 466) * ActorScale);
                var contact = new PointF(foeX - 10, foeY);
                DrawCounter(paint, palm, contact, Pulse(time, 2110, 2420), Pulse(time, 2360, 2650),
                    Pulse(time, 2395, 2540));
            }
            DrawFragments(paint, foeX - 6, foeY, Clamp((time - 2620) / 710));
        }

        private static void DrawEncounterActor(Graphics paint, Bitmap pose, float center)
        {
            if (pose != null)
            {
                DrawSprite(paint, pose, center - 160 * ActorScale, ActorGround - 466 * ActorScale,
                    320 * ActorScale, 480 * ActorScale, 1f);
                return;
            }

            var fallback = Hero.Value;
            if (fallback != null)
                DrawSprite(paint, fallback, center - 68, ActorGround - 132, 136, 136, 1);
        }

        private static void DrawRift(Graphics paint, float x, float y, float opening)
        {
            if (opening <= 0.02f) return;
            float height = 13 + 17 * opening;
            float split = 6 + 5 * opening;
            var crack = new[] { new PointF(x + 2, y - height), new PointF(x - split, y - 9),
                new PointF(x - 3, y + 3), new PointF(x - split * 0.64f, y + height),
                new PointF(x + split, y + 4), new PointF(x + 4, y - 5) };
            using (var hollow = new SolidBrush(Color.FromArgb((int)(130 * opening), 62, 42, 83)))
            using (var edge = new Pen(Color.FromArgb((int)(216 * opening), 189, 139, 230), 1.4f) { LineJoin = LineJoin.Round })
            {
                paint.FillPolygon(hollow, crack);
                paint.DrawPolygon(edge, crack);
                paint.DrawEllipse(edge, x - 29, y + 24, 57, 10);
            }
        }

        private static void DrawLungeTrail(Graphics paint, float x, float y, float amount)
        {
            if (amount <= 0.02f) return;
            using (var trail = new Pen(Color.FromArgb((int)(147 * amount), 201, 169, 229), 1.65f))
            {
                trail.StartCap = trail.EndCap = LineCap.Round;
                paint.DrawLine(trail, x + 19, y - 6, x + 32 + 10 * amount, y - 10);
                paint.DrawLine(trail, x + 24, y + 5, x + 36 + 14 * amount, y + 2);
            }
        }

        private static void DrawCounter(Graphics paint, PointF palm, PointF contact, float charge, float impact, float bloom)
        {
            if (charge > 0.02f)
            {
                using (var halo = new Pen(Color.FromArgb((int)(184 * charge), 137, 221, 253), 1.65f))
                    paint.DrawArc(halo, palm.X - 8 - 4 * charge, palm.Y - 9 - 4 * charge,
                        17 + 8 * charge, 18 + 8 * charge, -158, 254);
                using (var glint = new SolidBrush(Color.FromArgb((int)(188 * charge), 215, 251, 255)))
                    DrawDiamond(paint, glint, palm.X + 5, palm.Y - 4, 4, 6);
            }

            if (impact <= 0.02f) return;
            if (bloom > 0.02f)
            {
                float radius = 8 + 6 * bloom;
                using (var halo = new SolidBrush(Color.FromArgb((int)(106 * bloom), 112, 205, 253)))
                using (var light = new SolidBrush(Color.FromArgb((int)(151 * bloom), 255, 219, 124)))
                {
                    paint.FillEllipse(halo, contact.X - radius, contact.Y - radius, radius * 2, radius * 2);
                    paint.FillEllipse(light, contact.X - radius / 2, contact.Y - radius / 2, radius, radius);
                }
            }
            var bolt = new[] { palm, new PointF((palm.X + contact.X) / 2 - 3, palm.Y - 7),
                new PointF((palm.X + contact.X) / 2 + 3, palm.Y + 3), contact };
            using (var outer = new Pen(Color.FromArgb((int)(188 * impact), 95, 186, 249), 5f) { LineJoin = LineJoin.Round })
            using (var core = new Pen(Color.FromArgb((int)(245 * impact), 255, 227, 137), 2.3f) { LineJoin = LineJoin.Round })
            using (var hit = new SolidBrush(Color.FromArgb((int)(215 * impact), 255, 240, 175)))
            {
                paint.DrawLines(outer, bolt);
                paint.DrawLines(core, bolt);
                DrawDiamond(paint, hit, contact.X + 1, contact.Y - 1, 2.5f + impact * 4, 4f + impact * 5);
                DrawDiamond(paint, hit, contact.X + 9, contact.Y - 6, 2f, 3.5f + impact * 2);
                if (bloom > 0.02f)
                {
                    paint.DrawLine(core, contact.X - 4, contact.Y - 7, contact.X - 7, contact.Y - 13 - 4 * bloom);
                    paint.DrawLine(core, contact.X + 7, contact.Y + 5, contact.X + 13 + 3 * bloom, contact.Y + 9);
                    paint.DrawLine(core, contact.X - 6, contact.Y + 6, contact.X - 9 - 3 * bloom, contact.Y + 12);
                }
            }
        }

        private static void DrawFragments(Graphics paint, float x, float y, float scatter)
        {
            if (scatter <= 0.02f || scatter >= 0.995f) return;
            float travel = scatter * (2 - scatter);
            float opacity = 1 - Ease((scatter - 0.23f) / 0.77f);
            using (var dark = new SolidBrush(Color.FromArgb((int)(191 * opacity), 107, 67, 155)))
            using (var light = new SolidBrush(Color.FromArgb((int)(235 * opacity), 216, 169, 246)))
            {
                for (int i = -2; i <= 2; i++)
                {
                    float pieceX = x + i * (5 + travel * 14);
                    float pieceY = y + i * i * 2 - travel * (15 + (i + 2) % 3 * 8);
                    float size = (i % 2 == 0 ? 5.5f : 4.2f) * (1 - scatter * 0.25f);
                    DrawDiamond(paint, dark, pieceX, pieceY, size + 0.8f, size * 1.32f + 0.9f);
                    DrawDiamond(paint, light, pieceX + 0.3f, pieceY - 0.6f, size, size * 1.32f);
                }
            }
        }

        private static void DrawDiamond(Graphics paint, Brush brush, float x, float y, float width, float height)
        {
            paint.FillPolygon(brush, new[] { new PointF(x + 0.8f, y - height), new PointF(x + width, y + 0.5f),
                new PointF(x - 1f, y + height), new PointF(x - width, y - 0.8f) });
        }

        private static Lazy<Bitmap> EncounterPose(string resource)
        {
            return new Lazy<Bitmap>(() => PetArtwork.Load(resource, source => new Bitmap(source)));
        }

        private static float Ramp(float time, float start, float end)
        {
            return Ease((time - start) / (end - start));
        }

        private static SizeF Fit(Bitmap sprite, float maxWidth, float maxHeight)
        {
            float scale = Math.Min(maxWidth / sprite.Width, maxHeight / sprite.Height);
            return new SizeF(sprite.Width * scale, sprite.Height * scale);
        }

        private static void DrawSprite(Graphics paint, Bitmap image, float x, float y, float width, float height, float opacity)
        {
            if (opacity <= 0) return;
            if (opacity >= 1)
            {
                paint.DrawImage(image, new RectangleF(x, y, width, height));
                return;
            }
            var destination = Rectangle.Round(new RectangleF(x, y, width, height));
            using (var alpha = new ImageAttributes())
            {
                alpha.SetColorMatrix(new ColorMatrix { Matrix33 = opacity });
                paint.DrawImage(image, destination, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, alpha);
            }
        }

        private static Bitmap Trim(Bitmap source)
        {
            // Keep a high enough resolution for HiDPI without retaining the source canvas in memory.
            float scale = Math.Min(1f, 448f / Math.Max(source.Width, source.Height));
            var size = new Size(Math.Max(1, (int)Math.Round(source.Width * scale)),
                Math.Max(1, (int)Math.Round(source.Height * scale)));
            using (var reduced = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb))
            {
                var full = new Rectangle(Point.Empty, size);
                using (var paint = Graphics.FromImage(reduced))
                {
                    paint.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    paint.PixelOffsetMode = PixelOffsetMode.Half;
                    paint.DrawImage(source, full);
                }
                var pixels = reduced.LockBits(full, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                Rectangle bounds;
                try
                {
                    int left = size.Width, top = size.Height, right = -1, bottom = -1;
                    var row = new int[size.Width];
                    for (int y = 0; y < size.Height; y++)
                    {
                        Marshal.Copy(IntPtr.Add(pixels.Scan0, y * pixels.Stride), row, 0, row.Length);
                        for (int x = 0; x < row.Length; x++)
                        {
                            if ((uint)row[x] >> 24 < 32) continue;
                            left = Math.Min(left, x);
                            right = Math.Max(right, x);
                            top = Math.Min(top, y);
                            bottom = Math.Max(bottom, y);
                        }
                    }
                    if (right < left || bottom < top) return null;
                    bounds = Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
                    bounds.Inflate(2, 2);
                }
                finally { reduced.UnlockBits(pixels); }
                return reduced.Clone(Rectangle.Intersect(full, bounds), PixelFormat.Format32bppPArgb);
            }
        }

        private static float Clamp(float p) { return Math.Max(0, Math.Min(1, p)); }

        private static float Ease(float p)
        {
            p = Clamp(p);
            return p * p * (3 - 2 * p);
        }

        private static float Pulse(float p, float start, float end)
        {
            float amount = (p - start) / (end - start);
            return amount <= 0 || amount >= 1 ? 0 : (float)Math.Sin(amount * Math.PI);
        }

        public void Dispose()
        {
            Stop();
            timer.Dispose();
        }
    }
}
