using System;

namespace MechanicusVr.Core
{
    // Both access paths write the same RaycastHit[] and must query again
    // when full. Unity may omit even the nearest surface on saturation.
    internal abstract class BoardRaycast<TRay>
    {
        readonly Type hitType;
        Array buffer;
        public bool TypedRefused { get; private set; }

        protected BoardRaycast(Type hitType)
        {
            this.hitType = hitType;
            buffer = Array.CreateInstance(hitType, 16);
        }

        protected abstract int Fill(TRay ray, Array buffer, bool typed);
        protected abstract BoardHits Collect(Array buffer, int count, bool throughPlatform, bool typed);
        protected abstract void Refused(Exception error);

        public BoardHits Cast(TRay ray, bool throughPlatform, bool typed)
        {
            if (!typed) TypedRefused = false;
            if (typed && !TypedRefused)
            {
                try { return Trace(ray, throughPlatform, true); }
                catch (Exception e) when (!(e is OutOfMemoryException) && !(e is OverflowException))
                {
                    // Discard all partial contacts. Never retry a normal miss
                    // or ambiguity, and leave reflection failures to BoardAim.
                    TypedRefused = true;
                    Refused(e);
                }
            }
            return Trace(ray, throughPlatform, false);
        }

        BoardHits Trace(TRay ray, bool throughPlatform, bool typed)
        {
            while (true)
            {
                int count = Fill(ray, buffer, typed);
                if (count < 0 || count > buffer.Length) throw new InvalidOperationException("Invalid board hit count");
                if (count < buffer.Length) return Collect(buffer, count, throughPlatform, typed);
                buffer = Array.CreateInstance(hitType, checked(buffer.Length * 2));
            }
        }
    }
}
