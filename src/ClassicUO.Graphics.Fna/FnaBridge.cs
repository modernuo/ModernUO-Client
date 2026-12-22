// SPDX-License-Identifier: BSD-2-Clause

using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Graphics.Fna
{
    /// <summary>
    /// phase 1 bridge: between our textures and FNA's, for the code that still draws with FNA. FnaBridgeTests counts the
    /// uses per file, and the count may only go down; this class goes with the last one.
    /// </summary>
    internal static class FnaBridge
    {
        /// <summary>FNA's texture behind one of ours; null stays null.</summary>
        public static Texture2D Native(GfxTexture texture) => ((IFnaTexture)texture)?.Native;

        /// <summary>
        /// A target the client still makes with FNA, as a texture to draw. The same object for the life of the target (it is
        /// kept in the target's Tag), because runs and recorded passes compare textures by reference.
        /// </summary>
        public static GfxTexture Wrap(RenderTarget2D target) =>
            target == null ? null : (GfxTexture)(target.Tag ??= new FnaTexture(target));
    }
}
