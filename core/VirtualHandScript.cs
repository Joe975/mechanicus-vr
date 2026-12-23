using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using MechanicusVr.Xr;

namespace MechanicusVr.Core
{
    // One update emits one pair of raw samples. Never collapse multiple button edges into a
    // slow frame. The only requests that leave this class are for LOCAL points to aim at.
    internal sealed class VirtualHandScript
    {
        public Vec3 Origin = new Vec3(.22f, -.24f, .32f);
        public float ClickSeconds = .1f, AimSeconds = .08f, RecenterSeconds = 1.25f, IdleSeconds = 5f;

        readonly HandSample[] state = new HandSample[2];
        readonly Queue<VirtualHandCommand> pending = new Queue<VirtualHandCommand>();
        readonly Action<JsonLine> report;
        long offset;
        int line;
        bool ready, partialLine, discardTail;
        VirtualHandCommand current;
        enum Phase { Waiting, Aiming, Pressed, Releasing }
        Phase phase;
        float deadline, lastCommand;

        public VirtualHandScript(Action<JsonLine> report) { this.report = report; }

        // Reopen for each poll. Commit the byte offset only at LF, including across a partial
        // UTF-8 character or a writer holding the file open. Never rewind after focus loss.
        public void Read(Stream file)
        {
            if (file.Length <= offset) return;
            file.Position = offset;
            using (var bytes = new MemoryStream())
            {
                int b;
                while ((b = file.ReadByte()) >= 0)
                {
                    if (b != '\n') { bytes.WriteByte((byte)b); continue; }
                    string text = Encoding.UTF8.GetString(bytes.GetBuffer(), 0, (int)bytes.Length)
                        .TrimStart('\uFEFF').Trim();
                    bytes.SetLength(0);
                    offset = file.Position;
                    line++;
                    if (discardTail) discardTail = false;
                    else if (text.Length != 0 && text[0] != '#')
                        pending.Enqueue(new VirtualHandCommand(line, text));
                }
                partialLine = bytes.Length != 0;
            }
        }

        public void Reset(bool overlayLost = false)
        {
            ready = false;
            Release();
            // A closed guide or keyboard changes the meaning of every
            // remaining pixel. Do not feed that batch to the game below it.
            if (overlayLost)
            {
                discardTail |= partialLine;
                while (current != null || pending.Count > 0)
                {
                    if (current == null) current = pending.Dequeue();
                    Finish("overlay reset before completion");
                }
                return;
            }
            if (current != null && phase != Phase.Waiting) Finish("reset before completion");
        }

        public void Tick(float now, HandSample[] hands, Func<bool, int, int, Vec3> target)
        {
            if (!ready)
            {
                for (int i = 0; i < 2; i++)
                    if (!state[i].Active) Pose(i, Start(i), -Vec3.Up);
                ready = true; // The real recognizers need a valid, neutral sample to arm.
            }
            else if (current != null || pending.Count != 0)
            {
                lastCommand = now;
                if (current == null) Begin(now, target);
                else Advance(now, target);
            }
            else if (now - lastCommand >= IdleSeconds && (Held(state[0]) || Held(state[1])))
            {
                Release();
                report(new JsonLine().Str("kind", "virtual-hands").Str("status", "failed")
                    .Bool("ok", false).Str("detail", "idle timeout released outstanding controls"));
            }

            hands[0] = state[0];
            hands[1] = state[1];
        }

        void Begin(float now, Func<bool, int, int, Vec3> target)
        {
            var c = current = pending.Dequeue();
            report(Record("started"));
            if (!c.Parse(ClickSeconds, RecenterSeconds)) { Finish("invalid command"); return; }

            switch (c.Verb)
            {
                case "wait":
                    phase = Phase.Waiting;
                    deadline = now + c.Seconds;
                    return;
                case "release":
                    Release();
                    break;
                case "stick":
                    state[c.Hand].StickX = c.StickX;
                    state[c.Hand].StickY = c.StickY;
                    break;
                case "pose":
                case "glove":
                    if (!Pose(c.Hand, c.Position, c.Direction, c.Verb == "glove")) { Finish("invalid direction"); return; }
                    break;
                case "panel":
                case "world":
                    if (!Aim(target)) return;
                    if (c.Button != null)
                    {
                        phase = Phase.Aiming;
                        deadline = now + AimSeconds;
                        return;
                    }
                    break;
                default:
                    Press(now);
                    return;
            }
            Finish();
        }

