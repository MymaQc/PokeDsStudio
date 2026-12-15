using System.Buffers.Binary;
using PokeDsStudio.Nds;
using PokeDsStudio.Nds.Compression;

namespace PokeDsStudio.Tests;

public class CompressionTests
{
    public static TheoryData<int, int> Samples
    {
        get
        {
            return new()
            {
                { 0, 1 }, { 1, 2 }, { 7, 3 }, { 100, 4 }, { 5000, 5 }, { 70_000, 6 }, { 300_000, 7 },
            };
        }
    }

    /// <summary>Half-random, half-repetitive data (like real game code/data).</summary>
    internal static byte[] MakeData(int length, int seed)
    {
        var rng = new Random(seed);
        byte[] data = new byte[length];
        int i = 0;
        while (i < length)
        {
            int mode = rng.Next(4);
            int run = Math.Min(rng.Next(1, 300), length - i);
            switch (mode)
            {
                case 0:
                {
                    rng.NextBytes(data.AsSpan(i, run));
                    break;
                }
                case 1:
                {
                    data.AsSpan(i, run).Fill((byte)rng.Next(256));
                    break;
                }
                case 2 when i > 16:
                {
                    int back = rng.Next(1, Math.Min(i, 4000));
                    for (int k = 0; k < run; k++)
                    {
                        data[i + k] = data[i + k - back];
                    }

                    break;
                }
                default:
                {
                    for (int k = 0; k < run; k++)
                    {
                        data[i + k] = (byte)(k % 7);
                    }

                    break;
                }
            }

            i += run;
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void Lz10_RoundTrip(int length, int seed)
    {
        byte[] data = MakeData(length, seed);
        byte[] packed = Lz.CompressLz10(data);
        Assert.Equal(Lz.TypeLz10, packed[0]);
        Assert.Equal(data, Lz.Decompress(packed));
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void Lz11_RoundTrip(int length, int seed)
    {
        byte[] data = MakeData(length, seed);
        byte[] packed = Lz.CompressLz11(data);
        Assert.Equal(Lz.TypeLz11, packed[0]);
        Assert.Equal(data, Lz.Decompress(packed));
    }

    [Fact]
    public void Lz11_LongRunsUseExtendedTokens()
    {
        byte[] data = new byte[100_000];
        byte[] packed = Lz.CompressLz11(data);
        Assert.True(packed.Length < 200, $"Compression trop faible : {packed.Length} octets");
        Assert.Equal(data, Lz.Decompress(packed));
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void Blz_RoundTrip_AndInPlaceSafe(int length, int seed)
    {
        byte[] data = MakeData(length, seed);
        byte[]? packed = Blz.Compress(data);
        if (packed is null)
        {
            return;   // incompressible: expected behavior for very small inputs
        }

        Assert.True(Blz.HasFooter(packed));
        Assert.Equal(data, Blz.Decompress(packed));
        Assert.Equal(data, DecompressInPlace(packed));
    }

    [Fact]
    public void Blz_RespectsUncompressedPrefix()
    {
        byte[] data = MakeData(50_000, 42);
        byte[] packed = Blz.Compress(data, minRawPrefix: 0x4000)!;
        Assert.Equal(data.AsSpan(0, 0x4000).ToArray(), packed.AsSpan(0, 0x4000).ToArray());
        Assert.Equal(data, Blz.Decompress(packed));
    }

    [Fact]
    public void Crc16_MatchesReferenceValue()
    {
        // CRC-16/MODBUS("123456789") = 0x4B37
        Assert.Equal(0x4B37, Crc16.Compute("123456789"u8));
    }

    /// <summary>
    /// Strictly in-place decompression, as the console does it: a single shared buffer.
    /// If the compressor were not "safe", unread bytes would be overwritten and the result wrong.
    /// </summary>
    private static byte[] DecompressInPlace(byte[] packed)
    {
        int inc = BinaryPrimitives.ReadInt32LittleEndian(packed.AsSpan(packed.Length - 4));
        uint hdr = BinaryPrimitives.ReadUInt32LittleEndian(packed.AsSpan(packed.Length - 8));
        int hdrLen = (int)(hdr >> 24);
        int encLen = (int)(hdr & 0xFFFFFF);
        int dec = packed.Length - encLen;
        byte[] buf = new byte[packed.Length + inc];
        packed.CopyTo(buf, 0);

        int pak = dec + encLen - hdrLen;
        int raw = buf.Length;
        while (raw > dec)
        {
            byte flags = buf[--pak];
            for (int mask = 0x80; mask != 0 && raw > dec; mask >>= 1)
            {
                if ((flags & mask) == 0)
                {
                    byte b = buf[--pak];
                    buf[--raw] = b;
                    continue;
                }

                int pos = buf[--pak] << 8;
                pos |= buf[--pak];
                int len = Math.Min((pos >> 12) + 3, raw - dec);
                int disp = (pos & 0xFFF) + 3;
                while (len-- > 0)
                {
                    raw--;
                    buf[raw] = buf[raw + disp];
                }

                Assert.True(raw >= pak, "In-place decompression would overwrite unread data.");
            }
        }

        return buf;
    }
}
