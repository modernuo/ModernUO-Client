using System.Runtime.InteropServices;
using MUOC.Assets;
using MUOC.IO;
using MUOC.Utility;
using Uo.Pack;
using LoaderDir = MUOC.Assets.AnimationsLoader.AnimationDirection;

namespace Uo.Converter;

/// <summary>
/// A private UOFileManager with a loaded AnimationsLoader, for index lookups and the serial verification decode
/// (frame decoding during conversion uses the managed port, AnimConvert.ReadFrames). Bodyconv.def is applied as the body
/// import choices resolve it (BodyPlan); a null plan installs no conversion at all (each body's own art).
/// </summary>
public sealed class AnimWorker : IDisposable
{
    public readonly UOFileManager Fm;
    public AnimationsLoader Loader => Fm.Animations;

    public AnimWorker(UOFileManager main, BodyPlan? plan)
    {
        Fm = new UOFileManager(main.Version, main.BasePath, main.OverrideMap);
        Fm.Animations.Load();
        if (plan == null) return;
        Fm.Animations.SetBodyConv(plan.Conv);
        foreach (var (id, mt) in plan.MobTypes) Fm.Animations.SetMobType(id, mt.Type, mt.Flags);
    }

    public void Dispose() => Fm.Dispose();
}

public static class AnimConvert
{
    public sealed record Stats(int Bodies, int WithFrames, int Aliased, int UopBodies, int DirRecords, int UniqueDirs, int Frames, int Packed, int ContentDupes,
        int Pages, double Occupancy, long Bytes, long BytesStored, double DecodeSeconds, int DamagedBlocks, string Extra);

    /// <summary>Bodies scanned: ClassicUO's initial index size; raised to cover every id named in the def files.</summary>
    public const int MinBodyCount = 2048;

    /// <summary>--bodies: only these bodies get frames (the body table still covers every body).</summary>
    public static HashSet<int>? Bodies;

    /// <summary>What GetIndices returns for one body, plus the Bodyconv.def details it does not expose.</summary>
    public sealed class BodyMeta
    {
        public int Body;
        public bool Uop;
        public int FileIndex;
        public AnimType Type;
        public uint Flags;
        public LoaderDir[] Idx = [];
        public ushort SourceBody;
        public sbyte MountHeight;
        /// <summary>
        /// Converted MUL bodies: the body whose AnimationSequence.uop group replacements apply, which is the converted
        /// target (owner, 2026-10-31: daemon 9 drawn as anim2 body 7 follows 7's action list); -1 = none.
        /// </summary>
        public int SeqBody = -1;
    }

    /// <summary>A distinct block of client data: one stored direction of one action in one file.</summary>
    public readonly record struct DirKey(bool Uop, int FileIndex, uint Position, uint Size, int Dir, bool Equip);

    public sealed class DirJob
    {
        public DirKey Key;
        public BodyMeta Meta = null!;
        public int Action; // UOP: the replaced group; MUL: the action
        public int Dir;
    }

    private sealed class DecodedFrame
    {
        public short CenterX, CenterY, W, H;
        public SpriteImage? Img;
        public CellKey Key;
        // --anim-format indexed8: trimmed palette indices, the canonical palette (entry 0 = transparent) and its source.
        public byte[]? Indices;
        public ushort[]? Palette, SourcePalette;
        public bool PaletteOverflow;
        public int Merged;
    }

    private static IEnumerable<int> DefIds(UOFileManager fm, string name)
    {
        var p = fm.GetUOFilePath(name);
        if (!File.Exists(p)) yield break;
        foreach (var line in File.ReadLines(p))
        {
            var t = line.TrimStart();
            int n = 0;
            while (n < t.Length && char.IsDigit(t[n])) n++;
            if (n > 0 && int.TryParse(t.AsSpan(0, n), out var id)) yield return id;
        }
    }

    public static int BodyCount(UOFileManager fm)
    {
        int max = MinBodyCount - 1;
        foreach (var f in new[] { "mobtypes.txt", "Bodyconv.def", "Body.def", "Corpse.def" })
            foreach (var id in DefIds(fm, f)) if (id < 0x10000) max = Math.Max(max, id);
        return max + 1;
    }

    public static BodyMeta Meta(AnimationsLoader l, ClientVersion version, int body, BodyPlan plan) =>
        Meta(l, version, body, plan.Conv, plan.Choices.TargetSequences);

    /// <param name="targetSequence">bodies.json "sequences": "target": a converted MUL body follows its target's AnimationSequence.</param>
    public static BodyMeta Meta(AnimationsLoader l, ClientVersion version, int body, Dictionary<int, (int FileIndex, ushort Graphic, sbyte MountHeight)> conv, bool targetSequence)
    {
        ushort hue = 0;
        AnimationFlags flags = 0;
        var idx = l.GetIndices(version, (ushort)body, ref hue, ref flags, out int fileIndex, out var type);
        var m = new BodyMeta
        {
            Body = body, Uop = (flags & AnimationFlags.UseUopAnimation) != 0, FileIndex = fileIndex, Type = (AnimType)type,
            Flags = (uint)flags, Idx = idx.ToArray(), SourceBody = (ushort)body,
        };
        if (!m.Uop && conv.TryGetValue(body, out var c))
        {
            if (c.FileIndex != fileIndex) throw new InvalidOperationException($"body {body}: Bodyconv port says anim{c.FileIndex + 1}, loader says {fileIndex + 1}");
            m.SourceBody = c.Graphic;
            m.MountHeight = c.MountHeight;
            if (targetSequence && c.FileIndex > 0 && l.HasUopGroups(c.Graphic)) m.SeqBody = c.Graphic;
        }
        return m;
    }

    /// <summary>Stored data of (action, stored dir) for a body, as Animations.GetAnimationFrames picks it; null when there is none.</summary>
    public static DirJob? Job(AnimationsLoader l, BodyMeta m, int action, int dir)
    {
        if (m.Idx.Length == 0) return null;
        if (m.Uop)
        {
            byte g = (byte)action;
            l.ReplaceUopGroup((ushort)m.Body, ref g);
            if (g >= m.Idx.Length) return null;
            var e = m.Idx[g];
            if (e.Position == 0 && e.Size == 0) return null;
            return new DirJob { Key = new DirKey(true, m.FileIndex, e.Position, e.Size, dir, m.Type == AnimType.Equipment), Meta = m, Action = g, Dir = dir };
        }
        int group = SequenceGroup(l, m, action, dir);
        int i = group * AnimationsLoader.MAX_DIRECTIONS + dir;
        if (i >= m.Idx.Length) return null;
        var d = m.Idx[i];
        if (d.Position == uint.MaxValue || d.Size == uint.MaxValue || d.Size == 0 || (d.Position == 0 && d.Size == 0)) return null;
        return new DirJob { Key = new DirKey(false, m.FileIndex, d.Position, d.Size, 0, false), Meta = m, Action = group, Dir = dir };
    }

