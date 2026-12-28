using System;
using System.Diagnostics;
using System.Windows.Forms;

namespace AnbyPet
{
    internal enum PetFullBodyPose
    {
        None, Stand, Walk01, Walk02, Walk03, Walk04, Walk05, Walk06,
        Focused, Waiting, Complete, Anomaly, Sleep, Wake, PatrolReturn,
        Gait01, Gait02, Gait03, Gait04, Gait05, Gait06, Gait07, Gait08,
        SeatShift, SeatPlant, SeatCrouch, SeatExtend, LoungeBrace
    }

    internal sealed class PetFullBodyMotion : IDisposable
    {
        private const int PatrolDelay = 90000, SleepDelay = 300000;
        private const int FocusDuration = 8000, FocusCooldown = 120000;
        private const int CompletionCooldown = 60000;
        private const int WalkSample = 34, WalkRamp = 180, StepDuration = 510;
        private const int CushionSample = 40;
        private const double WalkSpeed = 0.084; // Logical pixels per millisecond.
        private static readonly PetFullBodyPose[] SeatFrames =
        {
            PetFullBodyPose.LoungeBrace, PetFullBodyPose.SeatCrouch,
            PetFullBodyPose.SeatExtend, PetFullBodyPose.Stand
        };
        private static readonly int[] SeatDurations = { 180, 150, 130, 105 };
        private static readonly float[] CushionAtRiseEnd = { 1f, 0.52f, 0f, 0f };

        private readonly Timer timer = new Timer();
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly Action changed;
        private readonly Func<int[]> planPatrol;
        private readonly Func<bool> isInUse;
        private readonly Random pauseRandom = new Random();
        private bool active, blocked, patrolEnabled, manualWalk, walkArrived, working, waiting;
        private int[] walkRoute;
        private int walkLeg, walkStart, walkDistance, walkStepCount, seatFrame;
        private SeatTransition seatTransition;
        private PetFullBodyPose pendingAction;
        private long walkStarted;
        private long seatStarted, nextCushionSample;
        private float cushionFrom, cushionTo;
        private double walkDuration, walkRamp, gaitStartsAt, lastPassAt, closeStepAt;
        private long poseEnds = long.MaxValue, idleAt, patrolAt, focusAt, completeAt;

        internal PetFullBodyPose Pose { get; private set; }
        internal bool FacingLeft { get; private set; }
        internal bool IsWalkingHome { get; private set; }
        // Logical X offset from the start of the route, including completed legs.
        internal float Travel { get; private set; }
        internal float LoungeCushionOpacity { get { return CushionOpacityAt(clock.ElapsedMilliseconds); } }
        internal event Action SettledOnLounge;
        internal bool IsWalking
        {
            get
            {
                return (Pose >= PetFullBodyPose.Walk01 && Pose <= PetFullBodyPose.Walk06) ||
                    (Pose >= PetFullBodyPose.Gait01 && Pose <= PetFullBodyPose.Gait08);
            }
        }

        internal PetFullBodyMotion(Action changed, Func<int[]> planPatrol, Func<bool> isInUse)
        {
            this.changed = changed;
            this.planPatrol = planPatrol;
            this.isInUse = isInUse;
            timer.Tick += OnTick;
        }

        private bool Available { get { return active && !blocked; } }
        private bool IsPatrolling { get { return walkRoute != null; } }

        private bool IsSeated
        {
            get { return Pose == PetFullBodyPose.None || Pose == PetFullBodyPose.Sleep || Pose == PetFullBodyPose.Wake; }
        }

        private bool IsCushionFading
        {
            get { return seatTransition != SeatTransition.None && seatFrame > 0 && seatFrame < SeatFrames.Length - 1; }
        }

        private bool HasCue(PetFullBodyPose pose)
        {
            return Pose == pose || pendingAction == pose;
        }

        internal void SetActive(bool value)
        {
            if (active == value) return;
            active = value;
            ResetIdle(clock.ElapsedMilliseconds);
            if (Available) Update(clock.ElapsedMilliseconds);
            else ClearPose();
        }

        internal void SetInteractionBlocked(bool value)
        {
            if (blocked == value) return;
            blocked = value;
            ResetIdle(clock.ElapsedMilliseconds);
            if (Available) Update(clock.ElapsedMilliseconds);
            else ClearPose();
        }

