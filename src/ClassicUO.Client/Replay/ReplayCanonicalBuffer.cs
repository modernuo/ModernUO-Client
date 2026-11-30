// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Buffers.Binary;
using System.Text;
using ClassicUO.Ecs;
using Friflo.Engine.ECS;
using Microsoft.Xna.Framework;

namespace ClassicUO.Replay;

internal sealed class ReplayCanonicalBuffer
{
    private readonly byte[] _bytes;
    private int _length;
    internal ReplayClientActions Actions { get; set; }
    internal ReplayCanonicalBuffer(int capacity = 1048576) => _bytes = new byte[capacity];
    internal ReadOnlySpan<byte> Written => _bytes.AsSpan(0, _length);
    internal void Clear() => _length = 0;
    private Span<byte> Take(int count)
    {
        ReplayAdmission.Require(count >= 0 && count <= _bytes.Length - _length, "canonical state capacity exceeded");
        var result = _bytes.AsSpan(_length, count); _length += count; return result;
    }
    internal void Value(bool v) => Value(v ? (byte)1 : (byte)0);
    internal void Value(byte v) => Take(1)[0] = v;
    internal void Value(sbyte v) => Value(unchecked((byte)v));
    internal void Value(ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(Take(2), v);
    internal void Value(short v) => BinaryPrimitives.WriteInt16LittleEndian(Take(2), v);
    internal void Value(uint v) => BinaryPrimitives.WriteUInt32LittleEndian(Take(4), v);
    internal void Value(int v) => BinaryPrimitives.WriteInt32LittleEndian(Take(4), v);
    internal void Value(ulong v) => BinaryPrimitives.WriteUInt64LittleEndian(Take(8), v);
    internal void Value(long v) => BinaryPrimitives.WriteInt64LittleEndian(Take(8), v);
    internal void Value(float v) => Value(BitConverter.SingleToUInt32Bits(v));
    internal void Value(double v) => Value(BitConverter.DoubleToUInt64Bits(v));
    internal void Value(Point v) { Value(v.X); Value(v.Y); }
    internal void Value(Point? v) { Value(v.HasValue); if (v.HasValue) Value(v.Value); }
    internal void Value(Rectangle v) { Value(v.X); Value(v.Y); Value(v.Width); Value(v.Height); }
    internal void Value(Rectangle? v) { Value(v.HasValue); if (v.HasValue) Value(v.Value); }
    internal void Value(Vector2 v) { Value(v.X); Value(v.Y); }
    internal void Value(Vector3 v) { Value(v.X); Value(v.Y); Value(v.Z); }
    internal void Value(string v)
    {
        if (v == null) { Value(-1); return; }
        int length = Encoding.UTF8.GetByteCount(v);
        Value(length); Encoding.UTF8.GetBytes(v.AsSpan(), Take(length));
    }
    internal void Bytes(ReadOnlySpan<byte> v) { Value(v.Length); v.CopyTo(Take(v.Length)); }
    internal void RecordReference(Entity entity)
    {
        Value(!entity.IsNull);
        if (entity.IsNull) return;
        ReplayAdmission.Require(Actions != null, "semantic reference without an identity owner");
        var identity = Actions.IdentityOf(entity);
        Value(identity.Serial); Value(identity.Generation);
    }
}
#endif
