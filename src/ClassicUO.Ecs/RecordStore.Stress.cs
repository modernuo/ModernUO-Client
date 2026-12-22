// SPDX-License-Identifier: BSD-2-Clause

#if CUO_RECORD_STRESS
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ClassicUO.Ecs.Own
{
    // Tests only (-p:CuoRecordStress=true, DevTools.props; in every other build the calls compile to nothing). Each structural
    // change moves every array a ref or a row may point into and fills the old one with 0xFF, so a ref kept over a change
    // reads nonsense at once and not only at 1,024, 2,048, ... records. A RecordSet used after its children changed throws.
    // The arrays are new ones each time, so the tests that count allocations fail in this mode.
    public sealed partial class RecordStore
    {
        partial void StressStructuralChange()
        {
            Renew(ref _slots);
            Renew(ref Mobiles);
            Renew(ref Clocks);
            Renew(ref Timers);
            Renew(ref StepQueues);
            Renew(ref Equipment);
            Worn.Stress();
            Contained.Stress();
            Names.Stress();
            Vitals.Stress();
            Prices.Stress();
            ItemTraits.Stress();
            Spellbooks.Stress();
            Offsets.Stress();
            Boats.Stress();
            ActiveEntries.Stress();
            Effects.Stress();
#if !CUO_OWN_RECORDS
            Renew(ref DrawRows);
#endif
        }

        internal static void Renew<T>(ref T[] array) where T : struct
        {
            T[] old = array;
            array = old.AsSpan().ToArray();

            if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
            {
                Array.Clear(old);
            }
            else
            {
                MemoryMarshal.AsBytes(old.AsSpan()).Fill(0xFF);
            }
        }
    }

    internal sealed partial class SparseSet<T>
    {
        public void Stress() => RecordStore.Renew(ref _values);
    }

    /// <summary>How often a parent's children changed.</summary>
    internal sealed class ChildChanges
    {
        public int Count;
    }

    internal sealed partial class ParentIndex<T>
    {
        // by group; a group used again counts on
        private ChildChanges[] _changes = Array.Empty<ChildChanges>();

        // not the children: a RecordSet stays valid while other records change
        public void Stress() => RecordStore.Renew(ref _entries);

        public ChildChanges ChangesOf(int group)
        {
            if (group >= _changes.Length)
            {
                Array.Resize(ref _changes, _groups.Length);
            }

            return _changes[group] ??= new ChildChanges();
        }

        partial void StressChildrenChanged(int group) => ChangesOf(group).Count++;

        partial void StressAllChildrenChanged()
        {
            for (int group = 0; group < _groupCount; group++)
            {
                StressChildrenChanged(group);
            }
        }
    }
}
#endif
