using System;
using MechanicusVr.Xr;

namespace MechanicusVr.Core
{
    // Convert LOCAL metres to floor-aligned metres before moving the table.
    // The source heading then takes this floor into the game world about the fixed pivot.
    internal sealed class SeatedTable
    {
        readonly Tabletop table = new Tabletop();
        readonly AnalogButton leftGrip = new AnalogButton(), rightGrip = new AnalogButton();
        readonly SnapTurn snap = new SnapTurn();
        bool leftReady, rightReady, placed;
        int sourceId, battleId;
        Vec3 pivot, seat, forward, origin, anchor;
        Quat trackingToFloor = Quat.Identity, sourceHeading = Quat.Identity, seatHeading = Quat.Identity;
        float units = 1;

        public readonly SeatedSettings Settings = new SeatedSettings();
        // Use the calibrated table centre, independent of where the user looks
        // or leans. Tabletop.Offset is already scaled into base table metres.
        public Vec3 BoardFocus => pivot + sourceHeading * table.Offset * units;
        public Vec3 RequestedFocus { get; private set; }
        public bool Limited { get; private set; }
        public float UnitsPerMetre => units * table.Scale;
        Vec3 Floor(Vec3 local) => trackingToFloor * (local - origin);
        public Vec3 ToWorld(Vec3 local) => TableRig.WorldPosition(anchor, sourceHeading, units, table, Floor(local));
        public Quat ToWorldRotation(Quat local) => TableRig.WorldRotation(sourceHeading, table, trackingToFloor * local);
        public Vec3 ToLocal(Vec3 world)
        {
            var mapped = sourceHeading.Inverse * (world - anchor) / units;
            return origin + trackingToFloor.Inverse * (table.Rotation.Inverse * (mapped - table.Offset) / table.Scale);
        }

        public void Reset()
        {
            placed = Limited = false;
            RequestedFocus = Vec3.Zero;
            table.Reset();
            pivot = anchor = origin = Vec3.Zero;
            trackingToFloor = sourceHeading = Quat.Identity;
            units = 1;
            Release();
        }

        // A missing camera or a panel can interrupt a grab. Keep placement
        // across camera swaps until the next battle or deliberate recenter.
        public void Suspend() => Release();

        public bool NeedsPlacement(int source, bool recenter, int battle = 0) =>
            !placed || recenter || battle != battleId || (battle == 0 && source != sourceId);

        // True on placement, so the caller can record the actual eye and focus positions.
        public bool Update(int source, Vec3 camera, Quat cameraRotation, Vec3? focus, float unitsPerMetre,
            Vec3 head, Quat rotation, HandSample[] hands, bool controlsActive, bool recenter, float dt, bool scaleChanged = false,
            PlayArea area = null, int battle = 0)
        {
            var s = Settings;
            bool place = NeedsPlacement(source, recenter, battle);
            if (!place && source != sourceId) Suspend();
            sourceId = source;
            var before = BoardFocus;
            if (place)
            {
                Reset();
                battleId = battle;
                placed = true;
                seat = head;
                seatHeading = Heading(rotation);
                forward = seatHeading * Vec3.Forward;
                sourceHeading = Heading(cameraRotation);
                units = Positive(unitsPerMetre) ? unitsPerMetre : 1f;
                pivot = focus ?? camera + cameraRotation * Vec3.Forward * (units * s.FallbackMetres);
                before = pivot;
            }
            // Native camera zoom can change the computed input every frame. Only a
            // deliberate settings edit should change the base scale of a placed table.
            else if (scaleChanged && Positive(unitsPerMetre))
                units = unitsPerMetre;

            // Tip the whole board about its calibrated centre, including its input space.
            // Never inherit a moving native lens or bake pitch into the tracked head pose.
            trackingToFloor = (Quat.AxisAngle(Vec3.Right, s.InclineDegrees * (float)(Math.PI / 180))
                * seatHeading.Inverse).Normalized;
            float height = Tabletop.Clamp(s.HeightMetres, s.MinHeightMetres, s.MaxHeightMetres);
            origin = seat + forward * s.ForwardMetres - Vec3.Up * height;

            if (!controlsActive || hands == null)
                Release();
            else
                Move(head, rotation, hands, dt, ref before);

            // Commit only the permitted displacement. Rebase the common map so
            // grip anchors, both eyes and the inverse laser see the same limit.
            RequestedFocus = BoardFocus;
            var correction = area?.Correction(before, RequestedFocus) ?? Vec3.Zero;
            Limited = correction.X != 0 || correction.Z != 0;
            if (Limited) table.Rebase(sourceHeading.Inverse * -correction / units);

            // Limit artificial lift at the calibrated seat in effective metres.
            // A real lean past the lower limit needs only a temporary correction.
            // Never feed it back into the next frame's grip pivot or seat.
            float seated = table.Map(Floor(seat)).Y / table.Scale;
            float clamped = Tabletop.Clamp(seated, s.MinHeightMetres, s.MaxHeightMetres);
            if (clamped != seated) table.Translate(Vec3.Up * (clamped - seated));
            float clearance = table.Map(Floor(head)).Y / table.Scale;
            anchor = pivot + Vec3.Up * (Math.Max(0, s.MinHeightMetres - clearance) * UnitsPerMetre);
            return place;
        }

