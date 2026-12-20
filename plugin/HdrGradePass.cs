using System;
using System.Reflection;
using BepInEx.Configuration;
using MechanicusVr.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace MechanicusVr
{
    // Reuse the native camera's current grade, never its PostProcessLayer callbacks.
    // In this PPv2 build OnPreCull resets the projection even with AA disabled.
    internal sealed class HdrGradePass : IHdrGradePair, IDisposable
    {
        const string Namespace = "UnityEngine.Rendering.PostProcessing.";
        const string Keyword = "COLOR_GRADING_HDR_3D";
        readonly Plugin plugin;
        readonly DecalPass decals;
        readonly Camera[] eyes;
        readonly ConfigEntry<string> mode;
        readonly ConfigEntry<bool> autoExposure;

        Camera source;
        Behaviour layer;
        int nativeFrame = -1;
        Type layerType;
        string stackHash;
        FieldInfo triangleField;
        Mesh triangle;
        Material grade;
        bool diagnose, useExposure;
        JsonLine info;

        public HdrGradePass(Plugin plugin, ConfigFile config, DecalPass decals, Camera[] eyes)
        {
            this.plugin = plugin;
            this.decals = decals;
            this.eyes = eyes;
            mode = config.Bind("Stereo", "GradeMode", "Disabled",
                "Grade applies the native HDR 3D LUT before battle HUD composition in CameraOnly. Disabled by default.");
            autoExposure = config.Bind("Stereo", "GradeAutoExposure", false,
                "Use the desktop exposure texture for both graded eyes. Off uses neutral auto exposure.");
        }

        public bool TryRender(Camera camera, string effects, string snapshot)
        {
            string requested = mode.Value;
            useExposure = autoExposure.Value;
            diagnose = snapshot != null;
            info = diagnose ? new JsonLine() : null;
            string reason = camera ? HdrGrading.Gate(plugin.Build, requested, effects) : "panel";
            if ((reason != null || camera != source) && !ReferenceEquals(source, null)) StopWatching();
            if (reason == null)
            {
                source = camera;
                reason = HdrGrading.TryPair(this);
            }
            if (diagnose)
            {
                try
                {
                    plugin.Records.Write(info.Str("kind", "hdr-grade")
                        .Str("snapshot", System.IO.Path.GetFileName(snapshot)).Int("build", plugin.Build)
                        .Str("requested", requested).Str("effects", camera ? effects : "panel")
                        .Bool("autoExposure", useExposure).Int("nativeFrame", nativeFrame)
                        .Str("stackHash", stackHash).Bool("applied", reason == null).Str("reason", reason));
                }
                catch (Exception ex) { plugin.Log.LogWarning("Grade diagnostics unavailable: " + ex.Message); }
                info = null;
            }
            return reason == null;
        }

        // Observe completion only. The first pair after opting in or switching
        // source stays direct until we have seen this camera render in this frame.
        void NativeRendered(Camera camera)
        {
            if (camera == source && layer && layer.isActiveAndEnabled) nativeFrame = Time.frameCount;
        }

        void StopWatching()
        {
            if (!ReferenceEquals(layer, null)) Camera.onPostRender -= NativeRendered;
            layer = null;
            source = null;
            nativeFrame = -1;
            triangle = null;
            if (grade) UnityEngine.Object.Destroy(grade);
            grade = null;
        }

        string IHdrGradePair.Prepare()
        {
            if (!source.allowHDR || QualitySettings.activeColorSpace != ColorSpace.Linear ||
                !SystemInfo.supports3DRenderTextures || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf))
                return "linear HDR or 3D textures unavailable";
            if (layerType == null)
            {
                layerType = Type.GetType(Namespace + "PostProcessLayer, com.unity.postprocessing.Runtime", false);
                if (layerType == null) return "no PPv2 type";
                stackHash = Plugin.Sha256(layerType.Assembly.Location);
            }
            if (!HdrGrading.PinnedStack(stackHash)) return "unsupported PPv2 build";
            if (!layer)
            {
                if (!ReferenceEquals(layer, null)) Camera.onPostRender -= NativeRendered;
                nativeFrame = -1;
                layer = source.GetComponent(layerType) as Behaviour;
                if (!layer) return "no native PPv2 layer";
                Camera.onPostRender += NativeRendered;
            }
            if (!layer.isActiveAndEnabled) return "inactive PPv2 layer";
            if (!HdrGrading.Fresh(nativeFrame, Time.frameCount)) return "no native render this frame";

            var context = Observe.Field(layer, "m_CurrentContext");
            if ((Observe.Field(context, "m_Camera") as Camera) != source) return "wrong PPv2 camera";
            var sheet = Observe.Field(context, "uberSheet");
            var native = Observe.Field(sheet, "<material>k__BackingField") as Material;
            var props = Observe.Field(sheet, "<properties>k__BackingField") as MaterialPropertyBlock;
            if (!native || props == null || !native.shader || !native.shader.isSupported ||
                native.shader.name != "Hidden/PostProcessing/Uber") return "unsupported PPv2 material";
            if (!native.IsKeywordEnabled(Keyword)) return "native HDR 3D grading inactive";

            var lut = props.GetTexture("_Lut3D") as RenderTexture;
            var parameters = props.GetVector("_Lut3D_Params");
            float post = props.GetFloat("_PostExposure");
            if (diagnose)
            {
                info.Num("postExposure", post).Num("inverseSize", parameters.x).Num("last", parameters.y);
                if (lut) info.Int("lut", lut.GetInstanceID()).Int("width", lut.width).Int("height", lut.height)
                    .Int("depth", lut.volumeDepth).Str("format", lut.format.ToString()).Bool("created", lut.IsCreated());
            }
            // This path requires ARGBHalf support, PPv2's first choice in GetLutFormat.
            string invalid = HdrGrading.CheckTexture(lut, lut == (Observe.Field(context, "logLut") as Texture),
                lut && lut.IsCreated(), lut && lut.dimension == TextureDimension.Tex3D &&
                lut.format == RenderTextureFormat.ARGBHalf && !lut.sRGB && lut.enableRandomWrite &&
                lut.filterMode == FilterMode.Bilinear && lut.wrapMode == TextureWrapMode.Clamp);
            if (invalid != null) return invalid;
            invalid = HdrGrading.CheckLut(lut.width, lut.height, lut.volumeDepth, parameters.x, parameters.y, post);
            if (invalid != null) return invalid;

            Texture exposure = useExposure ? props.GetTexture("_AutoExposureTex") : Texture2D.whiteTexture;
            if (!exposure || exposure.dimension != TextureDimension.Tex2D ||
                (exposure is RenderTexture rt && !rt.IsCreated()) ||
                (useExposure && exposure != (Observe.Field(context, "autoExposureTexture") as Texture)))
                return "invalid exposure texture";
            if (diagnose) info.Int("exposureTexture", exposure.GetInstanceID());

            if (triangleField == null)
                triangleField = layerType.Assembly.GetType(Namespace + "RuntimeUtilities")?.GetField(
                    "s_FullscreenTriangle", BindingFlags.Static | BindingFlags.NonPublic);
            triangle = triangleField?.GetValue(null) as Mesh;
            if (!triangle) return "missing PPv2 fullscreen triangle";

            // Private material, no native keywords for AA, lens effects, bloom or grain.
            if (!grade || grade.shader != native.shader)
            {
                if (grade) UnityEngine.Object.Destroy(grade);
                grade = new Material(native.shader) { hideFlags = HideFlags.HideAndDontSave };
                grade.EnableKeyword(Keyword);
            }
            if (grade.passCount == 0 || !grade.IsKeywordEnabled(Keyword)) return "grade pass unavailable";
            grade.SetTexture("_Lut3D", lut);
            grade.SetVector("_Lut3D_Params", parameters);
            grade.SetFloat("_PostExposure", post);
            grade.SetTexture("_AutoExposureTex", exposure);
            // PPv2 ApplyDefaultFlip for a texture-to-texture draw, independent of desktop output.
            grade.SetVector("_UVTransform", SystemInfo.graphicsUVStartsAtTop
                ? new Vector4(1, -1, 0, 1) : new Vector4(1, 1, 0, 0));
            return null;
        }

        string IHdrGradePair.GradeEye(int index)
        {
            var eye = eyes[index];
            if (!eye || eye == source || !eye.allowHDR) return "invalid HDR eye";
            var output = eye.targetTexture;
            if (!output || !output.IsCreated() || !output.sRGB) return "invalid sRGB output";
            var projection = eye.projectionMatrix;
            var previous = RenderTexture.active;
            bool srgb = GL.sRGBWrite;
            var hdr = RenderTexture.GetTemporary(output.width, output.height, 24,
                RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear, 1);
            try
            {
                if (!hdr || !hdr.IsCreated() || hdr.format != RenderTextureFormat.ARGBHalf || hdr.sRGB)
                    return "no linear half-float target";
                GL.sRGBWrite = false;
                eye.targetTexture = hdr;
                eye.projectionMatrix = projection;
                decals.Render(eye, source, diagnose);
                if (eye.projectionMatrix != projection || eye.targetTexture != hdr)
                    return "eye projection or target changed";

                RenderTexture.active = output;
                GL.sRGBWrite = true;
                grade.SetTexture("_MainTex", hdr);
                if (!grade.SetPass(0)) return "Uber pass 0 failed";
                Graphics.DrawMeshNow(triangle, Matrix4x4.identity);
                if (diagnose) info.Obj(index == 0 ? "left" : "right", new JsonLine()
                    .Int("width", hdr.width).Int("height", hdr.height)
                    .Num("m02", projection.m02).Num("m12", projection.m12).Bool("drawn", true));
                return null;
            }
            finally
            {
                eye.targetTexture = output;
                eye.projectionMatrix = projection;
                RenderTexture.active = previous;
                GL.sRGBWrite = srgb;
                try { if (grade) grade.SetTexture("_MainTex", null); }
                finally { if (hdr) RenderTexture.ReleaseTemporary(hdr); }
            }
        }

        public void Dispose() => StopWatching();
    }
}
