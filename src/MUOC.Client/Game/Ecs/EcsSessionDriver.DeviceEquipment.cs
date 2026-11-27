#if MUOC_DEVTOOLS
using System;
using MUOC.DevTools;
using MUOC.Game.Data;

namespace MUOC.Game;

internal sealed partial class EcsSessionDriver
{
    private static void ExecuteDeviceEquipment(World world, string[] args)
    {
        if (args.Length == 1 && args[0] == "auto") DeviceEquipmentFixture.Install(world);
        else if (args.Length == 3 && args[0] == "install")
            DeviceEquipmentFixture.Install(world, Convert.ToUInt16(args[1], 16), (Layer)byte.Parse(args[2]));
        else if (args.Length == 1 && args[0] == "mutate") DeviceEquipmentFixture.Mutate();
        else if (args.Length == 1 && args[0] == "restore") DeviceEquipmentFixture.Restore(true);
        else throw new ArgumentException("deviceequipment auto | install <wearable hex> <layer decimal> | mutate | restore");
    }
}
#endif
