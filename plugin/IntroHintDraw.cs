using System;
using MechanicusVr.Core;
using MechanicusVr.Xr;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace MechanicusVr
{
    internal sealed partial class VrSurface
    {
        Graphic skipGraphic;
        readonly Vector3[] skipCorners = new Vector3[4];
        GuideRect skipRect;
        string skipHint;
        bool skipError;

        // Track the actual text rectangle. Never edit the game's canvas or
        // create a raycast target. The two eye draws share this one result.
        string ReadSkipHint(HandSample[] samples)
        {
            if (!active || Table || !guideEnabled.Value || !guideHint.Value ||
                plugin.Build != GameBuild.Steam14431362 ||
                SceneManager.GetActiveScene().name != "Initialize") return null;
            if (!skipGraphic)
            {
                var go = GameObject.Find("Canvas/Skip/SkipTxt");
                if (!go || Probe.PathOf(go.transform) != "Canvas/Skip/SkipTxt") return null;
                skipGraphic = go.GetComponent<Graphic>();
            }
            var g = skipGraphic;
            if (!g || !g.isActiveAndEnabled || g.color.a <= 0 || g.canvasRenderer.GetAlpha() <= 0 ||
                !g.canvas || !g.canvas.isActiveAndEnabled) return null;
            string native = g is Text text ? text.text : Observe.Field(g,"m_text") as string;
            string label = IntroHint.Label(native,samples[0],plugin.Xr?.InputProfile(0),
                samples[1],plugin.Xr?.InputProfile(1));
            if (label == null) return null;
            var root = g.canvas.rootCanvas;
            if (!root || root.renderMode == RenderMode.WorldSpace || root.targetDisplay != 0) return null;
            var cam = root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera;
            if (root.renderMode != RenderMode.ScreenSpaceOverlay && (!cam || cam.targetTexture)) return null;

            g.rectTransform.GetWorldCorners(skipCorners);
            Vector2 lo = RectTransformUtility.WorldToScreenPoint(cam,skipCorners[0]);
            Vector2 hi = RectTransformUtility.WorldToScreenPoint(cam,skipCorners[2]);
            if (!(lo.x >= 0 && lo.y >= 0 && hi.x <= Screen.width && hi.y <= Screen.height &&
                hi.x > lo.x && hi.y > lo.y)) return null;
            skipRect = new GuideRect(lo.x,Screen.height-hi.y,hi.x-lo.x,hi.y-lo.y);
            return label;
        }

        void UpdateSkipHint(HandSample[] samples)
        {
            if (skipError) return;
            try
            {
                var label = ReadSkipHint(samples);
                if (label != skipHint && plugin.RunDir != null)
                    plugin.Records.Write(new JsonLine().Str("kind","intro-hint").Str("label",label)
                        .Int("x",skipRect.CenterX).Int("y",skipRect.CenterY));
                skipHint = label;
            }
            catch (Exception e) { SkipHintFailure(e); }
        }

        void SkipHintFailure(Exception e)
        {
            skipHint = null;
            skipError = true;
            plugin.Log.LogWarning("Intro hint unavailable: "+e.Message);
        }

        void DrawSkipHint()
        {
            if (skipHint == null || !skipGraphic || !skipGraphic.isActiveAndEnabled ||
                Table || !placed || panel.W != Screen.width || panel.H != Screen.height) return;
            try
            {
                if (!keyAtlas) keyAtlas = MakeKeyAtlas();
                var r = skipRect;
                for (int pass=0;pass<2;pass++)
                {
                    draw.mainTexture = pass == 0 ? Texture2D.whiteTexture : keyAtlas;
                    if (!draw.SetPass(0)) throw new InvalidOperationException("Intro hint pass unavailable");
                    GL.Begin(GL.QUADS);
                    try
                    {
                        if (pass == 0)
                        {
                            GuideBox(r,guidePaper);
                            GuideBox(new GuideRect(r.X,r.Y,r.H*.1f,r.H),guideTeal);
                        }
                        else GuideText(new GuideRect(r.X+r.W*.05f,r.Y+r.H*.16f,r.W*.9f,r.H*.68f),
                            skipHint,guideInk,true);
                    }
                    finally { GL.End(); }
                }
            }
            catch (Exception e) { SkipHintFailure(e); }
        }
    }
}
