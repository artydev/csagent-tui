using System.Buffers.Binary;
using System.IO.Compression;

namespace CsAgentTui;

/// <summary>A picture taken from the clipboard, as a PNG, to go with the next message.</summary>
public sealed record PastedImage(byte[] Png, int Width, int Height)
{
    /// <summary>What CSAgent accepts.</summary>
    public const int MaxBytes = 10 * 1024 * 1024;

    private static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];

    public string Size => Png.Length >= 1024 * 1024
        ? $"{Width}×{Height}, {(Png.Length / 1048576.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)} MB"
        : $"{Width}×{Height}, {Math.Max(1, Png.Length / 1024)} KB";

    /// <summary>Null when these bytes are not a PNG.</summary>
    public static PastedImage? FromPng(byte[] png)
    {
        // The signature, then the length and the name of the first block, which starts with the size.
        if (png.Length < 33 || !png.AsSpan(0, 8).SequenceEqual(Signature) || !png.AsSpan(12, 4).SequenceEqual("IHDR"u8)) return null;
        var (width, height) = (BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)), BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
        return width > 0 && height > 0 ? new(png, width, height) : null;
    }

    /// <summary>The bitmap of Windows (CF_DIB): a header, then the rows, the last one first. Null for one this does not read.</summary>
    public static PastedImage? FromDib(byte[] dib)
    {
        if (dib.Length < 40) return null;
        var header = Int(0);
        var (width, rows) = (Int(4), Int(8));
        var bits = BinaryPrimitives.ReadUInt16LittleEndian(dib.AsSpan(14));
        var compression = Int(16);
        if (header < 40 || width is <= 0 or > 60000 || rows is 0 or < -60000 or > 60000 || bits is not (24 or 32) || compression is not (0 or 3) || compression == 3 && bits != 32) return null;

        uint red = 0xFF0000, green = 0xFF00, blue = 0xFF;
        long start = header;
        if (compression == 3)
        {
            // Which bits hold each colour: after a short header, inside a long one, so at the same place.
            if (dib.Length < 52) return null;
            (red, green, blue) = ((uint)Int(40), (uint)Int(44), (uint)Int(48));
            start = Math.Max(header, 52);
        }
        var height = Math.Abs(rows);
        var stride = ((long)width * bits / 8 + 3) & ~3L;
        if (start + stride * height > dib.Length) return null;

        // Colours only: the fourth byte is often left at 0, which would make the whole picture transparent.
        var line = width * 3 + 1;
        using var packed = new MemoryStream();
        using (var zip = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            var row = new byte[line];
            var (r, g, b) = (new Channel(red), new Channel(green), new Channel(blue));
            for (var y = 0; y < height; y++)
            {
                var source = dib.AsSpan((int)(start + stride * (rows < 0 ? y : height - 1 - y)), (int)stride);
                row[0] = 1;   // each byte is the difference with the pixel on its left: it packs better
                byte lastR = 0, lastG = 0, lastB = 0;
                for (int x = 0, at = 1; x < width; x++, at += 3)
                {
                    byte nowR, nowG, nowB;
                    if (bits == 24) (nowB, nowG, nowR) = (source[x * 3], source[x * 3 + 1], source[x * 3 + 2]);
                    else
                    {
                        var pixel = BinaryPrimitives.ReadUInt32LittleEndian(source[(x * 4)..]);
                        (nowR, nowG, nowB) = (r.Of(pixel), g.Of(pixel), b.Of(pixel));
                    }
                    (row[at], row[at + 1], row[at + 2]) = ((byte)(nowR - lastR), (byte)(nowG - lastG), (byte)(nowB - lastB));
                    (lastR, lastG, lastB) = (nowR, nowG, nowB);
                }
                zip.Write(row);
            }
        }

        using var png = new MemoryStream();
        png.Write(Signature);
        var size = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(size, width);
        BinaryPrimitives.WriteInt32BigEndian(size.AsSpan(4), height);
        (size[8], size[9]) = (8, 2);   // 8 bits for each of red, green and blue
        Block(png, "IHDR"u8, size);
        Block(png, "IDAT"u8, packed.ToArray());
        Block(png, "IEND"u8, []);
        return new(png.ToArray(), width, height);

        int Int(int at) => BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(at));
    }

    private readonly struct Channel(uint mask)
    {
        private readonly int _shift = mask == 0 ? 0 : System.Numerics.BitOperations.TrailingZeroCount(mask);
        private readonly uint _max = mask == 0 ? 0 : mask >> System.Numerics.BitOperations.TrailingZeroCount(mask);

        public byte Of(uint pixel) => _max == 0 ? (byte)0 : _max == 255 ? (byte)(pixel >> _shift) : (byte)((ulong)((pixel & mask) >> _shift) * 255 / _max);
    }

    private static void Block(Stream to, ReadOnlySpan<byte> name, ReadOnlySpan<byte> data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        to.Write(number);
        to.Write(name);
        to.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(number, ~Sum(Sum(uint.MaxValue, name), data));
        to.Write(number);
    }

    // The CRC-32 of PNG.
    private static readonly uint[] Table = [.. Enumerable.Range(0, 256).Select(i =>
    {
        var c = (uint)i;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? (c >> 1) ^ 0xEDB88320 : c >> 1;
        return c;
    })];

    private static uint Sum(uint sum, ReadOnlySpan<byte> data)
    {
        foreach (var b in data) sum = Table[(byte)(sum ^ b)] ^ (sum >> 8);
        return sum;
    }
}
