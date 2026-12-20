using System;
using System.Reflection;
using System.Reflection.Emit;
using MechanicusVr.Core;
using Xunit;

namespace MechanicusVr.Tests
{
    public class CursorMaterialTests
    {
        static readonly CursorTemplate Template = new CursorTemplate(8, 9, 123);
        static readonly CursorTint Tint = new CursorTint(.1f, .2f, .3f, 1);

        static CursorFrame Sample(int first = 50, int second = 51) => new CursorFrame
        {
            Cursor = 1, Actor = 2, Preview = 3, Instances = 2, Context = "GameContextBattleControlMe", Tint = Tint,
            Slots = {
                new CursorSlot(10, 0, first, 9, 4, 444, 1),
                new CursorSlot(10, 1, second, 9, 4, 445, 1)
            }
        };

        static CursorHistory Native() => new CursorHistory(Template, Sample(30,31), Sample());

        [Theory]
        [InlineData("Off", "Off")]
        [InlineData("Audit", "Audit")]
        [InlineData("reuse", "Reuse")]
        [InlineData("2", "Invalid")]
        [InlineData(null, "Invalid")]
        public void ExplicitModesOnly(string text, string expected)
        {
            var mode = CursorHistory.Parse(text);
            Assert.Equal(expected, mode.ToString());
            if (mode != CursorMode.Reuse)
                Assert.False(Native().CanReuse(mode, CursorDecision.Repeat, Template, 0, 0, 50));
        }

        [Fact]
        public void OnlyReuseAfterMatchingColorAndFadeAndAtTheVerifiedNativeSlot()
        {
            var history = Native();
            var repeat = history.Compare(Sample());
            Assert.Equal(CursorDecision.Repeat, repeat);
            Assert.True(history.CanReuse(CursorMode.Reuse, repeat, Template, 0, 0, 50));
            Assert.True(history.CanReuse(CursorMode.Reuse, repeat, Template, 1, 1, 51));
            Assert.False(history.CanReuse(CursorMode.Reuse, repeat, Template, 1, 0, 51));
            Assert.False(history.CanReuse(CursorMode.Reuse, repeat, Template, 0, 0, 90));
            Assert.False(history.CanReuse(CursorMode.Reuse, repeat, Template, 2, 0, 50));
            Assert.False(history.CanReuse(CursorMode.Reuse, repeat, new CursorTemplate(8,9,124), 0,0,50));
            Assert.False(history.CanReuse(CursorMode.Reuse, repeat, new CursorTemplate(7,9,123), 0,0,50));
            foreach (var reason in Enum.GetValues<CursorDecision>())
                if (reason != CursorDecision.Repeat)
                    Assert.False(history.CanReuse(CursorMode.Reuse,reason,Template,0,0,50));
        }

        [Fact]
        public void AChangedFadeEvenOnOneSlotRequiresANewNativeTransition()
        {
            var beforeFade = Sample(30,31);
            beforeFade.Slots[1] = new CursorSlot(10,1,31,9,4,445,0);
            var history = new CursorHistory(Template,beforeFade,Sample());
            Assert.Equal(CursorDecision.Transition, history.Compare(Sample()));
            beforeFade.Slots[1] = new CursorSlot(10,1,31,9,4,1234,1);
            Assert.Equal(CursorDecision.Transition, history.Compare(Sample()));
        }

        [Fact]
        public void RejectChangedCursorActorPreviewContextExactColorOrSlots()
        {
            void Reject(Action<CursorFrame> change)
            {
                var now = Sample();
                change(now);
                Assert.NotEqual(CursorDecision.Repeat, Native().Compare(now));
            }
            Reject(f => f.Cursor++);
            Reject(f => f.Actor++);
            Reject(f => f.Instances--);
            Reject(f => f.Preview++);
            Reject(f => f.Context += " GameContextBattleConfirmMove");
            Reject(f => f.Tint = new CursorTint(.1000001f,.2f,.3f,1));
            Reject(f => f.Slots.Reverse());
            Reject(f => f.Slots.RemoveAt(1));
            Reject(f => f.Slots[0] = new CursorSlot(11,0,50,9,4,444,1));
            Reject(f => f.Slots[0] = new CursorSlot(10,0,150,9,4,444,1));
            Reject(f => f.Slots[0] = new CursorSlot(10,0,50,8,4,444,1));
            Reject(f => f.Slots[0] = new CursorSlot(10,0,50,9,5,444,1));
            Reject(f => f.Slots[0] = new CursorSlot(10,0,50,9,4,555,1));
            Reject(f => f.Slots[0] = new CursorSlot(10,0,50,9,4,444,.9f));
        }

