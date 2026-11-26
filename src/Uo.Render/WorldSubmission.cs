namespace Uo.Render;

// A value-type choice made by the host frame, carried through capture and native submission.
// Standalone renderers choose the same types at their own frame entry.
public readonly struct OrdinarySubmission { }
public readonly struct LandSubmission { }
public readonly struct CheckedSubmission { }
