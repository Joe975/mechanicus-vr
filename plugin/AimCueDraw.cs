using BepInEx.Configuration;
using MechanicusVr.Core;
using UnityEngine;

namespace MechanicusVr
{
    internal sealed partial class VrSurface
    {
        readonly ConfigEntry<bool> showAimCue;
        readonly ConfigEntry<float> cueWidth;
        AimCue aimCue;
        string cueContext;
        Quat viewRotation;

        string lastCueError;

        void CueFailure(System.Exception e)
        {
            aimCue = default;
            if (lastCueError != e.Message) plugin.Log.LogWarning("Combat hint unavailable: "+e.Message);
            lastCueError = e.Message;
        }

        void UpdateAimCue(Beam b,string context)
        {
            if (!showAimCue.Value || !b.Visible || b.Blocked || b.Tab || (Table && !HudVisible)) return;
            string live = plugin.LiveContext;
            if (!AimCue.Applies(live,b.Target) || !mouse.CanTransfer) return;
            try
            {
                // A temporary probe must never arm a click or replace the
                // identity pinned by a real button press.
                var probe = new MoveShortcut();
                bool ready = live == ActionConfirm.Move && ResolveMoveTick(ref probe) &&
                    (b.Target == probe.Path || MoveShortcut.FreeAim(b.Target,b.Hud));
                aimCue = AimCue.For(live,b.Target,b.AssistedUnit,ready,owner,
                    plugin.Xr?.InputProfile(owner),hands[owner]);
                cueContext = context;
            }
            catch (System.Exception e) { CueFailure(e); }
        }

        void DrawAimCue(AimCue aimCue,Vec3 spot)
        {
            if (!aimCue.Visible || cueContext != plugin.InputContext(Table) ||
                !AimCue.Layout(spot,renderHead,viewRotation,cueWidth.Value,out var face)) return;

            // Layout pixels in the spot's plane. These shapes never enter
            // the UI raycast or change the coordinates sent to the game.
            var saved = tabSurface;
            tabSurface = face;
            try
            {
                if (aimCue.Label != null && !keyAtlas) keyAtlas = MakeKeyAtlas();
                for (int pass=0; pass<(aimCue.Label == null ? 1 : 2); pass++)
                {
                    draw.mainTexture = pass == 0 ? Texture2D.whiteTexture : keyAtlas;
                    if (!draw.SetPass(0)) return;
                    GL.Begin(GL.QUADS);
                    try
                    {
                        if (pass == 0 && aimCue.Snapped)
                        {
                            Brackets(2,guidePaper);
                            Brackets(0,new Color(1,.20f,.13f,1));
                        }
                        if (aimCue.Label == null) continue;
                        bool hold = aimCue.Hold != HoldPrompt.None;
                        float w = hold ? 200 : 20 + 10*aimCue.Label.Length;
                        float x = (face.W-w)/2;
                        if (pass == 0)
                        {
                            Color accent = hold && aimCue.Hold != HoldPrompt.Complete ? guideGold : guideTeal;
                            GuideBox(new GuideRect(x,10,w,hold ? 42 : 28),guidePaper);
                            GuideBox(new GuideRect(x,10,3,hold ? 42 : 28),accent);
                            if (hold)
                            {
                                GuideBox(new GuideRect(x+9,38,w-18,8),guideLine);
                                if (aimCue.Fill > 0) GuideBox(new GuideRect(x+9,38,(w-18)*aimCue.Fill,8),accent);
                            }
                        }
                        else GuideText(new GuideRect(x+8,16,w-16,16),aimCue.Label,guideInk,true);
                    }
                    finally { GL.End(); }
                }
            }
            catch (System.Exception e) { CueFailure(e); }
            finally { tabSurface = saved; }
        }

        void Brackets(float pad,Color color)
        {
            GL.Color(color);
            for (int dx=-1; dx<=1; dx+=2)
                for (int dy=-1; dy<=1; dy+=2)
                {
                    float x = 120+dx*20, y = 80+dy*20;
                    KeyRect(x-(dx>0 ? 11 : 0)-pad,y-(dy>0 ? 3 : 0)-pad,11+2*pad,3+2*pad);
                    KeyRect(x-(dx>0 ? 3 : 0)-pad,y-(dy>0 ? 11 : 0)-pad,3+2*pad,11+2*pad);
                }
        }
    }
}
