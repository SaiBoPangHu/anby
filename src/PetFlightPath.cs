using System;
using System.Drawing;

namespace AnbyPet
{
    internal sealed class PetFlightPath
    {
        private struct Waypoint
        {
            internal readonly float Time, Along, Height;

            internal Waypoint(float time, float along, float height)
            {
                Time = time;
                Along = along;
                Height = height;
            }
        }

        private static readonly Waypoint[] PlaneRoute =
        {
            new Waypoint(0, 0, 0), new Waypoint(.14f, .13f, 0), new Waypoint(.34f, .68f, .88f),
            new Waypoint(.47f, .96f, 1), new Waypoint(.53f, 1, .94f), new Waypoint(.66f, .74f, .70f),
            new Waypoint(.84f, .25f, .23f), new Waypoint(.92f, .09f, 0), new Waypoint(1, 0, 0)
        };
        private static readonly Waypoint[] AirshipRoute =
        {
            new Waypoint(0, 0, 0), new Waypoint(.16f, .07f, .34f), new Waypoint(.34f, .64f, .92f),
            new Waypoint(.46f, .93f, 1), new Waypoint(.55f, 1, .95f), new Waypoint(.66f, .81f, .85f),
            new Waypoint(.82f, .35f, .52f), new Waypoint(.94f, .05f, .06f), new Waypoint(1, 0, 0)
        };
        private static readonly Waypoint[] PlaneMishap =
        {
            new Waypoint(0, 0, 0), new Waypoint(.14f, .13f, 0), new Waypoint(.34f, .57f, .85f),
            new Waypoint(.43f, .69f, 1), new Waypoint(.52f, .75f, .82f), new Waypoint(.68f, .86f, 0),
            new Waypoint(.715f, .92f, .027f), new Waypoint(.775f, .96f, 0), new Waypoint(1, .96f, 0)
        };
        private static readonly Waypoint[] AirshipMishap =
        {
            new Waypoint(0, 0, 0), new Waypoint(.16f, .07f, .34f), new Waypoint(.34f, .56f, .91f),
            new Waypoint(.43f, .72f, 1), new Waypoint(.55f, .78f, .52f), new Waypoint(.70f, .87f, 0),
            new Waypoint(.74f, .90f, .034f), new Waypoint(.795f, .925f, 0), new Waypoint(1, .925f, 0)
        };

        private readonly Waypoint[] waypoints;
        private readonly int across, lift;
        private readonly bool plane;

        internal bool Crash { get; private set; }
        internal bool OutboundLeft { get { return across < 0; } }
        internal int Duration { get { return plane ? 9600 : 11400; } }
        internal float Turn { get { return plane ? .53f : .55f; } }
        internal bool UsesLowerAirspace { get { return lift < 0; } }
        internal float Impact { get { return plane ? .68f : .70f; } }
        internal float Stop { get { return plane ? .775f : .795f; } }

        private PetFlightPath(bool plane, int across, int lift, bool crash)
        {
            this.plane = plane;
            this.across = across;
            this.lift = lift;
            Crash = crash;
            waypoints = plane ? (crash ? PlaneMishap : PlaneRoute) : (crash ? AirshipMishap : AirshipRoute);
        }

        internal static PetFlightPath TryCreate(PetVignetteKind kind, Rectangle launch, Rectangle workArea,
            double scale, bool requestCrash)
        {
            if ((kind != PetVignetteKind.Plane && kind != PetVignetteKind.Airship) ||
                launch.Width < 1 || launch.Height < 1 || !workArea.Contains(launch) ||
                scale <= 0 || double.IsNaN(scale) || double.IsInfinity(scale)) return null;

            bool plane = kind == PetVignetteKind.Plane;
            int left = launch.Left - workArea.Left;
            int right = workArea.Right - launch.Right;
            int top = launch.Top - workArea.Top;
            int bottom = workArea.Bottom - launch.Bottom;
            int horizontalRoom = Math.Max(left, right);
            int across = Limit(plane ? 565 : 445, scale, horizontalRoom, 12);
            int lift = Limit(plane ? 235 : 190, scale, top, 10);
            // Preserve the launch coordinate even when the pet starts near the upper edge.
            if (lift < 50 * scale && bottom > top)
                lift = -Limit(plane ? 160 : 137, scale, bottom, 10);
            if (across < 10 * scale && Math.Abs(lift) < 10 * scale) return null;

            bool crash = requestCrash && across >= 145 * scale && lift >= 70 * scale;
            return new PetFlightPath(plane, right >= left ? across : -across, lift, crash);
        }

        internal Point Sample(float phase)
        {
            int segment = 0;
            var cursor = Math.Max(0, Math.Min(1, phase));
            while (segment < waypoints.Length - 2 && cursor > waypoints[segment + 1].Time) segment++;
            return new Point((int)Math.Round(across * Coordinate(segment, cursor, false)),
                -(int)Math.Round(lift * Coordinate(segment, cursor, true)));
        }

        private float Coordinate(int segment, float phase, bool vertical)
        {
            var start = waypoints[segment];
            var end = waypoints[segment + 1];
            float span = end.Time - start.Time;
            float progress = (phase - start.Time) / span;
            float progressSquared = progress * progress;
            float smooth = progressSquared * (3 - 2 * progress);
            float a = CoordinateOf(start, vertical), b = CoordinateOf(end, vertical);
            float offset = a + (b - a) * smooth
                + span * (Slope(segment, vertical) * progress * (1 - progress) * (1 - progress)
                - Slope(segment + 1, vertical) * progressSquared * (1 - progress));
            return Math.Max(Math.Min(a, b), Math.Min(Math.Max(a, b), offset));
        }

        // A zero tangent at a reversal and a bounded shared tangent elsewhere keep the route smooth and in bounds.
        private float Slope(int index, bool vertical)
        {
            if (index == 0 || index == waypoints.Length - 1) return 0;
            var previous = waypoints[index - 1];
            var current = waypoints[index];
            var next = waypoints[index + 1];
            float value = CoordinateOf(current, vertical);
            float before = (value - CoordinateOf(previous, vertical)) / (current.Time - previous.Time);
            float after = (CoordinateOf(next, vertical) - value) / (next.Time - current.Time);
            return before * after <= 0 ? 0 : 2 * before * after / (before + after);
        }

        private static float CoordinateOf(Waypoint point, bool vertical)
        {
            return vertical ? point.Height : point.Along;
        }

        private static int Limit(int ideal, double scale, int room, int inset)
        {
            return (int)Math.Max(0, Math.Min(ideal * scale, room - Math.Min(inset * scale, room / 4d)));
        }
    }
}
