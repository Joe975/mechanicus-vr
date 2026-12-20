using System;

namespace MechanicusVr.Core
{
    // Small maths types for the pure stereo logic. Core builds for net35 (the plugin) and net7
    // (the tests) without UnityEngine or System.Numerics, so these mirror Unity's conventions:
    // left-handed, +Y up, +Z forward, Matrix4x4 fields named mRowColumn, column vectors (M * v).
    public struct Vec3
    {
        public float X, Y, Z;
        public Vec3(float x, float y, float z) { X = x; Y = y; Z = z; }

        public static readonly Vec3 Zero = new Vec3(0, 0, 0);
        public static readonly Vec3 Up = new Vec3(0, 1, 0);
        public static readonly Vec3 Forward = new Vec3(0, 0, 1);
        public static readonly Vec3 Right = new Vec3(1, 0, 0);

        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator -(Vec3 a) => new Vec3(-a.X, -a.Y, -a.Z);
        public static Vec3 operator *(Vec3 a, float s) => new Vec3(a.X * s, a.Y * s, a.Z * s);
        public static Vec3 operator /(Vec3 a, float s) => new Vec3(a.X / s, a.Y / s, a.Z / s);

        public static float Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static Vec3 Cross(Vec3 a, Vec3 b) =>
            new Vec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public float Length => (float)Math.Sqrt(Dot(this, this));
        public Vec3 Normalized { get { float l = Length; return l > 1e-12f ? this / l : Zero; } }

        public override string ToString() => "(" + X.ToString("0.###") + ", " + Y.ToString("0.###") + ", " + Z.ToString("0.###") + ")";
    }

    public struct Quat
    {
        public float X, Y, Z, W;
        public Quat(float x, float y, float z, float w) { X = x; Y = y; Z = z; W = w; }

        public static readonly Quat Identity = new Quat(0, 0, 0, 1);

        // Rotation of `radians` about `axis`. In a left-handed frame a positive angle about +Y
        // turns +Z towards +X (Unity's convention), the same formula as Unity's AngleAxis.
        public static Quat AxisAngle(Vec3 axis, float radians)
        {
            var n = axis.Normalized;
            float s = (float)Math.Sin(radians / 2), c = (float)Math.Cos(radians / 2);
            return new Quat(n.X * s, n.Y * s, n.Z * s, c);
        }

        public static Quat operator *(Quat a, Quat b) => new Quat(
            a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
            a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
            a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
            a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);

        public static Vec3 operator *(Quat q, Vec3 v)
        {
            // v + 2w(u x v) + 2u x (u x v)
            var u = new Vec3(q.X, q.Y, q.Z);
            var t = Vec3.Cross(u, v) * 2f;
            return v + t * q.W + Vec3.Cross(u, t);
        }

        public Quat Inverse
        {
            get
            {
                float n = X * X + Y * Y + Z * Z + W * W;
                if (n < 1e-12f) return Identity;
                return new Quat(-X / n, -Y / n, -Z / n, W / n);
            }
        }

        public Quat Normalized
        {
            get
            {
                float n = (float)Math.Sqrt(X * X + Y * Y + Z * Z + W * W);
                return n < 1e-12f ? Identity : new Quat(X / n, Y / n, Z / n, W / n);
            }
        }
    }

    public struct Mat4
    {
        public float m00, m01, m02, m03, m10, m11, m12, m13, m20, m21, m22, m23, m30, m31, m32, m33;

        public static Mat4 Identity => new Mat4 { m00 = 1, m11 = 1, m22 = 1, m33 = 1 };

        public static Mat4 Scale(Vec3 s) => new Mat4 { m00 = s.X, m11 = s.Y, m22 = s.Z, m33 = 1 };

        // Translation * rotation, like Unity's Matrix4x4.TRS with unit scale.
        public static Mat4 Pose(Vec3 position, Quat rotation)
        {
            var q = rotation.Normalized;
            float x = q.X, y = q.Y, z = q.Z, w = q.W;
            return new Mat4
            {
                m00 = 1 - 2 * (y * y + z * z), m01 = 2 * (x * y - z * w), m02 = 2 * (x * z + y * w), m03 = position.X,
                m10 = 2 * (x * y + z * w), m11 = 1 - 2 * (x * x + z * z), m12 = 2 * (y * z - x * w), m13 = position.Y,
                m20 = 2 * (x * z - y * w), m21 = 2 * (y * z + x * w), m22 = 1 - 2 * (x * x + y * y), m23 = position.Z,
                m33 = 1,
            };
        }

