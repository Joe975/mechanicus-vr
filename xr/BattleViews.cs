using MechanicusVr.Core;

namespace MechanicusVr.Xr
{
    // Recorded in frames.bin. A failed validation retains both original
    // views for drawing, but cannot authorize the next physical input poll.
    internal enum BattleRefreshResult { Skipped = 0, Invalid = 1, Untracked = 2, Accepted = 3 }

    internal sealed class BattleViews
    {
        readonly XrView[] candidate = new XrView[2];

        public static bool Eligible(bool enabled, bool render, bool queuedBegin, bool valid, bool tracked) =>
            enabled && render && !queuedBegin && valid && tracked;

        public static bool ValidPair(XrView[] pair) => Valid(pair[0]) && Valid(pair[1]);

        static bool Valid(XrView view)
        {
            var p = view.Pose;
            var f = view.Fov;
            float norm = p.Qx*p.Qx + p.Qy*p.Qy + p.Qz*p.Qz + p.Qw*p.Qw;
            // Require a unit rotation within 1% in squared length. These
            // comparisons also reject NaNs without altering the runtime pose.
            return norm >= .99f && norm <= 1.01f &&
                Finite(p.Px) && Finite(p.Py) && Finite(p.Pz) &&
                new EyeFov(f.AngleLeft, f.AngleRight, f.AngleUp, f.AngleDown).Valid;
        }

        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        static bool Changed(XrPosef a, XrPosef b) =>
            a.Px != b.Px || a.Py != b.Py || a.Pz != b.Pz ||
            a.Qx != b.Qx || a.Qy != b.Qy || a.Qz != b.Qz || a.Qw != b.Qw;

        // Called only in game-thread preparation, after HUD capture. Never
        // expose a partially written pair, even if a runtime leaves an eye out.
        public BattleRefreshResult Refresh(XrSession session, long displayTime, XrView[] views,
            FrameTrace trace, ref bool trackedView)
        {
            bool inputTracked = trackedView;
            trackedView = false;
            candidate[0] = candidate[1] = default;
            trace.Mark(Phase.RefreshCall);
            bool valid = session.LocateViews(displayTime, candidate);
            trace.Mark(Phase.RefreshDone);
            var result = !valid ? BattleRefreshResult.Invalid :
                !session.ViewsTracked ? BattleRefreshResult.Untracked :
                !ValidPair(candidate) ? BattleRefreshResult.Invalid : BattleRefreshResult.Accepted;
            trace.Set(Phase.RefreshResult, (int)result);
            if (result != BattleRefreshResult.Accepted) return result;

            bool changed = Changed(views[0].Pose, candidate[0].Pose) || Changed(views[1].Pose, candidate[1].Pose);
            trace.Set(Phase.RefreshChanged, changed ? 1 : 0);
            views[0] = candidate[0];
            views[1] = candidate[1];
            trackedView = inputTracked; // A scripted view never gains physical input.
            return result;
        }
    }

    internal static class ViewPoses
    {
        // Reuse the scripted target computed once for this frame. Each raw
        // pair supplies its own midpoint, eye offsets and relative rotations.
        public static void Apply(XrView[] views, Vec3[] pos, Quat[] rot, bool scripted, Vec3 target, Quat orientation)
        {
            for (int e = 0; e < 2; e++)
            {
                var p = views[e].Pose;
                pos[e] = XrSpace.ToUnity(p.Px, p.Py, p.Pz);
                rot[e] = XrSpace.ToUnity(p.Qx, p.Qy, p.Qz, p.Qw);
            }
            if (!scripted) return;
            EyeRig.Head(pos[0], pos[1], rot[0], out var head, out var headRot);
            for (int e = 0; e < 2; e++)
                EyeRig.Rehead(pos[e], rot[e], head, headRot, target, orientation, out pos[e], out rot[e]);
        }

        public static XrView Layer(XrView view, Vec3 position, Quat rotation)
        {
            var p = XrSpace.ToXr(position);
            var q = XrSpace.ToXr(rotation);
            view.Pose = new XrPosef { Px = p.X, Py = p.Y, Pz = p.Z, Qx = q.X, Qy = q.Y, Qz = q.Z, Qw = q.W };
            return view;
        }
    }
}