        internal void SetPatrolEnabled(bool value)
        {
            if (patrolEnabled == value) return;
            patrolEnabled = value;
            patrolAt = clock.ElapsedMilliseconds + PatrolDelay;
            if (!value && IsPatrolling && !manualWalk) ClearPose();
            Arm();
        }

        internal void SetStatus(bool working, bool waiting)
        {
            if (this.working == working && this.waiting == waiting)
                return;

            long now = clock.ElapsedMilliseconds;
            if (working && !this.working) focusAt = now;
            this.working = working;
            this.waiting = waiting;
            ResetIdle(now);

            if (Available) Update(now);
        }

        internal void Fail()
        {
            if (!Available || HasCue(PetFullBodyPose.Anomaly)) return;
            long now = clock.ElapsedMilliseconds;
            ResetIdle(now);
            RequestStanding(PetFullBodyPose.Anomaly, now);
            Arm();
        }

        internal void Complete()
        {
            long now = clock.ElapsedMilliseconds;
            if (!Available || now < completeAt || waiting || HasCue(PetFullBodyPose.Anomaly)) return;
            completeAt = now + CompletionCooldown;
            ResetIdle(now);
            RequestStanding(PetFullBodyPose.Complete, now);
            Arm();
        }

        internal void Interact()
        {
            long now = clock.ElapsedMilliseconds;
            ResetIdle(now);
            if (!Available) return;
            if (Pose == PetFullBodyPose.Sleep) SetPose(PetFullBodyPose.Wake, now + 800);
            else if (IsPatrolling || seatTransition != SeatTransition.None || Pose == PetFullBodyPose.Focused) ClearPose();
            Arm();
        }

        internal bool StartPatrol()
        {
            if (!Available || waiting ||
                (!IsSeated && !HasCue(PetFullBodyPose.Focused) && seatTransition != SeatTransition.Lowering))
                return false;
            ResetIdle(clock.ElapsedMilliseconds);
            bool started = BeginPatrol(true);
            Arm();
            return started;
        }

        internal bool StartWalkHome(int distance)
        {
            if (!Available || waiting || distance == 0 || HasCue(PetFullBodyPose.Complete) || HasCue(PetFullBodyPose.Anomaly))
                return false;

            long now = clock.ElapsedMilliseconds;
            ResetIdle(now);
            seatTransition = SeatTransition.None;
            pendingAction = PetFullBodyPose.None;
            SetWalkRoute(new[] { distance }, true, true);
            // The flight's final frame already has both feet down in this walk's first pose.
            BeginStandingAction(PetFullBodyPose.Walk01, now);
            Arm();
            return true;
        }

        internal bool PrepareLoungePreview()
        {
            if (!Available || HasCue(PetFullBodyPose.Anomaly) || HasCue(PetFullBodyPose.Complete)) return false;
            long now = clock.ElapsedMilliseconds;
            ResetIdle(now);
            if (working) focusAt = Math.Max(focusAt, now + 4000);
            ClearPose();
            Arm();
            return true;
        }

        private bool BeginPatrol(bool manual)
        {
            if (!Available) return false;
            int[] route = planPatrol();
            if (route == null || route.Length < 2 || route[0] == 0) return false;
            SetWalkRoute(route, manual, false);
            RequestStanding(PetFullBodyPose.Walk01, clock.ElapsedMilliseconds);
            return true;
        }

        private void SetWalkRoute(int[] route, bool manual, bool home)
        {
            walkRoute = route;
            walkLeg = 0;
            manualWalk = manual;
            IsWalkingHome = home;
            ConfigureWalkLeg();
        }

        private void ConfigureWalkLeg()
        {
            walkArrived = false;
            walkStart = walkLeg == 0 ? 0 : walkRoute[walkLeg - 1];
            walkDistance = walkRoute[walkLeg] - walkStart;
            double length = Math.Abs((double)walkDistance);
            double cruiseDuration = length / WalkSpeed;
            walkRamp = Math.Min(WalkRamp, cruiseDuration);
            walkDuration = cruiseDuration + walkRamp;
            gaitStartsAt = Math.Min(4, length * .12);
            lastPassAt = length - Math.Min(10, length * .30);
            closeStepAt = length - Math.Min(4, length * .12);
            // Fit whole steps between the compact passing poses that bracket the stride loop.
            walkStepCount = Math.Max(1, (int)Math.Round((lastPassAt - gaitStartsAt) / (WalkSpeed * StepDuration)));
            Travel = walkStart;
        }

