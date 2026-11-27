namespace MUOC.Game.Scenes;

// Value-type traversal parameters specialize the few shared walk/capture bodies. Selecting the
// type before traversal eliminates device-only branches from each normal object visit.
internal readonly struct NormalTraversal { }
#if MUOC_DEVTOOLS
internal readonly struct DiagnosticTraversal { }
#endif
