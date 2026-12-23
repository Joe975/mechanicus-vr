using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace MechanicusVr.Core
{
    internal enum PanelPart { None, Roster, Skills, Canticles, EndTurn, Objectives, Resources,
        Cognition, Details, Dialogue, Move, Deployment, Noosphere, Console, Status }
    internal enum Pin { Seat, World, View }

    // During a hover transition two previews may coexist. Leave both with
    // their own labels until only one line can own the shared Details tab.
    internal struct DamagePreview<T> where T : class
    {
        T label, line;
        bool ambiguous;
        public T Label => ambiguous ? null : label;
        public T Line => ambiguous ? null : line;

        public void Consider(string context,T owner,T candidate,string name,bool active)
        {
            if (context != EnemyTile.Attack || !active || owner == null || candidate == null ||
                (name != "BGLinePhysicalDamage" && name != "BGLineEnergyDamage")) return;
            if (line != null) ambiguous = true;
            label = owner;
            line = candidate;
        }
    }

    // Position and rotation in tracking metres. Scale is relative to the native HUD.
    internal readonly struct PanelPose
    {
        public readonly Vec3 Position;
        public readonly Quat Rotation;
        public readonly float Scale;

        public PanelPose(Vec3 position, Quat rotation, float scale = 1)
        {
            Position = position;
            Rotation = rotation;
            Scale = scale;
        }

        public PanelPose Into(PanelPose frame) =>
            new PanelPose(frame.Position + frame.Rotation * (Position * frame.Scale),
                (frame.Rotation * Rotation).Normalized, Scale * frame.Scale);

        public PanelPose RelativeTo(PanelPose frame) =>
            new PanelPose(frame.Rotation.Inverse * (Position - frame.Position) / frame.Scale,
                (frame.Rotation.Inverse * Rotation).Normalized, Scale / frame.Scale);

        public bool Valid
        {
            get
            {
                var q = Rotation;
                float norm = q.X*q.X + q.Y*q.Y + q.Z*q.Z + q.W*q.W;
                return Position.Length < float.PositiveInfinity && Math.Abs(norm-1) < .001f &&
                    Scale > 0 && Scale < float.PositiveInfinity;
            }
        }
    }

    internal sealed class BattleLayout
    {
        struct Item
        {
            public Pin Pin;
            public PanelPose Saved, Local;
            public bool Bound;
        }

        readonly Dictionary<PanelPart, Item> items = new Dictionary<PanelPart, Item>();
        PanelPose seat, view, world;
        public float MinScale = .4f, MaxScale = 3, Reach = 5;

        public void Frame(PanelPose seat, PanelPose view, PanelPose world)
        {
            this.seat = seat;
            this.view = view;
            this.world = world;
        }

        public void Reset() => items.Clear();

        // The game's own bottom bar is one piece in the room, and everything
        // along the top and right edges stays on the main panel as another.
        public static PanelPart GroupOf(PanelPart part,PanelPart weapons,bool grouped)
        {
            if (!grouped) return part;
            switch (part)
            {
                case PanelPart.Cognition: case PanelPart.Canticles: case PanelPart.EndTurn:
                    return weapons;
                case PanelPart.Roster: case PanelPart.Resources: case PanelPart.Objectives: case PanelPart.Noosphere:
                    return PanelPart.Status;
                default: return part;
            }
        }

        // Has the player moved anything that still moves by itself? Positions
        // saved for the old separate pieces are kept but no longer count.
        public bool AnyEdited(PanelPart weapons,bool grouped)
        {
            foreach (var key in items.Keys)
                if (GroupOf(key,weapons,grouped) == key && (key != PanelPart.Status || grouped)) return true;
            return false;
        }

        // A full-screen tap advances ordinary tutorial pages. A detached
        // message may carry its own Validate button above that same target.
        public static bool TutorialBackdrop(string target) =>
            target == "UI/Canvas/UITutoDialog/UITutoBtnNext";

        // Once the card is moved nothing lies behind it, so the text itself has
        // to carry that tap. Any other unowned control stays blocked.
        public static bool TutorialTap(PanelPart part, string target, bool owned) =>
            part == PanelPart.Dialogue && !owned && TutorialBackdrop(target);

        // The card's own graphics swallow a native tap, on the desktop too. Send
        // it to the full-screen target beside the card. The caller must check
        // that nothing else covers the point.
        public static int[][] TutorialPoints(HudQuad card, int width, int height)
        {
            const int gap = 12;
            int x = (card.X+card.Right)/2, y = (card.Y+card.Bottom)/2;
            var points = new List<int[]>();
            foreach (var p in new[] { new[] {card.X-gap,y}, new[] {card.Right+gap,y},
                new[] {x,card.Y-gap}, new[] {x,card.Bottom+gap} })
                if (p[0] >= 0 && p[1] >= 0 && p[0] < width && p[1] < height) points.Add(p);
            return points.ToArray();
        }

        // Native hover can lag a hand by one or more frames. Don't associate
        // one unit's tooltip with the next contact while the cursor catches up.
        public static Vec3? DetailPoint(bool board,int x,int y,int mouseX,int mouseY,Vec3 point) =>
            board && x == mouseX && y == mouseY ? point : (Vec3?)null;

        // A new room has a different map origin. Rebind from the stored seat
        // pose on first use there, never load a previous room's absolute point.
        public void NewRoom()
        {
            foreach (var key in new List<PanelPart>(items.Keys))
            {
                var item = items[key];
                item.Bound = false;
                items[key] = item;
            }
        }

        public Pin Mode(PanelPart key) => items.TryGetValue(key,out var item) ? item.Pin : Pin.Seat;
        public bool Edited(PanelPart key) => items.ContainsKey(key);

        public PanelPose Resolve(PanelPart key, PanelPose initial)
        {
            if (!items.TryGetValue(key,out var item)) return initial;
            if (item.Pin == Pin.View) return item.Saved.Into(view);
            if (item.Pin == Pin.Seat) return item.Saved.Into(seat);
            if (!item.Bound)
            {
                item.Local = item.Saved.Into(seat).RelativeTo(world);
                item.Bound = true;
                items[key] = item;
            }
            return item.Local.Into(world);
        }

        bool Usable(PanelPose pose) => pose.Valid && pose.Position.Length <= Reach &&
            pose.Scale >= MinScale && pose.Scale <= MaxScale;

        public bool Store(PanelPart key, Pin pin, PanelPose pose)
        {
            if (key == PanelPart.None || !pose.Valid) return false;
            // A WORLD panel grows with the table, past what a panel may be.
            pose = new PanelPose(pose.Position,pose.Rotation,Tabletop.Clamp(pose.Scale,MinScale,MaxScale));
            var relative = pose.RelativeTo(pin == Pin.View ? view : seat);
            if (!Usable(relative)) return false;
            items[key] = new Item { Pin = pin, Saved = relative,
                Local = pose.RelativeTo(world), Bound = true };
            return true;
        }

        // One entry per edited panel, in the same cfg the player launcher preserves.
        public string Save()
        {
            if (items.Count == 0) return "";
            var text = new StringBuilder("v1");
            foreach (var pair in items)
            {
                var p = pair.Value.Saved;
                var v = p.Position;
                var q = p.Rotation;
                text.Append('|').Append(pair.Key).Append(',').Append(pair.Value.Pin);
                foreach (float f in new[] {v.X,v.Y,v.Z,q.X,q.Y,q.Z,q.W,p.Scale})
                    text.Append(',').Append(f.ToString("R",CultureInfo.InvariantCulture));
            }
            return text.ToString();
        }

        // False if anything had to be left out. One bad panel keeps the others.
        public bool Load(string text)
        {
            if (string.IsNullOrEmpty(text)) { Reset(); return true; }
            var rows = text.Split('|');
            if (rows[0] != "v1" || rows.Length == 1 || rows.Length > Enum.GetValues(typeof(PanelPart)).Length)
                return false;
            Reset();
            bool whole = true;
            for (int i=1; i<rows.Length; i++) whole &= LoadRow(rows[i].Split(','));
            return whole;
        }

        bool LoadRow(string[] fields)
        {
            if (fields.Length != 10 || !Enum.IsDefined(typeof(PanelPart),fields[0]) ||
                !Enum.IsDefined(typeof(Pin),fields[1])) return false;
            var key = (PanelPart)Enum.Parse(typeof(PanelPart),fields[0]);
            if (key == PanelPart.None || items.ContainsKey(key)) return false;
            var f = new float[8];
            for (int j=0; j<8; j++)
                if (!float.TryParse(fields[j+2],NumberStyles.Float,CultureInfo.InvariantCulture,out f[j]))
                    return false;
            var p = new PanelPose(new Vec3(f[0],f[1],f[2]),new Quat(f[3],f[4],f[5],f[6]),f[7]);
            if (!Usable(p)) return false;
            items.Add(key,new Item { Pin = (Pin)Enum.Parse(typeof(Pin),fields[1]), Saved = p });
            return true;
        }
    }

    internal sealed class PanelGrab
    {
        public PanelPart Part { get; private set; }
        public int Hand { get; private set; }
        public PanelPose Pose { get; private set; }
        public bool Holding => Part != PanelPart.None;
        PanelPose offset;
        float startSpan, startScale;
        bool resizing;

        public void Begin(PanelPart part, int hand, PanelPose panel, PanelPose grip)
        {
            Hand = hand;
            Part = part;
            Pose = panel;
            offset = panel.RelativeTo(grip);
            resizing = false;
        }

        public void Move(PanelPose grip, bool both, float span, float minSpan, float minScale, float maxScale)
        {
            if (!Holding) return;
            if (both)
            {
                if (!resizing)
                {
                    if (!(span >= minSpan && span > 0)) return;
                    startSpan = span;
                    startScale = Pose.Scale;
                    resizing = true;
                }
                float scale = Tabletop.Clamp(startScale * span / startSpan,minScale,maxScale);
                Pose = new PanelPose(Pose.Position,Pose.Rotation,scale);
                return;
            }
            if (resizing) offset = Pose.RelativeTo(grip);
            resizing = false;
            Pose = offset.Into(grip);
        }

        public void Cancel() => Part = PanelPart.None;
    }
}
