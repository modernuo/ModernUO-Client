// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using ClassicUO.Game.GameObjects;
using ClassicUO.Utility.Logging;
using Uo.Pack;
using Uo.Render;

namespace ClassicUO.Game.Scenes;

internal sealed partial class GpuWorldRenderer
{
    private int _deviceChunk = -1;
    private SpriteInstance[] _deviceChunkInstances;
    private ChunkStore _deviceChunkStore;
    private StreamWriter _deviceChunkRows;
    private long _deviceChunkDeadline;
    private bool _deviceChunkCaptured;
    private readonly List<int> _parityChunks = new();
    private ChunkStore _parityStore;
    internal int DeviceOwnedChunkCount => _parityChunks.Count + (_deviceChunk >= 0 ? 1 : 0);

    internal void InstallParityMapFixture(IReadOnlyList<GameObject> objects)
    {
        if (!DeviceFixture.Enabled || _world == null || objects.Count == 0 || _parityChunks.Count != 0) return;
        DeviceFixture.UseGpuOwner(this);
        if (_pack.BakeGeo) throw new InvalidOperationException("Device tie fixtures require the key depth model");
        var blocks = new Dictionary<int, List<Static>>();
        foreach (var obj in objects)
        {
            if (obj is not Static st) throw new InvalidOperationException("Parity map fixtures require Static objects");
            int key = (st.Y >> 3) * _pack.BlocksX + (st.X >> 3);
            if (!blocks.TryGetValue(key, out var group)) blocks[key] = group = new();
            group.Add(st);
        }
        // After switching renderer, let the ordinary region load finish. The adapter waits on actual trace readiness.
        foreach (int key in blocks.Keys)
            if (!_world.Chunks.TryGetReadySlot(key % _pack.BlocksX, key / _pack.BlocksX, out _)) return;
        _parityStore = _world.Chunks;
        _world.DeviceSubmission = DeviceFixture.RecordGpuSubmission;
        try
        {
            foreach (var (key, group) in blocks)
            {
                int bx = key % _pack.BlocksX, by = key / _pack.BlocksX;
                _parityStore.TryGetReadySlot(bx, by, out int oldSlot);
                var original = _parityStore.CpuInstances(oldSlot);
                var oldKeys = _parityStore.ObjectKeys(oldSlot);
                bool collect = GpuDepthKey.Collect && _parityStore.TieMetadataReady;
                var facts = collect ? new List<BakedTieData>(original.Length + group.Count) : null;
                var combined = new List<(SpriteInstance Sprite, uint Key, int Ordinal, int Primary)>(original.Length + group.Count);
                for (int i = 0; i < original.Length; i++)
                {
                    combined.Add((original[i], oldKeys[i], i, TieDepth.Primary(original[i].Depth, false)));
                    if (collect) facts.Add(_parityStore.TieDataAt((uint)(_parityStore.FirstInstance(oldSlot) + i)));
                }
                foreach (var st in group)
                {
                    int originalGraphic = st.OriginalGraphic;
                    int g = _pack.StaticRemap == null ? originalGraphic : _pack.StaticRemap[originalGraphic];
                    ref readonly var sp = ref _pack.Sprites[0x4000 + g];
                    ref readonly var td = ref _pack.Statics[g];
                    if (!sp.Present || sp.W == 0 || sp.H == 0) throw new InvalidOperationException("Parity art is absent");
                    int hue = st.Hue & 0x3FFF;
                    uint flags = SpriteInstance.FlagZTest;
                    uint hueRow = 0;
                    if ((st.Hue & 0x4000) == 0 && hue > 0 && hue - 1 < _pack.HueCount)
                    {
                        flags |= SpriteInstance.FlagHued;
                        if ((td.Flags & TileFlags.PartialHue) != 0 || (st.Hue & 0x8000) != 0) flags |= SpriteInstance.FlagPartial;
                        hueRow = (uint)(hue - 1);
                    }
                    uint light = SpriteInstance.StaticTileBits(st.X, st.Y);
                    if (_pack.BakeTranslucentAlpha && (td.Flags & TileFlags.Translucent) != 0) light |= 255 - BakeJob.TranslucentAlpha;
                    var sprite = new SpriteInstance
                    {
                        X = (st.X - st.Y) * 22 - (sp.OrigW >> 1) + sp.TrimX,
                        Y = (st.X + st.Y) * 22 - st.Z * 4 + 22 - sp.OrigH + sp.TrimY,
                        Whf = SpriteInstance.PackWhf(sp.W, sp.H, flags),
                        Uv = (uint)sp.X | (uint)sp.Y << 16,
                        PageHue = (uint)sp.Page | hueRow << 16,
                        Depth = TieDepth.Encode((int)MathF.Round(st.CalculateDepthZ() * 100f), st.X, 0, false),
                        Light = light,
                        Corners = BakeJob.ZInfo(g, st.Z, _pack.Statics, st.Z, false)
                    };
                    int primary = (int)MathF.Round(st.CalculateDepthZ() * 100f);
                    combined.Add((sprite, BakeJob.ObjectKey((st.Y & 7) * 8 + (st.X & 7), true, st.Z, originalGraphic), combined.Count, primary));
                    if (collect) facts.Add(new BakedTieData(primary, st.X, st.Y, 0, StaticMatchOrdinal(st)));
                }
                combined.Sort(static (a, b) =>
                {
                    int cell = (a.Key >> 25).CompareTo(b.Key >> 25);
                    if (cell != 0) return cell;
                    int depth = a.Primary.CompareTo(b.Primary);
                    return depth != 0 ? depth : a.Ordinal.CompareTo(b.Ordinal);
                });
                var sprites = new SpriteInstance[combined.Count];
                var keys = new uint[combined.Count];
                var ties = collect ? new BakedTieData[combined.Count] : null;
                int rank = 0;
                for (int i = 0; i < combined.Count; i++)
                {
                    var entry = combined[i];
                    bool same = i > 0 && entry.Key >> 25 == combined[i - 1].Key >> 25 &&
                        entry.Primary == combined[i - 1].Primary;
                    rank = same ? rank + 1 : 0;
                    sprites[i] = entry.Sprite;
                    sprites[i].Depth = TieDepth.Encode(entry.Primary, bx * 8 + (int)(entry.Key >> 25 & 7), rank, false);
                    if (collect) ties[i] = facts[entry.Ordinal] with { Ordinal = rank };
                    keys[i] = entry.Key;
                }
                _parityChunks.Add(_parityStore.InjectDeviceMapChunk(sprites, keys, sprites.Length, bx, by, ties));
            }
        }
        catch { ClearParityMapFixture(); throw; }
    }

