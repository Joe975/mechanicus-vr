using System;

namespace MechanicusVr.Core
{
    // Only the game thread touches this state. While the first ticket is
    // outstanding, let Unity advance instead of spinning in the next Update.
    // The render callback and its gate keep full ownership of the frame.
    internal sealed class FirstSubmission
    {
        public bool Armed { get; private set; }
        long start;
        public bool Pending { get; private set; }
        public int Deferred { get; private set; }
        public const float DefaultMs = 5000;

        public void Reset()
        {
            Armed = true;
            Pending = false;
            Deferred = 0;
        }

        public void Issued(long now, float limitMs)
        {
            if (!Armed) return;
            Armed = false;
            if (limitMs == 0) return;
            start = now;
            Pending = true;
        }

        public double Elapsed(long now, long frequency) => (now - start) * 1000.0 / frequency;

        public bool Ready(bool idle, long now, long frequency, float limitMs)
        {
            if (!Pending) return true;
            if (idle)
            {
                Pending = false;
                return true;
            }
            float limit = limitMs >= 0 && limitMs <= 60000 ? limitMs : DefaultMs;
            if (Elapsed(now, frequency) >= limit)
                throw new TimeoutException("first render submission still pending after " + limit + " ms");
            Deferred++;
            return false;
        }
    }
}
