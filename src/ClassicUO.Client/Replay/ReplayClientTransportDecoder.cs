// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
namespace ClassicUO.Replay;
internal sealed class ReplayClientTransportDecoder : IReplayTransportDecoder
{
    private int _node;
    public bool Complete { get; private set; } = true;
    public int Decode(byte value, Span<byte> output)
    {
        Complete = false;
        int count = 0;
        var tree = Network.Huffman.ReplayDecodingTree;
        for (int mask = 128; mask != 0; mask >>= 1)
        {
            _node = tree[_node * 2 + ((value & mask) != 0 ? 0 : 1)];
            if (_node > 0) continue;
            if (_node == -256) { _node = 0; Complete = true; break; }
            if (count == output.Length) throw new System.IO.InvalidDataException("INVALID_INPUT: Huffman expansion");
            output[count++] = (byte)-_node; _node = 0;
        }
        return count;
    }
}
#endif
