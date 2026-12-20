using System;
using System.Threading;

namespace MechanicusVr.Core
{
    // A delivery timeout is latched. Never pay a deferred event wait on
    // every frame, or mistake the fallback for an active measurement arm.
    internal sealed class EarlyBeginTrial
    {
        public bool Refused { get; private set; }
        public bool Select(bool requested, bool rendering)
        {
            if (!requested) Refused = false;
            return requested && rendering && !Refused;
        }
        public void Timeout() => Refused = true;
        public static double Budget(float ms) => ms >= 1f && ms <= 30f ? ms : 16f;
    }

    internal interface IFrameCommands
    {
        void Begin();
        void Copy();
        void End(bool layer);
    }

    // One Wait owns one ticket until the final render callback, including
    // empty submissions. Only render callbacks touch Begin, Copy or End.
    internal sealed class FrameDispatch
    {
        static int sequence;
        readonly IFrameCommands commands;
        readonly FrameTrace trace;
        readonly object callbacks = new object();
        public readonly FrameGate Gate = new FrameGate();
        volatile int earlyId, submitId;
        volatile bool beginFinished;
        volatile string error;
        bool early, sealedFrame, layer;
        public bool BeginFinished => beginFinished;
        public string Error => error;

        // Read-only policy for Update. The end-of-frame gate is unconditional.
        public bool NeedsInputWait(bool overlap) => (!overlap && !Gate.Idle) || Error != null;

        public FrameDispatch(IFrameCommands commands, FrameTrace trace = null)
        {
            this.commands = commands;
            this.trace = trace;
        }

        public void Reset()
        {
            if (!Gate.Idle) throw new InvalidOperationException("render callback still outstanding");
            error = null;
        }

        // IDs advance across restarts. A stale or repeated callback cannot
        // operate on the next frame. Zero means no event.
        static int Ticket() => (Interlocked.Increment(ref sequence) & 0x3fffffff) + 1;

        public int Open(bool requestEarly)
        {
            if (!Gate.Idle) throw new InvalidOperationException("previous frame still in flight");
            Gate.Issue();
            error = null;
            sealedFrame = false;
            early = requestEarly;
            beginFinished = false;
            earlyId = early ? Ticket() : 0;
            return earlyId;
        }

        // Include time spent delivering the event in the budget. A native
        // call already in progress cannot be cancelled by the game thread.
        public bool AwaitBegin(long start, double budgetTicks, Func<long> clock, Action yieldThread)
        {
            while (!beginFinished)
            {
                if (clock() - start >= budgetTicks) return false;
                yieldThread();
            }
            return true;
        }

        public bool Prepare()
        {
            if (Gate.Idle || sealedFrame || Gate.Preparing)
                throw new InvalidOperationException("frame is not awaiting preparation");
            if (early && (!beginFinished || error != null)) return false;
            Gate.Preparing = true;
            return true;
        }

        // After LocateViews, issue a Begin callback independently of drawing
        // the eyes. No swapchain calls or source copies until Seal + submit.
        // The render callbacks serialize. Submit supplies a missing Begin.
        public int QueueBegin()
        {
            if (Gate.Idle || !Gate.Preparing || sealedFrame || early)
                throw new InvalidOperationException("Begin unavailable");
            early = true;
            earlyId = Ticket();
            return earlyId;
        }

        public int Seal(bool withLayer)
        {
            if (Gate.Idle || sealedFrame || (withLayer && !Gate.Preparing))
                throw new InvalidOperationException("invalid frame submission");
            sealedFrame = true;
            Gate.Preparing = false;
            layer = withLayer;
            submitId = Ticket();
            return submitId;
        }

        void Begin()
        {
            try
            {
                trace?.Mark(Phase.BeginCall);
                commands.Begin();
                trace?.Mark(Phase.Begun);
            }
            catch (Exception e) { error = "begin: " + e.Message; }
            finally { beginFinished = true; }
        }

        public void Callback(int id)
        {
            // Only render callbacks take this lock. The game thread never
            // waits on it, even on timeout or shutdown.
            lock (callbacks)
            {
                if (id == 0) return;
                if (id == earlyId)
                {
                    earlyId = 0;
                    Begin();
                    return;
                }
                if (id != submitId) return;
                submitId = 0;
                earlyId = 0;
                try
                {
                    trace?.Mark(Phase.Callback);
                    // Late mode, or a missing early event on an empty fallback.
                    if (!beginFinished) Begin();
                    if (error != null) return;
                    bool copied = false;
                    try
                    {
                        if (layer) { commands.Copy(); copied = true; }
                    }
                    finally { commands.End(copied); }
                    trace?.Mark(Phase.Ended);
                }
                catch (Exception e) { error = "submit: " + e.Message; }
                finally { Gate.Reach(); }
            }
        }
    }
}
