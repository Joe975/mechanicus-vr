using System;

namespace MechanicusVr.Core
{
    // Scripted head paths for checks with nobody in the headset (eye_freshness.py needs a still
    // hold and a moving head). Poses are in the OpenXR LOCAL space, in Unity handedness.
    public enum HeadPath { None, Hold, Yaw, Sway }

    internal struct HeadPathClock
    {
        HeadPath previous;
        float seconds;
        public float Step(HeadPath path,float dt)
        {
            // Loading time and still captures must not choose the starting
            // phase of a later motion check.
            seconds = path == previous ? seconds + dt : 0f;
            previous = path;
            return seconds;
        }
    }

    public static class ScriptedHead
    {
        public static bool TryParse(string text, out HeadPath path)
        {
            path = HeadPath.None;
            if (string.IsNullOrEmpty(text)) return true;
            switch (text.Trim().ToLowerInvariant())
            {
                case "": case "none": path = HeadPath.None; return true;
                case "hold": path = HeadPath.Hold; return true;
                case "yaw": path = HeadPath.Yaw; return true;
                case "sway": path = HeadPath.Sway; return true;
                default: return false;
            }
        }

        // Hold: the head at the LOCAL origin looking forward. Yaw: turns left and right by
        // `degrees` with a `period`-second cycle. Sway: moves sideways by `metres` on the same cycle.
        public static void Pose(HeadPath path, float t, float degrees, float metres, float period, out Vec3 position, out Quat rotation)
        {
            position = Vec3.Zero;
            rotation = Quat.Identity;
            if (period <= 0f) period = 2f;
            float s = (float)Math.Sin(2 * Math.PI * t / period);
            if (path == HeadPath.Yaw) rotation = Quat.AxisAngle(Vec3.Up, (float)(degrees * Math.PI / 180.0) * s);
            else if (path == HeadPath.Sway) position = new Vec3(metres * s, 0, 0);
        }
    }

    public static class EyeRig
    {
        // The tracked head pose from the two eye poses: the midpoint, with the left eye's rotation
        // (OpenXR runtimes give both eyes the head's orientation).
        public static void Head(Vec3 left, Vec3 right, Quat leftRotation, out Vec3 position, out Quat rotation)
        {
            position = (left + right) * 0.5f;
            rotation = leftRotation.Normalized;
        }

        // Keep an eye's offset from the tracked head but put that head at a new pose.
        public static void Rehead(Vec3 eye, Quat eyeRotation, Vec3 head, Quat headRotation,
            Vec3 newHead, Quat newHeadRotation, out Vec3 position, out Quat rotation)
        {
            var inv = headRotation.Normalized.Inverse;
            var local = inv * (eye - head);
            position = newHead + newHeadRotation * local;
            rotation = (newHeadRotation * (inv * eyeRotation)).Normalized;
        }

        // An eye's world pose: the anchor (the game camera) carries the LOCAL space, and one real
        // metre is `unitsPerMetre` game units, so the eye separation scales with the world.
        public static void World(Vec3 anchor, Quat anchorRotation, float unitsPerMetre, Vec3 eye, Quat eyeRotation,
            out Vec3 position, out Quat rotation)
        {
            position = anchor + anchorRotation * (eye * unitsPerMetre);
            rotation = (anchorRotation * eyeRotation).Normalized;
        }

        // Game units per real metre so the anchor's focus point (the camera rig's pivot, `distance`
        // units away) appears `viewMetres` away. A fixed value wins when it is positive.
        public static float UnitsPerMetre(float fixedValue, float distance, float viewMetres)
        {
            if (fixedValue > 0f) return fixedValue;
            if (!(distance > 0f) || !(viewMetres > 0f)) return 1f;
            return distance / viewMetres;
        }
    }

    // One frame in flight between the game thread and the render thread. OpenXR needs
    // xrBeginFrame (render thread) for frame N before xrWaitFrame (game thread) for N+1.
    public class FrameGate
    {
        int issued, reached;
        public int Issued => issued;
        public int Reached => System.Threading.Thread.VolatileRead(ref reached);
        public bool Idle => Reached == issued;
        // Only the game thread prepares the pair. An early Begin reserves
        // this same gate but cannot access the textures until Seal.
        internal bool Preparing { get; set; }
        internal bool CanPrepare => Idle || Preparing;
        public void Issue() => issued++;
        public void Reach() => System.Threading.Interlocked.Increment(ref reached);
    }
}
