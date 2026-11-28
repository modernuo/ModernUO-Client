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
public sealed class IntegrateT15aPhaseTests
{
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public void ItemPresentationComposesWithPhaseAcrossExtractionPreparationAndLight(int mode)
    {
        using var seam = new GameSeam();
        ushort original = mode == 2 ? (ushort)42 : (ushort)41;
        var facts = mode switch
        {
            0 => new ItemVisualFacts(ItemVisualFields.AmountVariants, 0, 0, 0) { AmountVariants = new([new(2, 42)]) },
            1 => new ItemVisualFacts(ItemVisualFields.FieldReplacement, 0, 0, 0) { FieldReplacement = new(42, 0) },
            _ => new ItemVisualFacts(ItemVisualFields.StackOffset, 0, 0, 0) { StackOffset = new(19, -23) }
        };
        using var fixture = new RenderMountMetadataTests.PackFixture(new RenderMetadata([new(original, facts)]));
        fixture.Manifest.RenderMetadata[0].Schema = 2;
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
        var input = new ItemSpriteInput { Serial = 124, Graphic = original, OnGround = true, AllowedToDraw = true, ReplaceFields = mode == 1, TileStackable = true,
            AlphaHue = 255, Amount = 2, Movable = true };
        var extract = new ItemSpriteExtract(fm.Arts, null);
        fm.TileData.StaticData[original] = new() { Flags = TileFlag.Animation | TileFlag.Generic };
        var item = world.Writer.UpsertWorldItem(124, original, 0, 2, 100, 200, 0, 0, 0, 0, 0, out _, out _);
        int oldFields = ProfileManager.CurrentProfile.FieldsType;
        ProfileManager.CurrentProfile.FieldsType = 2;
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
                Assert.Equal(mode == 0 ? 1 : 2, extract.Selected.Length);
                foreach (var sprite in extract.Selected) Assert.Equal(enabled ? 49u : 42u, sprite.Id);
                if (mode == 2)
                {
                    Assert.Equal(19, extract.Selected[0].X - extract.Selected[1].X);
                    Assert.Equal(-23, extract.Selected[0].Y - extract.Selected[1].Y);
                }
                Assert.Equal(enabled ? 49 : 42, StaticRenderFacts.DrawnFrame(item));
                Assert.Equal(enabled ? 49u : 42u, StaticRenderFacts.SourceFrame(item));
                int count = 0;
                var selected = extract.Selected[0];
                Assert.True(LegacySpriteResolve.Resolve(atlas, selected, out var legacy));
                GpuSpriteResolve.Resolve(tables, selected, 0, 0, ref instances, ref count);
                Assert.Equal(1, count);
                Assert.Equal(legacy.Position.X, instances[0].X);
                Assert.Equal(legacy.Position.Y, instances[0].Y);
                Assert.Equal(42, st.Graphic);
                Assert.Equal(original, input.Graphic);
                Assert.Equal(original, item.Graphic);
                Assert.Equal((ushort)2, item.Amount);
            }
            Settings.GlobalSettings.RenderAnimationPhase = true;
            AllocationAssert.Zero(() =>
            {
                StaticRenderFacts.DrawnFrame(st);
                StaticRenderFacts.DrawnFrame(item);
                StaticRenderFacts.SourceFrame(item);
                extract.Select(input, false, 100, 200, 500);
            }, operationsPerBatch: 1024);
            input.Multi = true;
            Assert.Equal(0, RenderAnimationPhase.ItemOffset(input, 42, fm.Arts));
            Assert.Equal(12, System.Runtime.InteropServices.Marshal.SizeOf<ArtEntry>());
        }
        finally { Settings.GlobalSettings = saved; ProfileManager.CurrentProfile.FieldsType = oldFields; }
    }
}