    private void KeepParityMapFixture()
    {
        if (!DeviceFixture.Active || DeviceFixture.Case is "routing" or "baked33") return;
        if (_parityChunks.Count == 0) InstallParityMapFixture(DeviceFixture.BodyObjects);
        if (_parityStore != null && !ReferenceEquals(_world.Chunks, _parityStore))
            throw new InvalidOperationException("Parity fixture renderer generation changed");
        foreach (int handle in _parityChunks) _parityStore.KeepDeviceChunk(handle, _world.Frame + 1);
    }

    internal void ClearParityMapFixture()
    {
        foreach (int handle in _parityChunks) _parityStore?.RemoveDeviceChunk(handle);
        _parityChunks.Clear();
        _parityStore = null;
        if (_world != null) _world.DeviceSubmission = null;
    }

    internal static SpriteInstance[] BuildBakedPageFixture(ReadOnlySpan<SpriteEntry> entries, int pageLimit, int x, int y, int z)
    {
        var instances = new SpriteInstance[33];
        int count = 0;
        for (int i = 0; i < entries.Length && count < instances.Length; i++)
        {
            ref readonly var sprite = ref entries[i];
            if (!sprite.Present || sprite.Page >= pageLimit || sprite.W == 0 || sprite.H == 0 || sprite.OrigW == 0 || sprite.OrigH == 0)
                continue;
            bool seen = false;
            for (int p = 0; p < count; p++) seen |= instances[p].Page == sprite.Page;
            if (seen) continue;
            instances[count++] = new SpriteInstance
            {
                X = (x - y) * 22 - (sprite.OrigW >> 1) + sprite.TrimX,
                Y = (x + y) * 22 - z * 4 + 22 - sprite.OrigH + sprite.TrimY,
                Whf = SpriteInstance.PackWhf(sprite.W, sprite.H, SpriteInstance.FlagZTest),
                Uv = (uint)sprite.X | (uint)sprite.Y << 16,
                PageHue = sprite.Page,
                Depth = TieDepth.Encode((x + y) * 100 + 127 + z, x, count & TieDepth.LegacyRankMask, false),
                Light = SpriteInstance.StaticTileBits(x, y),
                Corners = (byte)(sbyte)z
            };
        }
        if (count != instances.Length)
            throw new InvalidOperationException($"CURRENT exposes only {count} eligible art pages; baked33 needs 33 real distinct pages");
        return instances;
    }

