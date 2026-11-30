// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using ClassicUO.Game;
using Uo.Pack;
using Uo.Replay;

namespace ClassicUO.Replay;

// World-visible publication belongs to the source, never to a renderer's asynchronous demand queue.
internal sealed class ReplayMapSchedule : IDisposable
{
    private static ReplayMapSchedule _active;
    internal static bool IsActive { get; private set; }
    private readonly int _thread=Environment.CurrentManagedThreadId;
    private readonly ReplaySceneManifest _manifest;
    private readonly bool _exact;
    private readonly IReadOnlyList<ReplayMapBlock> _footprint;
    private readonly HashSet<ReplayMapBlock> _published;
    private readonly List<ReplayMapBlock> _order;
    private World _world;
    private ulong _sequence, _ordinalSequence;
    private uint _ordinal;
    private int _observedCanonicalBlocks;
    private bool _disposed;
    private bool _samplingTerrain;
    private ReplayMapBlock _terrainBlock;
    public bool Invalid { get; private set; }
    public ulong ActivationSequence { get; private set; }
    public uint ActivationOrdinal { get; private set; }
    public int Facet { get; private set; }=-1;
    public int PublishedCount => _order.Count;
    public IReadOnlyList<ReplayMapBlock> PublishedBlocks { get; }

    public ReplayMapSchedule(ReplaySceneManifest manifest,World world)
    {
        if (_active!=null) throw new InvalidOperationException("Only one map publication schedule may be active");
        _manifest=manifest ?? throw new ArgumentNullException(nameof(manifest));
        _world=world ?? throw new ArgumentNullException(nameof(world));
        _exact=manifest.Header.Provenance==ReplayProvenance.Exact;
        _footprint=manifest.PublicationFootprint(ReplayRenderer.Legacy);
        _published=new(_footprint.Count); _order=new(_footprint.Count); PublishedBlocks=_order.AsReadOnly();
        _active=this; IsActive=true;
    }
    internal static ReplayMapSchedule For(World world)=>_active?._world==world ? _active : null;
    public void SetBoundary(ulong sequence)
    {
        RequireValid();
        if(sequence==0 || sequence<_sequence) Fail("map boundary sequence");
        _sequence=sequence;
    }
    internal static void MapCreated(World world) => For(world)?.Activate();
    private void Activate()
    {
        RequireValid();
        if(_sequence==0) Fail("map activation without source event");
        if(_ordinalSequence!=_sequence) { _ordinalSequence=_sequence; _ordinal=0; }
        ActivationSequence=_sequence; ActivationOrdinal=checked(++_ordinal); Facet=_world.MapIndex;
        _published.Clear(); _order.Clear(); _observedCanonicalBlocks=0;
        bool covered=false;
        foreach(var block in _footprint)
        {
            if(block.Facet!=Facet) continue;
            covered=true;
            if(!_exact) Publish(block);
        }
        if(!covered) Fail("facet outside declared footprint");
    }
    internal void RequireRead(int facet,int x,int y,bool load=false)
    {
        RequireValid();
        if(facet!=Facet || facet>255 || x<0 || y<0) Fail("foreign facet or negative world read");
        var block=new ReplayMapBlock(checked((byte)facet),checked((uint)x),checked((uint)y));
        RequireBlock(block);
        if(load && !_published.Contains(block)) Fail("unrecorded world publication attempt");
    }
    private void RequireBlock(ReplayMapBlock block)
    {
        RequireValid();
        if(block.Facet!=Facet) Fail("foreign facet");
        // Membership rejects unsigned wire coordinates before any narrowing conversion.
        try { _manifest.RequireCovered(block); }
        catch(InvalidDataException) { Invalid=true; throw; }
        if(_world.Map==null || !_world.Map.IsInMap((int)block.X,(int)block.Y))
            Fail("declared footprint exceeds loaded map bounds");
    }
    internal void RequirePrivateTerrainSample(int facet,int x,int y)
    {
        RequireValid();
        int bx=(int)_terrainBlock.X*8, by=(int)_terrainBlock.Y*8;
        if(!_samplingTerrain || facet!=Facet || x<bx-2 || x>=bx+10 || y<by-2 || y>=by+10)
            Fail("terrain sample outside the publishing block's private pack halo");
    }
    public void WriteBlockHash(ReplayMapBlock block,Span<byte> hash)
    {
        RequireBlock(block);
        if(_world.Map.TryGetBlock((int)block.X,(int)block.Y,out var data))
            RenderPlacementSource.WriteHash(data.Land,data.Statics,hash);
        else SHA256.HashData("CUOABSENTBLOCK1"u8,hash);
    }
    private void Publish(ReplayMapBlock block)
    {
        RequireBlock(block);
        if(!_published.Add(block)) Fail("duplicate block publication");
        _terrainBlock=block; _samplingTerrain=true;
        try
        {
            if(_world.Map.GetChunk2((int)block.X,(int)block.Y,true)==null)
                Fail("publication produced no resident world chunk");
            _order.Add(block);
        }
        catch { Invalid=true; throw; }
        finally { _samplingTerrain=false; }
    }
    public void Apply(in ReplayEvent e)
    {
        RequireValid(); SetBoundary(e.Sequence);
        if(e.Kind!=ReplayEventKind.SemanticPublication || e.Payload.Length!=64) Fail("publication payload");
        var p=e.Publication;
        if(p.ActivationSequence!=ActivationSequence || p.ActivationOrdinal!=ActivationOrdinal || p.Facet!=Facet)
            Fail("publication activation identity");
        var block=new ReplayMapBlock(p.Facet,p.BlockX,p.BlockY);
        if(p.Kind==ReplayPublicationKind.ActivateFacet) return;
        if(p.Kind!=ReplayPublicationKind.PublishBlock)
        {
            Invalid=true;
            throw new InvalidDataException("UNSUPPORTED_INPUT: publication kind requires its semantic owner: "+p.Kind);
        }
        Span<byte> actual=stackalloc byte[32]; WriteBlockHash(block,actual);
        if(!actual.SequenceEqual(p.ContentSha256)) Fail("publication content hash");
        if(_exact) Publish(block);
        else
        {
            // A normalized source can journal its canonical publication, but observation never reinserts a block.
            if(_observedCanonicalBlocks==_order.Count || _order[_observedCanonicalBlocks++]!=block)
                Fail("normalized publication order differs from canonical activation");
        }
    }
    public void RequireValid()
    {
        if(_thread!=Environment.CurrentManagedThreadId) throw new InvalidOperationException("Map publication requires the mutation thread");
        if(_disposed || Invalid) throw new InvalidDataException("INVALID_INPUT: invalid/disposed map publication schedule");
    }
    private void Fail(string why) { Invalid=true; throw new InvalidDataException("INVALID_INPUT: "+why); }
    public void Dispose()
    {
        if(_disposed) return;
        if(_thread!=Environment.CurrentManagedThreadId) throw new InvalidOperationException("Map retirement requires the mutation thread");
        if(ReferenceEquals(_active,this)) { _active=null; IsActive=false; }
        _world=null; _published.Clear(); _order.Clear(); _disposed=true;
    }
}
#endif