    /// <summary>
    /// The stored MUL group drawn for <paramref name="action"/> in stored direction <paramref name="dir"/>: the converted
    /// target's AnimationSequence replacement, else the action. Checked per direction: a replacement is applied to a
    /// direction only when that direction of the replacement group decodes to visible frames in the drawn file, else that
    /// direction keeps the action's own group. The sequence entries describe the target's UOP group layout; some point
    /// past the MUL groups (giant spider 28 as anim2 5 would walk with group 22 of 22 and draw nothing), and a custom
    /// replacement may be populated in only some directions.
    /// </summary>
    public static int SequenceGroup(AnimationsLoader l, BodyMeta m, int action, int dir)
    {
        if (m.SeqBody < 0 || action >= AnimationsLoader.MAX_ACTIONS) return action;
        byte g = (byte)action;
        l.ReplaceUopGroup((ushort)m.SeqBody, ref g);
        return g == action || MulDirVisible(l.FileManager, m, g, dir) ? g : action;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(int, uint, uint), bool> _dirVisible = new();

    /// <summary>Whether stored direction <paramref name="dir"/> of MUL group <paramref name="group"/> has an index entry and decodes to a visible pixel.</summary>
    public static bool MulDirVisible(UOFileManager fm, BodyMeta m, int group, int dir)
    {
        int i = group * AnimationsLoader.MAX_DIRECTIONS + dir;
        if (i >= m.Idx.Length) return false;
        var e = m.Idx[i];
        if (e.Position == uint.MaxValue || e.Size == uint.MaxValue || e.Size == 0 || (e.Position == 0 && e.Size == 0)) return false;
        return _dirVisible.GetOrAdd((m.FileIndex, e.Position, e.Size), _ =>
            BodyPlan.Visible(ReadFrames(fm, new DirJob { Key = new DirKey(false, m.FileIndex, e.Position, e.Size, 0, false), Meta = m, Action = group, Dir = dir })));
    }

    public static bool MulGroupHasFrames(BodyMeta m, int group)
    {
        for (int d = 0; d < AnimationsLoader.MAX_DIRECTIONS; d++)
        {
            int i = group * AnimationsLoader.MAX_DIRECTIONS + d;
            if (i >= m.Idx.Length) return false;
            var e = m.Idx[i];
            if (!(e.Position == uint.MaxValue || e.Size == uint.MaxValue || e.Size == 0 || (e.Position == 0 && e.Size == 0))) return true;
        }
        return false;
    }

    /// <summary>
    /// Decodes one stored direction with the ClassicUO loader (the same calls Animations.GetAnimationFrames makes).
    /// The loader is not safe to call from several threads (see ReadFrames), so this is for serial use (verification).
    /// Blocks the port rejects as malformed are skipped, since the loader would crash or throw on them.
    /// </summary>
    public static Span<AnimationsLoader.FrameInfo> Read(AnimationsLoader l, DirJob j)
    {
        if (ReadFrames(l.FileManager, j) == null) return default;
        var m = j.Meta;
        if (m.Uop)
            return l.ReadUOPAnimationFrames((ushort)m.Body, (byte)j.Action, (byte)j.Dir, (AnimationGroupsType)m.Type, m.FileIndex, m.Idx[j.Action]);
        var e = m.Idx[j.Action * AnimationsLoader.MAX_DIRECTIONS + j.Dir];
        return l.ReadMULAnimationFrames(m.FileIndex, new LoaderDir { Position = e.Position, Size = e.Size });
    }

    /// <summary>Palette = the client's 256-entry 16-bit palette (MUL: per direction, shared; UOP: per frame); Uop = value 0 is transparent.</summary>
    public sealed record RawFrame(short CenterX, short CenterY, short W, short H, uint[]? Pixels, ushort[]? Palette = null, bool Uop = false)
    {
        /// <summary>Pixels redrawn in the closest other colour because the frame uses more colours than an Indexed8 page holds.</summary>
        public int Merged { get; init; }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(bool, int), Microsoft.Win32.SafeHandles.SafeFileHandle?> Handles = new();
    /// <summary>Blocks that are left out, by the reason; every reader of a block finds the same one.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<DirKey, string> Damaged = new();

    private static string FileName(DirKey k) => k.Uop ? $"AnimationFrame{k.FileIndex + 1}.uop" : $"anim{(k.FileIndex == 0 ? "" : (k.FileIndex + 1).ToString())}.mul";

    private static string Describe(DirJob j) => $"body {j.Meta.Body} action {j.Action} direction {j.Dir}";

    /// <summary>
    /// Port of ReadUOPAnimationFrames / ReadMULAnimationFrames + ReadSpriteData, with StackDataReader semantics (reads
    /// past the end return 0 and do not advance), so the output is bit-identical to the loader's. The loader itself
    /// cannot run on parallel workers: MUL reads take Unsafe.AsPointer of an unpinned array (a GC on another thread can
    /// move it mid-read), and concurrent calls into the native zlib crash. It also trusts the data, and a few Bodyconv
    /// targets in anim2/anim3 are malformed (offset tables past the end, runs outside the frame). Those return null and
    /// are treated as empty.
    /// </summary>
    public static RawFrame[]? ReadFrames(UOFileManager fm, DirJob j)
    {
        var m = j.Meta;
        var e = m.Uop ? m.Idx[j.Action] : m.Idx[j.Action * AnimationsLoader.MAX_DIRECTIONS + j.Dir];
        if (e.Position == 0 && e.Size == 0) return [];
        if (!m.Uop && (e.Position == uint.MaxValue || e.Size == uint.MaxValue || e.Size == 0)) return [];
        RenderPoseDecodeBudget.Begin(e.Size, m.Uop ? e.UncompressedSize : 0, m.Body, j.Action, j.Dir);
        var fh = Handles.GetOrAdd((m.Uop, m.FileIndex), k =>
        {
            var p = k.Item1 ? fm.GetUOFilePath($"AnimationFrame{k.Item2 + 1}.uop") : fm.GetUOFilePath("anim" + (k.Item2 == 0 ? "" : (k.Item2 + 1).ToString()) + ".mul");
            return File.Exists(p) ? File.OpenHandle(p) : null;
        });
        if (fh == null) return m.Uop ? null : [];
        if (e.Position + (long)e.Size > RandomAccess.GetLength(fh))
        {
            Damaged[j.Key] = $"the index points past the end of the file (byte {e.Position} + {e.Size} of {RandomAccess.GetLength(fh)})";
            return m.Uop ? null : [];
        }
        var b = new byte[e.Size];
        RandomAccess.Read(fh, b, e.Position);
        try
        {
            return m.Uop ? ParseUop(b, e, j.Dir, m.Type) : ParseMul(b);
        }
        catch (Exception ex) when (ex is InvalidDataException or IndexOutOfRangeException or ArgumentOutOfRangeException or DivideByZeroException)
        {
            Damaged[j.Key] = ex is InvalidDataException ? ex.Message : "an offset points outside its data";
            return null;
        }
    }

    private static RawFrame[] ParseMul(byte[] b)
    {
        if (b.Length < 516) throw new InvalidDataException($"it holds {b.Length} bytes; a palette and frame count need 516");
        var r = new Reader(b, 512);
        var palette = MemoryMarshal.Cast<byte, ushort>(b.AsSpan(0, 512)).ToArray();
        bool fit = ConvertOptions.AnimIndexed && FrameColours.CanExceed(palette, zeroIsTransparent: false);
        uint fc = r.U32();
        RenderPoseDecodeBudget.Count(fc);
        if (516 + 4L * fc > b.Length) throw new InvalidDataException($"it claims {fc} frames in {b.Length} bytes");
        var res = new RawFrame[fc];
        for (int i = 0; i < fc; i++)
        {
            long start = 512 + (long)System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(516 + 4 * i));
            if (start + 8 > b.Length) throw new InvalidDataException($"frame {i} starts at byte {start} of {b.Length}");
            r.Pos = (int)start;
            res[i] = ReadSprite(ref r, palette, alphaCheck: false, fit) ?? throw new InvalidDataException($"frame {i} draws outside its own size");
        }
        return res;
    }

    private static RawFrame[] ParseUop(byte[] b, LoaderDir e, int dir, AnimType type)
    {
        if (e.CompressionType >= CompressionType.Zlib)
        {
            // zlib cannot shrink data more than about 1032 times
            if (e.UncompressedSize > b.Length * 1032L + 1024) throw new InvalidDataException($"it claims to unpack from {b.Length} to {e.UncompressedSize} bytes");
            var d = new byte[e.UncompressedSize];
            using (var z = new System.IO.Compression.ZLibStream(new MemoryStream(b), System.IO.Compression.CompressionMode.Decompress))
                if (z.ReadAtLeast(d, d.Length, throwOnEndOfStream: false) != d.Length) throw new InvalidDataException("it unpacks to less than its stated size");
            if (e.CompressionType == CompressionType.ZlibBwt)
            {
                RenderPoseDecodeBudget.Bwt(d);
                d = BwtDecompress.Decompress(d);
            }
            b = d;
        }
        var r = new Reader(b, 32);
        int fc = (int)r.U32();
        RenderPoseDecodeBudget.Count(fc, allDirections: true);
        r.Pos = (int)r.U32();
        var list = new List<(int Pos, uint PixelOffset, int FrameId)>();
        int last = 1;
        for (int i = 0; i < fc; i++)
        {
            int start = r.Pos;
            r.U16();
            int frameId = r.U16();
            r.U32(); r.U32();
            uint pixelOffset = r.U32();
            RenderPoseDecodeBudget.Count((long)list.Count + Math.Max(1, frameId - last), allDirections: true);
            while (frameId - last > 1) list.Add((0, 0, ++last)); // missing frames stay empty
            list.Add((start, pixelOffset, frameId));
            last = frameId;
        }
        int real = (int)Math.Round(list.Count / (float)AnimationsLoader.MAX_DIRECTIONS);
        if (type == AnimType.Equipment) real = Math.Max(10, real);
        RenderPoseDecodeBudget.Count(real);
        var res = new RawFrame[real];
        for (int i = 0; i < real; i++) res[i] = new RawFrame(0, 0, 0, 0, null);
        foreach (var f in list)
        {
            int fd = (f.FrameId - 1) / real;
            if (fd < dir) continue;
            if (fd > dir) break;
            int idx = (f.FrameId - 1) % real;
            if (f.Pos == 0) continue;
            r.Pos = (int)(f.Pos + f.PixelOffset);
            var palette = MemoryMarshal.Cast<byte, ushort>(b.AsSpan(r.Pos, 512)).ToArray();
            r.Pos += 512;
            bool fit = ConvertOptions.AnimIndexed && FrameColours.CanExceed(palette, zeroIsTransparent: true);
            res[idx] = ReadSprite(ref r, palette, alphaCheck: true, fit) ?? throw new InvalidDataException($"frame {f.FrameId} draws outside its own size");
        }
        return res;
    }

    private static RawFrame? ReadSprite(ref Reader r, ushort[] palette, bool alphaCheck, bool fit)
    {
        short cx = (short)r.U16(), cy = (short)r.U16(), w = (short)r.U16(), h = (short)r.U16();
        if (w <= 0 || h <= 0) return new RawFrame(cx, cy, w, h, null, palette, alphaCheck);
        RenderPoseDecodeBudget.Frame(w, h);
        if (w * h > MaxFramePixels) throw new InvalidDataException($"a frame claims to be {w}x{h} pixels");
        var px = new uint[w * h];
        uint header = r.U32();
        while (header != 0x7FFF7FFF && r.Pos < r.Len)
        {
            int run = (int)(header & 0x0FFF);
            int x = (int)((header >> 22) & 0x03FF), y = (int)((header >> 12) & 0x3FF);
            if ((x & 0x0200) > 0) x |= unchecked((int)0xFFFFFE00);
            if ((y & 0x0200) > 0) y |= unchecked((int)0xFFFFFE00);
            long block = (long)(y + cy + h) * w + x + cx;
            if (run > 0 && (block < 0 || block + run > px.Length)) return null;
            for (int k = 0; k < run; k++)
            {
                ushort v = palette[r.U8()];
                px[block + k] = !alphaCheck || v != 0 ? HuesHelper.Color16To32(v) | 0xFF000000 : 0;
            }
            int before = r.Pos;
            header = r.U32();
            if (r.Pos == before && r.Pos < r.Len) return null; // the loader would spin here forever
        }
        return new RawFrame(cx, cy, w, h, px, palette, alphaCheck) { Merged = fit ? FrameColours.Fit(px) : 0 };
    }

    /// <summary>Runs address 1024 pixels each way, so a real frame stays far below this.</summary>
    private const int MaxFramePixels = 4096 * 4096;

    /// <summary>StackDataReader semantics: reads past the end return 0 and leave the position unchanged.</summary>
    private struct Reader(byte[] b, int pos)
    {
        public int Pos = pos;
        public readonly int Len => b.Length;
        public byte U8() => Pos < 0 || Pos + 1 > b.Length ? (byte)0 : b[Pos++];
        public ushort U16() { if (Pos < 0 || Pos + 2 > b.Length) return 0; Pos += 2; return System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(Pos - 2)); }
        public uint U32() { if (Pos < 0 || Pos + 4 > b.Length) return 0; Pos += 4; return System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(Pos - 4)); }
    }

    // Body.def chain, as Animations.GetAnimationFrames walks it (only while the body is a plain anim.mul body).
    private static (ushort Body, ushort Hue) LiveChain(AnimationsLoader l, int body, Func<int, bool> plain)
    {
        ushort id = (ushort)body, hue = 0;
        for (int guard = 0; plain(id) && guard < 16; guard++)
            if (!l.ReplaceBody(ref id, ref hue)) break;
        return id == body && hue == 0 ? (AnimConst.NoBody, (ushort)0) : (id, hue);
    }

    /// <summary>
    /// One Corpse.def hop as the loader reads it: the target and hue, (<paramref name="id"/>, hue) for an explicit
    /// self-target (a line mapping the body to itself, usually to hue it), null when the body has no line. Presence comes
    /// from the loader's table (<see cref="AnimationsLoader.TryGetCorpseDef"/>), not from a hue sentinel, so a
    /// self-target with hue 0xFFFF is still a self-target.
    /// </summary>
    public static (ushort Body, ushort Hue)? CorpseHop(AnimationsLoader l, ushort id) =>
        l.TryGetCorpseDef(id, out var b, out var hue) ? (b, hue) : null;

    /// <summary>
    /// Whether body <paramref name="x"/> stores no frames: an addition the plan draws as its Body.def stand-in (the
    /// client draws the alias only), unless its corpse explicitly needs its own frames (a Corpse.def self-target).
    /// </summary>
    public static bool DropsFrames(int x, Func<int, bool> standIn, Func<int, bool> plain, Func<ushort, (ushort Body, ushort Hue)?> corpseHop, Func<int, (ushort Body, ushort Hue)> live)
    {
        if (!standIn(x)) return false;
        var a = live(x).Body;
        if (a == AnimConst.NoBody || a == x) return false;
        return !(plain(x) && corpseHop((ushort)x) is { } h && h.Body == x);
    }

    /// <summary>
    /// The effective corpse target of <paramref name="body"/>, as the pack stores it for the client's single-hop lookup
    /// (AnimationsLoader.ResolveBody): Corpse.def hops are followed while the body is a plain anim.mul body (as the
    /// loader does), and a body that stores no frames (<paramref name="drop"/>) continues to its live stand-in, so a
    /// chain such as Corpse.def <c>43 {191}</c> with t2a's frame-less 191 ends at 191's stand-in 228. An explicit
    /// self-target ends the walk at that body with its hue. Absent mapping and no hops: (NoBody, 0) = the body's own
    /// frames. A cycle throws.
    /// </summary>
    public static (ushort Body, ushort Hue) CorpseTarget(int body, Func<int, bool> plain, Func<ushort, (ushort Body, ushort Hue)?> corpseHop,
        Func<int, bool> drop, Func<int, (ushort Body, ushort Hue)> live)
    {
        ushort cur = (ushort)body, hue = 0;
        var path = new List<int> { body };
        while (true)
        {
            if (plain(cur) && corpseHop(cur) is { } h)
            {
                if (h.Body == cur) { hue = h.Hue; break; } // explicit self-target: its own frames, with its hue
                (cur, hue) = h;
            }
            else if (drop(cur))
            {
                (cur, hue) = live(cur);
            }
            else break;
            if (path.Contains(cur))
                throw new BodyChoicesException($"body {body}: its corpse target never ends: {string.Join(" -> ", path)} -> {cur} (Corpse.def lines and Body.def stand-ins form a cycle)");
            path.Add(cur);
        }
        return cur == body && hue == 0 ? (AnimConst.NoBody, (ushort)0) : (cur, hue);
    }

    /// <summary>
    /// The live (Body.def) and corpse targets of a body, and whether its frames are dropped (<see cref="DropsFrames"/>).
    /// The corpse target is the effective one (<see cref="CorpseTarget"/>): it follows Corpse.def, and through bodies
    /// that store no frames to their live stand-in (t2a 191-195: the corpse of 192 is drawn as 228's death frames).
    /// </summary>
    public static (ushort Alias, ushort AliasHue, ushort Corpse, ushort CorpseHue, bool DropFrames) Targets(AnimationsLoader l, int body, Func<int, bool> standIn, Func<int, BodyMeta> meta)
    {
        bool Plain(int id) { var m = meta(id); return !m.Uop && m.FileIndex == 0; }
        (ushort, ushort) Live(int id) => LiveChain(l, id, Plain);
        (ushort, ushort)? Hop(ushort id) => CorpseHop(l, id);
        bool Drop(int id) => DropsFrames(id, standIn, Plain, Hop, Live);
        var (ab, ah) = Live(body);
        var (cb, ch) = CorpseTarget(body, Plain, Hop, Drop, Live);
        return (ab, ah, cb, ch, Drop(body));
    }

    /// <summary>
    /// Stores <paramref name="seat"/> in the entry: the value in MountShift and the absolute bit in Flags, over the mobtypes
    /// flags with that pack-only bit cleared.
    /// </summary>
    public static void SetMountSeat(ref AnimBodyEntry e, uint mobFlags, MountSeat seat)
    {
        e.Flags = (mobFlags & ~AnimBodyEntry.MountAbsoluteFlag) | (seat.Absolute ? AnimBodyEntry.MountAbsoluteFlag : 0);
        e.MountShift = seat.Value;
    }

    /// <summary>One Body.def hop (null = none), as the loader reads it.</summary>
    public static ushort? BodyDefNext(AnimationsLoader l, ushort id)
    {
        ushort b = id, hue = 0;
        return l.ReplaceBody(ref b, ref hue) ? b : null;
    }

    /// <param name="previous">The pack of the release before: frames it holds keep their page, position and palette, its
    /// pages are copied, new frames go on new pages, and its table numbers stay (<see cref="AnimTables"/>).</param>
    public static Stats Run(UOFileManager fm, string outDir, BodyPlan plan, PreviousAnims? previous = null)
    {
        var dir = Path.Combine(outDir, "anim");
        // Stale pages from a previous run: delete the files written here (all *.bin, plus crashed-writer temps), never
        // the folder, which in a test pack may hold hard links from a published pack (deleting a link keeps the source).
        PackOutputFiles.DeleteFiles(dir, "*.bin");
        PackOutputFiles.DeleteFiles(dir, ReplacingFile.TempPattern);
        Directory.CreateDirectory(dir);
        long copiedBytes = 0;
        if (previous != null)
            Parallel.For(0, previous.PageCount, ConvertOptions.Par, p =>
            {
                var page = PackConst.PagePath(dir, p);
                ReplacingFile.Copy(PackConst.PagePath(previous.Dir, p), page);
                Interlocked.Add(ref copiedBytes, new FileInfo(page).Length);
            });
        int bodyCount = plan.BodyCount;
        var conv = plan.Conv;
        Console.WriteLine($"  bodies: {plan}");
        foreach (var line in plan.Describe()) Console.WriteLine($"  bodies: {line}");
        using var main = new AnimWorker(fm, plan);
        var l = main.Loader;
        var metas = new Dictionary<int, BodyMeta>();
        var standIns = plan.StandInIds.ToHashSet();
        BodyMeta MetaOf(int b) => metas.TryGetValue(b, out var m) ? m : metas[b] = Meta(l, fm.Version, b, plan);

        // Phase A (serial, cheap): body metadata and the distinct client blocks, in body/action/dir order.
        var bodies = new AnimBodyEntry[bodyCount];
        var bodyDirs = new int[bodyCount][];   // per body: (action * 5 + stored dir) -> unique dir job, -1 = none
        var jobs = new List<DirJob>();
        var jobOf = new Dictionary<DirKey, int>();
        int dirRecords = 0, withFrames = 0, aliased = 0, uopBodies = 0;
        var baseline = plan.MountBaseline();
        var mountOffsets = BodyPlan.MountOffsets.FromTileData(fm);
        if (mountOffsets.Conflicts.Count > 0) Console.WriteLine($"  warning: Mounts table items disagree on the rider offset of bodies {string.Join(" ", mountOffsets.Conflicts)}; their stand-in shifts use the mount-height rule");
        for (int b = 0; b < bodyCount; b++)
        {
            var m = MetaOf(b);
            var (ab, ah, cb, ch, dropFrames) = Targets(l, b, standIns.Contains, MetaOf);
            bodies[b] = new AnimBodyEntry
            {
                Type = m.Type, Source = AnimSource.None, SourceBody = m.SourceBody, MountHeight = m.MountHeight,
                AliasBody = ab, AliasHue = ah, CorpseBody = cb, CorpseHue = ch,
            };
            SetMountSeat(ref bodies[b], m.Flags, plan.RiderSeat(b, baseline, id => MetaOf(id).Uop, id => BodyDefNext(l, id), mountOffsets));
            if (ab != AnimConst.NoBody) aliased++;
            if (Bodies != null && !Bodies.Contains(b)) continue;
            if (dropFrames) continue;
            int actions = m.Uop ? AnimConst.MaxActions : m.Idx.Length / AnimationsLoader.MAX_DIRECTIONS;
            var map = new int[actions * AnimConst.StoredDirections];
            int last = -1;
            for (int a = 0; a < actions; a++)
                for (int d = 0; d < AnimConst.StoredDirections; d++)
                {
                    var j = Job(l, m, a, d);
                    int ji = -1;
                    if (j != null && !jobOf.TryGetValue(j.Key, out ji)) { ji = jobs.Count; jobOf[j.Key] = ji; jobs.Add(j); }
                    map[a * AnimConst.StoredDirections + d] = ji;
                    if (ji >= 0) last = a;
                }
            if (last < 0) continue;
            bodyDirs[b] = map;
            bodies[b].ActionCount = (ushort)(last + 1);
            bodies[b].Source = (byte)((m.Uop ? AnimSource.Uop : 0) | m.FileIndex);
            dirRecords += (last + 1) * AnimConst.Directions;
            withFrames++;
            if (m.Uop) uopBodies++;
        }

        ReportBodies(l, plan, metas, bodies);
        Damaged.Clear();
        _usage = Survey(fm, jobs);

        // Phase B: decode distinct blocks in parallel batches; pack serially in job order (streaming atlas).
        var atlas = new StreamingAtlas(dir, previous?.PageCount ?? 0);
        var tables = new AnimTables(previous);
        var jobFrames = new AnimFrameEntry[jobs.Count][];
        var jobPalettes = new uint[jobs.Count][];
        var byKey = new Dictionary<CellKey, (SpriteEntry E, uint Pal)>();
        int packed = 0, dupes = 0, kept = 0;
        bool indexed = ConvertOptions.AnimIndexed;
        var srcPalIds = new HashSet<ushort[]>(PaletteComparer.Instance);
        long srcPalInstances = 0, overflow = 0;
        int mergedFrames = 0, mergedMax = 0;
        var mergedBodies = new List<string>();
        var decodeSw = new System.Diagnostics.Stopwatch();
        int batch = ConvertOptions.Threads * 24;
        for (int start = 0; start < jobs.Count; start += batch)
        {
            int n = Math.Min(batch, jobs.Count - start);
            var decoded = new DecodedFrame[n][];
            decodeSw.Start();
            Parallel.For(0, n, ConvertOptions.Par, k => decoded[k] = Decode(fm, jobs[start + k]));
            decodeSw.Stop();
            for (int k = 0; k < n; k++)
            {
                var run = jobFrames[start + k] = new AnimFrameEntry[decoded[k].Length];
                var runPalettes = jobPalettes[start + k] = new uint[run.Length];
                ushort[]? lastSrc = null;
                for (int i = 0; i < run.Length; i++)
                {
                    var f = decoded[k][i];
                    var e = SpriteEntry.Absent;
                    uint pal = uint.MaxValue;
                    if (f.Img != null)
                    {
                        if (indexed && f.SourcePalette != lastSrc)
                        {
                            // MUL frames of one direction share one palette array; UOP frames each carry their own.
                            lastSrc = f.SourcePalette;
                            srcPalInstances++;
                            srcPalIds.Add(f.SourcePalette!);
                        }
                        if (byKey.TryGetValue(f.Key, out var hit)) { e = hit.E; pal = hit.Pal; dupes++; }
                        else if (previous != null && previous.TryFind(f.Key, out e, out pal))
                        {
                            byKey[f.Key] = (e, pal);
                            kept++;
                        }
                        else
                        {
                            if (indexed)
                            {
                                pal = tables.Palette(f.Palette!);
                                if (f.PaletteOverflow) overflow++;
                            }
                            e = atlas.Add(f.Img, f.Indices, f.Palette);
                            byKey[f.Key] = (e, pal);
                            packed++;
                        }
                    }
                    if (f.Merged > 0)
                    {
                        mergedFrames++;
                        mergedMax = Math.Max(mergedMax, f.Merged);
                        mergedBodies.Add($"{jobs[start + k].Meta.Body} ({FileName(jobs[start + k].Key)})");
                    }
                    runPalettes[i] = pal;
                    e.OrigW = (ushort)Math.Max((short)0, f.W);
                    e.OrigH = (ushort)Math.Max((short)0, f.H);
                    run[i] = new AnimFrameEntry { Sprite = e, CenterX = f.CenterX, CenterY = f.CenterY };
                }
            }
            atlas.FlushClosed();
        }
        atlas.Finish();
        if (mergedFrames > 0)
            Console.WriteLine($"  colours: {mergedFrames} frames use all 256 colours of their palette and the pack holds 255 beside transparency, so their two closest colours became one (at most {mergedMax} pixels of a frame); bodies {string.Join(", ", mergedBodies.Distinct())}");
        int damaged = 0;
        for (int k = 0; k < jobs.Count; k++)
        {
            if (!Damaged.TryGetValue(jobs[k].Key, out var reason)) continue;
            damaged++;
            DataProblems.Report(FileName(jobs[k].Key), Describe(jobs[k]), reason, k);
        }

        // Phase C: dir records (8 per action; the 3 mirrored directions point at their stored direction's frames). The
        // walk meets the jobs in the order Phase A numbered them, so without a previous pack the frames are in job order.
        Span<(uint First, int Count)> stored = stackalloc (uint, int)[AnimConst.StoredDirections];
        for (int b = 0; b < bodyCount; b++)
        {
            if (bodyDirs[b] == null) continue;
            var dirs = new AnimDirEntry[bodies[b].ActionCount * AnimConst.Directions];
            for (int a = 0; a < bodies[b].ActionCount; a++)
            {
                for (int sd = 0; sd < AnimConst.StoredDirections; sd++)
                {
                    int ji = bodyDirs[b][a * AnimConst.StoredDirections + sd];
                    stored[sd] = ji >= 0 ? (tables.Frames(b, a, sd, ji, jobFrames[ji], jobPalettes[ji]), jobFrames[ji].Length) : (0, 0);
                }
                for (int d = 0; d < AnimConst.Directions; d++)
                {
                    var (sd, mirrored) = AnimConst.MapDirection(d);
                    dirs[a * AnimConst.Directions + d] = new AnimDirEntry
                    {
                        FirstFrame = stored[sd].First, FrameCount = (ushort)stored[sd].Count, StoredDir = sd, Flags = mirrored ? AnimDirFlags.Mirrored : 0,
                    };
                }
            }
            bodies[b].FirstDir = tables.BodyDirs(b, dirs);
        }
        var frameArr = tables.FrameTable();
        AnimTableFile.Write(Path.Combine(dir, AnimTableFile.FileName), bodies, tables.DirTable(), frameArr);
        AnimDataFile.Write(Path.Combine(dir, AnimDataFile.FileName), AnimData(fm));
        string extra = $"page {atlas.Size}px x{atlas.Mips} mips, sprite texels / page texels {atlas.SpriteFill:P1}";
        if (indexed)
        {
            var flat = tables.PaletteTable();
            var palPath = Path.Combine(dir, AnimPaletteFile.FileName);
            AnimPaletteFile.Write(palPath, tables.FramePalettes(), flat);
            extra += $"; indexed8: source palettes {srcPalInstances} ({srcPalIds.Count} distinct by content), canonical after dedupe {tables.PaletteCount}, overflow (>255 colours) {overflow}, " +
                     $"palettes.bin {new FileInfo(palPath).Length} B ({flat.Length * 2} B palettes); mips sidecar raw {atlas.MipBytes} B, file {atlas.MipBytesStored} B; " +
                     $"self-check vs B5G5R5A1 mip0: {atlas.IndexedMismatch} mismatching texels";
        }
        if (previous != null)
            extra += $"; previous pack: {kept} distinct frames kept, {packed} new, {previous.PageCount} pages copied, {atlas.PageCount - previous.PageCount} new (occupancy is of the new pages)";
        return new Stats(bodyCount, withFrames, aliased, uopBodies, dirRecords, jobs.Count, frameArr.Length, packed, dupes,
            atlas.PageCount, atlas.Occupancy, atlas.PageBytes, atlas.PageBytesStored + copiedBytes, decodeSw.Elapsed.TotalSeconds, damaged, extra);
    }

    /// <summary>Console notes: converted bodies whose drawn groups follow their target's AnimationSequence, and a ModernUO bodyTable.cfg line per extra.</summary>
    private static void ReportBodies(AnimationsLoader l, BodyPlan plan, Dictionary<int, BodyMeta> metas, AnimBodyEntry[] bodies)
    {
        var seq = new List<string>();
        int replaced = 0, hidden = 0, skipped = 0, partial = 0;
        foreach (var (b, m) in metas.OrderBy(kv => kv.Key))
        {
            if (m.SeqBody < 0 || m.Uop || !plan.Choices.TargetSequences) continue;
            int actions = m.Idx.Length / AnimationsLoader.MAX_DIRECTIONS;
            var diffs = new List<string>();
            for (int a = 0; a < actions; a++)
            {
                byte raw = (byte)a;
                l.ReplaceUopGroup((ushort)m.SeqBody, ref raw);
                if (raw == a) continue;
                int applied = 0;
                for (int d = 0; d < AnimationsLoader.MAX_DIRECTIONS; d++)
                    if (SequenceGroup(l, m, a, d) != a) applied++;
                if (applied == 0) { skipped++; diffs.Add($"{a}->{raw}(empty, kept {a})"); continue; }
                // '*': the stored group a has frames of its own, which the replacement hides; '/n': applied in n of 5 directions
                bool own = MulGroupHasFrames(m, a);
                replaced++;
                if (own) hidden++;
                if (applied < AnimationsLoader.MAX_DIRECTIONS) partial++;
                diffs.Add($"{a}->{raw}{(own ? "*" : "")}{(applied < AnimationsLoader.MAX_DIRECTIONS ? $"/{applied}" : "")}");
            }
            if (diffs.Count > 0) seq.Add($"{b} (anim{m.FileIndex + 1}:{m.SourceBody}: {string.Join(" ", diffs)})");
        }
        if (plan.Choices.TargetSequences)
            Console.WriteLine($"  bodies: {seq.Count} converted bodies draw groups per their target's AnimationSequence ({replaced} replaced groups, {hidden} of them (*) had frames of their own, {partial} applied in only some directions (/n, the others keep their own group); {skipped} replacements to an empty group not applied): {string.Join(", ", seq)}");
        foreach (var x in plan.Choices.Extras)
        {
            var kind = bodies[x.Id].Type switch
            {
                AnimType.Monster => "Monster", AnimType.SeaMonster => "Sea", AnimType.Animal => "Animal", AnimType.Human => "Human",
                AnimType.Equipment => "Equipment", _ => "Empty",
            };
            Console.WriteLine($"  extra {x.Id} = {x.From} (type {bodies[x.Id].Type}, flags 0x{bodies[x.Id].Flags:X8}, mount height {bodies[x.Id].MountHeight}); ModernUO Data/bodyTable.cfg line: {x.Id}	{kind}");
        }
    }

    private static DecodedFrame[] Decode(UOFileManager fm, DirJob j)
    {
        var src = ReadFrames(fm, j) ?? [];
        var res = new DecodedFrame[src.Length];
        for (int i = 0; i < src.Length; i++)
        {
            res[i] = Frame(src[i].CenterX, src[i].CenterY, src[i].W, src[i].H, src[i].Pixels);
            res[i].Merged = src[i].Merged;
            if (ConvertOptions.AnimIndexed && res[i].Img != null) Index(res[i], src[i].Palette!, src[i].Uop, _usage![src[i].Palette!]);
        }
        return res;
    }

    /// <summary>The frames whose visible part no page can hold, refused all at once and before any page is written.</summary>
    private sealed class FrameSizes
    {
        private readonly int _max = ConvertOptions.AnimPageSize - 2 * PackConst.Gutter;
        private readonly SortedDictionary<int, string> _tooLarge = new();
        private int _side;

        public void Check(int job, DirJob j, RawFrame[] frames)
        {
            foreach (var f in frames)
            {
                if (f.W <= _max && f.H <= _max) continue; // the visible part is never larger than the frame
                if (Frame(f.CenterX, f.CenterY, f.W, f.H, f.Pixels).Img is not { } img || (img.W <= _max && img.H <= _max)) continue;
                lock (_tooLarge)
                {
                    _tooLarge.TryAdd(job, $"{Describe(j)} in {FileName(j.Key)}: {img.W}x{img.H}");
                    _side = Math.Max(_side, Math.Max(img.W, img.H));
                }
            }
        }

        public void ThrowIfAny()
        {
            if (_tooLarge.Count == 0) return;
            var page = System.Numerics.BitOperations.RoundUpToPowerOf2((uint)(_side + 2 * PackConst.Gutter));
            var lines = _tooLarge.Values.Take(20).Append(_tooLarge.Count > 20 ? $"and {_tooLarge.Count - 20} more" : "").Where(t => t.Length > 0);
            throw new InvalidDataException($"{_tooLarge.Count} animation directions have frames larger than the {_max}x{_max} pixels a page holds; make them smaller, or use --anim-page-size {page}:" +
                string.Concat(lines.Select(t => $"{Environment.NewLine}  {t}")));
        }
    }

    [ThreadStatic] private static byte[]? _lut;
    private static Dictionary<ushort[], ulong[]>? _usage;

    /// <summary>
    /// One decode of everything before packing: refuses frames too large for a page (<see cref="FrameSizes"/>), and is the
    /// Indexed8 pre-pass: for every distinct source palette (by content), the set of 15-bit colours any frame drawn with
    /// it actually uses. MUL palettes often hold 256 distinct colours and no transparent entry; dropping colours no
    /// frame uses frees index 0 for transparency while keeping one canonical palette per source palette.
    /// </summary>
    private static Dictionary<ushort[], ulong[]> Survey(UOFileManager fm, List<DirJob> jobs)
    {
        var map = new Dictionary<ushort[], ulong[]>(PaletteComparer.Instance);
        var sizes = new FrameSizes();
        Parallel.For(0, jobs.Count, ConvertOptions.Par, k =>
        {
            var local = new Dictionary<ushort[], ulong[]>(ReferenceEqualityComparer.Instance);
            var frames = ReadFrames(fm, jobs[k]) ?? [];
            sizes.Check(k, jobs[k], frames);
            if (!ConvertOptions.AnimIndexed) return;
            foreach (var f in frames)
            {
                if (f.Palette == null) continue;
                if (!local.TryGetValue(f.Palette, out var bits)) local[f.Palette] = bits = new ulong[0x8000 / 64];
                if (f.Pixels == null) continue;
                foreach (var p in f.Pixels)
                    if ((p >> 24) != 0) { int c = To16(p); bits[c >> 6] |= 1UL << (c & 63); }
            }
            lock (map)
                foreach (var (pal, bits) in local)
                {
                    if (!map.TryGetValue(pal, out var all)) { map[pal] = bits; continue; }
                    for (int i = 0; i < all.Length; i++) all[i] |= bits[i];
                }
        });
        sizes.ThrowIfAny();
        return map;
    }

    /// <summary>
    /// Canonical palette: entry 0 = transparent (0), then the source palette's distinct visible B5G5R5A1 colours that some
    /// frame drawn with that palette uses (see Survey), in order of first appearance (UOP value 0 is transparent and
    /// skipped). If that still exceeds 255 colours, the frame's own used colours are used instead.
    /// </summary>
    private static void Index(DecodedFrame d, ushort[] src, bool uop, ulong[] used)
    {
        var lut = _lut ??= new byte[0x8000];
        var img = d.Img!;
        var pal = new ushort[AnimPaletteFile.Entries];
        int n = 1;
        foreach (var v in src)
        {
            if (uop && v == 0) continue;
            int c = v & 0x7FFF;
            if (lut[c] != 0 || (used[c >> 6] & (1UL << (c & 63))) == 0) continue;
            if (n == 256) { n = -1; break; }
            lut[c] = (byte)n;
            pal[n++] = (ushort)(c | 0x8000);
        }
        if (n < 0)
        {
            for (int i = 1; i < 256; i++) lut[pal[i] & 0x7FFF] = 0;
            Array.Clear(pal);
            n = 1;
            d.PaletteOverflow = true;
            foreach (var p in img.Pixels)
            {
                if ((p >> 24) == 0) continue;
                int c = To16(p);
                if (lut[c] != 0) continue;
                if (n == 256) throw new InvalidOperationException("frame uses more than 255 colours");
                lut[c] = (byte)n;
                pal[n++] = (ushort)(c | 0x8000);
            }
        }
        var idx = new byte[img.Pixels.Length];
        for (int i = 0; i < idx.Length; i++)
        {
            uint p = img.Pixels[i];
            if ((p >> 24) == 0) continue;
            byte b = lut[To16(p)];
            if (b == 0) throw new InvalidOperationException("pixel colour missing from its palette");
            idx[i] = b;
        }
        for (int i = 1; i < n; i++) lut[pal[i] & 0x7FFF] = 0;
        d.Indices = idx;
        d.Palette = pal;
        d.SourcePalette = src;
    }

    /// <summary>RGBA8 (ClassicUO-expanded) -> 15-bit colour; exact inverse of HuesHelper.Color16To32.</summary>
    public static int To16(uint p) => (int)(((((p >> 16) & 0xFF) * 31 + 127) / 255) | ((((p >> 8) & 0xFF) * 31 + 127) / 255) << 5 | (((p & 0xFF) * 31 + 127) / 255) << 10);

    private static DecodedFrame Frame(short cx, short cy, short w, short h, ReadOnlySpan<uint> px)
    {
        var d = new DecodedFrame { CenterX = cx, CenterY = cy, W = w, H = h };
        if (w <= 0 || h <= 0 || px.IsEmpty) return d;
        d.Img = SpriteImage.Trim(0, px, w, h, SpriteFlags.None);
        if (d.Img == null) return d;
        d.Key = CellKey.Of(d.Img.Pixels, d.Img.W, d.Img.H, d.Img.TrimX, d.Img.TrimY, 0, 0);
        return d;
    }

    /// <summary>animdata.mul records of every static graphic that has frames.</summary>
    public static AnimDataEntry[] AnimData(UOFileManager fm)
    {
        var path = fm.GetUOFilePath("animdata.mul");
        if (!File.Exists(path)) return [];
        var bytes = File.ReadAllBytes(path);
        var list = new List<AnimDataEntry>();
        for (int g = 0; g < 0x10000; g++)
        {
            int pos = g * 68 + 4 * ((g >> 3) + 1); // AnimDataLoader.CalculateCurrentGraphic
            if (pos + 68 > bytes.Length) break;
            var e = new AnimDataEntry { Graphic = (ushort)g, Unknown = bytes[pos + 64], FrameCount = bytes[pos + 65], FrameInterval = bytes[pos + 66], FrameStart = bytes[pos + 67] };
            if (e.FrameCount == 0) continue;
            for (int i = 0; i < 64; i++) e.Frames[i] = (sbyte)bytes[pos + i];
            list.Add(e);
        }
        return list.ToArray();
    }
}

