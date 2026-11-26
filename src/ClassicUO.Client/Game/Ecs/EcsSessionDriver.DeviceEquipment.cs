// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using ClassicUO.DevTools;
using ClassicUO.Game.Data;

namespace ClassicUO.Game;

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
