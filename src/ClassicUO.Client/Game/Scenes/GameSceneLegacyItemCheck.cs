// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;

namespace ClassicUO.Game.Scenes
{
    internal partial class GameScene
    {
        private LegacyChunkItemChecker _legacyItemCheck;
        private ItemSpriteExtract _legacyCheckExtract;

        private void LegacyItemCheckBegin(bool repeat)
        {
            if (_gpuWorld != null || !LegacyChunkItemChecker.Enabled)
            {
                _legacyItemCheck?.Deactivate();
                return;
            }
            _legacyItemCheck ??= new LegacyChunkItemChecker();
            _legacyCheckExtract ??= new ItemSpriteExtract();
            _legacyItemCheck.BeginFrame(LegacyChunkItems.Enabled, repeat);
        }

        // Independent of the cache lookup and the serving switch. Reusable items have no pending alpha transition;
        // the remaining items are expected after ordinary preparation, before their render-list insertion.
        private bool LegacyItemCheckConsider(Item item, Chunk chunk, int maxZ, int screenY)
        {
            if (_legacyItemCheck?.Active != true || screenY < _minPixel.Y || screenY > _maxPixel.Y ||
                LegacyItemReason(item, chunk, maxZ) != 0) return false;
            _legacyItemCheck.Expect(item, _renderLists.StaticsCount);
            return true;
        }

        private void LegacyItemCheckFallback(Item item, bool expected)
        {
            if (_legacyItemCheck?.Active == true && !expected && item.AlphaHue != 0 && item.Z <= _maxGroundZ)
                _legacyItemCheck.Expect(item, !item.IsCorpse && item.AlphaHue == 255 ? _renderLists.StaticsCount : -1);
        }

        internal void LegacyItemCheckSubmit(Item item, int insertAt, bool resident)
            => _legacyItemCheck?.Submit(item, insertAt, resident);

        private void LegacyItemCheckResident(LegacyItemCache cache, int index, int insertAt)
        {
            if (_legacyItemCheck?.Active != true) return;
            var light = _legacyItemCheck.EndLight();
            Item item = cache.Entries[index].Item;
            _legacyItemCheck.PlanResident(cache, index, _offset.X, _offset.Y);
            RenderEmitterInput.Gather(item, out ItemSpriteInput input);
            _legacyItemCheck.Compare(cache, index, in input, _legacyCheckExtract, ClientLegacySpriteSource.Instance,
                false, item.RealScreenPosition.X, item.RealScreenPosition.Y, item.CalculateDepthZ(), _offset.X, _offset.Y,
                light.Count != 0, light.X, light.Y, light.Count, light.Identity);
        }
    }
}
#endif
