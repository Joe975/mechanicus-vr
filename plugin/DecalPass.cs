using System;
using System.Collections;
using System.Reflection;
using BepInEx.Configuration;
using MechanicusVr.Core;
using UnityEngine;

namespace MechanicusVr
{
    // Only for the synchronous eye.Render call at WaitForEndOfFrame. The game's
    // DynamicDecals callbacks skip ordinary disabled cameras on build 14431362.
    internal sealed class DecalPass
    {
        readonly Plugin plugin;
        readonly ConfigEntry<string> mode;

        public DecalPass(Plugin plugin, ConfigFile config)
        {
            this.plugin = plugin;
            mode = config.Bind("Stereo", "DecalMode", "Active",
                "Active enables the eye only during Render. Preview temporarily uses CameraType.Preview. " +
                "Disabled preserves the original manual render. Unknown values use Disabled.");
        }

        public void Render(Camera eye, Camera source, bool diagnose)
        {
            if (!eye) throw new ArgumentNullException(nameof(eye));
            string requested = mode.Value;
            var effective = DecalEligibility.Resolve(plugin.Build, requested);
            bool pinned = plugin.Build == GameBuild.Steam14431362;
            var before = diagnose ? State(eye, pinned) : null;
            var native = diagnose ? State(source, pinned) : null;
            var during = diagnose ? new JsonLine() : null;
            bool completed = false;
            try
            {
                DecalEligibility.Render(new Eye(eye, source, during, plugin.Growth), CameraType.Preview, effective);
                completed = true;
            }
            finally
            {
                // The eligibility scope has closed even when Camera.Render failed.
                if (diagnose)
                {
                    try
                    {
                        plugin.Records.Write(new JsonLine().Str("kind", "decal-pass")
                            .Int("build", plugin.Build).Bool("pinned", pinned)
                            .Str("requested", requested).Str("mode", effective.ToString())
                            .Bool("completed", completed).Obj("source", native)
                            .Obj("before", before).Obj("during", during).Obj("after", State(eye, pinned)));
                    }
                    catch (Exception e)
                    {
                        plugin.Log.LogWarning("Decal diagnostics unavailable: " + e.Message);
                    }
                }
            }
        }

        readonly struct Eye : IDecalEye<CameraType>
        {
            readonly Camera camera;
            readonly JsonLine during;
            readonly ManagedGrowth growth;
            public bool IsSource { get; }

            public Eye(Camera camera, Camera source, JsonLine during, ManagedGrowth growth)
            {
                this.camera = camera;
                this.during = during;
                this.growth = growth;
                IsSource = camera == source;
            }

            public bool Enabled { get => camera.enabled; set => camera.enabled = value; }
            public CameraType Type { get => camera.cameraType; set => camera.cameraType = value; }

            public void Draw()
            {
                if (during != null)
                {
                    try { Flags(during, camera); }
                    catch (Exception e) { during.Str("error", e.Message); }
                }
                growth?.Mark(GrowthPhase.EyeCamera);
                try { camera.Render(); }
                finally { growth?.Mark(GrowthPhase.StereoDraw); }
            }
        }

        static void Flags(JsonLine row, Camera camera)
        {
            row.Bool("enabled", camera.enabled).Bool("activeAndEnabled", camera.isActiveAndEnabled)
                .Str("cameraType", camera.cameraType.ToString());
        }

        // Field reads only for game objects. DynamicDecals.System and GetData()
        // both create state, so neither can be used as observational evidence.
        static JsonLine State(Camera camera, bool pinned)
        {
            var row = new JsonLine();
            try
            {
                if (!camera) return row.Str("error", "missing camera");
                Flags(row, camera);
                row.Str("name", camera.name).Int("id", camera.GetInstanceID())
                    .Int("cullingMask", camera.cullingMask).Str("path", camera.actualRenderingPath.ToString())
                    .Str("depthTextureMode", camera.depthTextureMode.ToString())
                    .Obj("target", TextureInfo(camera.targetTexture));
                if (!pinned) return row.Str("decals", "unsupported build");

                var type = Type.GetType("LlockhamIndustries.Decals.DynamicDecals, Assembly-CSharp", false);
                var field = type?.GetField("system", BindingFlags.Static | BindingFlags.NonPublic);
                if (field == null) return row.Str("decals", "missing system field");
                var system = field.GetValue(null) as MonoBehaviour;
                if (!system) return row.Str("decals", "no existing system");
                var blocker = type.Assembly.GetType("LlockhamIndustries.Decals.ProjectionBlocker", false);
                if (blocker != null) row.Bool("blocked", camera.GetComponent(blocker) != null);
                row.Bool("systemActive", system.isActiveAndEnabled);
                Observe.Values(row, system, "fireInCulling", "shaderReplacement", "renderingPath");
                if (Observe.Field(system, "Projections") is ICollection projections)
                    row.Int("projectionGroups", projections.Count);
                var cache = Observe.Field(system, "cameraData") as IDictionary;
                if (cache == null) return row.Str("decals", "missing cameraData");
                row.Int("cachedCameras", cache.Count);
                var data = cache[camera];
                if (data == null) return row.Str("decals", "no camera entry");
                Observe.Values(row, data, "initialized", "replacement", "originalDTM", "desiredDTM");
                foreach (var key in new[] { "depthBuffer", "normalBuffer", "maskBuffer" })
                    row.Obj(key, TextureInfo(Observe.Field(data, key) as RenderTexture));
                row.Str("decals", "camera entry");
            }
            catch (Exception e) { row.Str("error", e.GetType().Name + ": " + e.Message); }
            return row;
        }

        static JsonLine TextureInfo(RenderTexture texture)
        {
            var row = new JsonLine().Bool("present", texture != null);
            if (texture)
                row.Int("id", texture.GetInstanceID()).Bool("created", texture.IsCreated())
                    .Int("width", texture.width).Int("height", texture.height).Str("format", texture.format.ToString());
            return row;
        }
    }
}
