// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Security.Cryptography;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using Uo.Buffers;
using Uo.Replay;

namespace ClassicUO.Replay;

// No process handles: statics are identified by facet activation, pack block and original entry ordinal.
public enum ReplayObjectKind : uint { Land, Item, Mobile, Static, Multi, Effect }
public readonly record struct ReplayObjectIdentity(ReplayObjectKind Kind, uint Serial, uint Generation, uint Facet,
    ulong ActivationSequence, uint ActivationOrdinal, uint BlockX, uint BlockY, uint EntryOrdinal) : IComparable<ReplayObjectIdentity>
{
    public const int EncodedSize = 40;
    public void Encode(Span<byte> b)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(b,(uint)Kind);
        BinaryPrimitives.WriteUInt32LittleEndian(b[4..],Serial);
        BinaryPrimitives.WriteUInt32LittleEndian(b[8..],Generation);
        BinaryPrimitives.WriteUInt32LittleEndian(b[12..],Facet);
        BinaryPrimitives.WriteUInt64LittleEndian(b[16..],ActivationSequence);
        BinaryPrimitives.WriteUInt32LittleEndian(b[24..],ActivationOrdinal);
        BinaryPrimitives.WriteUInt32LittleEndian(b[28..],BlockX);
        BinaryPrimitives.WriteUInt32LittleEndian(b[32..],BlockY);
        BinaryPrimitives.WriteUInt32LittleEndian(b[36..],EntryOrdinal);
    }
    public int CompareTo(ReplayObjectIdentity b)
    {
        int c=((uint)Kind).CompareTo((uint)b.Kind);
        if(c==0)c=Serial.CompareTo(b.Serial);
        if(c==0)c=Generation.CompareTo(b.Generation);
        if(c==0)c=Facet.CompareTo(b.Facet);
        if(c==0)c=ActivationSequence.CompareTo(b.ActivationSequence);
        if(c==0)c=ActivationOrdinal.CompareTo(b.ActivationOrdinal);
        if(c==0)c=BlockY.CompareTo(b.BlockY);
        if(c==0)c=BlockX.CompareTo(b.BlockX);
        return c==0?EntryOrdinal.CompareTo(b.EntryOrdinal):c;
    }
}

/// <summary>SHA-256 bytes represented without allocating a hex string on the frame path.</summary>
public readonly record struct ReplayHash(ulong A,ulong B,ulong C,ulong D)
{
    public static ReplayHash Read(ReadOnlySpan<byte> b) => new(BinaryPrimitives.ReadUInt64LittleEndian(b),
        BinaryPrimitives.ReadUInt64LittleEndian(b[8..]),BinaryPrimitives.ReadUInt64LittleEndian(b[16..]),BinaryPrimitives.ReadUInt64LittleEndian(b[24..]));
    public void Write(Span<byte> b)
    {
        BinaryPrimitives.WriteUInt64LittleEndian(b,A);BinaryPrimitives.WriteUInt64LittleEndian(b[8..],B);
        BinaryPrimitives.WriteUInt64LittleEndian(b[16..],C);BinaryPrimitives.WriteUInt64LittleEndian(b[24..],D);
    }
    public override string ToString() { Span<byte> b=stackalloc byte[32];Write(b);return Convert.ToHexStringLower(b); }
}

public readonly record struct ReplayInputDigest(ReplayHash SemanticWorld,ReplayHash OrderedTiles,ReplayHash DrawInput,
    ReplayHash PoseVisual,ReplayHash Rng,ReplayHash Clock,ReplayHash BaseSettings,ReplayHash CommonFeature,
    ReplayHash ArmOverlay,ReplayHash RawRenderer)
{
    public ReplayHash Get(ReplayDigestKind kind) => kind switch
    {
        ReplayDigestKind.SemanticWorld=>SemanticWorld,ReplayDigestKind.OrderedTiles=>OrderedTiles,
        ReplayDigestKind.DrawInput=>DrawInput,ReplayDigestKind.PoseVisual=>PoseVisual,ReplayDigestKind.Rng=>Rng,
        ReplayDigestKind.Clock=>Clock,ReplayDigestKind.BaseSettings=>BaseSettings,ReplayDigestKind.CommonFeature=>CommonFeature,
        ReplayDigestKind.ArmOverlay=>ArmOverlay,ReplayDigestKind.RawRenderer=>RawRenderer,
        _=>throw new ArgumentOutOfRangeException(nameof(kind))
    };
    public void Write(Span<byte> destination)
    {
        for(int i=0;i<10;i++) Get((ReplayDigestKind)i).Write(destination.Slice(i*32,32));
    }
    public bool SameSemanticInput(in ReplayInputDigest other) => SemanticWorld==other.SemanticWorld && OrderedTiles==other.OrderedTiles &&
        DrawInput==other.DrawInput && PoseVisual==other.PoseVisual && Rng==other.Rng && Clock==other.Clock &&
        BaseSettings==other.BaseSettings && CommonFeature==other.CommonFeature;
}

