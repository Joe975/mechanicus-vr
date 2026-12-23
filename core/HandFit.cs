using System;

namespace MechanicusVr.Core
{
    // Where the glove sits on a real controller, measured from the laser pose.
    // OpenXR's grip pose runs along the handle, about 55-60 degrees away from
    // the way the fingers point, so a glove drawn straight in it lies along the
    // controller. These fits put the glove's knuckles, wrist and fingertips on
    // SteamVR's own hand skeleton for each controller (right hand, Unity axes).
    internal static class HandFit
    {
        public static readonly PanelPose Index = new PanelPose(new Vec3(.0386f,-.0467f,-.0908f),
            new Quat(-.0500f,-.0877f,.7544f,-.6486f).Normalized);
        public static readonly PanelPose Touch = new PanelPose(new Vec3(.0486f,-.0334f,-.1087f),
            new Quat(-.0855f,-.0789f,.7650f,-.6334f).Normalized);
        // The Index grip pose from the laser pose, for scripted hands.
        public static readonly PanelPose IndexGrip = new PanelPose(new Vec3(.0049f,-.0220f,-.0554f),
            Quat.AxisAngle(Vec3.Right,-55.5f*(float)Math.PI/180));

        public static PanelPose Mirror(PanelPose p,int hand) => hand != 0 ? p :
            new PanelPose(new Vec3(-p.Position.X,p.Position.Y,p.Position.Z),
                new Quat(p.Rotation.X,-p.Rotation.Y,-p.Rotation.Z,p.Rotation.W),p.Scale);

        // The player's own correction, in the right glove's axes: out toward the
        // little finger, up through the back of the hand, forward along the fingers.
        public static PanelPose Nudge(float outward,float up,float forward,float pitch,float yaw,float roll)
        {
            const float rad = (float)Math.PI/180;
            return new PanelPose(new Vec3(outward,up,forward),(Quat.AxisAngle(Vec3.Up,yaw*rad)*
                Quat.AxisAngle(Vec3.Right,pitch*rad)*Quat.AxisAngle(Vec3.Forward,roll*rad)).Normalized);
        }

        public static PanelPose Place(int hand,bool touch,Vec3 aim,Quat rotation,PanelPose nudge) =>
            Mirror(nudge.Into(touch ? Touch : Index),hand).Into(new PanelPose(aim,rotation.Normalized));

        // The laser pose that puts the Index glove at this place.
        public static PanelPose Aim(int hand,PanelPose glove) =>
            new PanelPose(Vec3.Zero,Quat.Identity).RelativeTo(Mirror(Index,hand)).Into(glove);
    }
}