        [Fact]
        public void AmbiguityCannotSeedARepeat()
        {
            void Reject(CursorTemplate source, CursorFrame painted, CursorFrame faded)
            {
                Assert.NotEqual(CursorDecision.Repeat,new CursorHistory(source,painted,faded).Compare(faded));
            }
            Reject(default,Sample(30,31),Sample());
            Reject(Template,Sample(30,31),Sample(50,50));
            Reject(Template,Sample(30,30),Sample());
            Reject(Template,Sample(30,31),Sample(8,51));
            Reject(Template,Sample(30,31),Sample(0,51));
            Reject(Template,Sample(30,31),Sample(31,30));
            Reject(Template,Sample(30,31),null);
            Reject(Template,null,Sample());
            var missing = Sample();
            missing.Slots[0] = new CursorSlot(10,0,50,9,4,0,1);
            Reject(Template,missing,missing);
            var empty = Sample();
            empty.Slots.Clear();
            Reject(Template,empty,empty);
        }

        [Fact]
        public void UnknownBuildAndWrongMethodBodiesFailClosed()
        {
            Assert.False(CursorMethodPin.Allowed(GameBuild.Unknown,GameBuild.AssemblyCSharp14431362));
            Assert.False(CursorMethodPin.Allowed(GameBuild.Steam14431362,"wrong"));
            Assert.True(CursorMethodPin.Allowed(GameBuild.Steam14431362,GameBuild.AssemblyCSharp14431362));
            Assert.False(CursorMethodPin.SameBody(null,0,new byte[3]));
            Assert.False(CursorMethodPin.SameBody(new byte[5],-1,new byte[3]));
            Assert.False(CursorMethodPin.SameBody(new byte[5],int.MaxValue,new byte[3]));
            Assert.False(CursorMethodPin.SameBody(new byte[5],1,null));
        }

        [Fact]
        public void SceneFocusAndModalBoundaries()
        {
            const string play = "GameContextBattleControlMe";
            const string bridge = "Ekropis_B_01";
            Assert.True(CursorHistory.InScope(true,bridge,play));
            Assert.True(CursorHistory.InScope(true,bridge,play+" GameContextBattleConfirmMove"));
            Assert.False(CursorHistory.InScope(false,bridge,play));
            Assert.False(CursorHistory.InScope(true,"Ekropis_B_10",play));
            Assert.False(CursorHistory.InScope(true,bridge,play+" GameContextDungeonPauseMenu"));
            Assert.False(CursorHistory.InScope(true,bridge,"GameContextBattleDeploy"));
            Assert.False(CursorHistory.InScope(true,bridge,null));
        }

        [Fact]
        public void NoFingerprintMeansAuditEvenOnExplicitOptIn()
        {
            Assert.Equal(CursorMode.Audit,CursorHistory.Effective(CursorMode.Reuse,false));
            Assert.Equal(CursorMode.Reuse,CursorHistory.Effective(CursorMode.Reuse,true));
            Assert.Equal(CursorMode.Audit,CursorHistory.Effective(CursorMode.Audit,true));
            Assert.Equal(CursorMode.Off,CursorHistory.Effective(CursorMode.Off,false));
        }

        [Fact]
        public void OnlyFreshNativeOrFullyStableReplaysMayCarryEvidence()
        {
            var old = Native();
            var clones = Sample(30,31);
            clones.Clones = 2;
            clones.Instances = 0;
            var stock = new CursorReadback(Sample(10,11),clones,Sample(),2,0,false,1,null);
            Assert.True(stock.Fresh);
            Assert.False(stock.Stable);
            Assert.Equal(2,stock.Painted);
            Assert.Equal(2,stock.Instanced);
            Assert.Equal(0,stock.FadeChanges);
            var reuse = new CursorReadback(Sample(),Sample(),Sample(),2,2,false,1,old);
            Assert.True(reuse.Stable);
            Assert.False(reuse.Fresh);
            Assert.Equal(0,reuse.Painted);
            Assert.Equal(0,reuse.Instanced);
            foreach (var invalid in new[] {
                new CursorReadback(Sample(),Sample(51,50),Sample(60,61),2,0,false,1,old),
                new CursorReadback(Sample(),clones,Sample(51,50),2,0,false,1,old),
                new CursorReadback(Sample(),clones,Sample(30,31),2,0,false,1,old),
                new CursorReadback(Sample(),Sample(30,31),Sample(52,53),2,0,false,1,old),
                new CursorReadback(Sample(),Sample(),Sample(),2,1,false,1,old),
                new CursorReadback(Sample(),Sample(),Sample(),2,2,true,1,old),
                new CursorReadback(Sample(),Sample(),Sample(),1,2,false,1,old),
                new CursorReadback(Sample(),Sample(),Sample(),2,2,false,0,old),
                new CursorReadback(Sample(),Sample(),Sample(80,81),2,2,false,1,old),
                new CursorReadback(Sample(),null,Sample(),2,2,false,1,old) })
                Assert.False(invalid.Fresh || invalid.Stable);
        }

