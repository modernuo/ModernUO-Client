// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace MUOC.Resources
{
    public partial class Loader
    {
        [FileEmbed.FileEmbed("muoc-logo.png")]
        public static partial ReadOnlySpan<byte> GetLogo();

        [FileEmbed.FileEmbed("game-background.png")]
        public static partial ReadOnlySpan<byte> GetBackgroundImage();
    }
}