/// <summary>Content equality for 256-entry palettes.</summary>
public sealed class PaletteComparer : IEqualityComparer<ushort[]>
{
    public static readonly PaletteComparer Instance = new();
    public bool Equals(ushort[]? a, ushort[]? b) => a.AsSpan().SequenceEqual(b);
    public int GetHashCode(ushort[] p)
    {
        var h = new HashCode();
        h.AddBytes(MemoryMarshal.AsBytes(p.AsSpan()));
        return h.ToHashCode();
    }
}

/// <summary>
/// AtlasBuilder's packing (skyline, sequential, previous page kept open for small sprites) without holding every
/// sprite in memory: once a page can no longer receive sprites it is encoded, written, and its pixels released.
/// Page files are identical in format to AtlasBuilder's. Page side is --anim-page-size. With --anim-format indexed8,
/// mip0 is written as Indexed8 and mips 1+ (optionally) as a half-size B5G5R5A1 sidecar page.
/// </summary>
public sealed class StreamingAtlas
{
    private const int G = PackConst.Gutter;
    private readonly int S = ConvertOptions.AnimPageSize, _mips = ConvertOptions.MipsFor(ConvertOptions.AnimPageSize);
    private readonly string _dir;
    private readonly int _align = ConvertOptions.AnimIndexed ? 1 : ConvertOptions.Align;
    private readonly List<SkylinePacker> _packers = new();
    private readonly List<List<(SpriteImage Img, SpriteEntry E, byte[]? Idx, ushort[]? Pal)>?> _pages = new();
    private readonly List<int> _closed = new();
    private readonly int _first;
    private int _cur, _prev = -1;
    private long _used, _spriteArea;
    public long PageBytes, PageBytesStored, MipBytes, MipBytesStored, IndexedMismatch;
    /// <summary>Pages in the folder: the ones before the first page given, plus the new ones.</summary>
    public int PageCount => _first + _pages.Count;
    public int Size => S;
    public int Mips => _mips;
    public double Occupancy => _pages.Count == 0 ? 0 : _used / (double)((long)_pages.Count * S * S);
    public double SpriteFill => _pages.Count == 0 ? 0 : _spriteArea / (double)((long)_pages.Count * S * S);

