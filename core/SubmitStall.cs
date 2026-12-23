using System;

namespace MechanicusVr.Core
{
    // Thrown when the render thread is still busy with a frame after the limit.
    internal sealed class SubmitStallException : Exception
    {
        public SubmitStallException(string message) : base(message) { }
    }

    // Time spent waiting for the render thread. One long gap between two looks
    // means this thread didn't run either (the whole game was paused), so it
    // only counts as one step.
    internal struct StallWait
    {
        double spent, last;

        public static StallWait Start(double nowMs) => new StallWait { last = nowMs };

        public bool Over(double nowMs, double limitMs, double stepMs = 100)
        {
            spent += Math.Max(0,Math.Min(nowMs-last,stepMs));
            last = nowMs;
            return spent > limitMs;
        }
    }

    // A stalled frame closes the headset session. Open it again, but not over
    // and over when the cause stays.
    internal sealed class StallRestarts
    {
        readonly double[] times = new double[16];
        int next;

        public StallRestarts()
        {
            for (int i=0;i<times.Length;i++) times[i] = double.NegativeInfinity;
        }

        // True when a restart may go ahead: fewer than limit in the last window seconds.
        public bool Allow(double now, int limit, double window)
        {
            int recent = 0;
            foreach (var t in times) if (now-t < window) recent++;
            if (recent >= Math.Min(limit,times.Length)) return false;
            times[next] = now;
            next = (next+1)%times.Length;
            return true;
        }
    }
}
