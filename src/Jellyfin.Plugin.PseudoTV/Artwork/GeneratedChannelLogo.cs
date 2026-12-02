using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Jellyfin.Plugin.PseudoTV.Artwork;

/// <summary>Draws a neutral, transparent station badge without a media or font dependency.</summary>
internal static class GeneratedChannelLogo
{
    private const int Width = 128;
    private const int Height = 80;
    private static readonly byte[] Digits = [0x3f, 0x06, 0x5b, 0x4f, 0x66, 0x6d, 0x7d, 0x07, 0x7f, 0x6f];
    private static readonly (int X, int Y, int Width, int Height)[] Strokes =
    [
        (1, 0, 5, 1), (6, 1, 1, 5), (6, 7, 1, 5), (1, 12, 5, 1), (0, 7, 1, 5), (0, 1, 1, 5), (1, 6, 5, 1)
    ];

    internal static byte[] Draw(int number, bool colored)
    {
        var pixels = new byte[Height * ((Width * 4) + 1)];
        var tint = colored ? (Red: (byte)36, Green: (byte)66, Blue: (byte)130) : (Red: (byte)42, Green: (byte)48, Blue: (byte)60);
        Paint(8, 8, Width - 16, Height - 16, tint.Red, tint.Green, tint.Blue, 255);
        Paint(8, Height - 13, Width - 16, 5, 87, 166, 236, 255);

        var text = number.ToString(CultureInfo.InvariantCulture);
        var scale = Math.Clamp(112 / (text.Length * 9), 1, 4);
        var startX = (Width - ((text.Length * 9 - 2) * scale)) / 2;
        var startY = (Height - (13 * scale)) / 2 - 2;
        foreach (var digit in text)
        {
            var pattern = Digits[digit - '0'];
            for (var i = 0; i < Strokes.Length; i++)
            {
                if ((pattern & (1 << i)) == 0)
                {
                    continue;
                }

                var stroke = Strokes[i];
                Paint(startX + (stroke.X * scale), startY + (stroke.Y * scale),
                    stroke.Width * scale, stroke.Height * scale, 245, 248, 255, 255);
            }

            startX += 9 * scale;
        }

        using var png = new MemoryStream();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, Width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), Height);
        header[8] = 8;
        header[9] = 6;
        Chunk(png, "IHDR", header);
        using var compressed = new MemoryStream();
        using (var zipper = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            zipper.Write(pixels);
        }

        Chunk(png, "IDAT", compressed.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();

        void Paint(int x, int y, int width, int height, byte red, byte green, byte blue, byte alpha)
        {
            for (var row = y; row < y + height; row++)
            {
                for (var column = x; column < x + width; column++)
                {
                    var index = (row * ((Width * 4) + 1)) + 1 + (column * 4);
                    pixels[index] = red;
                    pixels[index + 1] = green;
                    pixels[index + 2] = blue;
                    pixels[index + 3] = alpha;
                }
            }
        }
    }

    private static void Chunk(Stream destination, string type, byte[] data)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, data.Length);
        destination.Write(bytes);
        var marker = Encoding.ASCII.GetBytes(type);
        destination.Write(marker);
        destination.Write(data);
        var crc = uint.MaxValue;
        Update(marker);
        Update(data);
        BinaryPrimitives.WriteUInt32BigEndian(bytes, ~crc);
        destination.Write(bytes);

        void Update(byte[] source)
        {
            foreach (var item in source)
            {
                crc ^= item;
                for (var bit = 0; bit < 8; bit++)
                {
                    crc = (crc >> 1) ^ ((crc & 1) == 1 ? 0xedb88320u : 0);
                }
            }
        }
    }
}
