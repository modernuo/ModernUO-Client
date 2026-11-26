using System;
using System.Runtime.InteropServices;
using ClassicUO.Game.Scenes;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes
{
    public sealed class LegacyItemUploadTests
    {
        private struct Target : LegacyItemUpload.ITarget
        {
            public int Bytes, First, Last;
            public void Write(IntPtr data, int bytes)
            {
                Bytes = bytes;
                First = Marshal.ReadByte(data);
                Last = Marshal.ReadByte(data, bytes - 1);
            }
        }

        [Fact]
        public void UploadUsesOnlyThePopulatedMirrorBytes()
        {
            byte[] mirror = new byte[256];
            mirror[0] = 12;
            mirror[87] = 34;
            mirror[255] = 99;
            var target = new Target();
            LegacyItemUpload.Write(mirror, 88, ref target);
            Assert.Equal(88, target.Bytes);
            Assert.Equal(12, target.First);
            Assert.Equal(34, target.Last);
        }

        [Fact]
        public void WarmUploadDoesNotAllocate()
        {
            byte[] mirror = new byte[88];
            var target = new Target();
            for (int i = 0; i < 1000; i++) LegacyItemUpload.Write(mirror, 88, ref target);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) LegacyItemUpload.Write(mirror, 88, ref target);
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        }
    }
}