    /// <param name="firstPage">Number of the first page to write; the pages before it are a previous pack's.</param>
    public StreamingAtlas(string dir, int firstPage = 0) { _dir = dir; _first = firstPage; _cur = Open(); }

    private int Open()
    {
        if (_first + _pages.Count >= PackConst.NoPage)
            throw new PreviousPackException($"more than {PackConst.NoPage} animation pages. Pages of removed art stay with --previous: convert once without --previous to pack everything anew. This output folder is incomplete; do not use it");
        _packers.Add(new SkylinePacker(S, S));
        _pages.Add(new());
        return _packers.Count - 1;
    }

    private int Cell(int v) => (v + 2 * G + _align - 1) / _align * _align;

    public SpriteEntry Add(SpriteImage sp, byte[]? indices = null, ushort[]? palette = null)
    {
        int pw = Cell(sp.W), ph = Cell(sp.H);
        if (pw > S || ph > S) throw new InvalidOperationException($"frame {sp.W}x{sp.H} too large for a page");
        int page, x, y;
        if (_packers[_cur].TryInsert(pw, ph, out x, out y)) page = _cur;
        else if (_prev >= 0 && _packers[_prev].TryInsert(pw, ph, out x, out y)) page = _prev;
        else
        {
            if (_prev >= 0) _closed.Add(_prev);
            _prev = _cur;
            _cur = Open();
            if (!_packers[_cur].TryInsert(pw, ph, out x, out y)) throw new InvalidOperationException("cannot pack");
            page = _cur;
        }
        var e = new SpriteEntry
        {
            Page = (ushort)(_first + page), X = (ushort)(x + G), Y = (ushort)(y + G), W = (ushort)sp.W, H = (ushort)sp.H,
            TrimX = (short)sp.TrimX, TrimY = (short)sp.TrimY, OrigW = (ushort)sp.OrigW, OrigH = (ushort)sp.OrigH, Flags = sp.Flags,
        };
        _pages[page]!.Add((sp, e, indices, palette));
        _spriteArea += (long)sp.W * sp.H;
        return e;
    }

