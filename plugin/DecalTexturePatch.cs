using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using MechanicusVr.Core;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR;

namespace MechanicusVr
{
    // One hook on the allocation check only. Drawing and global texture
    // assignment remain in the game's own camera callbacks.
    internal sealed class DecalTexturePatch : IDisposable
    {
        const string Owner = Plugin.Guid + ".decal-texture";
        const string Module = "Assembly-CSharp";
        const string Namespace = "LlockhamIndustries.Decals.";
        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic |
                                      BindingFlags.DeclaredOnly;
        static DecalTexturePatch active;
        readonly Plugin plugin;
        readonly ConfigEntry<string> setting;
        readonly ConfigEntry<float> seconds;
        readonly DecalTextureWindow window = new DecalTextureWindow();
        readonly Dictionary<int, string> names = new Dictionary<int, string>();
        string lastRequest, fault;
        float since;
        int firstFrame;
        DecalTextureMode mode;
        Harmony harmony;
        MethodInfo target;
        FieldInfo replacement, singleton, cameras, projections, shader;
        object singleTarget;

        public DecalTexturePatch(Plugin plugin, ConfigFile config)
        {
            this.plugin = plugin;
            setting = config.Bind("Stereo", "DecalTextureMode", "Stock",
                "Stock removes the hook. Audit counts only. Reuse keeps compatible SingleTarget depth buffers.");
            seconds = config.Bind("Stereo", "DecalTextureSeconds", 5f,
                new ConfigDescription("Seconds between decal texture diagnostic windows.",
                    new AcceptableValueRange<float>(1f, 60f)));
        }

        public void Tick(float now)
        {
            try
            {
                string request = setting.Value;
                if (fault != null)
                {
                    string reason = fault;
                    fault = null;
                    Refuse(reason);
                }
                if (request != lastRequest)
                {
                    lastRequest = request;
                    Stop();
                    Reset(now);
                    var requested = DecalTextureWindow.Parse(request);
                    if (requested == DecalTextureMode.Invalid)
                        throw new InvalidOperationException("unknown mode");
                    if (requested != DecalTextureMode.Stock)
                    {
                        Install();
                        mode = requested;
                        active = this;
                    }
                    Status("mode", null);
                }
                if (active == this && now - since >= seconds.Value) Report(now);
            }
            catch (Exception e) { Refuse(e.GetType().Name + " " + e.Message); }
        }

        static FieldInfo Field(Type type, string name, BindingFlags flags = Instance)
        {
            return type.GetField(name, flags) ?? throw new MissingFieldException(type.FullName, name);
        }

        void Install()
        {
            if (!plugin.HooksAllowed || plugin.Build != GameBuild.Steam14431362)
                throw new InvalidOperationException("unsupported game build");
            if (active != null || harmony != null) throw new InvalidOperationException("hook already active");
            var data = Type.GetType(Namespace + "CameraData, " + Module, true);
            var system = data.Assembly.GetType(Namespace + "DynamicDecals", true);
            target = data.GetMethod("UpdateRenderTextures", Instance, null, new[] { typeof(Camera), system }, null);
            if (target == null || target.ReturnType != typeof(void) || target.IsGenericMethod)
                throw new MissingMethodException(data.FullName, "UpdateRenderTextures");

            replacement = Field(data, "replacement");
            singleTarget = Enum.Parse(replacement.FieldType, "SingleTarget");
            singleton = Field(system, "system", BindingFlags.Static | BindingFlags.NonPublic);
            cameras = Field(system, "cameraData");
            projections = Field(system, "Projections");
            shader = Field(system, "shaderReplacement");

            var prefix = typeof(DecalTexturePatch).GetMethod(nameof(Prefix), BindingFlags.Static | BindingFlags.NonPublic);
            if (Harmony.GetPatchInfo(target)?.Owners.Count > 0)
                throw new InvalidOperationException("another patch on allocation check");
            if (!DecalTextureWindow.Verified(plugin.Build, target.GetMethodBody()?.GetILAsByteArray()))
                throw new InvalidOperationException("UpdateRenderTextures IL digest mismatch");
            harmony = new Harmony(Owner);
            harmony.Patch(target, prefix: new HarmonyMethod(prefix));
            var patches = Harmony.GetPatchInfo(target);
            if (patches == null || !patches.Owners.Contains(Owner))
                throw new InvalidOperationException("prefix installation not confirmed");
        }

