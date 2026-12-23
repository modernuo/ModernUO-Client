// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.CompilerServices;

namespace ClassicUO.Ecs
{
    public enum MirrorSpriteKind : byte
    {
        Item,
        Mobile,
        Player
    }

    public struct MirrorSprite
    {
        public uint Serial;
        public ushort Graphic, Hue, X, Y;
        public sbyte Z;
        public byte Facing, Flags;
        public MirrorSpriteKind Kind;
    }

    // Read-only system: on-ground items and mobiles within range of a tile, as flat sprite records for the GPU renderer.
    // Zero allocation after warm-up.
    public sealed class MirrorSpriteExtract
    {
        private readonly RecordQueries _queries;
        private MirrorSprite[] _buffer = new MirrorSprite[1024];
        private int _count;

        public MirrorSpriteExtract(RecordStore store)
        {
            _queries = new RecordQueries(store);
        }

        public ReadOnlySpan<MirrorSprite> Sprites => new ReadOnlySpan<MirrorSprite>(_buffer, 0, _count);

        public int ItemCount { get; private set; }

        public int MobileCount { get; private set; }

        public ReadOnlySpan<MirrorSprite> Run(int centerX, int centerY, int range)
        {
            var visitor = new Collector { Buffer = _buffer, X = centerX, Y = centerY, Range = range, Kind = MirrorSpriteKind.Item };
            _queries.GroundItemSprites(ref visitor);
            ItemCount = visitor.Count;
            visitor.Kind = MirrorSpriteKind.Mobile;
            _queries.MobileSprites(ref visitor);
            _buffer = visitor.Buffer;
            _count = visitor.Count;
            MobileCount = _count - ItemCount;

            return Sprites;
        }

        private struct Collector : ISpriteRecordVisitor
        {
            public MirrorSprite[] Buffer;
            public int Count, X, Y, Range;
            public MirrorSpriteKind Kind;

            public void Reserve(int count)
            {
                if (Count + count > Buffer.Length)
                {
                    Array.Resize(ref Buffer, Math.Max(Buffer.Length * 2, Count + count));
                }
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Visit(in Serial serial, in Graphic graphic, in Hue hue, in Position p, in Facing facing, in Flags flags, bool player)
            {
                if (Math.Abs(p.X - X) > Range || Math.Abs(p.Y - Y) > Range)
                {
                    return;
                }

                ref MirrorSprite s = ref Buffer[Count++];
                s.Serial = serial.Value;
                s.Graphic = graphic.Value;
                s.Hue = hue.Value;
                s.X = p.X;
                s.Y = p.Y;
                s.Z = p.Z;
                s.Facing = facing.Value;
                s.Flags = flags.Value;
                s.Kind = player ? MirrorSpriteKind.Player : Kind;
            }
        }
    }
}