    internal void InstallBakedPageFixture(PlayerMobile player)
    {
        if (!DeviceFixture.Enabled || _world == null || player == null)
            throw new InvalidOperationException("baked33 requires CUO_DEVICE_FIXTURES=1 and an active GPU world/player");
        ClearBakedPageFixture();
        DeviceFixture.UseGpuOwner(this);
        var instances = BuildBakedPageFixture(_pack.Sprites, _pack.PagePaths.Length, player.X, player.Y, player.Z);
        _deviceChunkStore = _world.Chunks;
        _deviceChunk = _deviceChunkStore.InjectDeviceChunk(instances, instances.Length);
        _deviceChunkInstances = instances;
        _deviceChunkDeadline = Environment.TickCount64 + 180000;
        _deviceChunkCaptured = false;
        string path = Environment.GetEnvironmentVariable("CUO_DEVICE_BAKED33");
        if (!string.IsNullOrWhiteSpace(path))
        {
            path = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            _deviceChunkRows = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
            _deviceChunkRows.WriteLine("frame,monotonic_ticks,pages,instances,chunk_first,in_draw_table,all_resident,submitted");
            _deviceChunkRows.Flush();
        }
        Log.Info($"[baked33-device] installed=true pages={instances.Length} instances={instances.Length} slot={_deviceChunk}");
    }

    private void KeepBakedPageFixture()
    {
        KeepParityMapFixture();
        if (_deviceChunk < 0) return;
        if (Environment.TickCount64 >= _deviceChunkDeadline)
        {
            ClearBakedPageFixture();
            throw new TimeoutException("baked33 fixture exceeded 180 seconds");
        }
        if (!ReferenceEquals(_world.Chunks, _deviceChunkStore))
            throw new InvalidOperationException("baked33 renderer/chunk generation changed; fixture must be installed again");
        _deviceChunkStore.KeepDeviceChunk(_deviceChunk, _world.Frame + 1);
    }

    private void RecordBakedPageFixture(bool rendered)
    {
        if (_deviceChunk < 0) return;
        bool ready = _deviceChunkStore.DeviceChunkInfo(_deviceChunk, out int pages, out int instances, out uint first);
        bool visible = ready && _deviceChunkStore.DeviceChunkWasVisible(_deviceChunk);
        bool resident = ready;
        foreach (ref readonly var sprite in _deviceChunkInstances.AsSpan()) resident &= _world.Pages.IsResident(sprite.Page);
        bool submitted = rendered && visible && resident;
        if (submitted && !_deviceChunkCaptured)
        {
            DevTools.TransitionTelemetry.BeginTransition();
            _deviceChunkCaptured = true;
        }
        string row = string.Create(CultureInfo.InvariantCulture,
            $"{_world.Frame},{Stopwatch.GetTimestamp()},{pages},{instances},{first},{(visible ? 1 : 0)},{(resident ? 1 : 0)},{(submitted ? 1 : 0)}");
        _deviceChunkRows?.WriteLine(row);
        _deviceChunkRows?.Flush();
        Log.Info($"[baked33-device] frame={_world.Frame} pages={pages} instances={instances} first={first} in_draw_table={visible} all_resident={resident} submitted={submitted}");
    }

    internal void ClearBakedPageFixture()
    {
        if (_deviceChunk >= 0) _deviceChunkStore?.RemoveDeviceChunk(_deviceChunk);
        _deviceChunk = -1;
        _deviceChunkStore = null;
        _deviceChunkInstances = null;
        _deviceChunkRows?.Dispose();
        _deviceChunkRows = null;
    }
}
#endif
