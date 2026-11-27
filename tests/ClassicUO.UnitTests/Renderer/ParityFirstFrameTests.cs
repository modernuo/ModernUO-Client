// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

[Collection("AnimationRolls")]
public sealed class ParityFirstFrameTests
{
    const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static void Set(object obj, string name, object value) => obj.GetType().GetField(name, Fields)!.SetValue(obj, value);
    static T Get<T>(object obj, string name) => (T)obj.GetType().GetField(name, Fields)!.GetValue(obj)!;

    // Catches counting a newly uploaded CPU match that the submitted draw table cannot address,
    // or losing the replacement hide on the first frame that actually submits the baked instance.
    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(false, true, 1)]
    [InlineData(true, false, 1)]
    [InlineData(true, true, 1)]
    [InlineData(false, false, 2)]
    [InlineData(true, true, 2)]
    [InlineData(false, true, 7)]
    [InlineData(true, false, 7)]
    [InlineData(false, true, 10)]
    public unsafe void BakedTraceCountsOnlySubmittedInstancesAndHidesFirstDrawableFrame(bool alreadyReady, bool diagnostic, int bodyCount)
    {
        var previousPack = BakeJob.Pack;
        var traceFields = typeof(DeviceFixture).GetFields(Fields);
        var saved = new Dictionary<FieldInfo, object>();
        foreach (var field in traceFields)
            if (field.IsStatic && !field.IsInitOnly && (field.Name.StartsWith("_trace") || field.Name is "_world" or "_name"))
                saved[field] = field.GetValue(null);
        var bodies = (List<GameObject>)typeof(DeviceFixture).GetField("Bodies", Fields)!.GetValue(null)!;
        var previousBodies = bodies.ToArray();
        using var stream = new MemoryStream();
        using var writer = new StreamWriter(stream, leaveOpen: true);
        try
        {
            var pack = (PackSet)RuntimeHelpers.GetUninitializedObject(typeof(PackSet));
            Set(pack, "BlocksX", 16); Set(pack, "BlocksY", 16); Set(pack, "RegionBlocks", 8);
            var chunks = new ChunkStore(pack, null, 32);
            var sprite = new SpriteInstance { X = 0, Y = 4400, Whf = SpriteInstance.PackWhf(44, 44, 0), Depth = 2614817 };
            uint key = BakeJob.ObjectKey(36, true, 0, 0x0E75);
            var sprites = new SpriteInstance[bodyCount];
            var keys = new uint[bodyCount];
            Array.Fill(sprites, sprite); Array.Fill(keys, key);
            if (diagnostic) chunks.InjectDeviceMapChunk(sprites, keys, bodyCount, 12, 12);
            else
            {
                // InjectDebugChunk uses OnBaked and the ordinary upload queue. Give its pending job
                // the map coordinates/keys a worker bake supplies; no diagnostic visibility path.
                chunks.InjectDebugChunk(sprites, bodyCount);
                var map = Get<Dictionary<int, int>>(chunks, "_map");
                int slot = map[-1]; map.Remove(-1); map[204] = slot;
                Get<int[]>(chunks, "_key")[slot] = 204;
                Get<int[]>(chunks, "_bx")[slot] = Get<int[]>(chunks, "_by")[slot] = 12;
                Array.Copy(keys, Get<BakeJob[]>(chunks, "_job")[slot].Keys, bodyCount);
            }
            byte* mapped = stackalloc byte[4096];
            uint offset = 0;
            if (alreadyReady) Assert.Equal(1, chunks.StageUploads(mapped, ref offset, 4096, 64));

            // Only residency/native IO is synthetic. The real frame builder resolves the real hide queue.
            var pages = (PageResidency)RuntimeHelpers.GetUninitializedObject(typeof(PageResidency));
            Set(pages, "LogicalCount", 1); Set(pages, "_layerOf", new[] { 0 });
            Set(pages, "_layerUsed", new long[1]); Set(pages, "_logicalOf", new[] { 0 });
            Set(pages, "_slots", new StagingSlots(0)); Set(pages, "_staging", Array.Empty<IntPtr>());
            var renderer = (Uo.Render.Renderer)RuntimeHelpers.GetUninitializedObject(typeof(Uo.Render.Renderer));
            var world = (WorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer));
            Set(world, "<Pack>k__BackingField", pack); Set(world, "Chunks", chunks); Set(world, "Pages", pages);
            Set(world, "Renderer", renderer); Set(world, "_o", new WorldOptions());
            Set(world, "_table", new ChunkDraw[8]); Set(world, "_dynamic", new SpriteInstance[1]);
            Set(world, "_dynFirst", 31u); Set(world, "_trans", Array.Empty<uint>());
            Set(world, "_transSort", Array.Empty<ulong>()); Set(world, "_transRuns", Array.Empty<TransRun>());
            Set(world, "_transOrder", new TranslucentOrderCache(0));
            Set(world, "_pending", new PendingOverrideQueue(8));
            Set(world, "_ovTable", new OverrideEntry[16]); Set(world, "_ovUsed", new int[16]);
            var view = new RectI(-100, 4300, 100, 4500);
            Set(world, "_view", view);

            bodies.Clear();
            var fixtureWorld = new World();
            for (int i = 0; i < bodyCount; i++)
            {
                var sibling = new Static(fixtureWorld) { X = 100, Y = 100, Z = 0, Hue = 2, AlphaHue = 255, InChunkMesh = true };
                Set(sibling, "<OriginalGraphic>k__BackingField", (ushort)0x0E75);
                if (i > 0) { sibling.TPrevious = (Static)bodies[i - 1]; sibling.TPrevious.TNext = sibling; }
                bodies.Add(sibling);
            }
            var body = (Static)bodies[^1];
            body.Hue = 0x4001;
            var gpu = (GpuWorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(GpuWorldRenderer));
            Set(gpu, "_world", world);
            void TraceSet(string name, object value) => typeof(DeviceFixture).GetField(name, Fields)!.SetValue(null, value);
            TraceSet("_trace", writer); TraceSet("_world", body.World); TraceSet("_name", "same-tile");
            foreach (string name in new[] { "_traceBodies", "_traceShadows", "_traceMesh", "_traceBodySource" }) TraceSet(name, new int[bodyCount]);
            foreach (string name in new[] { "_traceBodyKey", "_traceShadowKey" }) TraceSet(name, new uint[bodyCount]);
            foreach (string name in new[] { "_traceInTable", "_traceIntersects" }) TraceSet(name, new bool[bodyCount]);
            TraceSet("_traceBodyInstance", new SpriteInstance[bodyCount]);
            world.DeviceSubmission = DeviceFixture.RecordGpuSubmission;

            for (int frame = 0; frame < 3; frame++)
            {
                int count = chunks.BuildDrawList(view, Get<ChunkDraw[]>(world, "_table"), pages, frame, out int instances);
                Set(world, "_chunkCount", count); Set(world, "_instances", instances); Set(world, "_prepared", true);
                // The same queue entry GpuReplaceStatic issues before dynamic submission.
                gpu.StaticOverride(body, 255, true, 0);
                world.DynamicBuffer[0] = sprite; world.DynamicCount = 1;
                TraceSet("_traceRenderer", "gpu"); TraceSet("_traceFrame", (long)frame);
                DeviceFixture.RecordGpuObject(body, world.DynamicBuffer.Slice(0, 1), 0);
                DeviceFixture.GpuTraceLimits(1, 1);
                var input = (Uo.Render.Renderer.FrameInput)typeof(WorldRenderer).GetMethod("BuildFrame", Fields)!.Invoke(world, null)!;
                Assert.Equal(alreadyReady || frame > 0 ? 2 : 1, input.ChunkCount);
                Assert.Equal(alreadyReady || frame > 0 ? 1 : 0, world.OverridesApplied);
                Assert.Equal(alreadyReady || frame > 0 ? 0 : 1, world.OverridesMissed);
                Assert.Equal(1, input.DynamicCount);
                offset = 0;
                chunks.StageUploads(mapped, ref offset, 4096, 64);
                // Renderer stages chunks AFTER BuildFrame, without rebuilding its draw table. FinishSubmit invokes
                // the production trace while the applied hash is still live, then clears overrides for the next frame.
                typeof(WorldRenderer).GetMethod("FinishSubmit", Fields)!.Invoke(world, [input, true]);
                writer.Flush();
                string[] lines = System.Text.Encoding.UTF8.GetString(stream.ToArray()).Trim().Split((char)10);
                string[] row = lines[^1].TrimEnd((char)13).Split(',');
                for (int i = 0; i < bodyCount - 1; i++)
                {
                    string[] sibling = lines[lines.Length - bodyCount + i].TrimEnd((char)13).Split(',');
                    Assert.Equal("0", sibling[14]);
                    Assert.Equal(alreadyReady || frame > 0 ? "1" : "0", sibling[17]);
                    Assert.Equal("0", sibling[18]); // replacement must leave every sibling visible
                }
                Assert.Equal("1", row[14]); // dynamic_bodies
                Assert.Equal(alreadyReady || frame > 0 ? "1" : "0", row[17]); // baked_matches in submitted table
                Assert.Equal(alreadyReady || frame > 0 ? "1" : "0", row[18]); // baked_hidden
                Assert.Equal("1", row[19]); // submitted
                Assert.Equal("1", row[27]); // dynamic is in the draw table
                Assert.Equal("1", row[28]); // intersects_view
                Assert.All(Get<OverrideEntry[]>(world, "_ovTable"), entry => Assert.Equal(0u, entry.Index1));
                Array.Clear((int[])typeof(DeviceFixture).GetField("_traceBodies", Fields)!.GetValue(null)!);
            }
        }
        finally
        {
            bodies.Clear(); bodies.AddRange(previousBodies);
            foreach (var entry in saved) entry.Key.SetValue(null, entry.Value);
            BakeJob.Pack = previousPack;
        }
    }
}
#endif