    public void FlushClosed()
    {
        if (_closed.Count == 0) return;
        var todo = _closed.ToArray();
        _closed.Clear();
        int dop = ConvertOptions.Format == PixelFormat.Bc7 ? 1 : ConvertOptions.Threads;
        Parallel.ForEach(todo, new ParallelOptions { MaxDegreeOfParallelism = dop }, Write);
        foreach (var p in todo) { _used += _packers[p].UsedArea; _pages[p] = null; }
    }

    public void Finish()
    {
        if (_prev >= 0) _closed.Add(_prev);
        if (_pages[_cur]!.Count > 0 || _first + _cur == 0) _closed.Add(_cur);
        else { _pages.RemoveAt(_cur); _packers.RemoveAt(_cur); }
        FlushClosed();
    }

    private void Write(int p)
    {
        var format = ConvertOptions.Format;
        var chain = GC.AllocateUninitializedArray<byte>(AtlasPage.ChainBytes(S, _mips));
        var mip0 = MemoryMarshal.Cast<byte, uint>(chain.AsSpan(0, AtlasPage.MipBytes(S, 0)));
        mip0.Clear();
        foreach (var (sp, e, _, _) in _pages[p]!)
            AtlasBuilder.Blit(mip0, S, e.X, e.Y, sp.Pixels, sp.W, sp.H, G, Cell(sp.W) - sp.W - G, Cell(sp.H) - sp.H - G);
        PagePixels.BuildMips(chain, S, _mips);
        var path = PackConst.PagePath(_dir, _first + p);
        if (ConvertOptions.AnimIndexed)
        {
            WriteIndexed(p, chain, path);
            return;
        }
        byte[] data = format switch
        {
            PixelFormat.B5G5R5A1 => PagePixels.EncodeB5G5R5A1(chain, S, _mips),
            PixelFormat.Bc7 => PageCodec.EncodeBc7(chain, S, _mips),
            _ => chain,
        };
        AtlasPage.Write(path, S, _mips, format, data, ConvertOptions.PageKind, ConvertOptions.ChunkBytes);
        Interlocked.Add(ref PageBytes, data.Length + 32);
        Interlocked.Add(ref PageBytesStored, new FileInfo(path).Length);
    }

