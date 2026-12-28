// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Graphics;
using ClassicUO.Renderer;
using Xunit;

namespace ClassicUO.UnitTests.Renderer
{
    /// <summary>device_recreate: every field that holds something of the graphics device, and how it comes back after a new one
    /// (docs/dev/graphics-interface.md). A new field fails here until it is entered. OPEN: it does not come back yet, or nobody has looked.</summary>
    public sealed class ContentOwnerListTests
    {
        private static readonly Dictionary<string, string> Known = new()
        {
            ["Game.LegacyDraw.Texture"] = "OPEN: draws of the frame or of a recording",
            ["Game.Managers.Aura._texture"] = "OPEN: aura",
            ["Game.Map.TextureBucketTracker._textures"] = "disposed with its page, so the holder makes it again (ChunkMesh.HoldsFreedPage)",
            ["Game.MobileFrameCache+LegacyEntry.Texture"] = "disposed with its page, so the holder makes it again (AtlasEpoch)",
            ["Game.RenderedText.Texture"] = "OPEN: text with a texture of its own",
            ["Game.Scenes.GameScene+LightOccluder.Texture"] = "OPEN: light occluders",
            ["Game.Scenes.GameScene._landSurface"] = "OPEN: land clipping",
            ["Game.Scenes.GameScene._landWorld"] = "OPEN: land clipping",
            ["Game.Scenes.GameScene._lkAtlas"] = "OPEN: baked light",
            ["Game.Scenes.GameScene._settleTarget"] = "OPEN: settle gate; the target is a new object now",
            ["Game.Scenes.GpuWorldRenderer+FallbackDraw.Texture"] = "OPEN: GPU world",
            ["Game.Scenes.GpuWorldRenderer.LandSurfaceTarget"] = "OPEN: land clipping",
            ["Game.Scenes.GumpCommand.Texture"] = "OPEN: recorded gumps",
            ["Game.Scenes.LegacyItemCache+BufferUpload._buffer"] = "OPEN: item instances",
            ["Game.Scenes.LegacyItemCache+TextureRun.Texture"] = "OPEN: item instances",
            ["Game.Scenes.LegacyItemCache.Buffer"] = "OPEN: item instances",
            ["Game.TextQuadRun.Texture"] = "disposed with its page, so the holder makes it again (RenderedText)",
            ["Game.UI.Controls.HitBox._texture"] = "a solid colour, filled again in place (SolidColorTextureCache.Tick)",
            ["Game.UI.Controls.Line._texture"] = "a solid colour, filled again in place (SolidColorTextureCache.Tick)",
            ["Game.UI.Gumps.HealthBarGumpCustom+LineCHB.LineColor"] = "a solid colour, filled again in place (SolidColorTextureCache.Tick)",
            ["Game.UI.Gumps.MacroButtonGump.backgroundTexture"] = "a solid colour, filled again in place (SolidColorTextureCache.Tick)",
            ["Game.UI.Gumps.MapGump._mapTexture"] = "OPEN: packet-made map",
            ["Game.UI.Gumps.MarkersManagerGump+DrawTexture.Texture"] = "OPEN: map marker icons",
            ["Game.UI.Gumps.NameOverheadGump._borderColor"] = "a solid colour, filled again in place (SolidColorTextureCache.Tick)",
            ["Game.UI.Gumps.OptionsGump._logoTexture"] = "OPEN: options logo",
            ["Game.UI.Gumps.WorldMapGump+LabelCanvas._sheet"] = "OPEN: map labels",
            ["Game.UI.Gumps.WorldMapGump+WMapMarker.MarkerIcon"] = "OPEN: map marker icons",
            ["Game.UI.Gumps.WorldMapGump._mapTexture"] = "OPEN: map image",
            ["Game.UI.Gumps.WorldMapGump._markerIcons"] = "OPEN: map marker icons",
            ["Game.UI.Gumps.WorldMapLabelSheet._texture"] = "OPEN: map labels",
            ["Game.UI.Gumps.WorldMapTiles.MapTileStore+Tile.Texture"] = "OPEN: map tiles",
            ["Game.UI.Gumps.WorldMapTiles.MapTileStore._spareTextures"] = "OPEN: map tiles",
            ["GameController+UiCacheState._hue0"] = "OPEN: UI cache",
            ["GameController+UiCacheState._hue1"] = "OPEN: UI cache",
            ["GameController._uiCheckReplay"] = "OPEN: UI cache",
            ["Renderer.GlyphAtlasEntry.Texture"] = "atlas: forgotten and loaded again (ForgetLost)",
            ["Renderer.MeshLayer.Textures"] = "disposed with its page, so the holder makes it again (ChunkMesh.HoldsFreedPage)",
            ["Renderer.MeshLayer.VertexBuffer"] = "written when the mesh is built again",
            ["Renderer.MeshLayer._moreVertices"] = "written when the mesh is built again",
            ["Renderer.MeshLayerPool+Set.Textures"] = "written by the mesh that takes the set",
            ["Renderer.MeshLayerPool+Set.VertexBuffer"] = "written by the mesh that takes the set",
            ["Renderer.PackSpriteMap._map"] = "atlas: forgotten and loaded again (ForgetLost)",
            ["Renderer.RecordedPass.Textures"] = "disposed with its page, so the holder makes it again (compared by texture)",
            ["Renderer.RenderTargets._background"] = "made anew (RenderTargets.EnsureSizes)",
            ["Renderer.RenderTargets._borderRenderTarget"] = "made anew (RenderTargets.EnsureSizes)",
            ["Renderer.RenderTargets._candidateLight"] = "made anew (RenderTargets.EnsureSizes)",
            ["Renderer.RenderTargets._candidateWorld"] = "made anew (RenderTargets.EnsureSizes)",
            ["Renderer.RenderTargets._lightRenderTarget"] = "made anew (RenderTargets.EnsureSizes)",
            ["Renderer.RenderTargets._savedLight"] = "made anew (RenderTargets.EnsureSizes)",
            ["Renderer.RenderTargets._savedWorld"] = "made anew (RenderTargets.EnsureSizes)",
            ["Renderer.RenderTargets._uiCacheRenderTarget"] = "made anew (RenderTargets.EnsureSizes)",
            ["Renderer.RenderTargets._uiRenderTarget"] = "made anew (RenderTargets.EnsureSizes)",
            ["Renderer.RenderTargets._worldRenderTarget"] = "made anew (RenderTargets.EnsureSizes)",
            ["Renderer.SolidColorTextureCache._textures"] = "a solid colour, filled again in place (SolidColorTextureCache.Tick)",
            ["Renderer.SpriteFont.Texture"] = "decoded again (Fonts.Tick)",
            ["Renderer.SpriteFragment.Textures"] = "disposed with its page, so the holder makes it again (TexturesAlive)",
            ["Renderer.SpriteInfo.Texture"] = "atlas: forgotten and loaded again (ForgetLost)",
            ["Renderer.TextureAtlas._textureList"] = "atlas: forgotten and loaded again (ForgetLost)",
            ["Renderer.TextureRun.Texture"] = "disposed with its page, so the holder makes it again (ChunkMesh.HoldsFreedPage)",
            ["Renderer.UltimaBatcher2D._dynamicIndexBuffer"] = "written before each use",
            ["Renderer.UltimaBatcher2D._hueTable"] = "OPEN: the hue table of UltimaOnline.Load",
            ["Renderer.UltimaBatcher2D._indexBuffer"] = "written again (RestoreState)",
            ["Renderer.UltimaBatcher2D._instanceBuffer"] = "written before each use",
            ["Renderer.UltimaBatcher2D._instanceTextures"] = "for one frame or one draw",
            ["Renderer.UltimaBatcher2D._landSurface"] = "OPEN: land clipping",
            ["Renderer.UltimaBatcher2D._lightTable"] = "OPEN: the light table of UltimaOnline.Load",
            ["Renderer.UltimaBatcher2D._textureInfo"] = "for one frame or one draw",
            ["Renderer.UltimaBatcher2D._vertexBuffer"] = "written before each use",
#if CUO_DEVTOOLS
            ["Renderer.LandBatchReference._commands"] = "developer check, for one frame",
            ["Renderer.LandMeshReference._vertices"] = "developer check, for one frame",
            ["Renderer.LandQuadReference+Snapshot.Texture"] = "developer check, for one frame",
            ["Renderer.UltimaBatcher2D+LandBatchCheck._surface"] = "developer check, for one frame",
            ["Renderer.UltimaBatcher2D+LandQueueCheck._surface"] = "developer check, for one frame",
#endif
        };

