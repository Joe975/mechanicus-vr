using System;
using System.Collections.Generic;
using MechanicusVr.Core;
using CursorMode = MechanicusVr.Core.CursorMode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MechanicusVr
{
    internal sealed partial class CursorMaterialPatch
    {
        const string Hologram = "Hologram character";
        readonly Dictionary<int,CursorHistory> history = new Dictionary<int,CursorHistory>();
        Attempt pending;

        sealed class Attempt
        {
            public int Cursor, Frame, Calls, Eligible, Reused, Renderers;
            public CursorHistory Prior;
            public CursorDecision Decision;
            public CursorFrame Before, Painted;
            public CursorTemplate Template;
            public bool Mismatch;
        }

        static CursorTint Tint(Color c) => new CursorTint(c.r,c.g,c.b,c.a);

        // Read sharedMaterials only. Even an apparently innocent read of
        // Renderer.materials here could be the very allocation under study.
        CursorFrame Capture(Component cursor, CursorTint tint, out int count)
        {
            count = 0;
            var model = actor.GetValue(cursor) as Component;
            var root = preview.GetValue(cursor) as Transform;
            var list = renderers.GetValue(cursor) as List<Renderer>;
            if (!model || !root || list == null || !root.IsChildOf(cursor.transform)) return null;
            var sample = new CursorFrame { Cursor=cursor.GetInstanceID(), Actor=model.GetInstanceID(),
                Preview=root.GetInstanceID(), Context=plugin.LiveContext, Tint=tint };
            count = list.Count;
            foreach (var r in list)
            {
                if (!r || !r.transform.IsChildOf(root)) return null;
                int id = r.GetInstanceID(), layer = r.gameObject.layer;
                var slots = r.sharedMaterials;
                for (int i = 0; i < slots.Length; i++)
                {
                    var m = slots[i];
                    if (!m || !m.shader) return null;
                    int crc = 0;
                    float opacity = float.NaN;
                    string name = m.name;
                    if (name == Hologram+"(Clone)") sample.Clones++;
                    if (name == Hologram+"(Clone) (Instance)") sample.Instances++;
                    if (m.HasProperty("_Fade")) opacity = m.GetFloat("_Fade");
                    if (m.HasProperty("_Color") && m.HasProperty("_Color2") &&
                        tint.Same(Tint(m.GetColor("_Color"))) && tint.Same(Tint(m.GetColor("_Color2"))))
                        crc = Fingerprint(m);
                    sample.Slots.Add(new CursorSlot(id,i,m.GetInstanceID(),m.shader.GetInstanceID(),layer,crc,opacity));
                }
            }
            return sample;
        }

        int Fingerprint(Material m)
        {
            if (fingerprint == null) return 0;
            object value = fingerprint.Invoke(m,null);
            return value is int signed ? signed : unchecked((int)(uint)value);
        }

        static void BeforePaint(Component __instance, Color __0)
        {
            var self = active;
            if (self == null || self.fault != null) return;
            try
            {
                if (self.pending != null) throw new InvalidOperationException("unpaired cursor paint");
                if (!self.InScope() || self.scene != SceneManager.GetActiveScene())
                {
                    self.history.Clear();
                    self.plugin.Records.Write(self.Header("outside").Str("context",self.plugin.LiveContext));
                    return;
                }
                var p = new Attempt { Cursor=__instance.GetInstanceID(), Frame=Time.frameCount };
                p.Before = self.Capture(__instance,Tint(__0),out p.Renderers);
                self.history.TryGetValue(p.Cursor,out p.Prior);
                self.history.Remove(p.Cursor);
                p.Decision = p.Prior == null ? CursorDecision.First : p.Prior.Compare(p.Before);
                if (p.Decision == CursorDecision.Repeat && !self.OwnsHooks())
                    throw new InvalidOperationException("cursor hook changed");
                self.pending = p;
            }
            catch (Exception e) { self.fault = e.GetType().Name + " " + e.Message; }
        }

        // Runs only at the exact Instantiate<Material> store. Returning CLR
        // null leaves that call intact. Never fetch a replacement from a cache.
        static Material Candidate(Material[] slots, int index, Material template)
        {
            var self = active;
            if (self == null || self.fault != null || self.pending == null) return null;
            try
            {
                var p = self.pending;
                int ordinal = p.Calls++;
                if (p.Mismatch) return null;
                var current = template && template.shader && template.name == Hologram
                    ? new CursorTemplate(template.GetInstanceID(),template.shader.GetInstanceID(),self.Fingerprint(template))
                    : default;
                if (ordinal == 0) p.Template = current;
                if (current.Id == 0 || !current.Same(p.Template) || p.Before == null ||
                    ordinal >= p.Before.Slots.Count || p.Before.Slots[ordinal].Index != index)
                {
                    p.Mismatch = true;
                    return null;
                }
                if (p.Decision != CursorDecision.Repeat) return null;
                var existing = slots[index];
                if (!existing || !p.Prior.Matches(p.Decision,current,ordinal,index,existing.GetInstanceID()) ||
                    self.Fingerprint(existing) != p.Before.Slots[ordinal].Crc)
                {
                    p.Mismatch = true;
                    return null;
                }
                p.Eligible++;
                if (!p.Prior.CanReuse(self.mode,p.Decision,current,ordinal,index,existing.GetInstanceID())) return null;
                p.Reused++;
                return existing;
            }
            catch (Exception e) { self.fault = e.GetType().Name + " " + e.Message; return null; }
        }

        static void AfterPaint(Component __instance, Color __0)
        {
            var self = active;
            if (self == null || self.fault != null || self.pending == null) return;
            try { self.pending.Painted = self.Capture(__instance,Tint(__0),out _); }
            catch (Exception e) { self.fault = e.GetType().Name + " " + e.Message; }
        }

        static void AfterFade(Component __instance, float __0)
        {
            var self = active;
            if (self == null || self.fault != null || self.pending == null) return;
            try
            {
                var p = self.pending;
                self.pending = null;
                if (p.Frame != Time.frameCount || p.Cursor != __instance.GetInstanceID())
                    throw new InvalidOperationException("unexpected cursor fade");
                var end = self.Capture(__instance,p.Painted?.Tint ?? default,out _);
                self.Complete(p,end,__0);
            }
            catch (Exception e) { self.fault = e.GetType().Name + " " + e.Message; }
        }

        void Complete(Attempt p, CursorFrame end, float target)
        {
            var observed = new CursorHistory(p.Template,p.Painted,end);
            var next = observed.Compare(end);
            var receipt = new CursorReadback(p.Before,p.Painted,end,p.Calls,p.Reused,p.Mismatch,target,p.Prior);
            if (p.Reused > 0 && !receipt.Stable) fault = "unexpected cursor readback after reuse";
            if (receipt.Fresh) history[p.Cursor] = observed;
            else if (receipt.Stable) history[p.Cursor] = p.Prior;
            var tint = p.Painted?.Tint ?? default;
            plugin.Records.Write(Header("paint").Int("cursor",p.Cursor).Int("actor",end?.Actor ?? 0)
                .Str("context",plugin.LiveContext).Int("preview",end?.Preview ?? 0)
                .Int("template",p.Template.Id).Int("renderers",p.Renderers).Int("slots",p.Calls)
                .Num("r",tint.R).Num("g",tint.G).Num("b",tint.B).Num("a",tint.A)
                .Int("clones",p.Painted?.Clones ?? 0).Int("instances",end?.Instances ?? 0)
                .Num("targetFade",target).Int("paintChanges",receipt.Painted).Int("instanceChanges",receipt.Instanced)
                .Int("fadeChanges",receipt.FadeChanges).Int("unknownFade",receipt.UnknownFade)
                .Bool("complete",receipt.Complete).Bool("fresh",receipt.Fresh).Bool("mismatch",p.Mismatch)
                .Bool("sameRequest",p.Prior != null && p.Prior.SameRequest(p.Before))
                .Str("decision",p.Decision.ToString()).Str("transition",next.ToString())
                .Int("eligible",p.Eligible).Int("reused",p.Reused).Bool("stable",receipt.Stable));
        }
    }
}
