using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using MechanicusVr.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MechanicusVr
{
    // Read-only observations for RESEARCH.md section 6: system and graphics API, every enabled
    // camera, every root canvas, and the game's active contexts. Game types are read by reflection
    // from fields only, so the probe never runs game code or creates game singletons.
    internal class Probe
    {
        const string ContextSystemType = "BulwarkStudios.GameSystems.Contexts.GameContextSystem";
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        readonly Plugin plugin;
        float nextTick;
        string cameraSig, canvasSig, contextText, screenSig;
        bool sceneChanged = true;
        internal int BattleId { get; private set; }

        bool contextLookupDone;
        FieldInfo contextInstanceField;
        readonly List<FieldInfo> contextListFields = new List<FieldInfo>();
        FieldInfo contextLayerField;

        public Probe(Plugin plugin)
        {
            this.plugin = plugin;
            plugin.Records.Write(System());
            SceneManager.sceneLoaded += (scene, mode) =>
            {
                sceneChanged = true;
                // Additive once per encounter, even on reload of the same map.
                if (scene.name == "BattleConfig") BattleId++;
                plugin.Records.Write(new JsonLine().Str("kind", "scene").Str("name", scene.name)
                    .Int("buildIndex", scene.buildIndex).Str("mode", mode.ToString()));
            };
        }

        public void Tick(float now)
        {
            if (now < nextTick && !sceneChanged) return;
            nextTick = now + Math.Max(0.1f, plugin.ProbeInterval.Value);
            Observe(sceneChanged);
            sceneChanged = false;
        }

        // Write cameras, canvases and contexts when they change, or always when forced.
        public void Observe(bool force)
        {
            string screen = Screen.width + "x" + Screen.height + (Screen.fullScreen ? " fullscreen" : " windowed");
            if (force || screen != screenSig)
            {
                screenSig = screen;
                plugin.Records.Write(new JsonLine().Str("kind", "screen").Int("width", Screen.width)
                    .Int("height", Screen.height).Bool("fullScreen", Screen.fullScreen));
            }
            var cameras = Cameras(out string camSig);
            if (force || camSig != cameraSig)
            {
                cameraSig = camSig;
                plugin.Records.Write(new JsonLine().Str("kind", "cameras").Objs("cameras", cameras));
            }
            var canvases = Canvases(out string canSig);
            if (force || canSig != canvasSig)
            {
                canvasSig = canSig;
                plugin.Records.Write(new JsonLine().Str("kind", "canvases").Objs("canvases", canvases));
            }
            string ctx = Contexts();
            if (force || ctx != contextText)
            {
                contextText = ctx;
                plugin.Records.Write(new JsonLine().Str("kind", "context").Str("contexts", ctx));
            }
        }

        static JsonLine System()
        {
            return new JsonLine().Str("kind", "system")
                .Str("unityVersion", Application.unityVersion)
                .Str("appVersion", Application.version)
                .Str("graphicsDeviceType", SystemInfo.graphicsDeviceType.ToString())
                .Str("graphicsDeviceVersion", SystemInfo.graphicsDeviceVersion)
                .Str("graphicsDeviceName", SystemInfo.graphicsDeviceName)
                .Str("graphicsDeviceVendor", SystemInfo.graphicsDeviceVendor)
                .Bool("graphicsMultiThreaded", SystemInfo.graphicsMultiThreaded)
                .Int("screenWidth", Screen.width).Int("screenHeight", Screen.height)
                .Bool("fullScreen", Screen.fullScreen)
                .Str("quality", QualitySettings.names[QualitySettings.GetQualityLevel()])
                .Int("msaa", QualitySettings.antiAliasing)
                .Int("vSyncCount", QualitySettings.vSyncCount)
                .Int("targetFrameRate", Application.targetFrameRate)
                .Str("colorSpace", QualitySettings.activeColorSpace.ToString())
                .Bool("runInBackground", Application.runInBackground)
                .Str("persistentDataPath", Application.persistentDataPath)
                .Str("commandLine", Environment.CommandLine);
        }

        static List<JsonLine> Cameras(out string signature)
        {
            var list = new List<JsonLine>();
            var sig = new StringBuilder();
            foreach (var cam in Camera.allCameras)
            {
                var target = cam.targetTexture;
                var components = new List<string>();
                string aa = null;
                foreach (var c in cam.GetComponents<Component>())
                {
                    if (c == null) continue;
                    var type = c.GetType();
                    components.Add(type.FullName);
                    if (type.Name == "PostProcessLayer") aa = ReadField(c, "antialiasingMode");
                }
                string path = PathOf(cam.transform);
                sig.Append(path).Append('|').Append(cam.depth).Append('|').Append(cam.cullingMask).Append('|')
                   .Append(target == null ? "-" : target.name).Append(';');
                list.Add(new JsonLine()
                    .Str("name", cam.name).Str("path", path)
                    .Num("depth", cam.depth).Int("cullingMask", cam.cullingMask)
                    .Str("clearFlags", cam.clearFlags.ToString())
                    .Str("renderingPath", cam.renderingPath.ToString())
                    .Str("actualRenderingPath", cam.actualRenderingPath.ToString())
                    .Bool("allowHDR", cam.allowHDR).Bool("allowMSAA", cam.allowMSAA)
                    .Bool("orthographic", cam.orthographic)
                    .Num("fieldOfView", cam.fieldOfView).Num("near", cam.nearClipPlane).Num("far", cam.farClipPlane)
                    .Str("rect", cam.rect.ToString())
                    .Str("targetTexture", target == null ? null : target.name + " " + target.width + "x" + target.height + " " + target.format)
                    .Str("ppv2AntialiasingMode", aa)
                    .Strs("components", components));
            }
            signature = sig.ToString();
            return list;
        }

        internal Canvas[] SceneCanvases { get; private set; }

        List<JsonLine> Canvases(out string signature)
        {
            var list = new List<JsonLine>();
            var sig = new StringBuilder();
            SceneCanvases = UnityEngine.Object.FindObjectsOfType<Canvas>();
            foreach (var canvas in SceneCanvases)
            {
                if (!canvas.isRootCanvas) continue;
                string path = PathOf(canvas.transform);
                var cam = canvas.worldCamera;
                sig.Append(path).Append('|').Append(canvas.renderMode).Append('|').Append(cam == null ? "-" : cam.name).Append(';');
                list.Add(new JsonLine()
                    .Str("name", canvas.name).Str("path", path)
                    .Str("renderMode", canvas.renderMode.ToString())
                    .Str("worldCamera", cam == null ? null : cam.name)
                    .Int("sortingOrder", canvas.sortingOrder)
                    .Num("planeDistance", canvas.planeDistance)
                    .Num("scaleFactor", canvas.scaleFactor)
                    .Str("pixelRect", canvas.pixelRect.ToString())
                    .Bool("enabled", canvas.enabled));
            }
            signature = sig.ToString();
            return list;
        }

        internal readonly ContextText<ScriptableObject> Active = new ContextText<ScriptableObject>();

        internal void UpdateActiveContexts(bool reuse)
        {
            if (!contextLookupDone) LookUpContextSystem();
            Active.Read(contextInstanceField?.GetValue(null), contextListFields, reuse);
        }

        // "layer=N contexts=[...] l1=[...] ..." from GameContextSystem's fields, or a reason.
        string Contexts()
        {
            if (!contextLookupDone) LookUpContextSystem();
            if (contextInstanceField == null) return "unavailable: " + ContextSystemType + " singleton field not found";
            object system = contextInstanceField.GetValue(null);
            if (system == null) return "not initialised";
            var sb = new StringBuilder();
            if (contextLayerField != null) sb.Append("layer=").Append(contextLayerField.GetValue(system));
            foreach (var f in contextListFields)
            {
                var items = f.GetValue(system) as IEnumerable;
                if (items == null) continue;
                var names = new List<string>();
                foreach (var item in items) names.Add(item == null ? "null" : item.GetType().Name);
                if (names.Count == 0 && f.Name != "contexts") continue;
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(f.Name).Append("=[").Append(string.Join(",", names.ToArray())).Append(']');
            }
            return sb.ToString();
        }

        void LookUpContextSystem()
        {
            contextLookupDone = true;
            Type type = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                type = asm.GetType(ContextSystemType, false);
                if (type != null) break;
            }
            if (type == null) return;
            // The singleton lives in a static field of a generic base class; read it, never call
            // the Instance getter (that may load or create the asset).
            for (var t = type; t != null && contextInstanceField == null; t = t.BaseType)
                foreach (var f in t.GetFields(All | BindingFlags.DeclaredOnly))
                    if (f.IsStatic && f.FieldType == type) { contextInstanceField = f; break; }
            foreach (var f in type.GetFields(All | BindingFlags.DeclaredOnly))
            {
                if (f.IsStatic) continue;
                if (f.Name == "layer") contextLayerField = f;
                else if (f.Name == "contexts" || f.Name.StartsWith("layer")) contextListFields.Add(f);
            }
            plugin.Records.Write(new JsonLine().Str("kind", "contextLookup")
                .Str("type", type.AssemblyQualifiedName)
                .Str("instanceField", contextInstanceField == null ? null : contextInstanceField.DeclaringType.Name + "." + contextInstanceField.Name)
                .Int("listFields", contextListFields.Count));
        }

        static string ReadField(object target, string name)
        {
            try
            {
                var f = target.GetType().GetField(name, All);
                if (f != null) return Convert.ToString(f.GetValue(target));
                var p = target.GetType().GetProperty(name, All);
                return p == null ? "field missing" : Convert.ToString(p.GetValue(target, null));
            }
            catch (Exception e) { return "error: " + e.Message; }
        }

        internal static string PathOf(Transform t)
        {
            var parts = new List<string>();
            for (; t != null; t = t.parent)
            {
                string name = t.name;
                var parent = t.parent;
                if (parent != null)
                {
                    int same = 0, index = 0;
                    for (int i = 0; i < parent.childCount; i++)
                    {
                        var c = parent.GetChild(i);
                        if (c.name != name) continue;
                        if (c == t) index = same;
                        same++;
                    }
                    if (same > 1) name += "[" + index + "]";
                }
                parts.Add(name);
            }
            parts.Reverse();
            return string.Join("/", parts.ToArray());
        }
    }
}
