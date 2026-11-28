using System.Reflection;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Ecs;
using ClassicUO.UnitTests.Network.Packets;
using ClassicUO.UnitTests.TestSupport;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection("SpanBuffersCollection")]
public class RenderItemMultiMetadataTests
{
    [Theory]
    [InlineData(false, false, false)] [InlineData(true, false, false)]
    [InlineData(false, true, false)] [InlineData(true, true, false)]
    [InlineData(false, false, true)] [InlineData(true, false, true)]
    [InlineData(false, true, true)] [InlineData(true, true, true)]
    public void Animated_multi_keeps_static_field_in_draw_pick_and_preparation(bool enabled, bool itemRows, bool staticRows)
    {
        using var fixture = new RenderStaticIntegrationTests.Session(enabled);
        var facts = new ItemVisualFacts(ItemVisualFields.AmountVariants | ItemVisualFields.StackOffset |
            ItemVisualFields.Field | ItemVisualFields.FieldReplacement, 0, 0, 0)
        {
            AmountVariants = new([new(0, 0x0E76)]), StackOffset = new(300, 400),
            Field = FieldVisualClass.Poison, FieldReplacement = new(0x0E76, 99)
        };
        fixture.Metadata(new RenderMetadata(itemRows ? [new(42, facts)] : [], staticRows ?
            [new(42, RenderContext.World, new() { Fields = StaticVisualFields.Field, Field = FieldVisualClass.Fire })] : [], []));
        var (arts, tables) = DynamicSpriteTests.ArtFixture();
        arts.PackSpriteEntries[0x1826 + 0x4000] = arts.PackSpriteEntries[0x0E75 + 0x4000];
        fixture.Seam.Game.UO.FileManager.Arts.SetTablesForTests(arts.PackSpriteEntries);
        fixture.Seam.Game.UO.FileManager.TileData.StaticData[0x0E75] = new() { Flags = TileFlag.Animation | TileFlag.Generic };
        foreach (uint graphic in new uint[] { 0x0E75, 0x0E76, 0x1826 })
            fixture.Seam.Game.UO.Arts.SetResidentForTests(graphic, GameSeam.TextureWithoutDevice(), 44, 60);
        var picker = (PixelPicker)fixture.Seam.Game.UO.Arts.GetType().GetField("_picker",
            BindingFlags.Instance | BindingFlags.NonPublic).GetValue(fixture.Seam.Game.UO.Arts);
        picker.Set(0x0E75, 44, 60, new uint[44 * 60]);
        picker.Set(0x0E76, 44, 60, new uint[44 * 60]);
        picker.Set(0x1826, 44, 60, Enumerable.Repeat(uint.MaxValue, 44 * 60).ToArray());
        var world = new World();
        var item = world.Writer.UpsertWorldItem(0x40000001, 42, 0, 6, 1000, 1000, 0, 0, 0, 0, 0, out _, out _);
        item.IsMulti = true;
        typeof(Item).GetProperty(nameof(Item.MultiGraphic)).SetValue(item, (ushort)0x0E75);
        item.AllowedToDraw = true;
        world.Ecs.Sync(item);
        item.AlphaHue = 255;
        item.RealScreenPosition = new(100, 200);
        var profile = ProfileManager.CurrentProfile;
        int fieldsType = profile.FieldsType;
        var mouse = SelectedObject.TranslatedMousePositionByViewport;
        var selected = SelectedObject.Object;
        bool active = PickBox.ItemActive;
        try
        {
            profile.FieldsType = 2;
            PickBox.ItemActive = false;
            SelectedObject.TranslatedMousePositionByViewport = new(110, 194);
            ItemSpriteInput.BeginFrame();
            ItemSpriteInput.Gather(item, out var input);
            var extractor = new ItemSpriteExtract(arts, null);
            bool fire = enabled && staticRows;
            ushort expected = fire ? (ushort)0x1826 : (ushort)0x0E75;
            Assert.True(input.Multi);
            Assert.True(input.ReplaceFields);
            ushort drawnFrame = StaticRenderFacts.DrawnFrame(item);
            Assert.True(extractor.Select(input, false, 100, 200, 1));
            SelectedObject.Object = null;
            bool picked = item.CheckMouseSelection();
            Assert.Equal((expected, (uint)expected, fire), (drawnFrame, extractor.Selected[0].Id, picked));
            Assert.Equal(fire ? 31 : 0, extractor.Selected[0].Hue.X);
            AllocationAssert.Zero(() =>
            {
                extractor.Select(input, false, 100, 200, 1);
                extractor.Emit(input, tables, 0, 0, 100, 200, 1);
                StaticRenderFacts.DrawnFrame(item);
                item.CheckMouseSelection();
            }, operationsPerBatch: 100);
            Assert.Equal((ushort)42, item.Graphic);
            Assert.Equal((ushort)6, item.Amount);
            Assert.False(ItemVisualRules.Resolve(RenderFactResolver.Current, 42, 6, true, 0x0E75, true).Stack);
        }
        finally
        {
            profile.FieldsType = fieldsType;
            SelectedObject.TranslatedMousePositionByViewport = mouse;
            SelectedObject.Object = selected;
            PickBox.ItemActive = active;
            ItemSpriteInput.BeginFrame();
        }
    }
}