internal interface IReplayIdentityResolver
{
    ReplayObjectIdentity Resolve(GameObject obj);
}

/// <summary>Single mutation-thread reusable walker, v3. Begin/End bracket every draw (even without updates).
/// Entities: identity(40) + schema:u16 + byteLength:u32 + SHA256(full canonical semantic component bytes), sorted by
/// identity. Ordered tiles: global TileSeq:u64, then coordinate records and actual TileWalk placements. State domains:
/// schema:u16 + byteLength:u32 + canonical bytes in caller-declared order. Each domain starts CUORID3 + kind:u8 + SHA256(shared input identity envelope).
/// T4 supplies complete semantic/pose/clock/RNG records; omission of any domain fails. No resource handles/OS time.
/// All integers little endian, floating values supplied as exact IEEE bits. End writes ten hashes in frozen T1 order.</summary>
public sealed class ReplayInputDigestWriter : IDisposable
{
    private struct EntityRecord : IComparable<EntityRecord>
    {
        public ReplayObjectIdentity Identity;
        public ushort Schema;
        public uint Length;
        public ReplayHash Hash;
        public int CompareTo(EntityRecord b)=>Identity.CompareTo(b.Identity);
    }
    private readonly IncrementalHash[] _hashes=new IncrementalHash[10];
    private readonly HashSet<ReplayObjectIdentity> _identities;
    private readonly HashSet<ReplayObjectIdentity> _placements;
    private EntityRecord[] _entities;
    private readonly int _capacity;
    private int _count,_mask;
    private bool _active,_tile,_emptyTiles;
    private uint _facet,_x,_y;
    internal ReplayHash SharedInputHash { get; }
    internal string ArmReferenceKey { get; }
    public ReplayInputDigestWriter(int maxEntities, ReplayArmSettings inputIdentity)
    {
        if(maxEntities<1 || maxEntities>1048576)throw new ArgumentOutOfRangeException(nameof(maxEntities));
        ReplayAdmission.Require(inputIdentity != null, "missing digest input identity");
        SharedInputHash = inputIdentity.SharedInputHash;
        ArmReferenceKey = inputIdentity.ReferenceKey;
        _capacity=maxEntities;
        _entities=BufferPool.Rent<EntityRecord>(maxEntities);
        _identities=new HashSet<ReplayObjectIdentity>(maxEntities);
        _placements=new HashSet<ReplayObjectIdentity>(maxEntities);
        for(int i=0;i<10;i++)_hashes[i]=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    }
    public void Begin(ulong tileSequenceCounter)
    {
        ReplayAdmission.Require(_entities!=null && !_active,"digest lifecycle");
        _active=true;_count=0;_mask=1;_tile=false;_emptyTiles=false;_identities.Clear();_placements.Clear();
        Span<byte> discard=stackalloc byte[32];
        Span<byte> prefix=stackalloc byte[8]; "CUORID3"u8.CopyTo(prefix);
        Span<byte> identity=stackalloc byte[32]; SharedInputHash.Write(identity);
        for(int i=0;i<10;i++)
        {
            _hashes[i].GetHashAndReset(discard);prefix[7]=(byte)i;_hashes[i].AppendData(prefix);_hashes[i].AppendData(identity);
        }
        Span<byte> counter=stackalloc byte[8];BinaryPrimitives.WriteUInt64LittleEndian(counter,tileSequenceCounter);
        _hashes[1].AppendData(counter);
    }
    private void Active()=>ReplayAdmission.Require(_active && _entities!=null,"digest outside frame");
    public void Entity(ReplayObjectIdentity identity,ReadOnlySpan<byte> fullCanonicalSemanticState,ushort schema=1)
    {
        Active();
        ReplayAdmission.Require(_count<_capacity,"entity digest overflow");
        ReplayAdmission.Require(schema==1 && !fullCanonicalSemanticState.IsEmpty && fullCanonicalSemanticState.Length<=1048576 &&
            (uint)identity.Kind <= (uint)ReplayObjectKind.Effect && identity.Facet<=255,"entity schema/state/identity");
        if (identity.Kind is ReplayObjectKind.Item or ReplayObjectKind.Mobile)
            ReplayAdmission.Require(identity.Serial != 0 && identity.Generation != 0, "missing serial spawn generation");
        ReplayAdmission.Require(_identities.Add(identity),"duplicate entity identity");
        Span<byte> hash=stackalloc byte[32];SHA256.HashData(fullCanonicalSemanticState,hash);
        _entities[_count++]=new(){Identity=identity,Schema=schema,Length=(uint)fullCanonicalSemanticState.Length,Hash=ReplayHash.Read(hash)};
    }
    public void Tile(uint facet,uint x,uint y)
    {
        Active();
        ReplayAdmission.Require(!_emptyTiles && facet<=255 && x<=65535 && y<=65535 && (!_tile || facet>_facet || facet==_facet && (y>_y || y==_y && x>_x)),"tile coordinate order/duplicate");
        _facet=facet;_x=x;_y=y;_tile=true;_mask|=2;
        Span<byte>b=stackalloc byte[13];b[0]=1;
        BinaryPrimitives.WriteUInt32LittleEndian(b[1..],facet);BinaryPrimitives.WriteUInt32LittleEndian(b[5..],x);BinaryPrimitives.WriteUInt32LittleEndian(b[9..],y);
        _hashes[1].AppendData(b);
    }
    public void Placement(ReplayObjectIdentity identity,sbyte z,short priorityZ,byte rank,ulong tileSeq)
    {
        Active();ReplayAdmission.Require(_tile && tileSeq>0 && rank<=2 && identity.Facet==_facet,"placement outside tile/invalid stamp");
        ReplayAdmission.Require(_placements.Count < _capacity && _placements.Add(identity), "duplicate placement/placement digest overflow");
        Span<byte>b=stackalloc byte[53];b[0]=2;identity.Encode(b[1..]);b[41]=unchecked((byte)z);
        BinaryPrimitives.WriteInt16LittleEndian(b[42..],priorityZ);b[44]=rank;BinaryPrimitives.WriteUInt64LittleEndian(b[45..],tileSeq);
        _hashes[1].AppendData(b);
    }
    public void EmptyTiles()
    {
        Active(); ReplayAdmission.Require(!_tile && !_emptyTiles, "empty tiles after tile inventory");
        _emptyTiles = true; _mask |= 2;
        _hashes[1].AppendData("empty"u8);
    }
    internal void WalkTile(Chunk chunk,int cell,uint facet,uint x,uint y,IReplayIdentityResolver identities)
    {
        Tile(facet,x,y);
        int count=0;
        for(GameObject obj=TileWalk.Begin(chunk,cell,out TileWalk walk);obj!=null;obj=walk.Next())
        {
            ReplayAdmission.Require(++count<=_capacity,"tile digest overflow/cycle");
            Placement(identities.Resolve(obj),obj.Z,obj.PriorityZ,checked((byte)TileOrder.Rank(obj)),obj.TileSeq);
        }
    }
    public void State(ReplayDigestKind domain,ushort schema,ReadOnlySpan<byte> canonicalState)
    {
        Active();
        ReplayAdmission.Require((byte)domain is >=2 and <10 && schema==1 && !canonicalState.IsEmpty && canonicalState.Length<=1048576,"state digest domain/schema/length");
        Span<byte> envelope=stackalloc byte[6];BinaryPrimitives.WriteUInt16LittleEndian(envelope,schema);
        BinaryPrimitives.WriteUInt32LittleEndian(envelope[2..],(uint)canonicalState.Length);
        _hashes[(byte)domain].AppendData(envelope);_hashes[(byte)domain].AppendData(canonicalState);_mask|=1<<(byte)domain;
    }
    public ReplayInputDigest End()
    {
        Active();ReplayAdmission.Require(_mask==1023,"missing input digest domain");
        foreach (var identity in _placements) ReplayAdmission.Require(_identities.Contains(identity), "placement missing from semantic inventory");
        _entities.AsSpan(0,_count).Sort();
        Span<byte> entity=stackalloc byte[78];
        for(int i=0;i<_count;i++)
        {
            ref var e=ref _entities[i];e.Identity.Encode(entity);
            BinaryPrimitives.WriteUInt16LittleEndian(entity[40..],e.Schema);BinaryPrimitives.WriteUInt32LittleEndian(entity[42..],e.Length);e.Hash.Write(entity[46..]);
            _hashes[0].AppendData(entity);
        }
        Span<byte> count=stackalloc byte[4];BinaryPrimitives.WriteUInt32LittleEndian(count,(uint)_count);_hashes[0].AppendData(count);
        Span<ReplayHash> result=stackalloc ReplayHash[10];Span<byte> bytes=stackalloc byte[32];
        for(int i=0;i<10;i++){_hashes[i].GetHashAndReset(bytes);result[i]=ReplayHash.Read(bytes);}
        _active=false;
        return new(result[0],result[1],result[2],result[3],result[4],result[5],result[6],result[7],result[8],result[9]);
    }
    public void Dispose()
    {
        if(_entities==null)return;
        BufferPool.Return(_entities);_entities=null;_identities.Clear();_placements.Clear();_active=false;
        for(int i=0;i<10;i++)_hashes[i].Dispose();
    }
}
#endif