    private void WriteIndexed(int p, byte[] chain, string path)
    {
        var idx = new byte[S * S];
        foreach (var (sp, e, ix, _) in _pages[p]!)
            AtlasBuilder.Blit<byte>(idx, S, e.X, e.Y, ix, sp.W, sp.H, G, G, G);
        // Self-check: palette[index] per cell must equal the B5G5R5A1 encoding of the same page's mip0, gutters included.
        var b16 = MemoryMarshal.Cast<byte, ushort>(PagePixels.EncodeB5G5R5A1(chain.AsSpan(0, AtlasPage.MipBytes(S, 0)), S, 1).AsSpan());
        var rec = new ushort[S * S];
        foreach (var (sp, e, _, pal) in _pages[p]!)
            for (int y = e.Y - G; y < e.Y + e.H + G; y++)
                for (int x = e.X - G; x < e.X + e.W + G; x++)
                    rec[y * S + x] = pal![idx[y * S + x]];
        long bad = 0;
        for (int i = 0; i < rec.Length; i++) if (rec[i] != b16[i]) bad++;
        if (bad != 0) Interlocked.Add(ref IndexedMismatch, bad);
        AtlasPage.Write(path, S, 1, PixelFormat.Indexed8, idx, ConvertOptions.PageKind, ConvertOptions.ChunkBytes);
        Interlocked.Add(ref PageBytes, idx.Length + 32);
        Interlocked.Add(ref PageBytesStored, new FileInfo(path).Length);
        if (!ConvertOptions.IndexedMips || _mips < 2) return;
        var mips = PagePixels.EncodeB5G5R5A1(chain.AsSpan(AtlasPage.MipBytes(S, 0)), S / 2, _mips - 1);
        var mp = AnimConst.MipsPath(_dir, _first + p);
        AtlasPage.Write(mp, S / 2, _mips - 1, PixelFormat.B5G5R5A1, mips, ConvertOptions.PageKind, ConvertOptions.ChunkBytes);
        Interlocked.Add(ref MipBytes, mips.Length + 32);
        Interlocked.Add(ref MipBytesStored, new FileInfo(mp).Length);
    }
}
