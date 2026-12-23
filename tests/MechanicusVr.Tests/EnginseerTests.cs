using System;
using System.Linq;
using MechanicusVr.Core;
using Xunit;

public class EnginseerTests
{
    readonly Enginseer rig = new Enginseer();
    readonly Vec3[][] mesh = new Vec3[Enginseer.Parts][];
    readonly Vec3[] tips = new Vec3[5];
    int triangles;

    public EnginseerTests()
    {
        rig.Load(png => Assert.Equal(new byte[]{137,80,78,71},png.Take(4)), (slot,v,indices) =>
        {
            triangles += indices.Length/3;
            Assert.InRange(indices.Max(),0,v.Length/5-1);
            mesh[slot] = Enumerable.Range(0,v.Length/5)
                .Select(i => new Vec3(v[i*5],v[i*5+1],v[i*5+2])).ToArray();
        });
        for (int f=0; f<5; f++)
        {
            var part = mesh[End(f)];
            float z = part.Max(p => p.Z);
            var cap = part.Where(p => p.Z>z-.003f).ToArray();
            tips[f] = cap.Aggregate(Vec3.Zero,(a,b)=>a+b)/cap.Length;
        }
    }

    static int End(int f) => Math.Min(3*f+3,14);
    Enginseer.Link[] Pose(float select,float squeeze,bool holding=false)
    {
        var a = new Enginseer.Link[15];
        rig.Pose(a,select,squeeze,holding,Enginseer.Bends.Full);
        return a;
    }

    [Theory]
    [InlineData(0,0f)]
    [InlineData(1,0f)]
    [InlineData(1,.6f)]
    public void FingertipIsTheEndOfTheDrawnIndexFinger(int hand,float trigger)
    {
        var a = Pose(trigger,1);
        var drawn = a[3].At(tips[0])*1.2f;
        var turn = Quat.AxisAngle(new Vec3(.3f,1,.2f),.8f);
        var expected = new Vec3(1,2,3) + turn*new Vec3(drawn.X*GlovePose.Side(hand),drawn.Y,drawn.Z);
        Assert.InRange((rig.PointAt(a,hand,1.2f,new Vec3(1,2,3),turn)-expected).Length,0,1e-5f);
        // Closing the other fingers to point does not move it.
        Assert.InRange((rig.PointAt(Pose(trigger,0),hand,1.2f,new Vec3(1,2,3),turn)-expected).Length,0,1e-5f);
    }

    [Fact]
    public void KeyClickScalesWithoutTouchingItsHeader()
    {
        using var stream = typeof(EnginseerTests).Assembly.GetManifestResourceStream("KeyClick.wav");
        var wav = new byte[stream.Length];
        Assert.Equal(wav.Length,stream.Read(wav,0,wav.Length));
        var half = WavGain.Scale(wav,.5f);
        Assert.Equal(wav.Take(44),half.Take(44));
        int Peak(byte[] w) => Enumerable.Range(22,w.Length/2-22).Max(i => Math.Abs((int)BitConverter.ToInt16(w,i*2)));
        Assert.InRange(Peak(half),Peak(wav)/2-1,Peak(wav)/2+1);
        Assert.True(wav.Length < 44+44100*2/10);
    }

    [Fact]
    public void OpenRestoresOriginalAndThumbIsInboardOnEachHand()
    {
        var a=Pose(0,0);
        Assert.Equal(19964,triangles);
        for (int i=0; i<a.Length; i++)
        {
            Assert.InRange((rig.Pivot[i]-a[i].Position).Length,0,.000001f);
            Assert.Equal(Quat.Identity,a[i].Rotation);
        }
        var thumb=a[14].At(tips[4]);
        Assert.True(thumb.X*GlovePose.Side(0)>.06f);
        Assert.True(thumb.X*GlovePose.Side(1)<-.06f);
        Assert.InRange(a[6].At(tips[1]).Z,.117f,.121f);
    }

    [Fact]
    public void TriggerAndGripAnimateOnlyTheirOwnChainsAndPickupHoldsIndex()
    {
        var open=Pose(0,0);
        var trigger=Pose(1,0);
        var grip=Pose(0,1);
        var hold=Pose(1,1,true);
        for (int i=1; i<15; i++)
        {
            Assert.Equal(open[i],i<=3?grip[i]:trigger[i]);
            Assert.NotEqual(open[i].Rotation,i<=3?trigger[i].Rotation:grip[i].Rotation);
            Assert.Equal(i<=3?Pose(.48f,0)[i]:grip[i],hold[i]);
        }
        Assert.Equal(hold,Pose(0,1,true));
        Assert.Equal(open,Pose(float.NaN,-1));
    }

    [Fact]
    public void HeldPieceSitsInsideTheClosedFist()
    {
        var a=Pose(0,1,true);
        var fingers=Enumerable.Range(4,9).SelectMany(i => mesh[i].Select(a[i].At)).ToArray();
        bool Inside(Vec3 p) => fingers.Any(q => q.Y<p.Y && Math.Abs(q.X-p.X)<.01f && Math.Abs(q.Z-p.Z)<.01f)
            && fingers.Any(q => q.Z>p.Z && Math.Abs(q.X-p.X)<.01f && Math.Abs(q.Y-p.Y)<.01f);
        Assert.True(Inside(MiniatureBody.Palm(Vec3.Zero,Quat.Identity,MiniatureBody.PalmForward,MiniatureBody.PalmDown)));
        // The earlier point, 5.5 cm along the grip, was past the knuckles.
        Assert.False(Inside(Vec3.Forward*.055f));
    }

    [Fact]
    public void SweepKeepsAxlesAttachedAndFingertipsApart()
    {
        for (int s=0; s<=20; s++)
        for (int t=0; t<=20; t++)
        {
            var a=Pose(t/20f,s/20f);
            var ends=new Vec3[5];
            for (int f=0; f<5; f++)
            {
                int first=1+3*f;
                Assert.Equal(rig.Pivot[first],a[first].Position);
                for (int j=first+1; j<=End(f); j++)
                {
                    var joint=a[j-1].At(rig.Pivot[j]-rig.Pivot[j-1]);
                    Assert.InRange((joint-a[j].Position).Length,0,.000001f);
                }
                ends[f]=a[End(f)].At(tips[f]);
                if ((f==0?t:s)==20) Assert.True(ends[f].Y<-.022f);
                for (int other=0; other<f; other++)
                    Assert.InRange((ends[f]-ends[other]).Length,.016f,.2f);
            }
        }
    }
}
