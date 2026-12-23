using System;
using System.Collections.Generic;

namespace MechanicusVr.Core
{
    // One key on a panel, in the panel's own metres. X right, Y up.
    internal struct PokeKey
    {
        public int Id;
        public float Left, Right, Bottom, Top;
        // False for a weapon that can't be used now. It stays low and never presses.
        public bool Live;
        // Beside the weapons plate, on the same bar.
        public bool Aside;
        public bool Contains(float x, float y, float margin = 0) =>
            x >= Left-margin && x <= Right+margin && y >= Bottom-margin && y <= Top+margin;
        public Vec3 Centre => new Vec3((Left+Right)*.5f,(Bottom+Top)*.5f,0);
    }

    internal enum PokeEvent { None, Touch, Press, Release }

    // One fingertip against raised keys. The tip is in panel metres with Z the
    // height in front of the plate. A press must come down through the top of the
    // key. A finger from the side, from behind, sliding across or already there
    // when keys appear does nothing until it lifts clear.
    internal sealed class FingerPoke
    {
        public float Raise = .016f, PressAt = .008f, ReleaseAt = .004f, Slip = .014f, Near = .035f, Jump = .15f, Gap = .1f;
        public int Key { get; private set; }
        public int Hover { get; private set; }
        public bool Close { get; private set; }
        public bool Pressed { get; private set; }
        public float Sink { get; private set; }
        bool seen;
        Vec3 last;
        float time;
        float startX, startY;

        public void Reset()
        {
            Drop();
            Hover = 0;
            Close = seen = false;
        }

        void Drop()
        {
            Key = 0;
            Sink = 0;
            Pressed = false;
        }

        // A pause, menu or lost tracking leaves an old position behind. Never join
        // it to the next one.
        public PokeEvent Step(bool ready, Vec3 tip, IList<PokeKey> keys, float now)
        {
            if (!(now-time < Gap)) seen = false;
            time = now;
            return Step(ready,tip,keys);
        }

        public PokeEvent Step(bool ready, Vec3 tip, IList<PokeKey> keys)
        {
            bool was = Pressed;
            if (!(tip.Length < float.PositiveInfinity) || keys == null || keys.Count == 0)
            {
                Reset();
                return was ? PokeEvent.Release : PokeEvent.None;
            }
            var before = last;
            bool follows = seen && (tip-before).Length <= Jump;
            last = tip;
            seen = true;
            Hover = 0;
            Close = false;
            if (tip.Z > -Near && tip.Z < Raise+Near)
                foreach (var k in keys)
                    if (k.Contains(tip.X,tip.Y,Near))
                    {
                        Close = true;
                        if (k.Live && k.Contains(tip.X,tip.Y)) Hover = k.Id;
                    }

            if (!ready || !follows) { Drop(); return was ? PokeEvent.Release : PokeEvent.None; }

            var heard = PokeEvent.None;
            if (Key == 0)
            {
                if (!(before.Z >= Raise && tip.Z < Raise)) return PokeEvent.None;
                var at = before + (tip-before)*((before.Z-Raise)/(before.Z-tip.Z));
                foreach (var k in keys)
                    if (k.Live && k.Contains(at.X,at.Y)) { Key = k.Id; startX = at.X; startY = at.Y; break; }
                if (Key == 0) return PokeEvent.None;
                heard = PokeEvent.Touch;
            }

            bool present = false;
            foreach (var k in keys)
                // A click can disable its own key while the finger is still on it.
                if (k.Id == Key && (k.Live || Pressed)) { present = true; break; }
            float x = tip.X-startX, y = tip.Y-startY, depth = Raise-tip.Z;
            float slide = Pressed ? Slip*2 : Slip;
            if (!present || depth < 0 || x*x+y*y > slide*slide)
            {
                Drop();
                return was ? PokeEvent.Release : PokeEvent.None;
            }
            Sink = Math.Min(depth,Raise);
            if (!Pressed && depth >= Math.Max(.001f,PressAt)) { Pressed = true; return PokeEvent.Press; }
            if (Pressed && depth <= Math.Min(ReleaseAt,PressAt*.75f)) { Pressed = false; return PokeEvent.Release; }
            return heard;
        }
    }

    // Ending a turn takes a push that is held down, as it does with the laser.
    internal sealed class PokeHold
    {
        public readonly HoldToConfirm Guard = new HoldToConfirm();
        public int Key { get; private set; }
        public int Hand { get; private set; }

        public void Begin(int key, int hand)
        {
            Reset();
            Key = key;
            Hand = hand;
        }

