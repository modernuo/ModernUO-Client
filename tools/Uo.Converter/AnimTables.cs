using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Uo.Pack;

namespace Uo.Converter;

/// <summary>
/// The tables of anim.bin and palettes.bin while they are built. With a previous pack they only grow at the end: frame,
/// direction and palette numbers never shift, and entries nothing uses any more stay. A new creature then changes a few
/// kilobytes instead of every number after it.
/// </summary>
public sealed class AnimTables
{
    private readonly PreviousAnims? _previous;
    private readonly List<AnimFrameEntry> _frames = new();
    private readonly List<uint> _framePalettes = new();
    private readonly List<AnimDirEntry> _dirs = new();
    private readonly List<ushort[]> _palettes = new();
    private readonly Dictionary<ushort[], uint> _paletteIds = new(PaletteComparer.Instance);
    private readonly Dictionary<int, uint> _jobRuns = new();
    private readonly Dictionary<UInt128, uint> _oldRuns = new();

    public int PaletteCount => _palettes.Count;

    public AnimTables(PreviousAnims? previous)
    {
        _previous = previous;
        if (previous == null) return;
        _frames.AddRange(previous.Frames);
        _framePalettes.AddRange(previous.FramePalette);
        _dirs.AddRange(previous.Dirs);
        for (int i = 0; i < previous.Palettes.Length; i += AnimPaletteFile.Entries)
        {
            var p = previous.Palettes.AsSpan(i, AnimPaletteFile.Entries).ToArray();
            _paletteIds.TryAdd(p, (uint)_palettes.Count);
            _palettes.Add(p);
        }
        foreach (var d in previous.Dirs)
        {
            if (d.FrameCount == 0) continue;
            if ((long)d.FirstFrame + d.FrameCount > previous.Frames.Length)
                throw new PreviousPackException($"{Path.Combine(previous.Dir, AnimTableFile.FileName)}: a direction names frames outside the table");
            int first = (int)d.FirstFrame;
            _oldRuns.TryAdd(Content(previous.Frames.AsSpan(first, d.FrameCount), previous.FramePalette.AsSpan(first, d.FrameCount)), d.FirstFrame);
        }
    }

    /// <summary>The number of a palette with these colours; a new one goes to the end.</summary>
    public uint Palette(ushort[] palette)
    {
        if (_paletteIds.TryGetValue(palette, out uint id)) return id;
        if (_palettes.Count == AnimPaletteFile.MaxPalettes) throw Full($"{AnimPaletteFile.MaxPalettes} palettes");
        id = (uint)_palettes.Count;
        _paletteIds[palette] = id;
        _palettes.Add(palette);
        return id;
    }

    /// <summary>
    /// The first frame number of a run (one stored direction of an action). In this order: the run this body, action and
    /// direction had before, if it is the same; the run already chosen for this <paramref name="job"/> (one block of
    /// client data, which several bodies may share); any old run with this content; the end of the table.
    /// </summary>
    public uint Frames(int body, int action, int storedDir, int job, ReadOnlySpan<AnimFrameEntry> frames, ReadOnlySpan<uint> palettes)
    {
        if (frames.Length != palettes.Length) throw new ArgumentException("one palette per frame");
        if (_previous != null && body < _previous.Bodies.Length && action < _previous.Bodies[body].ActionCount)
        {
            // directions 3..7 are the stored ones 0..4, unmirrored
            long at = _previous.Bodies[body].FirstDir + (long)action * AnimConst.Directions + storedDir + 3;
            if (at < _previous.Dirs.Length && _previous.Dirs[at] is var d && Same(d.FirstFrame, d.FrameCount, frames, palettes)) return d.FirstFrame;
        }
        if (_jobRuns.TryGetValue(job, out uint first)) return first;
        if (frames.Length > 0 && _oldRuns.TryGetValue(Content(frames, palettes), out first) && Same(first, frames.Length, frames, palettes))
            return _jobRuns[job] = first;
        if (_frames.Count + (long)frames.Length > AnimPaletteFile.MaxFrames) throw Full($"{AnimPaletteFile.MaxFrames} frames");
        first = (uint)_frames.Count;
        CollectionExtensions.AddRange(_frames, frames);
        CollectionExtensions.AddRange(_framePalettes, palettes);
        return _jobRuns[job] = first;
    }

    /// <summary>The first direction number of a body: its old block when it has the same size, else the end of the table.</summary>
    public uint BodyDirs(int body, ReadOnlySpan<AnimDirEntry> dirs)
    {
        if (_previous != null && body < _previous.Bodies.Length)
        {
            var old = _previous.Bodies[body];
            if (old.ActionCount * AnimConst.Directions == dirs.Length && old.FirstDir + (long)dirs.Length <= _previous.Dirs.Length)
            {
                dirs.CopyTo(CollectionsMarshal.AsSpan(_dirs)[(int)old.FirstDir..]);
                return old.FirstDir;
            }
        }
        uint first = (uint)_dirs.Count;
        CollectionExtensions.AddRange(_dirs, dirs);
        return first;
    }

    public AnimFrameEntry[] FrameTable() => _frames.ToArray();
    public uint[] FramePalettes() => _framePalettes.ToArray();
    public AnimDirEntry[] DirTable() => _dirs.ToArray();

    public ushort[] PaletteTable()
    {
        var flat = new ushort[_palettes.Count * AnimPaletteFile.Entries];
        for (int i = 0; i < _palettes.Count; i++) _palettes[i].CopyTo(flat, i * AnimPaletteFile.Entries);
        return flat;
    }

    private bool Same(uint first, int count, ReadOnlySpan<AnimFrameEntry> frames, ReadOnlySpan<uint> palettes) =>
        count == frames.Length && first + (long)count <= _previous!.Frames.Length
        && MemoryMarshal.AsBytes(_previous.Frames.AsSpan((int)first, count)).SequenceEqual(MemoryMarshal.AsBytes(frames))
        && _previous.FramePalette.AsSpan((int)first, count).SequenceEqual(palettes);

    private static UInt128 Content(ReadOnlySpan<AnimFrameEntry> frames, ReadOnlySpan<uint> palettes)
    {
        Span<byte> hash = stackalloc byte[16];
        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        md5.AppendData(MemoryMarshal.AsBytes(frames));
        md5.AppendData(MemoryMarshal.AsBytes(palettes));
        md5.GetHashAndReset(hash);
        return MemoryMarshal.Read<UInt128>(hash);
    }

    private static PreviousPackException Full(string what) =>
        new($"the animation tables are full ({what}). Entries of removed art stay with --previous: convert once without --previous to pack everything anew");
}
