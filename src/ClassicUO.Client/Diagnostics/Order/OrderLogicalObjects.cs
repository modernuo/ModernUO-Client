#if CUO_DEVTOOLS
// Resolves logical identity for CUO_ORDER_CHECK; metadata uses its existing admission gates.
// Lifetime: LONG-LIVED; identities are frame-local and never alter renderer grouping.
using System;
using System.Collections.Generic;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;

namespace ClassicUO.OrderDiagnostics;

internal sealed class OrderLogicalObjects
{
    internal const int ObjectBudget = 4096;
    private readonly Dictionary<GameObject, OrderIdentity> _identities = new(ObjectBudget, ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Multi, uint> _houses = new(ObjectBudget);
    private readonly Dictionary<OrderIdentity, OrderIdentity> _statics = new(ObjectBudget);
    private int _visits;
    internal int MissingMulti, Dropped, Authored, HouseMembers;

    internal void Begin(World world)
    {
        Clear();
        int remaining = ObjectBudget;
        foreach (var house in world.HouseManager.Houses)
        {
            if (remaining-- == 0) { Dropped++; return; }
            foreach (var component in house.Components)
            {
                if (remaining-- == 0) { Dropped++; return; }
                _houses.TryAdd(component, house.Serial);
            }
        }
    }

    internal bool Resolve(GameObject obj, OrderLogicalScene scene, out OrderIdentity id, out int categories)
    {
        categories = obj switch
        {
            Mobile => (1 << (int)OrderCategory.MobileStrips) | (1 << (int)OrderCategory.EquipmentLayers),
            Item => 1 << (int)OrderCategory.ItemStacks,
            Multi => 1 << (int)OrderCategory.MultiComponents,
            Static => 1 << (int)OrderCategory.MultiTileStatics,
            _ => 0
        };
        if (_identities.TryGetValue(obj, out id)) return true;
        if (_visits++ >= ObjectBudget) { Dropped++; id = default; return false; }
        bool metadata = Settings.GlobalSettings?.RenderMetadata == true && Settings.GlobalSettings.RenderGroupMetadata;
        if (metadata && obj.World.Map?.RenderGroups?.TryResolveObject(obj, out var binding) == true)
        {
            id = new(1, ((ulong)binding.Group.Facet << 32) | binding.Group.Id, binding.Group.IsMulti ? 1 : 0);
            if (binding.Group.IsMulti) categories = 1 << (int)OrderCategory.MultiComponents;
        }
        else if (obj is Multi multi)
        {
            if (_houses.TryGetValue(multi, out uint serial)) id = new(2, serial);
            else { MissingMulti++; id = new(6, (ulong)_visits); }
        }
        else if (obj is Item) id = new(3, 0, obj.X, obj.Y);
        else if (obj is Static st) id = StaticIdentity(st.OriginalGraphic, obj.X, obj.Y, obj.Z);
        else id = new(6, (ulong)_visits);
        _identities.Add(obj, id);
        Authored += id.Kind == 1 ? 1 : 0;
        HouseMembers += id.Kind == 2 ? 1 : 0;
        return true;
    }

    internal void JoinStatic(GameObject obj, OrderIdentity id, OrderLogicalScene scene)
    {
        if (id.Kind != 5 || obj is not Static st) return;
        // No cross-Z or cross-graphic merge. Explicit membership always wins over adjacency.
        _statics.TryAdd(id, id);
        for (int dx = -1; dx <= 1; dx++)
        for (int dy = -1; dy <= 1; dy++)
        {
            var neighbor = StaticIdentity(st.OriginalGraphic, obj.X + dx, obj.Y + dy, obj.Z);
            if (_statics.ContainsKey(neighbor)) scene.Join(id, neighbor);
        }
    }

    internal static OrderIdentity StaticIdentity(int graphic, int x, int y, int z) => new(5, 0, x, y, z, graphic);
    internal void Clear()
    {
        _identities.Clear(); _houses.Clear(); _statics.Clear();
        _visits = MissingMulti = Dropped = Authored = HouseMembers = 0;
    }
}
#endif
