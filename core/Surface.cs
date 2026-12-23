namespace MechanicusVr.Core
{
    // Tracking-space screen. Pixel coordinates are client coordinates (top-left origin).
    public struct Surface
    {
        public const string Battle = "Dungeon/Engine3D/CameraContainer/Pivot/Shake/Main Camera";
        public static bool CenterSeat(bool placed, bool manual, bool battle, float distance, float rescue) =>
            !placed || manual || (!battle && distance > rescue);

        public static bool Table(string context, string camera, bool alreadyTable = false)
        {
            if (alreadyTable && camera == Battle && (context == "" || context == "GameContextDungeonTutorial"))
                return true;
            return camera == Battle && !string.IsNullOrEmpty(context) && context.Contains("GameContextBattle")
                && !context.Contains("Dialog") && !context.Contains("Pause") && !context.Contains("Menu")
                && !context.Contains("Cinematic") && !context.Contains("Cutscene")
                && !context.Contains("Settings") && !context.Contains("LoadGame") && !context.Contains("SaveGame");
        }

        public Vec3 Center;
        public Quat Rotation;
        public float Width;
        public int W,H;
        public float Height => Width * H / W;
        public Surface(Vec3 center, Quat rotation, float width, int w, int h)
        {
            Center = center;
            Rotation = rotation;
            Width = width;
            W = w;
            H = h;
        }

        public Vec3 At(float u, float v) =>
            Center + Rotation * new Vec3((u-.5f)*Width, (v-.5f)*Height, 0);
        public Vec3 Pixel(int x,int y) => At((x+.5f)/W, 1f-(y+.5f)/H);

        public bool Hit(Vec3 origin, Vec3 dir, out int x, out int y, out Vec3 end)
        {
            x = y = -1;
            end = origin;
            Vec3 n = Rotation * Vec3.Forward;
            float d = Vec3.Dot(n,dir);
            if (!(d > 0)) return false;
            float t = Vec3.Dot(n,Center-origin)/d;
            if (!(t > 0)) return false;
            end = origin+dir*t;
            Vec3 local = Rotation.Inverse * (end-Center);
            float u = local.X / Width + .5f, v = .5f - local.Y / Height;
            if (!(u >= 0 && u < 1 && v >= 0 && v < 1)) return false;
            x = (int)(u*W);
            y = (int)(v*H);
            return true;
        }
    }
}
