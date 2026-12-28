using System.Buffers.Binary;

namespace MultiCodexPets.Core;

/// <summary>Little-endian samples ready for playback.</summary>
public sealed record PcmAudio(int SampleRate, int Channels, int Bits, bool IsFloat, byte[] Data)
{
    // shortcut: uncompressed CAF only; add a decoder if users need AAC, ALAC, or IMA4 inside CAF.
    public static PcmAudio ReadCaf(string path)
    {
        ReadOnlySpan<byte> file = File.ReadAllBytes(path);
        if (file.Length < 8 || !file[..4].SequenceEqual("caff"u8)) throw new InvalidDataException("Not a CAF file.");
        PcmAudio? format = null;
        var littleEndian = false;
        for (long offset = 8; offset + 12 <= file.Length;)
        {
            var type = file.Slice((int)offset, 4);
            var size = BinaryPrimitives.ReadInt64BigEndian(file[((int)offset + 4)..]);
            offset += 12;
            if (size == -1) size = file.Length - offset;
            if (size < 0 || size > file.Length - offset) throw new InvalidDataException("Truncated CAF file.");
            var chunk = file.Slice((int)offset, (int)size);
            if (type.SequenceEqual("desc"u8) && size >= 32)
            {
                var flags = BinaryPrimitives.ReadUInt32BigEndian(chunk[12..]);
                littleEndian = (flags & 2) != 0;
                format = new((int)BinaryPrimitives.ReadDoubleBigEndian(chunk), BinaryPrimitives.ReadInt32BigEndian(chunk[24..]),
                    BinaryPrimitives.ReadInt32BigEndian(chunk[28..]), (flags & 1) != 0, []);
                if (!chunk[8..12].SequenceEqual("lpcm"u8) || format.SampleRate <= 0 || format.Channels is < 1 or > 8
                    || format.Bits is not (16 or 24 or 32) || (format.IsFloat && format.Bits != 32)
                    || BinaryPrimitives.ReadInt32BigEndian(chunk[16..]) != format.Channels * format.Bits / 8)
                    throw new InvalidDataException("Only uncompressed 16, 24, or 32-bit CAF audio is supported.");
            }
            else if (type.SequenceEqual("data"u8) && size > 4 && format is not null)
            {
                var data = chunk[4..].ToArray();
                var width = format.Bits / 8;
                if (!littleEndian)
                    for (var index = 0; index + width <= data.Length; index += width) data.AsSpan(index, width).Reverse();
                return format with { Data = data };
            }
            offset += size;
        }
        throw new InvalidDataException("The CAF file has no audio.");
    }
}
