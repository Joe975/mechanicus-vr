using System;

namespace MechanicusVr.Core
{
    // Called on the game thread between submissions. Keep the pair alive until the
    // previous render event has completed, even when Unity unloads scene resources.
    internal sealed class EyeTextures
    {
        readonly Action<IntPtr> retain, release;
        public IntPtr Left { get; private set; }
        public IntPtr Right { get; private set; }
        public int Generation { get; private set; }

        public EyeTextures(Action<IntPtr> retain, Action<IntPtr> release)
        {
            this.retain = retain;
            this.release = release;
        }

        public void Set(FrameGate gate, IntPtr left, IntPtr right)
        {
            if (!gate.CanPrepare) throw new InvalidOperationException("previous eye copy is still in flight");
            if ((left == IntPtr.Zero) != (right == IntPtr.Zero) || (left != IntPtr.Zero && left == right))
                throw new InvalidOperationException("invalid stereo texture pair");
            if (Left == left && Right == right) return;
            if (left != IntPtr.Zero)
            {
                retain(left);
                try { retain(right); }
                catch { release(left); throw; }
            }
            var oldLeft = Left;
            var oldRight = Right;
            Left = left;
            Right = right;
            Generation++;
            if (oldLeft != IntPtr.Zero) { release(oldLeft); release(oldRight); }
        }
    }
}
