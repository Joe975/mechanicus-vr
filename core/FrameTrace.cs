using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace MechanicusVr.Core
{
    // One fixed-width sample. The callback writes timestamps only. The game
    // thread reads it after FrameGate.Reach, before issuing another sample.
    internal enum Phase
    {
        Frame, Window, UtcTicks, Frequency, Mode, VSync, Cap, Rows, Generation, Gc,
        ManagedBytes, InputGateTicks, InputSyncTicks, Focus, PredictedDisplay, PredictedPeriod, Width, Height,
        HudStart, Collected, Found, Grouped, HudPasses, Hud0, Hud0Done, Hud1, Hud1Done,
        Hud2, Hud2Done, Hud3, Hud3Done, Isolated,
        Update, InputDone, EndOfFrame, Gate, Wait, Locate, Placed, Captured,
        Early, BeginIssued, BeginCall, PanelBefore, PanelStart, PanelDone, PanelHit, LocateCall,
        RefreshBattle, RefreshCall, RefreshDone, RefreshResult, RefreshChanged, EyeSetup,
        Drawn, Native, Issued, Callback, Begun, AcquiredL, CopiedL, ReleasedL,
        AcquiredR, CopiedR, ReleasedR, Ended
    }

    internal sealed class FrameTrace
    {
        static readonly string[] names = Enum.GetNames(typeof(Phase));
        readonly long[] ticks = new long[names.Length];
        public bool Recording { get; private set; }
        static readonly byte[] header = Encoding.ASCII.GetBytes("MECHVR1 " + string.Join(" ", names) + "\n");

        public static void Header(BinaryWriter writer)
        {
            var stream = writer.BaseStream;
            if (stream.Length == 0) { writer.Write(header); return; }
            // A live toggle may reopen our trace. Never append a new stride
            // to legacy fields or resume after a partial record.
            stream.Position = 0;
            foreach (byte b in header)
                if (stream.ReadByte() != b) throw new InvalidDataException("different frame timing header");
            if ((stream.Length - header.Length) % (8 * names.Length) != 0)
                throw new InvalidDataException("partial frame timing record");
            stream.Position = stream.Length;
        }

        public void Start(int frame, int window, long update, long inputDone, long endOfFrame)
        {
            Array.Clear(ticks, 0, ticks.Length);
            Recording = true;
            Set(Phase.Frame, frame);
            Set(Phase.Window, window);
            Set(Phase.Frequency, Stopwatch.Frequency);
            Set(Phase.Update, update);
            Set(Phase.InputDone, inputDone);
            Set(Phase.EndOfFrame, endOfFrame);
            Set(Phase.UtcTicks, DateTime.UtcNow.Ticks);
            Mark(Phase.Gate);
        }

        public void Set(Phase phase, long value)
        {
            if (Recording) ticks[(int)phase] = value;
        }

        public void Mark(Phase phase)
        {
            if (Recording) ticks[(int)phase] = Stopwatch.GetTimestamp();
        }

        public bool Finish(BinaryWriter writer)
        {
            if (!Recording) return false;
            Recording = false;
            // Keep partial frames distinguishable from successful submits.
            foreach (long value in ticks) writer.Write(value);
            return true;
        }
    }
}
