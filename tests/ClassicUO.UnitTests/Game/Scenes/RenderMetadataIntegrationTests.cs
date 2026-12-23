using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.Map;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.TestSupport;
using Uo.Pack;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public unsafe class RenderMetadataIntegrationTests
{
    public static IEnumerable<object[]> ShadowMatrix()
    {
        foreach (int switches in Enumerable.Range(0, 16))
        foreach (string caster in new[] { "absent", "silhouette", "never" })
            yield return [switches, caster];
    }

    [Theory]
    [MemberData(nameof(ShadowMatrix))]
    public void Combined_switches_emit_expected_cropped_shadow_sources(int switches, string caster)
    {
        var prior = Settings.GlobalSettings;
        try
        {
            var settings = new Settings();
            GraphicsTiers.Apply(settings, QualityTier.High);
            settings.RenderMetadata = (switches & 1) != 0;
            settings.RenderGroupMetadata = (switches & 2) != 0;
            settings.RenderAnimationPhase = (switches & 4) != 0;
            settings.GpuShadowSourceParity = (switches & 8) != 0;
            Settings.GlobalSettings = settings;
            var metadata = caster == "absent" ? RenderMetadata.Empty : new RenderMetadata([], new RenderPoses([
                new(200, PoseKind.Live, null, null, null, 0, null, new(PoseVisualFields.ShadowCaster, 0)
                { ShadowCaster = caster == "never" ? StaticShadowCaster.Never : StaticShadowCaster.ClassicSilhouette })
            ], RenderProfiles.Empty));
            var bodies = new AnimBodyEntry[201];
            bodies[200] = new() { ActionCount = 1, AliasBody = AnimConst.NoBody, CorpseBody = AnimConst.NoBody };
            var dirs = new AnimDirEntry[8];
            for (int i = 0; i < dirs.Length; i++) dirs[i].FrameCount = 1;
            AnimFrameEntry[] frames = [new() { Sprite = new() {
                Page = 1, X = 100, Y = 200, OrigW = 9, OrigH = 11, TrimX = 1, TrimY = 3, W = 7, H = 5 } }];
            var anims = new AnimationsLoader(new UOFileManager(default, Path.GetTempPath(), null));
            anims.SetTablesForTests(bodies, dirs, frames);
            var tables = new GpuSpriteTables([], frames, null, 3000, 10, false);
            var entity = ClassicUO.UnitTests.Ecs.DynamicSpriteTests.MobileCase(new WorldMirror(), "plain");
            ref var state = ref Records.GetCold<AnimationState>(entity);
            state.Body = 200; state.Group = 0; state.Frame = 0; state.Dir = 0;
            state.Flags = AnimStateFlags.Visible | AnimStateFlags.Shadow;
            var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = new(metadata, settings.RenderMetadata) };
            extract.Begin(in tables, 0, 0);
            extract.Select(entity, 600, 400, 812.25f);
            var selected = extract.Selected.ToArray();
            extract.Begin(in tables, 0, 0);
            extract.Emit(entity, 600, 400, 812.25f);
            var shadows = extract.Instances.ToArray().Where(s => s.Mode == HueMode.Shadow).ToArray();
            if (settings.RenderMetadata && caster == "never")
            {
                Assert.Empty(shadows);
                Assert.NotEmpty(extract.Instances.ToArray());
                return;
            }
            var shadow = Assert.Single(shadows);
            var source = Assert.Single(selected.Where(s => (int)s.Hue.Y == ShaderHueTranslator.SHADER_SHADOW));
            Assert.Equal(0, source.SrcY); Assert.Equal(11, source.SrcH);
            bool parity = settings.GpuShadowSourceParity;
            Assert.Equal(source.X + (parity ? 0 : 2), shadow.X);
            Assert.Equal(source.Y + (parity ? 0 : 4), shadow.Y);
            Assert.Equal(parity ? 9 : 7, shadow.Width);
            Assert.Equal(parity ? 11 : 5, shadow.Height);
            Assert.Equal(11U, shadow.PageHue & 0xFFFF);
            Assert.Equal(parity ? 0x5007U : 0U, shadow.PageHue >> 16);
            Assert.Equal(parity ? 1U << 24 : 0U, shadow.Corners);
            Assert.Equal(0x200U | (parity ? 3U << 20 : 0U), shadow.Light);
            Assert.Equal(100U | 200U << 16, shadow.Uv);
        }
        finally { Settings.GlobalSettings = prior; }
    }

    public static IEnumerable<object[]> Matrix()
    {
        foreach (int schema in new[] { 1, 2, 3 })
        foreach (string family in MetadataIntegrationPack.Paths.Keys)
        foreach (string state in new[] { "absent", "malformed", "partial", "admitted" })
        foreach (int switches in Enumerable.Range(0, 16))
            yield return [schema, family, state, switches];
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public void Independent_family_admission_and_combined_switches(int schema, string family, string state, int switches)
    {
        using var fixture = new MetadataIntegrationPack(schema);
        fixture.SetState(family, state);
        using var pack = PackAssets.OpenForTests(fixture.Root);
        var prior = Settings.GlobalSettings;
        try
        {
            var settings = new Settings();
            GraphicsTiers.Apply(settings, QualityTier.High);
            settings.RenderMetadata = (switches & 1) != 0;
            settings.RenderGroupMetadata = (switches & 2) != 0;
            settings.RenderAnimationPhase = (switches & 4) != 0;
            settings.GpuShadowSourceParity = (switches & 8) != 0;
            Settings.GlobalSettings = settings;
            var resolver = RenderFactResolver.FromPack(pack, settings.RenderMetadata);
            bool Available(string name) => family != name || state == "admitted";
            bool active = settings.RenderMetadata;
            Assert.Equal(active && Available("items") ? (ushort)201 : (ushort)42, resolver.MountBody(42, 0));
            Assert.Equal(active && Available("statics") ? StaticFacing.X : StaticFacing.None,
                resolver.ResolveStatic(42, 43, default).Facts.Facing);
            Assert.Equal(active && Available("statics") ? StaticFacing.Y : StaticFacing.None,
                resolver.ResolveEffect(42, 43).Facts.Facing);
            var pose = resolver.ResolvePose(new(200, 0, 0, PoseKind.Live, 0)).Facts;
            bool hasPose = active && Available("poses") && Available("profiles");
            Assert.Equal(hasPose ? new RenderPoint(2, 3) : default, pose.Ground);
            Assert.Equal(hasPose ? 2U : 0U, pose.SliceProfile);
            Assert.Equal(Available("seasons") ? (ushort)43 : (ushort)0,
                pack.RenderMetadata.ResolveSeason(GraphicKind.Static, 42, 3).Replacement);
            Assert.Equal(active && Available("clips") && Available("profiles") ? 1U : 0U,
                active ? pack.RenderMetadata.ResolveClip(42, 43).Profile : 0U);
            Assert.Equal(Available("statics"), pack.RenderStaticsPresent);
            Assert.Equal(Available("seasons"), pack.RenderSeasonsPresent);
            var animation = new AnimDataFrame { FrameCount = 8, FrameInterval = 3 };
            for (int i = 0; i < 8; i++) animation.FrameData[i] = (sbyte)(i * 2 - 7);
            var phaseSource = AnimationPhaseSource.Static(0, 100, 200, -5, 42);
            bool phased = active && settings.RenderAnimationPhase && schema >= 2 && Available("statics");
            int ordinal = (3 + (int)(phaseSource.Seed % 8)) % 8;
            Assert.Equal(phased ? ordinal * 2 - 7 : 29,
                RenderAnimationPhase.SelectOffset(resolver, settings, 42, 43, default, phaseSource, animation, 3, 29));

            var (groups, patches) = fixture.Indices(pack.RenderMetadata, settings);
            var sourceObject = new object();
            groups.LoadBlock(fixture.Key.Block, fixture.BlockHash);
            groups.BindSourceObject(sourceObject, fixture.Key.Block, 0);
            bool member = RenderGroupFactResolver.TryResolve(groups, sourceObject, out var binding);
            Assert.Equal(active && settings.RenderGroupMetadata && Available("groups") && Available("placements"), member);
            if (member) { Assert.Equal(7U, binding.Template); Assert.Equal(4U, binding.Facts.Socket); }
            var withPatches = new RenderFactResolver(patches.Metadata, active);
            Assert.Equal(active && Available("placement-patches") ? (ushort)9 : (ushort)0,
                withPatches.ResolveStatic(42, 43, fixture.Key).Facts.LightShape);

            // The unrelated key has literal pre-metadata answers, even with other families admitted.
            Assert.Equal((ushort)99, resolver.MountBody(99, 0));
            Assert.Equal(default, resolver.ResolvePose(new(199, 0, 0, PoseKind.Live, 0)).Facts);
            Assert.Equal(default, resolver.ResolveStatic(99, 99, default).Facts);
            Assert.Equal(default, pack.RenderMetadata.ResolveClip(99, 99));
            Assert.Equal(default, pack.RenderMetadata.ResolveSeason(GraphicKind.Static, 99, 3));
        }
        finally { Settings.GlobalSettings = prior; }
    }

    [Fact]
    public void Unbound_item_geometry_matches_frozen_extraction_across_every_family_and_switch_combination()
    {
        using var session = new RenderStaticIntegrationTests.Session(false);
        var (arts, tables) = ClassicUO.UnitTests.Ecs.DynamicSpriteTests.ArtFixture();
        var frozen = new ClassicUO.Game.FrozenItemSpriteExtract(arts, null);
        var current = new ClassicUO.Game.ItemSpriteExtract(arts, null);
        foreach (string family in MetadataIntegrationPack.Paths.Keys)
        foreach (string state in new[] { "absent", "malformed", "partial", "admitted" })
        {
            using var fixture = new MetadataIntegrationPack(3);
            fixture.SetState(family, state);
            using var pack = PackAssets.OpenForTests(fixture.Root);
            session.Metadata(pack.RenderMetadata);
            foreach (int switches in Enumerable.Range(0, 16))
            {
                var settings = Settings.GlobalSettings;
                GraphicsTiers.Apply(settings, QualityTier.High);
                settings.RenderMetadata = (switches & 1) != 0;
                settings.RenderGroupMetadata = (switches & 2) != 0;
                settings.RenderAnimationPhase = (switches & 4) != 0;
                settings.GpuShadowSourceParity = (switches & 8) != 0;
                current.PoseResolverForTests = new(pack.RenderMetadata, settings.RenderMetadata);
                foreach (ushort amount in new ushort[] { 0, 1, 2, 5, 6, ushort.MaxValue })
                {
                    var before = new ClassicUO.Game.FrozenItemSpriteInput { Graphic = 0x0E75, Amount = amount,
                        TileStackable = true, AllowedToDraw = true, AlphaHue = 177, OnGround = true };
                    var after = new ClassicUO.Game.ItemSpriteInput { Graphic = 0x0E75, Amount = amount,
                        TileStackable = true, AllowedToDraw = true, AlphaHue = 177, OnGround = true };
                    Assert.Equal(frozen.Select(before, false, 700, 300, 1), current.Select(after, false, 700, 300, 1));
                    Assert.True(MemoryMarshal.AsBytes(frozen.Selected).SequenceEqual(MemoryMarshal.AsBytes(current.Selected)));
                    frozen.Emit(before, tables, 10, 20, 700, 300, 1);
                    current.Emit(after, tables, 10, 20, 700, 300, 1);
                    Assert.True(MemoryMarshal.AsBytes(frozen.Instances).SequenceEqual(MemoryMarshal.AsBytes(current.Instances)));
                    Assert.Equal((frozen.ArtPickW, frozen.ArtPickH, frozen.Light, frozen.LightX, frozen.LightY),
                        (current.ArtPickW, current.ArtPickH, current.Light, current.LightX, current.LightY));
                }
            }
        }
    }

    [Fact]
    public void Every_preset_keeps_metadata_opt_in_and_source_parity_independent()
    {
        foreach (QualityTier tier in Enum.GetValues<QualityTier>())
        {
            var settings = new Settings();
            GraphicsTiers.Apply(settings, tier);
            Assert.False(settings.RenderMetadata);
            Assert.False(settings.RenderGroupMetadata);
            Assert.False(settings.RenderAnimationPhase);
            Assert.False(settings.GpuShadowSourceParity);
            settings.RenderAnimationPhase = true;
            GraphicsTiers.Apply(settings, tier);
            Assert.False(settings.RenderAnimationPhase);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Immutable_owner_and_shared_block_revocation_invalidate_only_affected_facts(bool enabled)
    {
        using var fixture = new MetadataIntegrationPack(3);
        using var pack = PackAssets.OpenForTests(fixture.Root);
        var settings = new Settings { RenderMetadata = enabled, RenderGroupMetadata = enabled };
        var (groups, patches) = fixture.Indices(pack.RenderMetadata, settings);
        var remote = new object();
        groups.LoadBlock(fixture.RemoteKey.Block, fixture.BlockHash);
        groups.BindSourceObject(remote, fixture.RemoteKey.Block, 0);
        var resolver = new RenderFactResolver(patches.Metadata, enabled);
        object identity = resolver.Identity;
        fixture.SetState("items", "malformed");
        Assert.Equal(enabled ? (ushort)201 : (ushort)42, resolver.MountBody(42, 0));
        using var next = PackAssets.OpenForTests(fixture.Root);
        Assert.Equal((ushort)42, RenderFactResolver.FromPack(next, enabled).MountBody(42, 0));
        Assert.NotSame(RenderFactResolver.FromPack(pack, enabled).Identity, RenderFactResolver.FromPack(next, enabled).Identity);
        groups.ReplaceBlock(fixture.Key.Block);
        Assert.Equal(0, resolver.ResolveStatic(42, 43, fixture.Key).Facts.LightShape);
        Assert.Equal(enabled ? 9 : 0, resolver.ResolveStatic(42, 43, fixture.RemoteKey).Facts.LightShape);
        Assert.Same(identity, resolver.Identity);
        Assert.Equal(enabled ? StaticFacing.X : StaticFacing.None, resolver.ResolveStatic(42, 43, fixture.Key).Facts.Facing);
        int sum = 0;
        AllocationAssert.Zero(() =>
        {
            for (int i = 0; i < 1000; i++)
            {
                sum += resolver.MountBody(42, 0);
                sum += resolver.ResolvePose(new(200, 0, 0, PoseKind.Live, 0)).Facts.Ground.X;
                sum += resolver.ResolveStatic(42, 43, fixture.RemoteKey).Facts.LightShape;
                sum += patches.Metadata.ResolveSeason(GraphicKind.Static, 42, 3).Replacement;
                sum += (int)patches.Metadata.ResolveClip(42, 43).Profile;
                sum += pack.RenderMetadata.Poses.Profiles.Find(2).Slices.Length;
                if (groups.TryResolveObject(remote, out var binding)) sum += (int)binding.Facts.Socket;
            }
        }, setup: () => sum = 0);
        Assert.True(sum > 0);
    }

    [Fact]
    public void Changed_source_refuses_dependent_families_without_mutating_an_open_owner()
    {
        using var fixture = new MetadataIntegrationPack(3);
        using var admitted = PackAssets.OpenForTests(fixture.Root);
        uint[] pixels = new uint[256 * 256]; Array.Fill(pixels, 0xFF00FF00);
        AtlasPage.Write(PackConst.PagePath(Path.Combine(fixture.Root, "anim"), 0), 256, 1, PixelFormat.Rgba8,
            MemoryMarshal.AsBytes(pixels.AsSpan()), false);
        using var changed = PackAssets.OpenForTests(fixture.Root);
        Assert.Equal(new RenderPoint(2, 3), admitted.RenderMetadata.ResolvePose(new(200, 0, 0, PoseKind.Live, 0)).Ground);
        Assert.Same(RenderPoses.Empty, changed.RenderMetadata.Poses);
        Assert.Equal((ushort)201, changed.RenderMetadata.ResolveItem(42).Body);
        Assert.Equal(1U, changed.RenderMetadata.ResolveClip(42, 43).Profile);
        fixture.Block.Statics[0].Hue = 7;
        var (groups, patches) = fixture.Indices(changed.RenderMetadata, new Settings { RenderMetadata = true, RenderGroupMetadata = true });
        Assert.False(groups.Admitted);
        Assert.False(patches.Admitted);
        Assert.Equal(0, patches.Metadata.ResolveStatic(42, 43, fixture.Key).LightShape);
        Assert.Equal(StaticFacing.X, patches.Metadata.ResolveStatic(42, 43, fixture.Key).Facing);
    }
}

internal sealed class MetadataIntegrationPack : IDisposable
{
    internal static readonly Dictionary<string, string> Paths = new()
    {
        ["items"] = RenderMetadataFile.ItemsFileName, ["poses"] = RenderPoseFile.PosesPath,
        ["profiles"] = RenderPoseFile.ProfilesPath, ["statics"] = RenderStaticFile.FileName,
        ["seasons"] = RenderSeasonFile.FileName, ["groups"] = RenderGroupFile.FileName,
        ["placements"] = RenderPlacementFile.FileName(0), ["placement-patches"] = RenderPlacementPatchFile.FileName(0),
        ["clips"] = RenderClipFile.FileName
    };
    internal string Root { get; } = Path.Combine(Path.GetTempPath(), "cuo-t14-" + Guid.NewGuid().ToString("N"));
    internal Manifest Manifest { get; } = new() { Facets = [new() { Index = 0 }] };
    internal PlacementKey Key = new(0, 1, 2, 0, 42, 0), RemoteKey = new(0, 9, 2, 0, 42, 0);
    internal BlockData Block = new(new LandCell[64], [new StaticCell { X = 1, Y = 2, Graphic = 42 }]);
    internal string BlockHash => RenderPlacementSource.Hash(Block);
    internal Dictionary<string, RenderMetadataTable> Tables { get; } = new();

    internal MetadataIntegrationPack(int schema)
    {
        Directory.CreateDirectory(Path.Combine(Root, "anim"));
        Directory.CreateDirectory(Path.Combine(Root, "render"));
        var bodies = new AnimBodyEntry[201];
        bodies[200] = new() { ActionCount = 1, AliasBody = AnimConst.NoBody, CorpseBody = AnimConst.NoBody };
        var dirs = new AnimDirEntry[8];
        for (int i = 0; i < dirs.Length; i++) dirs[i].FrameCount = 1;
        var frame = new AnimFrameEntry { Sprite = new() { OrigW = 5, OrigH = 4, W = 5, H = 4 } };
        AnimTableFile.Write(Path.Combine(Root, "anim", AnimTableFile.FileName), bodies, dirs, [frame]);
        uint[] pixels = new uint[256 * 256]; Array.Fill(pixels, 0xFFFFFFFF);
        AtlasPage.Write(PackConst.PagePath(Path.Combine(Root, "anim"), 0), 256, 1, PixelFormat.Rgba8,
            MemoryMarshal.AsBytes(pixels.AsSpan()), false);
        var source = PackRenderPoseSource.FromPack(Root, [200]);
        var profiles = new List<RenderProfile>
        {
            new(1, footprint: [new(0, 0), new(256, 0), new(256, 256), new(0, 256)]),
            new(2, [new(0, 0, 5, 4, 7, 0)])
        };
        if (schema >= 2) profiles.Add(new(3, weaponClass: WeaponActionClass.TwoHanded));
        if (schema == 3) profiles.Add(RenderProfile.CreateEnclosure(4, new(8, 1, 2, 3,
            new(0, 0, 256, 256, 0, 20), new(0, 0, 256, 128, 0, 20), new(0, 128, 256, 256, 0, 20))));
        var profileSet = new RenderProfiles(profiles);
        Tables["profiles"] = RenderPoseFile.ProfilesTable(profileSet, new string('a', 64));
        var pose = new PoseVisualFacts(PoseVisualFields.Ground | PoseVisualFields.SliceProfile, 0, Ground: new(2, 3), SliceProfile: 2);
        if (schema >= 2) pose = pose with { Fields = pose.Fields | PoseVisualFields.VisualBodyKind, VisualBodyKind = VisualBodyKind.Human };
        Tables["poses"] = RenderPoseFile.PosesTable(new([new(200, PoseKind.Live, null, null, null, 0, null, pose)], profileSet),
            new string('b', 64), [new(RenderDependencyKind.BodyContent, 200, source.BodyHash(200)),
                new(RenderDependencyKind.Profiles, 0, RenderPoseFile.ProfileHash(Tables["profiles"]))]);
        var item = new ItemVisualFacts(ItemVisualFields.MountBody, MountBodyMode.Explicit, 201, 0);
        if (schema >= 2) item = item with { Fields = item.Fields | ItemVisualFields.StackOffset, StackOffset = new(3, -2) };
        Tables["items"] = RenderMetadataFile.ItemsTable(new([new(42, item)]), new string('c', 64));
        var facts = new StaticVisualFacts { Fields = StaticVisualFields.Facing, Facing = StaticFacing.X };
        if (schema >= 2) facts = facts with { Fields = facts.Fields | StaticVisualFields.PhaseEligible, PhaseEligible = true };
        Tables["statics"] = RenderStaticFile.Table(new([new(42, RenderContext.World, facts),
            new(42, RenderContext.Effect, new() { Fields = StaticVisualFields.Facing, Facing = StaticFacing.Y })]), new string('d', 64));
        Tables["seasons"] = RenderSeasonFile.Table(new([new(GraphicKind.Static, 42, 3, new(SeasonVisualFields.Replacement, 43, false))]), new string('e', 64));
        var catalog = new RenderGroupCatalog([new(7, [new(42, 0, 0, 0, RenderGroupRole.Continuity, 4), new(42, 8, 0, 0, RenderGroupRole.Continuity, 4)]),
            new(8, [new(42, 0, 0, 0, RenderGroupRole.Enclosure, 1), new(43, 0, 0, 0, RenderGroupRole.Enclosure, 2), new(44, 0, 0, 0, RenderGroupRole.Enclosure, 3)])]);
        Tables["groups"] = RenderGroupFile.Table(catalog);
        Tables["placements"] = RenderPlacementFile.Table(new(0, catalog, [new(Key, 1, 7, 0, BlockHash), new(RemoteKey, 1, 7, 1, BlockHash)]));
        var patch = new StaticVisualFacts { Fields = StaticVisualFields.LightShape, LightShape = 9 };
        if (schema >= 2) patch = patch with { Fields = patch.Fields | StaticVisualFields.RoofRole, RoofRole = StaticRoofRole.CutoffCover };
        Tables["placement-patches"] = RenderPlacementPatchFile.Table(new(0, [new(Key, RenderContext.World, patch, BlockHash), new(RemoteKey, RenderContext.World, patch, BlockHash)]));
        Tables["clips"] = RenderClipFile.Table(new([new(42, RenderContext.World, new() { Fields = ClipVisualFields.Profile, Profile = 1 })], profileSet), new string('f', 64), Tables["profiles"]);
        foreach (var table in Tables) Write(table.Key, RenderMetadataFile.Encode(table.Value));
        Save();
    }

    internal void Write(string family, byte[] bytes)
    {
        string path = Paths[family];
        File.WriteAllBytes(Path.Combine(Root, path), bytes);
        Manifest.Files.RemoveAll(f => f.Path == path);
        Manifest.RenderMetadata ??= [];
        Manifest.RenderMetadata.RemoveAll(f => f.Path == path);
        string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var table = Tables[family];
        Manifest.Files.Add(new() { Path = path, Size = bytes.Length, Sha256 = hash });
        Manifest.RenderMetadata.Add(new() { Path = path, Schema = table.Schema, Policy = 1, Sha256 = hash,
            SourceSetSha256 = table.SourceSetSha256, Dependencies = table.Dependencies.ToArray().ToList() });
    }

    internal void Save() => ManifestFileIo.Write(Path.Combine(Root, "manifest.json"), Manifest);

    internal void SetState(string family, string state)
    {
        string path = Paths[family];
        if (state == "absent")
        {
            Manifest.RenderMetadata.RemoveAll(d => d.Path == path);
            Manifest.Files.RemoveAll(d => d.Path == path);
            File.Delete(Path.Combine(Root, path));
        }
        if (state == "malformed") Write(family, [1, 2, 3]);
        if (state == "partial") Manifest.Files.RemoveAll(d => d.Path == path);
        Save();
    }

    internal (RenderGroupIndex Groups, RenderPlacementPatchIndex Patches) Indices(RenderMetadata metadata, Settings settings)
    {
        var catalog = RenderGroupCatalog.Empty;
        var placements = new RenderPlacementSet(0, catalog, []);
        try
        {
            catalog = RenderGroupFile.Read(RenderClipCapability.Read(Root, Manifest, Paths["groups"], RenderMetadataFamily.Groups, 12));
            placements = RenderPlacementFile.Read(RenderClipCapability.Read(Root, Manifest, Paths["placements"], RenderMetadataFamily.Placements, 32), catalog);
        }
        catch (Exception e) when (e is IOException or InvalidDataException) { catalog = RenderGroupCatalog.Empty; placements = new(0, catalog, []); }
        var session = new RenderGroupSession();
        var keys = new Dictionary<(RenderMapBlockKey, int), PlacementKey> { [(Key.Block, 0)] = Key, [(RemoteKey.Block, 0)] = RemoteKey };
        var groups = new RenderGroupIndex(catalog, placements, settings.RenderGroupMetadata, _ => BlockHash, session, keys);
        RenderPlacementPatchSet patches;
        try { patches = RenderPlacementPatchIndex.Read(Root, Manifest, 0); }
        catch (Exception e) when (e is IOException or InvalidDataException) { patches = new(0, []); }
        return (groups, new(metadata, patches, settings.RenderMetadata, _ => Block, session));
    }

    public void Dispose() => Directory.Delete(Root, true);
}