        public static Mat4 operator *(Mat4 a, Mat4 b)
        {
            var r = new Mat4();
            r.m00 = a.m00 * b.m00 + a.m01 * b.m10 + a.m02 * b.m20 + a.m03 * b.m30;
            r.m01 = a.m00 * b.m01 + a.m01 * b.m11 + a.m02 * b.m21 + a.m03 * b.m31;
            r.m02 = a.m00 * b.m02 + a.m01 * b.m12 + a.m02 * b.m22 + a.m03 * b.m32;
            r.m03 = a.m00 * b.m03 + a.m01 * b.m13 + a.m02 * b.m23 + a.m03 * b.m33;
            r.m10 = a.m10 * b.m00 + a.m11 * b.m10 + a.m12 * b.m20 + a.m13 * b.m30;
            r.m11 = a.m10 * b.m01 + a.m11 * b.m11 + a.m12 * b.m21 + a.m13 * b.m31;
            r.m12 = a.m10 * b.m02 + a.m11 * b.m12 + a.m12 * b.m22 + a.m13 * b.m32;
            r.m13 = a.m10 * b.m03 + a.m11 * b.m13 + a.m12 * b.m23 + a.m13 * b.m33;
            r.m20 = a.m20 * b.m00 + a.m21 * b.m10 + a.m22 * b.m20 + a.m23 * b.m30;
            r.m21 = a.m20 * b.m01 + a.m21 * b.m11 + a.m22 * b.m21 + a.m23 * b.m31;
            r.m22 = a.m20 * b.m02 + a.m21 * b.m12 + a.m22 * b.m22 + a.m23 * b.m32;
            r.m23 = a.m20 * b.m03 + a.m21 * b.m13 + a.m22 * b.m23 + a.m23 * b.m33;
            r.m30 = a.m30 * b.m00 + a.m31 * b.m10 + a.m32 * b.m20 + a.m33 * b.m30;
            r.m31 = a.m30 * b.m01 + a.m31 * b.m11 + a.m32 * b.m21 + a.m33 * b.m31;
            r.m32 = a.m30 * b.m02 + a.m31 * b.m12 + a.m32 * b.m22 + a.m33 * b.m32;
            r.m33 = a.m30 * b.m03 + a.m31 * b.m13 + a.m32 * b.m23 + a.m33 * b.m33;
            return r;
        }

        // Homogeneous transform with the perspective divide (Unity's MultiplyPoint).
        public Vec3 MultiplyPoint(Vec3 p)
        {
            float x = m00 * p.X + m01 * p.Y + m02 * p.Z + m03;
            float y = m10 * p.X + m11 * p.Y + m12 * p.Z + m13;
            float z = m20 * p.X + m21 * p.Y + m22 * p.Z + m23;
            float w = m30 * p.X + m31 * p.Y + m32 * p.Z + m33;
            return new Vec3(x / w, y / w, z / w);
        }

        // The w the projection gives a point: positive means in front of the camera.
        public float W(Vec3 p) => m30 * p.X + m31 * p.Y + m32 * p.Z + m33;
    }

    // OpenXR is right-handed (+Y up, -Z forward); Unity is left-handed (+Y up, +Z forward).
    // Flipping Z maps one to the other: positions negate z, rotations negate x and y.
    public static class XrSpace
    {
        public static Vec3 ToUnity(float x, float y, float z) => new Vec3(x, y, -z);
        public static Quat ToUnity(float qx, float qy, float qz, float qw) => new Quat(-qx, -qy, qz, qw);
        public static Vec3 ToXr(Vec3 unity) => new Vec3(unity.X, unity.Y, -unity.Z);
        public static Quat ToXr(Quat unity) => new Quat(-unity.X, -unity.Y, unity.Z, unity.W);
    }

    // An OpenXR XrFovf as tangents: left and down are normally negative.
    public struct EyeFov
    {
        public float AngleLeft, AngleRight, AngleUp, AngleDown;
        public EyeFov(float left, float right, float up, float down)
        { AngleLeft = left; AngleRight = right; AngleUp = up; AngleDown = down; }

        public bool Valid =>
            AngleRight > AngleLeft && AngleUp > AngleDown &&
            AngleLeft > -Math.PI / 2 && AngleRight < Math.PI / 2 &&
            AngleDown > -Math.PI / 2 && AngleUp < Math.PI / 2;

        // Unity renders D3D11 RenderTextures bottom-up; a swap of up and down draws the image
        // upside down so a row copy can flip it back (DoW4 lesson).
        public EyeFov UpsideDown => new EyeFov(AngleLeft, AngleRight, AngleDown, AngleUp);
    }

    public static class StereoMath
    {
        // Camera.projectionMatrix for an OpenXR view (OpenGL convention, which Unity converts per
        // graphics API itself): an off-axis frustum from the four half-angles.
        public static Mat4 Projection(EyeFov fov, float near, float far)
        {
            if (!fov.Valid) throw new ArgumentException("invalid field of view");
            if (!(near > 0) || !(far > near)) throw new ArgumentException("need 0 < near < far");
            float l = (float)Math.Tan(fov.AngleLeft), r = (float)Math.Tan(fov.AngleRight);
            float t = (float)Math.Tan(fov.AngleUp), b = (float)Math.Tan(fov.AngleDown);
            return new Mat4
            {
                m00 = 2f / (r - l), m02 = (r + l) / (r - l),
                m11 = 2f / (t - b), m12 = (t + b) / (t - b),
                m22 = -(far + near) / (far - near), m23 = -2f * far * near / (far - near),
                m32 = -1f,
            };
        }

        // Camera.worldToCameraMatrix for an eye at a Unity pose. Unity's camera space follows
        // OpenGL (the camera looks down -Z), hence the Z flip after the inverse pose.
        public static Mat4 WorldToCamera(Vec3 position, Quat rotation)
        {
            var inv = rotation.Normalized.Inverse;
            var t = inv * -position;
            return Mat4.Scale(new Vec3(1, 1, -1)) * Mat4.Pose(t, inv);
        }

        // The union of two eye frusta (for a culling camera that sees what either eye sees).
        public static EyeFov Union(EyeFov a, EyeFov b) => new EyeFov(
            Math.Min(a.AngleLeft, b.AngleLeft), Math.Max(a.AngleRight, b.AngleRight),
            Math.Max(a.AngleUp, b.AngleUp), Math.Min(a.AngleDown, b.AngleDown));
    }
}