        private void OnTick(object sender, EventArgs e)
        {
            timer.Stop();
            if (Available) Update(clock.ElapsedMilliseconds);
        }

        private void Update(long now)
        {
            if (IsPatrolling && !IsWalkingHome && isInUse()) ClearPose();
            else if ((IsPatrolling && ((!manualWalk && working) || waiting)) ||
                (HasCue(PetFullBodyPose.Focused) && (!working || waiting)))
            {
                BeginLower(now);
            }
            else if (seatTransition != SeatTransition.None) AdvanceSeat(now);
            else if (IsPatrolling) AdvanceWalk(now);
            else if (!IsSeated && now >= poseEnds) BeginLower(now);
            else if (Pose == PetFullBodyPose.Wake && now >= poseEnds) SetPose(PetFullBodyPose.None);
            else if (Pose == PetFullBodyPose.Sleep && (working || waiting)) SetPose(PetFullBodyPose.Wake, now + 800);

            if (!Available) return;
            if (Pose == PetFullBodyPose.None)
            {
                if (working && !waiting && now >= focusAt)
                {
                    focusAt = now + FocusCooldown;
                    RequestStanding(PetFullBodyPose.Focused, now);
                }
                else if (!working && !waiting)
                    UpdateIdle(now);
            }

            Arm();
        }

        private void AdvanceWalk(long now)
        {
            if (now < poseEnds) return;
            if (Pose == PetFullBodyPose.Stand)
            {
                walkLeg++;
                ConfigureWalkLeg();
                BeginStandingAction(PetFullBodyPose.Walk01, now);
                return;
            }
            if (walkArrived)
            {
                if (walkLeg + 1 < walkRoute.Length)
                    SetPose(PetFullBodyPose.Stand, now + pauseRandom.Next(380, 951));
                else
                {
                    ClearWalkRoute();
                    ResetIdle(now);
                    SetPose(PetFullBodyPose.Stand, now + 180);
                }
                return;
            }

            long elapsed = now - walkStarted;
            if (elapsed >= walkDuration)
            {
                walkArrived = true;
                // Publish the exact endpoint while the host still considers this a movement frame.
                PublishWalk(PetFullBodyPose.Walk06, walkRoute[walkLeg], now + WalkSample);
                return;
            }

            double distance = WalkDistanceAt(elapsed);
            PetFullBodyPose pose = WalkPoseAt(distance);
            long next = Math.Min(now + WalkSample, walkStarted + (long)Math.Ceiling(walkDuration));
            PublishWalk(pose, walkStart + (float)(FacingLeft ? -distance : distance), next);
        }

        private PetFullBodyPose WalkPoseAt(double distance)
        {
            if (distance < gaitStartsAt) return PetFullBodyPose.Walk01;
            if (distance >= closeStepAt) return PetFullBodyPose.Walk06;

            double steps = distance >= lastPassAt ? walkStepCount :
                (distance - gaitStartsAt) * walkStepCount / (lastPassAt - gaitStartsAt);
            // Start and finish at passing. The support foot travels farther in the down and passing artwork.
            double step = steps + .48;
            int foot = (int)step;
            double phase = step - foot;
            int frame = 0;
            if (phase >= .82) frame = 3;
            else if (phase >= .45) frame = 2;
            else if (phase >= .11) frame = 1;
            return PetFullBodyPose.Gait01 + (foot % 2) * 4 + frame;
        }

        private double WalkDistanceAt(long elapsed)
        {
            if (elapsed < walkRamp)
                return WalkSpeed * elapsed * elapsed / (2 * walkRamp);

            double remaining = walkDuration - elapsed;
            if (remaining < walkRamp)
                return Math.Abs((double)walkDistance) - WalkSpeed * remaining * remaining / (2 * walkRamp);

            return WalkSpeed * (elapsed - walkRamp / 2);
        }

        private void PublishWalk(PetFullBodyPose pose, float travel, long next)
        {
            Travel = travel;
            if (Pose != pose) SetPose(pose, next);
            else
            {
                poseEnds = next;
                changed();
            }
        }

        private void RequestStanding(PetFullBodyPose action, long now)
        {
            if (action != PetFullBodyPose.Walk01) ClearWalkRoute();
            if (seatTransition != SeatTransition.None)
            {
                pendingAction = action;
                seatTransition = SeatTransition.Rising;
            }
            else if (IsSeated)
            {
                pendingAction = action;
                seatTransition = SeatTransition.Rising;
                SetSeatFrame(0, now);
            }
            else BeginStandingAction(action, now);
        }