        // Use the screen right axis at the vertical singularity (top-down map).
        static Quat Heading(Quat pose)
        {
            Vec3 f = pose * Vec3.Forward;
            if (f.X * f.X + f.Z * f.Z < 1e-8f)
                f = Vec3.Cross(pose * Vec3.Right, Vec3.Up);
            return Quat.AxisAngle(Vec3.Up, (float)Math.Atan2(f.X, f.Z));
        }

        static bool Positive(float x) => x > 0 && !float.IsInfinity(x);
        static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);

        void Release()
        {
            leftGrip.Update(false, 0, Settings.Grip);
            rightGrip.Update(false, 0, Settings.Grip);
            table.Release();
            ReleaseSticks();
        }

        void ReleaseSticks()
        {
            leftReady = rightReady = false;
            snap.Update(false, 0, Settings.SnapPress, Settings.SnapRelease);
        }

        bool ReadGrip(AnalogButton button, HandSample hand)
        {
            var p = hand.GripPosition;
            bool valid = hand.Active && hand.GripValid && Finite(p.X) && Finite(p.Y) && Finite(p.Z)
                && Finite(hand.Squeeze);
            button.Update(valid, hand.Squeeze, Settings.Grip);
            return valid || !button.Released;
        }

        void Move(Vec3 head, Quat rotation, HandSample[] hands, float dt, ref Vec3 before)
        {
            var s = Settings;
            var left = hands.Length > 0 ? hands[0] : default;
            var right = hands.Length > 1 ? hands[1] : default;
            // Losing a held controller cancels the entire gesture. A deliberate release
            // can transition to the remaining hand without moving the grabbed point.
            if (!ReadGrip(leftGrip, left) || !ReadGrip(rightGrip, right))
            {
                Release();
                return;
            }
            int grips = (leftGrip.Down ? 1 : 0) | (rightGrip.Down ? 2 : 0);
            if (grips != 0)
            {
                ReleaseSticks();
                Vec3 l = Floor(left.GripPosition), r = Floor(right.GripPosition);
                // One grip follows the hand in 3D. Project two grips onto the
                // actual game floor, including any previous vertical translation.
                if (grips == 3) l.Y = r.Y = -table.Offset.Y / table.Scale;
                table.Move(grips, l, r, Vec3.Up, s.MinSpanMetres, s.MinScale, s.MaxScale);
            }
            else
            {
                table.Release();
                MoveSticks(head, rotation, left, right, Positive(dt) ? Math.Min(dt, s.MaxStepSeconds) : 0, ref before);
            }
        }

        bool ReadStick(HandSample hand, ref bool ready, out float x, out float y)
        {
            x = hand.StickX;
            y = hand.StickY;
            if (!hand.Active || !(hand.GripValid || hand.AimValid) || !Finite(x) || !Finite(y))
                ready = false;
            else
            {
                Stick.DeadZone(ref x, ref y, Settings.DeadZone);
                if (x == 0 && y == 0) ready = true;
            }
            if (!ready) x = y = 0;
            return ready;
        }

        void MoveSticks(Vec3 head, Quat rotation, HandSample left, HandSample right, float dt, ref Vec3 before)
        {
            var s = Settings;
            ReadStick(left, ref leftReady, out float x, out float z);
            bool valid = ReadStick(right, ref rightReady, out float turn, out float lift);
            if (Math.Abs(turn) > Math.Abs(lift)) lift = 0;
            else turn = 0;
            // Passing through the lift axis while deflected is not a return to neutral.
            int step = snap.Update(valid && Math.Abs(lift) < s.SnapRelease, turn, s.SnapPress, s.SnapRelease);
            float degrees = s.SmoothTurn ? turn * s.TurnDegreesPerSecond * dt : step * s.SnapDegrees;
            if (degrees != 0)
            {
                table.Snap(Floor(head), Vec3.Up, degrees * (float)(Math.PI / 180));
                // The view centre sweeps an arc around a stationary head.
                // Only constrain actual travel applied after the turn.
                before = BoardFocus;
            }
            if (x != 0 || z != 0 || lift != 0)
            {
                Vec3 travel = Heading(trackingToFloor * rotation) * new Vec3(x, 0, z) * s.TravelMetresPerSecond;
                table.Translate((travel + Vec3.Up * (lift * s.LiftMetresPerSecond)) * dt);
            }
        }
    }

    internal sealed class SeatedSettings
    {
        public float InclineDegrees = 25f;
        public float ForwardMetres = .7f, HeightMetres = .45f, FallbackMetres = 1.5f;
        public float MinHeightMetres = .2f, MaxHeightMetres = .9f;
        public float MinSpanMetres = .08f, MinScale = .4f, MaxScale = 2.5f;
        public float TravelMetresPerSecond = .6f, LiftMetresPerSecond = .3f, MaxStepSeconds = .05f;
        public float DeadZone = .2f, SnapPress = .7f, SnapRelease = .3f, SnapDegrees = 30;
        public bool SmoothTurn = false;
        public float TurnDegreesPerSecond = 60;
        public Thresholds Grip = new Thresholds(Thresholds.DefaultPress, Thresholds.DefaultRelease);
    }
}
