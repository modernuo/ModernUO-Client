namespace Uo.Replay;

// DeflateStream can finish at a truncated tail and read ahead past a final block. Check RFC1951 framing
// independently so trailing input and missing end codes cannot acquire a valid footer.
internal static class ReplayDeflate
{
    internal static void Validate(ReadOnlySpan<byte> input, uint expectedBytes)
    {
        scoped Bits bits = new(input);
        Span<byte> lengths = stackalloc byte[320];
        Span<byte> codeLengths = stackalloc byte[19];
        Span<int> literalStorage = stackalloc int[336];
        Span<int> distanceStorage = stackalloc int[80];
        Span<int> codeStorage = stackalloc int[67];
        ReadOnlySpan<byte> order = [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15];
        ReadOnlySpan<ushort> lengthBase = [3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258];
        ReadOnlySpan<byte> lengthExtra = [0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0];
        ReadOnlySpan<ushort> distanceBase = [1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577];
        ReadOnlySpan<byte> distanceExtra = [0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13];
        uint produced = 0;
        bool final;
        do
        {
            final = bits.Read(1) != 0;
            uint type = bits.Read(2);
            ReplayFormat.Require(type != 3, "Deflate block type");
            if (type == 0)
            {
                bits.Align(); uint size = bits.Read(16), inverse = bits.Read(16);
                ReplayFormat.Require((size ^ inverse) == 65535 && size <= expectedBytes - produced, "Deflate stored block");
                bits.SkipBytes(size); produced += size; continue;
            }
            int literals, distances;
            if (type == 1)
            {
                literals = 288; distances = 32;
                lengths[..144].Fill(8); lengths.Slice(144, 112).Fill(9);
                lengths.Slice(256, 24).Fill(7); lengths.Slice(280, 8).Fill(8); lengths.Slice(288, 32).Fill(5);
            }
            else
            {
                literals = (int)bits.Read(5) + 257; distances = (int)bits.Read(5) + 1; int codes = (int)bits.Read(4) + 4;
                ReplayFormat.Require(literals <= 286, "Deflate literal count"); codeLengths.Clear();
                for (int i = 0; i < codes; i++) codeLengths[order[i]] = (byte)bits.Read(3);
                var codeTree = new Tree(codeLengths, codeStorage, false);
                int total = literals + distances;
                for (int i = 0; i < total;)
                {
                    int symbol = codeTree.Decode(ref bits);
                    if (symbol < 16) { lengths[i++] = (byte)symbol; continue; }
                    ReplayFormat.Require(symbol != 16 || i > 0, "Deflate repeat without previous code");
                    int repeat = symbol == 16 ? (int)bits.Read(2) + 3 : symbol == 17 ? (int)bits.Read(3) + 3 : (int)bits.Read(7) + 11;
                    ReplayFormat.Require(repeat <= total - i, "Deflate code repeat overflow");
                    byte value = symbol == 16 ? lengths[i - 1] : (byte)0; lengths.Slice(i, repeat).Fill(value); i += repeat;
                }
            }
            ReplayFormat.Require(lengths[256] != 0, "Deflate missing end code");
            var literalTree = new Tree(lengths[..literals], literalStorage, true);
            var distanceTree = new Tree(lengths.Slice(literals, distances), distanceStorage, true, true);
            while (true)
            {
                int symbol = literalTree.Decode(ref bits);
                if (symbol == 256) break;
                uint length = 1;
                if (symbol > 256)
                {
                    ReplayFormat.Require(symbol <= 285, "Deflate length symbol");
                    int slot = symbol - 257; length = lengthBase[slot] + bits.Read(lengthExtra[slot]);
                    int distanceSymbol = distanceTree.Decode(ref bits);
                    ReplayFormat.Require(distanceSymbol < 30, "Deflate distance symbol");
                    uint distance = distanceBase[distanceSymbol] + bits.Read(distanceExtra[distanceSymbol]);
                    ReplayFormat.Require(distance <= produced, "Deflate distance before output");
                }
                ReplayFormat.Require(length <= expectedBytes - produced, "Deflate output limit"); produced += length;
            }
        } while (!final);
        bits.Align(); ReplayFormat.Require(bits.AtEnd && produced == expectedBytes, "Deflate trailing/truncated input or size");
    }
    private ref struct Bits(ReadOnlySpan<byte> input)
    {
        private readonly ReadOnlySpan<byte> _input = input;
        private int _position;
        internal bool AtEnd => _position == _input.Length * 8;
        internal uint Read(int count)
        {
            ReplayFormat.Require(count <= _input.Length * 8 - _position, "truncated Deflate bits");
            uint value = 0;
            for (int i = 0; i < count; i++, _position++) value |= (uint)((_input[_position / 8] >> (_position % 8)) & 1) << i;
            return value;
        }
        internal void Align()
        {
            int count = (8 - _position % 8) % 8;
            Read(count);
        }
        internal void SkipBytes(uint count)
        {
            ReplayFormat.Require(count <= (_input.Length * 8 - _position) / 8, "truncated stored Deflate block");
            _position += (int)count * 8;
        }
    }
    private readonly ref struct Tree
    {
        private readonly ReadOnlySpan<int> _counts, _first, _symbols;
        internal Tree(ReadOnlySpan<byte> lengths, Span<int> storage, bool singleAllowed, bool emptyAllowed = false)
        {
            storage.Clear(); var counts = storage[..16]; var first = storage.Slice(16, 16); var symbols = storage[48..];
            foreach (byte length in lengths) { ReplayFormat.Require(length <= 15, "Deflate code length"); if (length != 0) counts[length]++; }
            int remaining = 1, code = 0, symbolCount = 0;
            Span<int> offsets = stackalloc int[16];
            for (int i = 1; i <= 15; i++)
            {
                remaining = remaining * 2 - counts[i]; ReplayFormat.Require(remaining >= 0, "oversubscribed Deflate tree");
                code = (code + counts[i - 1]) << 1; first[i] = code; offsets[i] = symbolCount; symbolCount += counts[i];
            }
            ReplayFormat.Require(remaining == 0 || (singleAllowed && symbolCount == 1 && counts[1] == 1) || (emptyAllowed && symbolCount == 0), "incomplete Deflate tree");
            for (int i = 0; i < lengths.Length; i++) if (lengths[i] != 0) symbols[offsets[lengths[i]]++] = i;
            _counts = counts; _first = first; _symbols = symbols;
        }
        internal int Decode(scoped ref Bits bits)
        {
            int code = 0, offset = 0;
            for (int length = 1; length <= 15; length++)
            {
                code = (code << 1) | (int)bits.Read(1); int index = code - _first[length];
                if (index >= 0 && index < _counts[length]) return _symbols[offset + index];
                offset += _counts[length];
            }
            throw new InvalidDataException("INVALID_INPUT: invalid Deflate code");
        }
    }
}