        // Harmony injects the pinned private fields. Check ownership against
        // the existing cache only. The game's singleton and data getters mutate it.
        static bool Prefix(object __instance, Camera __0, object __1, Camera ___camera, bool ___initialized,
                           RenderTexture ___depthBuffer, RenderTexture ___normalBuffer, RenderTexture ___maskBuffer,
                           RenderTexture ___depthEye, RenderTexture ___normalEye, RenderTexture ___maskEye)
        {
            var self = active;
            if (self == null || self.fault != null) return true;
            try
            {
                var sample = new DecalDepth { SingleTarget = self.singleTarget.Equals(self.replacement.GetValue(__instance)) };
                if (sample.SingleTarget && ___initialized && __0 && ReferenceEquals(__0, ___camera) &&
                    __1 is MonoBehaviour system && system && system.isActiveAndEnabled &&
                    ReferenceEquals(self.singleton.GetValue(null), system) &&
                    self.cameras.GetValue(system) is IDictionary map && ReferenceEquals(map[__0], __instance))
                {
                    sample.Owned = true;
                    // Reject even destroyed sibling references. Never convert a mixed layout.
                    sample.OtherBuffers = !ReferenceEquals(___normalBuffer, null) || !ReferenceEquals(___maskBuffer, null)
                        || !ReferenceEquals(___depthEye, null) || !ReferenceEquals(___normalEye, null)
                        || !ReferenceEquals(___maskEye, null);
                    if (!sample.OtherBuffers) self.Read(ref sample, __0, system, ___depthBuffer);
                }
                return self.window.RunOriginal(self.mode, sample.Inspect());
            }
            catch (Exception e)
            {
                // Unpatch only from Update, outside the affected camera callback.
                self.fault = e.GetType().Name + " " + e.Message;
                return true;
            }
        }

        void Read(ref DecalDepth sample, Camera cam, MonoBehaviour system, RenderTexture depth)
        {
            int id = cam.GetInstanceID();
            if (!names.TryGetValue(id, out string name)) names[id] = name = cam.name;
            if (name == "UICamera") window.Ui++;
            else if (name == "MechVR eye left" || name == "MechVR eye right") window.Eyes++;

            sample.Present = depth;
            if (!sample.Present) return;
            // The pinned non-XR path uses the camera's actual pixel dimensions.
            // Unity XR may substitute eye sizes or require additional eye buffers.
            sample.Supported = cam.cameraType == CameraType.Game && cam.isActiveAndEnabled &&
                !XRSettings.enabled && !cam.stereoEnabled && cam.targetTexture != depth && RenderTexture.active != depth &&
                SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGFloat);
            if (!sample.Supported) return;
            sample.CameraWidth = cam.pixelWidth;
            sample.CameraHeight = cam.pixelHeight;
            sample.Created = depth.IsCreated();
            var d = depth.descriptor;
            sample.Width = d.width;
            sample.Height = d.height;
            // GetTextures is the only non-null writer in the pinned CameraData.
            // Unity also tags the descriptor in GetTemporary before native acquisition.
            sample.ScriptFlag = (d.flags & RenderTextureCreationFlags.CreatedFromScript) != 0;
            sample.RgFloat = d.colorFormat == RenderTextureFormat.RGFloat;
            sample.DepthBits = d.depthBufferBits;
            sample.Samples = d.msaaSamples;
            sample.Compatible = d.dimension == TextureDimension.Tex2D && d.volumeDepth == 1 &&
                (d.flags & RenderTextureCreationFlags.EyeTexture) == 0 &&
                d.vrUsage == VRTextureUsage.None && d.memoryless == RenderTextureMemoryless.None &&
                d.shadowSamplingMode == ShadowSamplingMode.None && !d.useMipMap && !d.enableRandomWrite &&
                !d.bindMS && !depth.useDynamicScale;
            sample.Groups = (projections.GetValue(system) as ICollection)?.Count ?? -1;
            sample.ShaderReplacement = (bool)shader.GetValue(system);
            window.Observe(id, depth.GetInstanceID(), sample);
        }

        void Reset(float now)
        {
            since = now;
            firstFrame = Time.frameCount;
            names.Clear();
            window.Reset();
        }

        JsonLine Header(string action) => new JsonLine().Str("kind", "decal-texture").Str("event", action)
            .Int("build", plugin.Build).Str("requested", lastRequest).Str("mode", mode.ToString())
            .Bool("hooked", active == this);

        void Report(float now)
        {
            var counts = new JsonLine();
            foreach (DepthDecision key in Enum.GetValues(typeof(DepthDecision)))
                counts.Int(key.ToString(), window.Count(key));
            plugin.Records.Write(Header("window").Int("frames", Time.frameCount - firstFrame).Num("seconds", now - since)
                .Int("calls", window.Calls).Int("skipped", window.Skipped).Int("ui", window.Ui).Int("eyes", window.Eyes)
                .Int("depthComparisons", window.Observations).Int("depthChanges", window.Changed)
                .Int("noGroups", window.Idle).Int("uncreated", window.Uncreated).Obj("decisions", counts));
            Reset(now);
        }

        void Status(string action, string reason)
        {
            plugin.Records.Write(Header(action).Str("module", Module).Str("reason", reason));
        }

        void Refuse(string reason)
        {
            Stop();
            plugin.Log.LogWarning(Module + " decal texture hook refused: " + reason);
            try { Status("refused", reason); }
            catch (Exception) { /* Do not interrupt the game on a recording failure. */ }
        }

        void Stop()
        {
            if (active == this) active = null;
            mode = DecalTextureMode.Stock;
            if (harmony == null) return;
            try
            {
                harmony.Unpatch(target, HarmonyPatchType.Prefix, Owner);
                harmony = null;
            }
            catch (Exception e) { plugin.Log.LogWarning("Inert decal prefix cleanup failed: " + e.Message); }
        }

        public void Dispose() => Stop();
    }
}
