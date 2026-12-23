using BepInEx.Configuration;
using MechanicusVr.Core;
using MechanicusVr.Xr;
using UnityEngine;

namespace MechanicusVr
{
    internal sealed partial class VrSurface
    {
        readonly ConfigEntry<bool> showTurn;
        readonly ConfigEntry<float> turnWidth,turnLift,turnInset;
        TurnMarker turnMarker;
        bool hasTurn, turnFailed, lastEdge;
        int lastActor;

        internal void UpdateTurnMarker(Vec3[] eyes,Quat rotation,XrView[] views)
        {
            hasTurn = false;
            if (!showTurn.Value || !HudVisible || edit.Busy || plugin.Build != GameBuild.Steam14431362 ||
                !TurnMarker.Allowed(Table,plugin.LiveContext)) return;
            try
            {
                if (!boardAim.TryTurn(out var pivot,out bool friendly,out int actor)) return;
                if (Held.Count > 0 && pickup.Unit == actor) return; // it would sit over the piece in the hand
                Vec3 spot = C(rig.ToLocal(pivot + Vector3.up*turnLift.Value));
                EyeRig.Head(eyes[0],eyes[1],rotation,out var middle,out var face);
                hasTurn = TurnMarker.Layout(spot,friendly,middle,face,Fov(views[0]),Fov(views[1]),
                    (eyes[0]-eyes[1]).Length*.5f,hudDistance.Value,turnInset.Value,turnWidth.Value,out turnMarker);
                if (hasTurn && (actor != lastActor || lastEdge != turnMarker.Edge) && plugin.RunDir != null)
                {
                    lastActor = actor;
                    lastEdge = turnMarker.Edge;
                    plugin.Records.Write(new JsonLine().Str("kind","turn-marker").Int("actor",actor)
                        .Bool("friendly",friendly).Bool("edge",lastEdge).Str("centre",turnMarker.Center.ToString()));
                }
            }
            catch (System.Exception e)
            {
                if (!turnFailed) plugin.Log.LogWarning("Turn marker unavailable: "+e.Message);
                turnFailed = true;
            }
        }

        static EyeFov Fov(XrView eye) => new EyeFov(eye.Fov.AngleLeft,eye.Fov.AngleRight,
            eye.Fov.AngleUp,eye.Fov.AngleDown);

        // Render behind HUD controls. No collider, selectable or cursor target.
        void DrawTurnMarker()
        {
            if (!hasTurn) return;
            draw.mainTexture = Texture2D.whiteTexture;
            if (!draw.SetPass(0)) return;
            var m = turnMarker;
            GL.Begin(GL.QUADS);
            try
            {
                var ink = m.Friendly ? new Color(.2f,1,.86f,1) : new Color(1,.59f,.12f,1);
                for (int pass=0; pass<2; ++pass)
                {
                    GL.Color(pass == 0 ? Color.black : ink);
                    float border = pass == 0 ? .12f : 0;
                    // A single chevron marks allies, a double marks opposition.
                    for (int i=0; i<(m.Friendly ? 1 : 2); ++i)
                    {
                        var tip = m.Center + m.Tip*(.8f-i*.8f+border);
                        var basePoint = tip - m.Tip*(.44f+2*border);
                        var side = m.Side*(1+border);
                        var drop = m.Tip*.75f;
                        Quad(tip,tip+side-drop,basePoint+side-drop,basePoint,false);
                        Quad(tip,basePoint,basePoint-side-drop,tip-side-drop,false);
                    }
                }
            }
            finally { GL.End(); }
        }
    }
}