        void Advance(float now, Func<bool, int, int, Vec3> target)
        {
            if (now < deadline) return;
            switch (phase)
            {
                case Phase.Aiming:
                    // Recheck before pressing. A panel can disappear while the laser settles.
                    if (Aim(target)) Press(now);
                    return;
                case Phase.Pressed:
                    // TapOrHold samples the button while down. Even on a slow frame it must
                    // see the full hold duration before the release edge.
                    if (current.Hold) { phase = Phase.Releasing; return; }
                    goto case Phase.Releasing;
                case Phase.Releasing:
                    SetButton(0);
                    break;
            }
            Finish();
        }

        Vec3 Start(int hand) => new Vec3(hand == 0 ? -Origin.X : Origin.X, Origin.Y, Origin.Z);

        bool Aim(Func<bool, int, int, Vec3> target)
        {
            var c = current;
            Vec3 point;
            try { point = target(c.Verb == "world", c.X, c.Y); }
            catch (Exception ex) { Finish("target resolver: " + ex.Message); return false; }
            var origin = Start(c.Hand);
            if (Pose(c.Hand, origin, point - origin)) return true;
            Finish("no " + c.Verb + " target");
            return false;
        }

        bool Pose(int hand, Vec3 origin, Vec3 direction, bool glove = false)
        {
            if (!VirtualHandCommand.Finite(direction.Length) || direction.Length == 0) return false;
            // Yaw then local pitch, with zero roll. Also handles straight up/down and -Z.
            float yaw = (float)Math.Atan2(direction.X, direction.Z);
            float pitch = (float)Math.Atan2(-direction.Y, new Vec3(direction.X, 0, direction.Z).Length);
            Quat q = Quat.AxisAngle(Vec3.Up, yaw) * Quat.AxisAngle(Vec3.Right, pitch);
            ref var h = ref state[hand];
            h.Active = h.AimValid = h.GripValid = true;
            var aim = new PanelPose(origin, q);
            if (glove) aim = HandFit.Aim(hand, aim);
            // A real controller's grip pose is well away from its laser pose.
            var grip = HandFit.Mirror(HandFit.IndexGrip, hand).Into(aim);
            h.AimPosition = aim.Position;
            h.AimRotation = aim.Rotation;
            h.GripPosition = grip.Position;
            h.GripRotation = grip.Rotation;
            return true;
        }

        void Press(float now)
        {
            if (!current.Pulse)
            {
                SetButton(current.Level);
                Finish();
                return;
            }
            SetButton(1);
            phase = Phase.Pressed;
            deadline = now + current.Seconds;
        }

        void SetButton(float level)
        {
            ref var h = ref state[current.Hand];
            switch (current.Button)
            {
                case "select": h.Select = level; break;
                case "back": h.Back = level; break;
                case "confirm": h.Confirm = level; break;
                case "grip": h.Squeeze = level; break;
                case "stickclick": h.StickClick = level; break;
                case "touch": h.TriggerTouched = level > .5f; break;
            }
        }

        static bool Held(HandSample h) => h.Select != 0 || h.Back != 0 || h.Confirm != 0 ||
            h.Squeeze != 0 || h.StickClick != 0 || h.StickX != 0 || h.StickY != 0;

        void Release()
        {
            for (int i = 0; i < 2; i++)
            {
                ref var h = ref state[i];
                h.TriggerTouched = false;
                h.Select = h.Back = h.Confirm = h.Squeeze = h.StickClick = h.StickX = h.StickY = 0;
            }
        }

        JsonLine Record(string status) => new JsonLine().Str("kind", "virtual-hands")
            .Int("line", current.Line).Str("command", current.Text).Str("marker", current.Marker)
            .Str("status", status);

        void Finish(string error = null)
        {
            if (error != null) Release();
            var result = Record(error == null ? "completed" : "failed").Bool("ok", error == null)
                .Str("detail", error);
            current = null;
            report(result);
        }
    }
}
