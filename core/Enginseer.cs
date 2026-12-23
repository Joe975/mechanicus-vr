using System;
using System.IO;

namespace MechanicusVr.Core
{
    // Slot 0 is the rigid assembly. Then three links per finger from index
    // to little finger, followed by the thumb's two links.
    internal sealed class Enginseer
    {
        public const int Parts = 15;
        public const int IndexTip = 3;
        public readonly Vec3[] Pivot = new Vec3[Parts];
        // End of the index finger, in its last link.
        public Vec3 Fingertip { get; private set; }

        public delegate void MeshReader(int slot, float[] xyzuv, int[] triangles);

        public void Load(Action<byte[]> texture, MeshReader mesh)
        {
            using (var reader = new BinaryReader(typeof(Enginseer).Assembly.GetManifestResourceStream("Enginseer.hand")))
            {
                if (new string(reader.ReadChars(4)) != "EG01") throw new InvalidDataException("Unknown glove format");
                texture(reader.ReadBytes(reader.ReadInt32()));
                for (int i=0; i<Parts; i++)
                {
                    Pivot[i] = new Vec3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                    var vertices = new float[5*reader.ReadInt32()];
                    var indices = new int[reader.ReadInt32()];
                    for (int j=0; j<vertices.Length; j++) vertices[j]=reader.ReadSingle();
                    for (int j=0; j<indices.Length; j++) indices[j]=reader.ReadUInt16();
                    if (i == IndexTip) Fingertip = End(vertices);
                    mesh(i,vertices,indices);
                }
            }
        }

        static Vec3 End(float[] data)
        {
            float far = float.MinValue;
            for (int i=2; i<data.Length; i+=5) far = Math.Max(far,data[i]);
            var sum = Vec3.Zero;
            int count = 0;
            for (int i=0; i<data.Length; i+=5)
                if (data[i+2] > far-.003f) { sum += new Vec3(data[i],data[i+1],data[i+2]); count++; }
            return count > 0 ? sum/count : Vec3.Zero;
        }

        // Where the drawn index finger ends, in tracking metres.
        public Vec3 PointAt(Link[] links, int hand, float scale, Vec3 grip, Quat rotation)
        {
            var p = links[IndexTip].At(Fingertip)*scale;
            return grip + rotation*new Vec3(p.X*GlovePose.Side(hand),p.Y,p.Z);
        }

        // Rigid parts stay in bind space. Move each axle with its parent
        // before applying its own bend. The renderer mirrors the whole chain.
        public struct Link
        {
            public Vec3 Position;
            public Quat Rotation;
            public Vec3 At(Vec3 local) => Position + Rotation*local;
        }

        public struct Bends
        {
            public float Knuckle, Middle, Tip, Thumb, ThumbTip, Opposition;
            public static readonly Bends Full = new Bends {
                Knuckle=66, Middle=80, Tip=51, Thumb=61, ThumbTip=47, Opposition=3
            };
        }

        public void Pose(Link[] links, float trigger, float grip, bool holding, Bends bends)
        {
            links[0] = new Link { Rotation = Quat.Identity };
            for (int f=0; f<5; f++)
            {
                int first = 1+f*3;
                float radians = GlovePose.Curl(f,trigger,grip,holding)*(float)(Math.PI/180);
                bool thumb = f==4;
                // The proximal bones fan out more than the tips. Average
                // the two measured links and one forward terminal link
                // so the ring and middle tips don't cross when closing.
                Vec3 axis = Vec3.Right;
                if (!thumb)
                {
                    Vec3 span = Pivot[first+2]-Pivot[first];
                    axis = Vec3.Cross(Vec3.Up,span + Vec3.Forward*(span.Z/2));
                }
                for (int k=0; k<(thumb ? 2 : 3); k++)
                {
                    int slot = first+k, parent = k==0 ? 0 : slot-1;
                    Quat bend;
                    if (thumb)
                    {
                        bend = k==0
                            ? Quat.AxisAngle(Vec3.Forward,-bends.Opposition*radians)*Quat.AxisAngle(Vec3.Right,bends.Thumb*radians)
                            : Quat.AxisAngle(Vec3.Up,-bends.ThumbTip*radians);
                    }
                    else
                    {
                        float angle = k==0 ? bends.Knuckle : k==1 ? bends.Middle : bends.Tip;
                        bend = Quat.AxisAngle(axis,angle*radians);
                    }
                    links[slot].Position = links[parent].At(Pivot[slot]-Pivot[parent]);
                    links[slot].Rotation = links[parent].Rotation*bend;
                }
            }
        }
    }
}
