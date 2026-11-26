// SPDX-License-Identifier: BSD-2-Clause
namespace ClassicUO.Game.Scenes;

// Value-type traversal parameters specialize the few shared walk/capture bodies. Selecting the
// type before traversal eliminates device-only branches from each normal object visit.
internal readonly struct NormalTraversal { }
#if CUO_DEVTOOLS
internal readonly struct DiagnosticTraversal { }
#endif
