using System;
using MUOC.Graphics;
using MUOC.Renderer;
using MUOC.Game.GameObjects;
using MUOC.Game.Managers;
using Microsoft.Xna.Framework;
using Uo.Pack;
using Uo.Render;

namespace MUOC.Game.Scenes;

/// <summary>Read-only survey of the Legacy draw and whole submitted meshes. No GPU world, workers or new ECS extraction.</summary>
internal sealed class ArtRetrySurvey : IReadOnlySpriteCapture
{
    PackSet _pack;
    readonly int _layerLimit;
    readonly bool _facetOneAvailable;
    internal readonly ArtDemand Demand;
    internal readonly long PageBytes;
    internal bool Complete { get; private set; }

    internal ArtRetrySurvey(PackSet pack, PageResidency pages)
    {
        _pack = pack;
        _facetOneAvailable = pack.Root != null && System.IO.File.Exists(System.IO.Path.Combine(pack.Root, "map", "1", "facet.json"));
        _layerLimit = pages.Allowance.LayerLimit;
        PageBytes = pages.ChainBytes;
        Demand = new ArtDemand(pages.LogicalCount);
    }

    internal int Capacity(long steadyBytes) => (int)Math.Min(_layerLimit, steadyBytes / PageBytes);
    internal void Begin() { Demand.BeginFrame(); Complete = true; }

    internal RectI FreshViewBlocks(in WorldCamera camera, int facet)
    {
        if (facet == 1 && !_facetOneAvailable) facet = 0;
        if (_pack.Facet != facet) _pack = _pack.WithFacet(facet);
        int width = Math.Max(1, camera.ViewportWidth), height = Math.Max(1, camera.ViewportHeight);
        double cx = WorldRenderer.SnapCenter(camera.CenterX, width, camera.Zoom), cy = WorldRenderer.SnapCenter(camera.CenterY, height, camera.Zoom);
        float hw = width * 0.5f / camera.Zoom, hh = height * 0.5f / camera.Zoom;
        var need = new RectI((int)(cx - hw * 1.35f) - 128, (int)(cy - hh * 1.35f) - 128,
            (int)(cx + hw * 1.35f) + 128, (int)(cy + hh * 1.35f) + 128);
        return ChunkStore.DemandBlockRange(need, _pack.BlocksX, _pack.BlocksY);
    }

    internal void Scenery(Map.Chunk chunk, SeasonArt season)
    {
        if (chunk == null || chunk.IsDestroyed) { Complete = false; return; }
        // A fresh GPU bake submits these before shader Z/roof/fade tests. Legacy's visible meshes alone are insufficient.
        for (int cell = 0; cell < 64; cell++)
            for (var obj = chunk.HeadAt(cell); obj != null; obj = obj.TNext)
            {
                if (obj is Land land)
                {
                    LandPages(land.OriginalGraphic);
                    LandPages(SeasonManager.GetLandSeasonGraphic(season, land.OriginalGraphic, land.World.Map.Index, land.X, land.Y));
                }
                else if (obj is Static st)
                {
                    Record((uint)(0x4000 + st.OriginalGraphic));
                    Record((uint)(0x4000 + SeasonManager.GetSeasonGraphic(season, st.OriginalGraphic, st.X, st.Y)));
                }
            }
    }

    void LandPages(ushort graphic)
    {
        graphic &= 0x3FFF;
        Record(graphic);
        if (graphic < _pack.Land.Length && _pack.Land[graphic].TexId < _pack.Texmaps.Length)
            Record(PackSpriteMap.Texmap | _pack.Land[graphic].TexId);
    }

    internal void Record(uint reference)
    {
        SpriteEntry sprite;
        int page;
        if ((reference & PackSpriteMap.AnimFrame) != 0)
        {
            if (_pack.AnimIndexed) return;
            uint frame = reference & ~PackSpriteMap.AnimFrame;
            if (frame >= _pack.AnimFrames.Length) { Complete = false; return; }
            sprite = _pack.AnimFrames[frame].Sprite;
            page = _pack.AnimPageBase + sprite.Page;
        }
        else
        {
            bool texmap = (reference & PackSpriteMap.Texmap) != 0;
            var table = texmap ? _pack.Texmaps : _pack.Sprites;
            uint index = reference & ~PackSpriteMap.Texmap;
            if (index >= table.Length) { Complete = false; return; }
            sprite = table[index];
            page = (texmap ? _pack.TexPageBase : 0) + sprite.Page;
        }
        if (sprite.W != 0 && sprite.H != 0) Demand.Touch(page);
    }

    void Record(GfxTexture texture, Rectangle source, bool requiredMapping)
    {
        if (PackSpriteMap.TryFind(texture, source, out uint reference, out _)) Record(reference);
        else if (requiredMapping || PackSpriteMap.Contains(texture)) Complete = false;
    }

    internal void Mesh(MeshLayer layer)
    {
        if (layer == null) return;
        for (int i = 0; i < layer.Count; i++)
        {
            var texture = layer.Textures[i];
            if (texture == null || texture.IsDisposed) { Complete = false; continue; }
            ref readonly var v = ref layer.Vertices[i];
            float u = Math.Min(Math.Min(v.TextureCoordinate0.X, v.TextureCoordinate1.X), Math.Min(v.TextureCoordinate2.X, v.TextureCoordinate3.X));
            float t = Math.Min(Math.Min(v.TextureCoordinate0.Y, v.TextureCoordinate1.Y), Math.Min(v.TextureCoordinate2.Y, v.TextureCoordinate3.Y));
            // Stretched terrain uses a half-pixel inset; the original atlas origin is the floor of that coordinate.
            Record(texture, new Rectangle((int)Math.Floor(u * texture.Width), (int)Math.Floor(t * texture.Height), 1, 1), true);
        }
    }

    public bool Draw(GfxTexture texture, Vector2 position, Rectangle source, Vector3 hue, bool flip, bool scaled, float depth, SpriteCaptureMode mode)
    { Record(texture, source, false); return false; }
    public bool DrawRotated(GfxTexture texture, Vector2 position, Rectangle source, Vector3 hue, float rotation, float depth)
    { Record(texture, source, false); return false; }
    public bool DrawSitted(GfxTexture texture, Vector2 position, Rectangle source, Vector3 mod, Vector3 hue, bool flip, float depth)
    { Record(texture, source, false); return false; }
}
