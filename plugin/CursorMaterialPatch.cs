using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using MechanicusVr.Core;
using CursorMode = MechanicusVr.Core.CursorMode;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace MechanicusVr
{
    // Exactly one allocation site on the battle cursor, plus a read-only
    // post-fade witness. Never patch a Unity accessor or the map preview.
    internal sealed partial class CursorMaterialPatch : IDisposable
    {
        const string Owner = Plugin.Guid + ".cursor-material";
        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic |
                                      BindingFlags.Public | BindingFlags.DeclaredOnly;
        static CursorMaterialPatch active;
        readonly Plugin plugin;
        readonly ConfigEntry<string> setting;
        string requested, fault;
        CursorMode mode;
        Harmony harmony;
        MethodInfo paint, fade, init, show, fingerprint;
        FieldInfo actor, preview, renderers;
        Scene scene;

        public CursorMaterialPatch(Plugin plugin, ConfigFile config)
        {
            this.plugin = plugin;
            setting = config.Bind("Stereo","CursorMaterialMode","Off",
                "S1 movement holograms. Off removes hooks. Audit records native transitions. Reuse requires identical verified material state.");
        }

        public void Tick()
        {
            try
            {
                string value = setting.Value;
                if (fault != null) { Refuse(fault); return; }
                if (requested != value)
                {
                    requested = value;
                    Stop();
                    var choice = CursorHistory.Parse(value);
                    if (choice == CursorMode.Invalid) throw new InvalidOperationException("unknown mode");
                    if (choice != CursorMode.Off) Install(choice);
                    plugin.Records.Write(Header("mode").Str("reason",choice != mode ? "no material fingerprint" : null));
                }
                if (active != this) return;
                if (pending != null && pending.Frame != Time.frameCount)
                {
                    plugin.Records.Write(Header("incomplete").Int("cursor",pending.Cursor));
                    pending = null;
                }
                var current = SceneManager.GetActiveScene();
                if (current != scene || !InScope()) history.Clear();
                scene = current;
            }
            catch (Exception e) { Refuse(e.GetType().Name + " " + e.Message); }
        }

        bool InScope() => CursorHistory.InScope(Application.isFocused,scene.name,plugin.LiveContext);

        static MethodInfo Hook(string name) =>
            typeof(CursorMaterialPatch).GetMethod(name,BindingFlags.Static | BindingFlags.NonPublic);

        void Install(CursorMode choice)
        {
            if (!plugin.HooksAllowed || plugin.Build != GameBuild.Steam14431362)
                throw new InvalidOperationException("unsupported game build");
            if (active != null || harmony != null) throw new InvalidOperationException("hook already active");
            var type = Type.GetType("Mechanicus.Dungeon.HUD.HUDCursor, Assembly-CSharp",true);
            paint = type.GetMethod("UpdateColor",Instance,null,new[] { typeof(Color) },null);
            fade = type.GetMethod("FadePreviewTo",Instance,null,new[] { typeof(float),typeof(float),typeof(float) },null);
            init = type.GetMethod("Init",Instance);
            show = type.GetMethod("Show",Instance);
            var methods = new[] { paint, fade, init, show };
            foreach (var m in methods)
            {
                if (m == null || m.IsGenericMethod || m.ReturnType != typeof(void))
                    throw new InvalidOperationException("unexpected HUDCursor method");
                if (Harmony.GetPatchInfo(m)?.Owners.Count > 0)
                    throw new InvalidOperationException("another HUDCursor patch");
            }
            actor = type.GetField("nodeRenderer",Instance);
            preview = type.GetField("preview",Instance);
            renderers = type.GetField("previewRenderers",Instance);
            if (actor?.FieldType.FullName != "BulwarkStudios.Engine3D.NodeRenderer3D" ||
                preview?.FieldType != typeof(Transform) || renderers?.FieldType != typeof(List<Renderer>))
                throw new InvalidOperationException("unexpected HUDCursor fields");
            if (!CursorMethodPin.Verified(plugin.Build,Path.Combine(BepInEx.Paths.ManagedPath,"Assembly-CSharp.dll"),methods))
                throw new InvalidOperationException("HUDCursor body mismatch");

            fingerprint = typeof(Material).GetMethod("ComputeCRC",Instance,null,Type.EmptyTypes,null);
            if (fingerprint != null && fingerprint.ReturnType != typeof(int) && fingerprint.ReturnType != typeof(uint))
                fingerprint = null;
            harmony = new Harmony(Owner);
            harmony.Patch(fade,postfix:new HarmonyMethod(Hook(nameof(AfterFade))));
            harmony.Patch(paint,prefix:new HarmonyMethod(Hook(nameof(BeforePaint))),
                postfix:new HarmonyMethod(Hook(nameof(AfterPaint))),transpiler:new HarmonyMethod(Hook(nameof(InsertGuard))));
            if (!OwnsHooks()) throw new InvalidOperationException("cursor hooks not confirmed");
            mode = CursorHistory.Effective(choice,fingerprint != null);
            scene = SceneManager.GetActiveScene();
            active = this;
        }

        bool OwnsHooks()
        {
            if (Harmony.GetPatchInfo(init)?.Owners.Count > 0 || Harmony.GetPatchInfo(show)?.Owners.Count > 0)
                return false;
            var a = Harmony.GetPatchInfo(paint);
            var b = Harmony.GetPatchInfo(fade);
            return a != null && b != null && a.Owners.Count == 1 && a.Owners.Contains(Owner) &&
                b.Owners.Count == 1 && b.Owners.Contains(Owner) && a.Transpilers.Count == 1 &&
                a.Prefixes.Count == 1 && a.Postfixes.Count == 1 && b.Postfixes.Count == 1;
        }

        static IEnumerable<CodeInstruction> InsertGuard(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var code = new List<CodeInstruction>(instructions);
            int found = -1;
            for (int i = 0; i < code.Count; ++i)
            {
                if (code[i].opcode != OpCodes.Call || !(code[i].operand is MethodInfo method) ||
                    method.DeclaringType != typeof(Object) || method.Name != "Instantiate" ||
                    method.ReturnType != typeof(Material)) continue;
                var args = method.GetParameters();
                if (found != -1 || args.Length != 1 || args[0].ParameterType != typeof(Material) ||
                    i+1 >= code.Count || code[i+1].opcode != OpCodes.Stelem_Ref ||
                    code[i].labels.Count != 0 || code[i+1].labels.Count != 0 ||
                    code[i].blocks.Count != 0 || code[i+1].blocks.Count != 0)
                    throw new InvalidOperationException("ambiguous cursor allocation");
                found = i;
            }
            if (found < 0) throw new InvalidOperationException("missing cursor allocation");
            var guard = new List<CodeInstruction>();
            var label = CursorBranch.Emit(generator,typeof(Material),Hook(nameof(Candidate)),
                (op,arg) => guard.Add(new CodeInstruction(op,arg)));
            code[found+1].labels.Add(label);
            code.InsertRange(found,guard);
            return code;
        }

        JsonLine Header(string action) => new JsonLine().Str("kind","cursor-material").Str("event",action)
            .Int("build",plugin.Build).Str("requested",requested).Str("mode",mode.ToString())
            .Bool("hooked",active == this).Bool("fingerprint",fingerprint != null);

        void Refuse(string reason)
        {
            Stop();
            plugin.Log.LogWarning("Cursor material hook refused: " + reason);
            try { plugin.Records.Write(Header("refused").Str("reason",reason)); }
            catch (Exception) { /* Keep diagnostic failures out of the game. */ }
        }

        void Stop()
        {
            if (active == this) active = null;
            mode = CursorMode.Off;
            history.Clear();
            fault = null;
            pending = null;
            fingerprint = null;
            if (harmony == null) return;
            foreach (var m in new[] { paint, fade })
            {
                try { harmony.Unpatch(m,HarmonyPatchType.All,Owner); }
                catch (Exception e) { plugin.Log.LogWarning("Inert cursor hook cleanup failed: " + e.Message); }
            }
            harmony = null;
        }

        public void Dispose() => Stop();
    }
}