        [Fact]
        public void EveryOwnerOfAContent_WritesItAgain()
        {
            var found = new SortedSet<string>(StringComparer.Ordinal);

            foreach (Assembly assembly in new[] { typeof(UltimaBatcher2D).Assembly, typeof(GameController).Assembly })
            {
                foreach (Type type in assembly.GetTypes())
                {
                    if (type.IsDefined(typeof(CompilerGeneratedAttribute), false))
                    {
                        continue;
                    }

                    foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (Holds(field.FieldType))
                        {
                            found.Add($"{type.FullName.Replace("ClassicUO.", "")}.{field.Name.Replace(">k__BackingField", "").TrimStart('<')}");
                        }
                    }
                }
            }

            Assert.True(found.SetEquals(Known.Keys), "not entered: " + string.Join(", ", found.Except(Known.Keys)) + "\ngone: " + string.Join(", ", Known.Keys.Except(found)));
        }

        // also in arrays, collections and tuples
        private static bool Holds(Type type)
        {
            if (type.HasElementType)
            {
                return Holds(type.GetElementType());
            }

            return typeof(GfxTexture).IsAssignableFrom(type) || typeof(GfxBuffer).IsAssignableFrom(type) ||
                   type.IsGenericType && !typeof(Delegate).IsAssignableFrom(type) && type.GetGenericArguments().Any(Holds);
        }
    }
}
