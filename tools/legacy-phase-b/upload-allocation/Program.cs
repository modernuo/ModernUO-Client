// Links the production upload primitive: run the regression under NativeAOT as well as xUnit's JIT.
using System;
using System.Runtime.InteropServices;
using ClassicUO.Game.Scenes;

byte[] mirror = new byte[256];
mirror[0] = 12;
mirror[87] = 34;
mirror[255] = 99;
var target = new Target();
for (int i = 0; i < 1000; i++) LegacyItemUpload.Write(mirror, 88, ref target);
long before = GC.GetAllocatedBytesForCurrentThread();
for (int i = 0; i < 100000; i++) LegacyItemUpload.Write(mirror, 88, ref target);
long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
Console.WriteLine($"100000 warmed production uploads: {allocated} B; bytes={target.Bytes}, first={target.First}, last={target.Last}");
return allocated == 0 && target.Bytes == 88 && target.First == 12 && target.Last == 34 ? 0 : 1;

struct Target : LegacyItemUpload.ITarget
{
    public int Bytes, First, Last;
    public void Write(IntPtr data, int bytes)
    {
        Bytes = bytes;
        First = Marshal.ReadByte(data);
        Last = Marshal.ReadByte(data, bytes - 1);
    }
}
