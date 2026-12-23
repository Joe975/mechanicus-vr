using System;
using MechanicusVr.Core;
using UnityEngine;

namespace MechanicusVr
{
    // Draw only into the two existing eye targets, after the native panel.
    // The keyboard already owns the private bitmap atlas and its disposal.
    internal sealed partial class VrSurface
    {
        static readonly Color guideInk = new Color(.94f,.98f,1,1);
        static readonly Color guidePaper = new Color(.006f,.014f,.021f,1);
        static readonly Color guideTeal = new Color(.16f,.86f,.77f,1);
        static readonly Color guideGold = new Color(1,.59f,.20f,1);
        static readonly Color guideLine = new Color(.035f,.10f,.12f,1);

        void GuideBox(GuideRect rect, Color color)
        {
            GL.Color(color);
            KeyRect(rect.X,rect.Y,rect.W,rect.H);
        }

        void GuideText(GuideRect rect, string text, Color color, bool center = false)
        {
            GL.Color(color);
            float scale = Math.Min(rect.H / 7, rect.W / (6*text.Length-1));
            float x = rect.X + (center ? (rect.W - (6*text.Length-1)*scale) / 2 : 0);
            float y = rect.Y + (rect.H - 7*scale)/2;
            foreach (char ch in text)
            {
                if (ch != ' ')
                {
                    int u = 8 * Glyphs.IndexOf(ch);
                    KeyRect(x,y,5*scale,7*scale,u/512f,(u+5)/512f);
                }
                x += 6*scale;
            }
        }

        void GuideCard(GuideLayout layout, bool labels)
        {
            if (settings != null) { SettingsCard(layout,labels); return; }
            var close = layout.Close;
            bool hover = guide.Frame.OverClose != 0;
            if (!labels)
            {
                GuideBox(layout.Rect(40,24,1200,672),guideLine);
                GuideBox(layout.Rect(44,28,1192,664),guidePaper);
                GuideBox(layout.Rect(44,28,1192,6),guideTeal);
                GuideBox(layout.Rect(80,149,1120,2),guideLine);
                GuideBox(layout.Rect(639,177,2,484),guideLine);
                GuideBox(close, guide.Press != 0 && guide.Origin == GuideAction.Close ? guideGold : hover ? guideTeal : guideLine);
                DrawGuideButton(layout.Settings,GuideAction.Settings,"Settings",false);
                return;
            }
            GuideText(layout.Rect(84,68,575,40),"VR CONTROLS",guideInk);
            DrawGuideButton(layout.Settings,GuideAction.Settings,"Settings",true);
            GuideText(layout.Rect(84,118,1100,20),"Battle tabs   Hold trigger or grip to move   Both hands resize   Tap trigger to pin   Hold Reset to restore",guideTeal);
            GuideText(layout.Rect(994,72,186,34),"Close",hover ? guidePaper : guideInk,true);

            void Row(float x, int row, string label, string action)
            {
                float y = 222 + row*75;
                GuideText(layout.Rect(x,y,520,23),label,guideTeal);
                GuideText(layout.Rect(x,y+34,520,23),action,guideInk);
            }
            GuideText(layout.Rect(84,174,520,21),"LASERS AND MENUS",guideGold);
            Row(84,0,"Trigger","Click or hold and drag");
            Row(84,1,"B or Y","Tap for Back   Hold to recenter");
            Row(84,2,"One grip","Pull the panel or table");
            Row(84,3,"Main Menu and Ark missions","Hold right stick for Noosphere");
            Row(84,4,"Main Menu or Pause","Click left stick for this guide");

            GuideText(layout.Rect(680,174,520,21),"BATTLE TABLE",guideGold);
            Row(680,0,"Left stick","Move   Click to hide HUD once");
            Row(680,1,"Right stick","Turn or lift   Click for overview");
            Row(680,2,"Both grips","Spread to resize   Twist to turn");
            Row(680,3,"A or X","Confirm action   Unplug in Ark");
            Row(680,4,"End Turn","Hold trigger until the bar fills");
            Row(680,5,"Grip on a character","Lift to inspect   Set down to move");
        }

        void GuideReminder(GuideLayout layout, bool labels)
        {
            var r = layout.Hint(float.IsNaN(guideGap.Value) ? (float)guideGap.DefaultValue : guideGap.Value);
            float s = layout.Scale;
            if (!labels)
            {
                GuideBox(r,guidePaper);
                GuideBox(new GuideRect(r.X,r.Y,5*s,r.H),guideTeal);
                return;
            }
            GuideText(new GuideRect(r.X+22*s,r.Y+12*s,296*s,20*s),"VR Guide + Settings",guideTeal);
            GuideText(new GuideRect(r.X+22*s,r.Y+44*s,296*s,22*s),"Click left stick",guideInk);
        }

        void DrawGuide()
        {
            if (!guide.Visible && !guide.Hint) return;
            try
            {
                var frame = guide.Frame;
                if ((!guide.Visible && !guideHint.Value) || frame.Context != plugin.LiveContext ||
                    !frame.Layout.Same(CurrentLayout) ||
                    GuideWindow(ControlGuide.Menu(frame.Context)) != frame.Window)
                {
                    ResetGuide("panel changed");
                    return;
                }
                if (!keyAtlas) keyAtlas = MakeKeyAtlas();
                for (int pass = 0; pass < 2; pass++)
                {
                    draw.mainTexture = pass == 0 ? Texture2D.whiteTexture : keyAtlas;
                    if (!draw.SetPass(0)) throw new InvalidOperationException("Guide pass unavailable");
                    GL.Begin(GL.QUADS);
                    try
                    {
                        if (guide.Visible) GuideCard(frame.Layout,pass == 1);
                        else GuideReminder(frame.Layout,pass == 1);
                    }
                    finally { GL.End(); }
                }
                guide.Painted();
            }
            catch (Exception e) { GuideFailure(e); }
        }
    }
}
