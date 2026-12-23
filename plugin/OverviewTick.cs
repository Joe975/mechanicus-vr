using BepInEx.Configuration;
using MechanicusVr.Core;
using UnityEngine;

namespace MechanicusVr
{
    internal sealed partial class VrSurface
    {
        readonly ConfigEntry<float> moveRadius;
        MoveDisc moveDisc, discPress;

        // Draw directly in the panel plane. Do not resize or reparent game UI.
        void DrawMoveDisc()
        {
            var centre = panel.Pixel(moveDisc.Tick.X,moveDisc.Tick.Y);
            float r = panel.Width * moveDisc.Radius / panel.W;
            var right = panel.Rotation * new Vec3(r,0,0);
            var up = panel.Rotation * new Vec3(0,r,0);
            Vec3 Point(float x,float y) => centre + right*x + up*y;
            bool lit = beam[owner].OnMoveDisc && beam[owner].Valid;
            draw.mainTexture = Texture2D.whiteTexture;
            if (!draw.SetPass(0)) return;
            GL.Begin(GL.QUADS);
            try
            {
                // A dark backing, bright ring and solid check keep the target
                // readable against both the blue movement grid and unit models.
                var rim = lit ? Color.white : new Color(.45f,1,.8f,1);
                var ink = new Color(.015f,.06f,.08f,1);
                var face = lit ? new Color(.02f,.44f,.33f,1) : new Color(.02f,.2f,.18f,1);
                const int segments = 40;
                var a = right;
                for (int i=1;i<=segments;i++)
                {
                    float theta = i * (2*Mathf.PI/segments);
                    var b = right*Mathf.Cos(theta) + up*Mathf.Sin(theta);
                    GL.Color(ink);
                    Quad(centre+a,centre+b,centre+b*.92f,centre+a*.92f,false);
                    GL.Color(rim);
                    Quad(centre+a*.92f,centre+b*.92f,centre+b*.8f,centre+a*.8f,false);
                    GL.Color(face);
                    Quad(centre+a*.8f,centre+b*.8f,centre,centre,false);
                    a = b;
                }
                GL.Color(Color.white);
                Quad(Point(-.58f,-.02f),Point(-.14f,-.46f),Point(-.14f,-.13f),Point(-.42f,.14f),false);
                Quad(Point(-.14f,-.46f),Point(.59f,.28f),Point(.42f,.45f),Point(-.14f,-.13f),false);
            }
            finally { GL.End(); }
        }
    }
}
