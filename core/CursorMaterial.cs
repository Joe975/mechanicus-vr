using System;
using System.Collections.Generic;

namespace MechanicusVr.Core
{
    internal enum CursorMode { Off, Audit, Reuse, Invalid }
    internal enum CursorDecision { First, Unsupported, Identity, Color, Layout, Material, Transition, Repeat }

    internal readonly struct CursorTint
    {
        public readonly float R, G, B, A;
        public CursorTint(float r,float g,float b,float a) { R=r; G=g; B=b; A=a; }
        public bool Same(CursorTint c) => R == c.R && G == c.G && B == c.B && A == c.A;
    }

    internal readonly struct CursorTemplate
    {
        public readonly int Id, Shader, Crc;
        public CursorTemplate(int id,int shader,int crc) { Id=id; Shader=shader; Crc=crc; }
        public bool Valid => Id != 0 && Shader != 0 && Crc != 0;
        public bool Same(CursorTemplate t) => Id == t.Id && Shader == t.Shader && Crc == t.Crc;
    }

    internal readonly struct CursorSlot
    {
        public readonly int Renderer, Index, Material, Shader, Layer, Crc;
        public readonly float Fade;

        public CursorSlot(int renderer,int index,int material,int shader,int layer,int crc,float fade)
        {
            Renderer=renderer; Index=index; Material=material; Shader=shader; Layer=layer; Crc=crc; Fade=fade;
        }

        public bool SameSlot(CursorSlot s) => Renderer == s.Renderer && Index == s.Index && Layer == s.Layer;
        public bool SamePaint(CursorSlot s) => Shader == s.Shader && Crc == s.Crc && Fade == s.Fade;
    }

    // Evidence only. History holds no Unity objects, arrays of materials or scene references.
    internal sealed class CursorFrame
    {
        public int Cursor, Actor, Preview, Clones, Instances;
        public string Context;
        public CursorTint Tint;
        public readonly List<CursorSlot> Slots = new List<CursorSlot>();

        public bool SameOwner(CursorFrame f) => f != null && Cursor != 0 && Actor != 0 && Preview != 0 &&
            Cursor == f.Cursor && Actor == f.Actor && Preview == f.Preview && Context == f.Context;

        public bool Valid(CursorTemplate source)
        {
            if (Slots.Count == 0 || !source.Valid) return false;
            var materials = new HashSet<int>();
            foreach (var slot in Slots)
                if (slot.Renderer == 0 || slot.Index < 0 || slot.Material == 0 || slot.Material == source.Id ||
                    slot.Shader != source.Shader || slot.Crc == 0 || !materials.Add(slot.Material)) return false;
            return true;
        }
    }

    // Check both boundaries independently. Never arm from a partial pass or
    // a material that moved between slots, even when every per-index ID changed.
    internal struct CursorReadback
    {
        public int Painted, Instanced, FadeChanges, UnknownFade;
        public bool Complete, Fresh, Stable;

        public CursorReadback(CursorFrame before, CursorFrame painted, CursorFrame end, int calls,
                              int reused, bool mismatch, float target, CursorHistory prior)
        {
            this = default;
            if (calls <= 0 || end == null || !end.SameOwner(before) || !end.SameOwner(painted) ||
                calls != before.Slots.Count || calls != painted.Slots.Count || calls != end.Slots.Count) return;
            Complete = !mismatch && before.Tint.Same(painted.Tint) && painted.Tint.Same(end.Tint);
            var original = new HashSet<int>();
            foreach (var slot in before.Slots) original.Add(slot.Material);
            bool fresh = reused == 0 && painted.Clones == calls && end.Instances == calls;
            for (int i = 0; i < calls; i++)
            {
                var a = before.Slots[i];
                var b = painted.Slots[i];
                var c = end.Slots[i];
                if (a.Material != b.Material) Painted++;
                if (b.Material != c.Material) Instanced++;
                if (b.Material == c.Material || original.Contains(b.Material) || original.Contains(c.Material)) fresh = false;
                if (float.IsNaN(b.Fade) || float.IsNaN(c.Fade)) UnknownFade++;
                else if (b.Fade != c.Fade) FadeChanges++;
                if (!b.SameSlot(c) || a.Renderer != b.Renderer || a.Index != b.Index ||
                    c.Fade != target || float.IsInfinity(target)) Complete = false;
            }
            Fresh = Complete && fresh;
            Stable = Complete && reused == calls && prior != null &&
                prior.Compare(painted) == CursorDecision.Repeat && prior.Compare(end) == CursorDecision.Repeat;
        }
    }