        public void Reset()
        {
            Guard.Reset();
            Key = 0;
        }

        // held: the finger still has this key down. guarded: the key still ends
        // the turn. True once, when the hold is complete.
        public bool Step(bool held, bool guarded, float dt, float now, float notice)
        {
            if (Key == 0) return false;
            bool fire = Guard.Tick(held,guarded,dt,now,notice);
            if (!guarded || (!held && Guard.Prompt != HoldPrompt.Cancelled)) Reset();
            return fire;
        }
    }

    // A fist closed over the keys points at them. It stays the keys' fist until
    // it opens, even if the keys go away first. Otherwise it would grab the table.
    internal struct KeyFist
    {
        public bool Held { get; private set; }

        public bool Update(bool down, bool closed, bool overKeys)
        {
            if (!down) Held = false;
            else if (closed && overKeys) Held = true;
            return Held;
        }
    }

    // A pushed key waits briefly for the pointer, then is clicked once.
    internal struct PokeClick
    {
        public int Key, Hand;
        // The push was held long enough to end the turn.
        public bool Held;
        // Only a held push ends the turn, and a held push does nothing else.
        // Delay and End Turn share a button.
        public bool Suits(bool guarded) => guarded == Held;
        public float Until;
        public bool Waiting => Key != 0;
        public void Begin(int key, int hand, float now, float wait, bool held = false) { Key = key; Hand = hand; Until = now+wait; Held = held; }
        public bool Expired(float now) => Waiting && !(now < Until);
    }

    internal static class WeaponConsole
    {
        // Weapon slots and skills are separate button types in build 14431362.
        static readonly Dictionary<Type,bool> types = new Dictionary<Type,bool>();

        // Reading a type's name allocates, so each type is judged once.
        public static bool IsKey(Type type)
        {
            if (!types.TryGetValue(type,out bool key)) types[type] = key = IsKey(type.FullName);
            return key;
        }

        public static bool IsKey(string type) => type != null &&
            (type.StartsWith("Mechanicus.Dungeon.UI.UIBtnSkill",StringComparison.Ordinal) ||
             type == "Mechanicus.Dungeon.UI.UIBtnEquipmentWeapon");

        // Canticles, Delay and End Turn. The gamepad's twins are never clicked.
        public static bool IsBarButton(string name) => name != null &&
            name.StartsWith("Btn",StringComparison.Ordinal) && name.IndexOf("Gamepad",StringComparison.Ordinal) < 0;

        // In front of the seat, below the eyes, tipped up towards them.
        public static PanelPose Place(PanelPose seat, float x, float y, float z, float tiltDegrees, float scale) =>
            new PanelPose(seat.Position + seat.Rotation*new Vec3(x,y,z),
                (seat.Rotation*Quat.AxisAngle(Vec3.Right,(90-tiltDegrees)*(float)Math.PI/180)).Normalized,scale);

        // Panel metres, with Z towards the player.
        public static Vec3 Local(PanelPose pose, Vec3 point)
        {
            var p = pose.Rotation.Inverse*(point-pose.Position);
            return new Vec3(p.X,p.Y,-p.Z);
        }

        public const float Margin = .008f;

        // Whether a laser meets the plate under the keys. The panel's picture is
        // larger, because it also holds the details shown above a key.
        public static bool OnPlate(PanelPose pose, IList<PokeKey> keys, Vec3 origin, Vec3 direction)
        {
            if (keys == null || keys.Count == 0) return false;
            var from = Local(pose,origin);
            var d = pose.Rotation.Inverse*direction;
            if (!(from.Z > 0) || !(d.Z > 0)) return false;
            float t = from.Z/d.Z, x = from.X+d.X*t, y = from.Y+d.Y*t;
            float l = float.MaxValue, b = float.MaxValue, r = float.MinValue, top = float.MinValue;
            foreach (var k in keys)
            {
                if (k.Aside) continue;
                l = Math.Min(l,k.Left); r = Math.Max(r,k.Right);
                b = Math.Min(b,k.Bottom); top = Math.Max(top,k.Top);
            }
            return x >= l-Margin && x <= r+Margin && y >= b-Margin && y <= top+Margin;
        }

        public static Vec3 At(PanelPose pose, float x, float y, float height) =>
            pose.Position + pose.Rotation*new Vec3(x,y,-height);

        // Never from a hand that holds a character, pulls the table or curls
        // its finger on the trigger.
        public static bool Ready(bool tracked, bool holding, bool pulling, bool trigger, bool busy) =>
            tracked && !holding && !pulling && !trigger && !busy;
    }
}