        [Fact]
        public void TwoIndependentCursorRefreshesOfFortyOneSlots()
        {
            CursorFrame Make(int cursor,int start)
            {
                var frame = Sample();
                frame.Cursor = cursor;
                frame.Instances = 41;
                frame.Slots.Clear();
                for (int i=0;i<41;i++) frame.Slots.Add(new CursorSlot(20+i,0,start+i,9,4,800+i,1));
                return frame;
            }
            int eligible = 0;
            for (int cursor=1; cursor<=2; cursor++)
            {
                var history = new CursorHistory(Template,Make(cursor,100),Make(cursor,200));
                var now = Make(cursor,200);
                var decision = history.Compare(now);
                Assert.True(history.SameRequest(now));
                Assert.Equal(CursorDecision.Identity,history.Compare(Make(3-cursor,200)));
                for (int i=0;i<41;i++)
                {
                    if (history.Matches(decision,Template,i,0,200+i)) eligible++;
                    Assert.False(history.CanReuse(CursorMode.Audit,decision,Template,i,0,200+i));
                    Assert.True(history.CanReuse(CursorMode.Reuse,decision,Template,i,0,200+i));
                }
            }
            Assert.Equal(82,eligible);
        }

        static object Candidate(object[] slots, int index, object source) =>
            source == null ? null : slots[index];

        static object NewSlot(object source) => new object();

        [Fact]
        public void BranchPreservesStackAndNativeStoreOnHitAndMiss()
        {
            var method = new DynamicMethod("synthetic",typeof(void),
                new[] { typeof(object[]), typeof(int), typeof(object) },typeof(CursorMaterialTests));
            var il = method.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldarg_2);
            var flags = BindingFlags.Static | BindingFlags.NonPublic;
            var store = CursorBranch.Emit(il,typeof(object),GetType().GetMethod(nameof(Candidate),flags),(op,arg) =>
            {
                if (arg is LocalBuilder local) il.Emit(op,local);
                else if (arg is Label label) il.Emit(op,label);
                else if (arg is MethodInfo call) il.Emit(op,call);
                else il.Emit(op);
            });
            il.Emit(OpCodes.Call,GetType().GetMethod(nameof(NewSlot),flags));
            il.MarkLabel(store);
            il.Emit(OpCodes.Stelem_Ref);
            il.Emit(OpCodes.Ret);
            var assign = (Action<object[],int,object>)method.CreateDelegate(typeof(Action<object[],int,object>));
            var a = new object();
            var b = new object();
            var slots = new[] { a,b };
            assign(slots,1,new object());
            Assert.Same(b,slots[1]);
            assign(slots,1,null);
            Assert.NotSame(b,slots[1]);
            Assert.NotNull(slots[1]);
            Assert.Same(a,slots[0]);
        }

        // Exercise the same metadata reader on this test DLL, never a game DLL.
        [Fact]
        public void TheNamedMethodMustMatchItsOwnTokenAndImage()
        {
            var path = Environment.GetEnvironmentVariable("MECHVR_TEST_CECIL");
            if (string.IsNullOrEmpty(path)) return;
            var reader = Assembly.LoadFrom(path).GetType("Mono.Cecil.ModuleDefinition",true);
            var method = GetType().GetMethod(nameof(TheNamedMethodMustMatchItsOwnTokenAndImage));
            var file = System.IO.File.ReadAllBytes(method.Module.FullyQualifiedName);
            var body = method.GetMethodBody().GetILAsByteArray();
            int offset = CursorMethodPin.BodyOffset(reader,file,method);
            Assert.True(CursorMethodPin.SameBody(file,offset,body));
            body[body.Length/2] ^= 1;
            Assert.False(CursorMethodPin.SameBody(file,offset,body));
        }
    }
}
