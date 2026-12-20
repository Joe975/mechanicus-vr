using System;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using MechanicusVr.Core;
using Xunit;

namespace MechanicusVr.Tests
{
    public class DecalTextureTests
    {
        static DecalDepth Valid() => new DecalDepth
        {
            SingleTarget = true, Owned = true, Present = true, Supported = true,
            ScriptFlag = true, RgFloat = true, DepthBits = 24, Samples = 1, Compatible = true,
            Created = true, Groups = 1, ShaderReplacement = true,
            Width = 1280, CameraWidth = 1280, Height = 720, CameraHeight = 720
        };

        [Fact]
        public void SingleTargetHasNoMaskEvenWhenItsDepthIsReady()
        {
            var d = Valid();
            var w = new DecalTextureWindow();
            for (int i = 0; i < 100; ++i)
            {
                Assert.False(d.OtherBuffers);
                Assert.False(w.RunOriginal(DecalTextureMode.Reuse, d.Inspect()));
            }
            Assert.Equal(100, w.Count(DepthDecision.KeepCreated));
            Assert.Equal(100, w.Skipped);
        }

        [Fact]
        public void KeepAnIdleLazyTempButNeverSuppressFirstAllocationOrWakeup()
        {
            var d = Valid();
            d.Groups = 0;
            d.Created = d.Present = false;
            var w = new DecalTextureWindow();
            bool Stock() => w.RunOriginal(DecalTextureMode.Reuse, d.Inspect());
            Assert.True(Stock());
            d.Present = true;
            for (int i = 0; i < 10; i++) Assert.False(Stock());
            d.Groups = 1;
            Assert.True(Stock());
            d.Created = true;
            Assert.False(Stock());
            d.Created = false;
            Assert.True(Stock());
            Assert.Equal(10, w.Count(DepthDecision.KeepIdle));
            Assert.Equal(2, w.Count(DepthDecision.LazyDraw));
        }

        [Fact]
        public void UnsafeOrAmbiguousInputsAlwaysRunOriginal()
        {
            void Check(DecalDepth d)
            {
                Assert.True(new DecalTextureWindow().RunOriginal(DecalTextureMode.Reuse, d.Inspect()));
            }
            Check(Valid() with { SingleTarget = false });
            Check(Valid() with { Owned = false });
            Check(Valid() with { OtherBuffers = true });
            Check(Valid() with { Supported = false });
            Check(Valid() with { ScriptFlag = false });
            Check(Valid() with { RgFloat = false });
            Check(Valid() with { DepthBits = 16 });
            Check(Valid() with { Samples = 4 });
            Check(Valid() with { Compatible = false });
            Check(Valid() with { Present = false });
            Check(Valid() with { CameraWidth = 1281 });
            Check(Valid() with { CameraHeight = 719 });
            Check(Valid() with { Width = 0, CameraWidth = 0 });
            Check(Valid() with { Height = -1, CameraHeight = -1 });
            Check(Valid() with { Groups = -1 });
            Check(Valid() with { ShaderReplacement = false });
            Check(Valid() with { Created = false, Groups = 0, OtherBuffers = true });
            Check(Valid() with { Created = false, Groups = 0, Compatible = false });
        }

        [Fact]
        public void AuditSeparatesCamerasAndResetsIdentityHistory()
        {
            var w = new DecalTextureWindow();
            var lazy = Valid() with { Created = false, Groups = 0 };
            w.Observe(1, 100, lazy);
            w.Observe(2, 200, Valid());
            w.Observe(1, 101, lazy);
            w.Observe(2, 200, Valid());
            Assert.Equal(1, w.Changed);
            Assert.Equal(2, w.Observations);
            Assert.Equal(2, w.Idle);
            Assert.Equal(2, w.Uncreated);
            w.Reset();
            w.Observe(1, 102, Valid());
            Assert.Equal(0, w.Changed);
            Assert.Equal(0, w.Observations);
            Assert.Equal(0, w.Idle);
            Assert.Equal(0, w.Uncreated);
        }

        [Theory]
        [InlineData("Stock", "Stock")]
        [InlineData("audit", "Audit")]
        [InlineData("2", "Invalid")]
        [InlineData(null, "Invalid")]
        public void OnlyExplicitReuseMaySkip(string value, string expected)
        {
            var mode = DecalTextureWindow.Parse(value);
            Assert.Equal(expected, mode.ToString());
            var w = new DecalTextureWindow();
            foreach (DepthDecision decision in Enum.GetValues(typeof(DepthDecision)))
                Assert.True(w.RunOriginal(mode, decision));
            Assert.Equal(0, w.Skipped);
            Assert.False(w.RunOriginal(DecalTextureWindow.Parse("Reuse"), Valid().Inspect()));
            w.Reset();
            Assert.Equal(0, w.Calls);
            Assert.Equal(0, w.Skipped);
            Assert.Equal(0, w.Count(DepthDecision.KeepCreated));
        }

        [Fact]
        public void RejectMissingTruncatedAndWrongIL()
        {
            Assert.False(DecalTextureWindow.Verified(GameBuild.Steam14431362, null));
            Assert.False(DecalTextureWindow.Verified(GameBuild.Steam14431362, new byte[133]));
            Assert.False(DecalTextureWindow.Verified(GameBuild.Steam14431362, new byte[134]));
        }

        // Optional static check against the local reference. Never load game code.
        [Fact]
        public void VerifyReferenceBodyAndRejectOneChangedByteWhenAvailable()
        {
            string folder = Environment.GetEnvironmentVariable("MECHVR_PINNED_MANAGED");
            if (string.IsNullOrEmpty(folder)) return;
            using var file = File.OpenRead(Path.Combine(folder, "Assembly-CSharp.dll"));
            using var image = new PEReader(file);
            var metadata = image.GetMetadataReader();
            foreach (var handle in metadata.TypeDefinitions)
            {
                var type = metadata.GetTypeDefinition(handle);
                if (metadata.GetString(type.Namespace) != "LlockhamIndustries.Decals" ||
                    metadata.GetString(type.Name) != "CameraData") continue;
                foreach (var id in type.GetMethods())
                {
                    var method = metadata.GetMethodDefinition(id);
                    if (metadata.GetString(method.Name) != "UpdateRenderTextures") continue;
                    var il = image.GetMethodBody(method.RelativeVirtualAddress).GetILBytes();
                    Assert.True(DecalTextureWindow.Verified(GameBuild.Steam14431362, il));
                    Assert.False(DecalTextureWindow.Verified(GameBuild.Unknown, il));
                    il[il.Length / 2] ^= 1;
                    Assert.False(DecalTextureWindow.Verified(GameBuild.Steam14431362, il));
                    return;
                }
            }
            Assert.Fail("Pinned method not found");
        }
    }
}
