// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using Uo.Buffers;
using Uo.Replay;
namespace ClassicUO.Replay;

// T4 source checkpoint schema 1. Same canonical record envelopes as CUORID4, with CUOCHK1+kind and no
// file/selector seed: source hashes must be authorable before the containing recording is finalized.
// Kept separate to preserve the frozen T2 writer contract. Both writers receive the same actual codec records.
internal sealed class ReplaySourceCheckpointWriter : IDisposable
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
    // Private unmanaged scratch uses the existing byte pool family: a new generic array type would spend
    // another process-lifetime LargeBufferPool type slot and displace real renderer buffers. The native
    // scratch layout is never serialized; canonical hash envelopes below still write every LE field explicitly.
    private byte[] _entityStorage;
    private Span<EntityRecord> EntityRecords => MemoryMarshal.Cast<byte, EntityRecord>(_entityStorage.AsSpan()).Slice(0, _capacity);
    private readonly int _capacity;
    private int _count,_mask;
    private bool _active,_tile,_emptyTiles;
    private uint _facet,_x,_y;
    public ReplaySourceCheckpointWriter(int maxEntities)
    {
        if(maxEntities<1 || maxEntities>1048576)throw new ArgumentOutOfRangeException(nameof(maxEntities));
        _capacity=maxEntities;
        _entityStorage=BufferPool.Rent<byte>(checked(maxEntities * Unsafe.SizeOf<EntityRecord>()));
        _identities=new HashSet<ReplayObjectIdentity>(maxEntities);
        _placements=new HashSet<ReplayObjectIdentity>(maxEntities);
        for(int i=0;i<10;i++)_hashes[i]=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    }
    public void Begin(ulong tileSequenceCounter)
    {
        ReplayAdmission.Require(_entityStorage!=null && !_active,"digest lifecycle");
        _active=true;_count=0;_mask=1;_tile=false;_emptyTiles=false;_identities.Clear();_placements.Clear();
        Span<byte> discard=stackalloc byte[32];
        Span<byte> prefix=stackalloc byte[8]; "CUOCHK1"u8.CopyTo(prefix);
        for(int i=0;i<10;i++)
        {
            _hashes[i].GetHashAndReset(discard);prefix[7]=(byte)i;_hashes[i].AppendData(prefix);
        }
        Span<byte> counter=stackalloc byte[8];BinaryPrimitives.WriteUInt64LittleEndian(counter,tileSequenceCounter);
        _hashes[1].AppendData(counter);
    }
    private void Active()=>ReplayAdmission.Require(_active && _entityStorage!=null,"digest outside frame");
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
        EntityRecords[_count++]=new(){Identity=identity,Schema=schema,Length=(uint)fullCanonicalSemanticState.Length,Hash=ReplayHash.Read(hash)};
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
        EntityRecords[.._count].Sort();
        Span<byte> entity=stackalloc byte[78];
        for(int i=0;i<_count;i++)
        {
            ref var e=ref EntityRecords[i];e.Identity.Encode(entity);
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
        if(_entityStorage==null)return;
        BufferPool.Return(_entityStorage);_entityStorage=null;_identities.Clear();_placements.Clear();_active=false;
        for(int i=0;i<10;i++)_hashes[i].Dispose();
    }
}
#endif