    internal sealed class CursorHistory
    {
        readonly CursorTemplate source;
        readonly CursorFrame painted, faded;

        public CursorHistory(CursorTemplate source, CursorFrame painted, CursorFrame faded)
        {
            this.source = source;
            this.painted = painted;
            this.faded = faded;
        }

        public static CursorMode Parse(string value)
        {
            if (string.Equals(value,"Off",StringComparison.OrdinalIgnoreCase)) return CursorMode.Off;
            if (string.Equals(value,"Audit",StringComparison.OrdinalIgnoreCase)) return CursorMode.Audit;
            if (string.Equals(value,"Reuse",StringComparison.OrdinalIgnoreCase)) return CursorMode.Reuse;
            return CursorMode.Invalid;
        }

        public static bool InScope(bool focused, string scene, string context) =>
            focused && scene == "Ekropis_B_01" && (context == "GameContextBattleControlMe" ||
                context == "GameContextBattleControlMe GameContextBattleConfirmMove");

        public static CursorMode Effective(CursorMode request, bool fingerprint) =>
            request == CursorMode.Reuse && !fingerprint ? CursorMode.Audit : request;

        public bool SameRequest(CursorFrame f) => faded != null && faded.SameOwner(f) && faded.Tint.Same(f.Tint);

        public CursorDecision Compare(CursorFrame now)
        {
            if (painted == null || faded == null || now == null || !painted.Valid(source) || !faded.Valid(source))
                return CursorDecision.Unsupported;
            if (!painted.SameOwner(faded) || !faded.SameOwner(now)) return CursorDecision.Identity;
            if (faded.Instances != faded.Slots.Count || now.Instances != now.Slots.Count)
                return CursorDecision.Material;
            if (!painted.Tint.Same(faded.Tint) || !faded.Tint.Same(now.Tint)) return CursorDecision.Color;
            if (painted.Slots.Count != faded.Slots.Count || faded.Slots.Count != now.Slots.Count)
                return CursorDecision.Layout;

            // A renderer may have acquired a private instance when the game faded
            // the clone. It must belong to this slot and already look identical
            // to the freshly painted slot, even BEFORE the next activation.
            var prior = new HashSet<int>();
            foreach (var slot in painted.Slots) prior.Add(slot.Material);
            for (int i = 0; i < now.Slots.Count; i++)
            {
                var a = painted.Slots[i];
                var b = faded.Slots[i];
                var c = now.Slots[i];
                if (!a.SameSlot(b) || !b.SameSlot(c)) return CursorDecision.Layout;
                if (b.Material != c.Material || !b.SamePaint(c) ||
                    (a.Material != b.Material && prior.Contains(b.Material))) return CursorDecision.Material;
                if (!a.SamePaint(b)) return CursorDecision.Transition;
            }
            return CursorDecision.Repeat;
        }

        // Recheck the game's actual array after its instancing getter and the
        // template returned by its own lookup, at the specific allocation site.
        public bool CanReuse(CursorMode mode, CursorDecision decision, CursorTemplate current,
                             int ordinal, int index, int material) =>
            mode == CursorMode.Reuse && Matches(decision,current,ordinal,index,material);

        public bool Matches(CursorDecision decision, CursorTemplate current, int ordinal, int index, int material) =>
            decision == CursorDecision.Repeat && source.Valid &&
            source.Same(current) && faded != null && ordinal >= 0 && ordinal < faded.Slots.Count &&
            faded.Slots[ordinal].Index == index && faded.Slots[ordinal].Material == material;
    }
}
