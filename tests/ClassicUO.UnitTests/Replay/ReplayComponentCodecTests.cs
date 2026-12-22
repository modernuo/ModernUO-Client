// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System.Linq;
using ClassicUO.Ecs;
using ClassicUO.Replay;
using ClassicUO.UnitTests.Ecs;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

// The codec knows every component and tag type, whichever store the build has. DataKind and TagKind list all types
// (RecordStoreTests compares them with the assembly).
public sealed class ReplayComponentCodecTests
{
    [Fact]
    public void A_Record_With_Every_Component_And_Tag_Is_Written()
    {
        Record record = Records.Create(Records.CreateStore());

        // the draw row first: in the own store's build it is a view of the others
        foreach (DataKind kind in DataKind.All.OrderBy(k => k.Type != typeof(ItemDrawRow)))
        {
            kind.SetSeam(record, 1);
        }

        foreach (TagKind tag in TagKind.All)
        {
            tag.ChangeSeam(record, true);
        }

        Assert.Equal((DataKind.All.Length, TagKind.All.Length), (Records.ComponentCount(record), Records.TagCount(record)));

        // throws when the record holds a type the codec did not write
        var bytes = new ReplayCanonicalBuffer(65536);
        ReplayComponentCodec.Write(bytes, record);
        Assert.NotEqual(0, bytes.Written.Length);
    }
}
#endif