        private void BeginStandingAction(PetFullBodyPose action, long now)
        {
            if (action == PetFullBodyPose.Walk01)
            {
                FacingLeft = walkDistance < 0;
                walkStarted = now;
                SetPose(action, now + WalkSample);
            }
            else
                SetPose(action, now + (action == PetFullBodyPose.Focused ? FocusDuration : 1000));
        }

        private void BeginLower(long now)
        {
            ClearWalkRoute();
            pendingAction = PetFullBodyPose.None;
            if (seatTransition == SeatTransition.Rising)
            {
                seatTransition = SeatTransition.Lowering;
                return;
            }

            seatTransition = SeatTransition.Lowering;
            SetSeatFrame(SeatFrames.Length - 2, now);
        }

        private void AdvanceSeat(long now)
        {
            if (now < poseEnds)
            {
                if (IsCushionFading && now >= nextCushionSample)
                {
                    nextCushionSample = now + CushionSample;
                    changed();
                }
                return;
            }
            if (seatTransition == SeatTransition.Rising)
            {
                if (seatFrame + 1 < SeatFrames.Length)
                {
                    SetSeatFrame(seatFrame + 1, now);
                    return;
                }

                var action = pendingAction;
                pendingAction = PetFullBodyPose.None;
                seatTransition = SeatTransition.None;
                BeginStandingAction(action, now);
            }
            else if (seatFrame > 0) SetSeatFrame(seatFrame - 1, now);
            else
            {
                seatTransition = SeatTransition.None;
                SetPose(PetFullBodyPose.None);
                var settled = SettledOnLounge;
                if (settled != null) settled();
            }
        }

        private void SetSeatFrame(int index, long now)
        {
            cushionFrom = IsSeated || Pose == PetFullBodyPose.LoungeBrace ? 1f : CushionOpacityAt(now);
            cushionTo = CushionAtRiseEnd[seatTransition == SeatTransition.Rising ? index : Math.Max(0, index - 1)];
            seatFrame = index;
            seatStarted = now;
            nextCushionSample = now + CushionSample;
            SetPose(SeatFrames[index], now + SeatDurations[index]);
        }

        private float CushionOpacityAt(long now)
        {
            if (!IsCushionFading) return 0;
            float time = Math.Max(0f, Math.Min(1f, (float)(now - seatStarted) / SeatDurations[seatFrame]));
            return cushionFrom + (cushionTo - cushionFrom) * time;
        }

        private void UpdateIdle(long now)
        {
            bool patrolDue = patrolEnabled && now >= patrolAt;
            if (!patrolDue && now < idleAt) return;
            if (isInUse()) ResetIdle(now);
            else if (now >= idleAt) SetPose(PetFullBodyPose.Sleep);
            else
            {
                patrolAt = now + PatrolDelay;
                BeginPatrol(false);
            }
        }

        private void ResetIdle(long now)
        {
            idleAt = now + SleepDelay;
            patrolAt = now + PatrolDelay;
        }

        private void ClearPose()
        {
            timer.Stop();
            ClearWalkRoute();
            pendingAction = PetFullBodyPose.None;
            seatTransition = SeatTransition.None;
            SetPose(PetFullBodyPose.None);
        }

        private void ClearWalkRoute()
        {
            walkRoute = null;
            IsWalkingHome = false;
        }

        private void SetPose(PetFullBodyPose value, long until = long.MaxValue)
        {
            poseEnds = until;
            if (Pose == value) return;
            Pose = value;
            if (!IsWalking && value != PetFullBodyPose.Stand) FacingLeft = false;
            changed();
        }

        private void Arm()
        {
            timer.Stop();
            if (!Available) return;
            long next = poseEnds;
            if (IsCushionFading) next = Math.Min(next, nextCushionSample);
            if (Pose == PetFullBodyPose.None && !waiting)
            {
                if (working) next = Math.Min(next, focusAt);
                else
                {
                    next = Math.Min(next, idleAt);
                    if (patrolEnabled) next = Math.Min(next, patrolAt);
                }
            }
            if (next == long.MaxValue) return;
            timer.Interval = (int)Math.Max(1L, Math.Min(int.MaxValue, next - clock.ElapsedMilliseconds));
            timer.Start();
        }

        public void Dispose()
        {
            active = false;
            timer.Dispose();
        }

        private enum SeatTransition { None, Rising, Lowering }
    }
}
