using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using ClassicUO.UnitTests.Assets;
using ClassicUO.UnitTests.Ecs;
using ClassicUO.UnitTests.Network.Packets;
using ClassicUO.UnitTests.TestSupport;
using Uo.Pack;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection("SpanBuffersCollection")]
public sealed class RenderAnimationPhaseLiveTests
{
    [Fact]
    public void ResidentStaticAndItemFramesReachBothBackendsAndGeometryWithoutWorldMutation()
    {
        using var seam = new GameSeam();
        using var fixture = new RenderMountMetadataTests.PackFixture(RenderMetadata.Empty);
        var table = RenderStaticFile.Table(new RenderStaticTable([
            new(42, RenderContext.World, new() { Fields = StaticVisualFields.PhaseEligible, PhaseEligible = true })
        ]), new string('a', 64));
        byte[] bytes = RenderMetadataFile.Encode(table);
        File.WriteAllBytes(Path.Combine(fixture.Root, RenderStaticFile.FileName), bytes);
        string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        fixture.Manifest.Files.Add(new() { Path = RenderStaticFile.FileName, Sha256 = hash, Size = bytes.Length });
        fixture.Manifest.RenderMetadata.Add(new() { Path = RenderStaticFile.FileName, Sha256 = hash,
            Schema = 2, Policy = 1, SourceSetSha256 = table.SourceSetSha256, Dependencies = [] });
        fixture.SaveManifest();
        var animation = new AnimDataEntry { Graphic = 42, FrameCount = 8, FrameInterval = 3 };
        for (int i = 0; i < 8; i++) animation.Frames[i] = (sbyte)i;
        AnimDataFile.Write(Path.Combine(fixture.Root, "anim/animdata.bin"), [animation]);
        using var pack = PackAssets.OpenForTests(fixture.Root);
        var fm = seam.Game.UO.FileManager;
        typeof(UOFileManager).GetField("<Pack>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(fm, pack);
        fm.AnimData.Load();
        var sprites = new SpriteEntry[0x4000 + 50];
        var texture = GameSeam.TextureWithoutDevice();
        for (uint i = 0; i < 8; i++)
        {
            sprites[0x4000 + 42 + i] = new SpriteEntry { Page = 1, OrigW = (ushort)(44 + i * 2), OrigH = (ushort)(60 + i),
                W = (ushort)(44 + i * 2), H = (ushort)(60 + i) };
            seam.Game.UO.Arts.SetResidentForTests(42 + i, texture, 44 + (int)i * 2, 60 + (int)i);
        }
        fm.Arts.SetTablesForTests(sprites);
        fm.AnimData.TryGetAnimData(42, out var info);
        AnimatedStaticsManager.PublishFrame(ref fm.Arts.GetEntry(42 + 0x4000), info, 0);
        var world = new World();
        var st = Static.Create(world, 42, 0, 0, false);
        var saved = Settings.GlobalSettings;
        Settings.GlobalSettings = new Settings { RenderMetadata = true };
        GraphicsTiers.Apply(Settings.GlobalSettings, QualityTier.High);
        var input = new ItemSpriteInput { Serial = 124, Graphic = 42, OnGround = true, AllowedToDraw = true,
            AlphaHue = 255, Amount = 1, Movable = true };
        var extract = new ItemSpriteExtract(fm.Arts, null);
        var atlas = new DynamicSpriteTests.FakeAtlas(null, sprites);
        var tables = new GpuSpriteTables(sprites, [], null, 100, 2, false);
        var instances = new SpriteInstance[8];
        try
        {
            foreach (bool enabled in new[] { false, true, false })
            {
                Settings.GlobalSettings.RenderAnimationPhase = enabled;
                Assert.Equal(enabled ? 48 : 42, StaticRenderFacts.DrawnFrame(st));
                Assert.Equal(enabled ? 48 : 42, GameObject.StaticArt(st, 42, 100, 200, out var art, out int left, out int top));
                Assert.Equal(enabled ? 56 : 44, art.UV.Width);
                Assert.Equal(enabled ? 94 : 100, left);
                Assert.Equal(enabled ? 178 : 184, top);
                Assert.True(extract.Select(input, false, 100, 200, 500));
                Assert.Equal(enabled ? 49 : 42, extract.ArtPickGraphic);
                Assert.Equal(enabled ? 49u : 42u, Assert.Single(extract.Selected.ToArray()).Id);
                int count = 0;
                var selected = extract.Selected[0];
                Assert.True(LegacySpriteResolve.Resolve(atlas, selected, out var legacy));
                GpuSpriteResolve.Resolve(tables, selected, 0, 0, ref instances, ref count);
                Assert.Equal(1, count);
                Assert.Equal(legacy.Position.X, instances[0].X);
                Assert.Equal(legacy.Position.Y, instances[0].Y);
                Assert.Equal(42, st.Graphic);
                Assert.Equal(42, input.Graphic);
            }
            Settings.GlobalSettings.RenderAnimationPhase = true;
            AllocationAssert.Zero(() =>
            {
                StaticRenderFacts.DrawnFrame(st);
                extract.Select(input, false, 100, 200, 500);
            }, operationsPerBatch: 1024);
            input.Multi = true;
            Assert.Equal(0, RenderAnimationPhase.ItemOffset(input, 42, fm.Arts));
            Assert.Equal(12, System.Runtime.InteropServices.Marshal.SizeOf<ArtEntry>());
        }
        finally { Settings.GlobalSettings = saved; }
    }
}
