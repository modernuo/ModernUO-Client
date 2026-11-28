#if CUO_DEVTOOLS
using System;
using System.Collections.Generic;
using System.Diagnostics.Tracing;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;

namespace ClassicUO.UnitTests.Replay;

// CoreCLR TypeLoadStop includes constructed owners absent from Assembly.GetTypes/TypeSpec.
// Start before the CPU fixture loads any session types. Events are delivered on a runtime thread;
// the barrier drains them before reflection reads the mutation thread's static slots.
internal sealed class RuntimeLoadedTypes : EventListener
{
    private static RuntimeLoadedTypes _listener;
    private readonly HashSet<nint> _handles = new();
    private readonly object _gate = new();
    private string _barrier;
    private readonly ManualResetEventSlim _drained = new();
    private int _sequence;

    [ModuleInitializer]
    internal static void Start()
    {
        if (Environment.GetEnvironmentVariable("CUO_REPLAY_PROBE_OUTPUT") != null)
            _listener = new RuntimeLoadedTypes();
    }

    protected override void OnEventSourceCreated(EventSource source)
    {
        if (source.Name == "Microsoft-Windows-DotNETRuntime")
            EnableEvents(source, EventLevel.Informational, (EventKeywords)0x8000000000);
    }

    protected override void OnEventWritten(EventWrittenEventArgs args)
    {
        if (args.EventId != 74 || _gate == null) return;
        int id = args.PayloadNames.IndexOf("TypeID"), name = args.PayloadNames.IndexOf("TypeName");
        if (id < 0 || name < 0) return;
        if (Convert.ToInt32(args.Payload[args.PayloadNames.IndexOf("LoadLevel")]) != 4) return;
        lock (_gate)
        {
            _handles.Add((nint)Convert.ToInt64(args.Payload[id]));
            if ((string)args.Payload[name] == _barrier) _drained.Set();
        }
    }

    internal static Type[] Capture()
    {
        var listener = _listener ?? throw new InvalidOperationException("Runtime type tracking requires the fresh CPU probe");
        string name = "ReplayCaptureBarrier" + ++listener._sequence;
        listener._drained.Reset();
        lock (listener._gate) listener._barrier = name;
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(name), AssemblyBuilderAccess.Run);
        var barrier = assembly.DefineDynamicModule(name).DefineType(name).CreateType();
        RuntimeHelpers.RunClassConstructor(barrier.TypeHandle);
        if (!listener._drained.Wait(TimeSpan.FromSeconds(15)))
            throw new InvalidOperationException("CoreCLR type event drain timed out");
        nint[] handles;
        lock (listener._gate) handles = listener._handles.ToArray();
        return handles.Select(h => Type.GetTypeFromHandle(RuntimeTypeHandle.FromIntPtr(h))).ToArray();
    }
}
#endif
