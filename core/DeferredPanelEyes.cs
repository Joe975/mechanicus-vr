using System;

namespace MechanicusVr.Core
{
    // Unity may lose the backing texture without replacing its managed wrapper.
    internal struct PanelEyeTarget
    {
        readonly object owner;
        internal readonly IntPtr Native;
        internal readonly int Width, Height;

        internal PanelEyeTarget(object owner, IntPtr native, int width, int height)
        {
            this.owner = owner;
            Native = native;
            Width = width;
            Height = height;
        }

        internal bool Valid => owner != null && Native != IntPtr.Zero && Width > 0 && Height > 0;
        internal bool Same(PanelEyeTarget other) => ReferenceEquals(owner, other.owner) &&
            Native == other.Native && Width == other.Width && Height == other.Height;
    }

    // Lives only on the game thread, separately from the managed file writer.
    internal sealed class DeferredPanelEyes
    {
        readonly PanelEyeTarget left, right;
        readonly int frame, submitted;
        bool pending = true;

        internal DeferredPanelEyes(PanelEyeTarget left, PanelEyeTarget right, int frame, int submitted)
        {
            if (!left.Valid || !right.Valid || left.Native == right.Native ||
                left.Width != right.Width || left.Height != right.Height)
                throw new ArgumentException("invalid panel eye targets");
            this.left = left;
            this.right = right;
            this.frame = frame;
            this.submitted = submitted;
        }

        internal void Cancel() => pending = false;

        // Called only at entry to the next Render, after the previous callback
        // drained successfully. Empty frames can intervene without drawing eyes.
        internal string Take(PanelEyeTarget currentLeft, PanelEyeTarget currentRight, int readFrame, int retired)
        {
            if (!pending) return "panel read cancelled or already consumed";
            pending = false;
            if (readFrame <= frame || retired != submitted + 1) return "panel submission not confirmed";
            if (!left.Same(currentLeft) || !right.Same(currentRight)) return "panel eye targets changed or lost";
            return null;
        }
    }
}
