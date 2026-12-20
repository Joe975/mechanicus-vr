using System;
using System.Collections.Generic;

namespace MechanicusVr.Core
{
    // Build a fresh union of graphic owners and still-active canvases from the
    // last full scene scan. An independent scan can audit it on the same frame.
    internal sealed class CanvasRoster<T> where T : class
    {
        readonly List<T> live = new List<T>();
        readonly Func<T,T> root;
        public List<T> Live => live;
        public CanvasRoster(Func<T,T> activeRoot) { root = activeRoot; }

        public void Add(T canvas)
        {
            T r = root(canvas);
            if (r != null && !live.Contains(r)) live.Add(r);
        }

        public void Clear() => live.Clear();

        public bool Complete(T anchor, T[] previous, T[] audit)
        {
            // A stale registry cannot borrow its anchor from a reference scan.
            if (anchor == null || !live.Contains(anchor) || previous == null) return false;
            foreach (var canvas in previous) Add(canvas);
            if (audit == null) return true;
            foreach (var canvas in audit)
            {
                var r = root(canvas);
                if (r != null && !live.Contains(r)) return false;
            }
            return true;
        }
    }
}
