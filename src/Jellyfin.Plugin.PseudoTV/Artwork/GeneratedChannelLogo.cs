using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Jellyfin.Plugin.PseudoTV.Artwork;

/// <summary>Draws a transparent station badge without a media or font dependency.</summary>
internal enum StationPalette { Default, Television, Movies, Studio, International }

internal static class GeneratedChannelLogo
{
    private const int Width = 128;
    private const int Height = 80;
    private const string Characters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-&+";
    private static readonly byte[][] Glyphs =
    [
        [14, 17, 17, 31, 17, 17, 17], // A
        [30, 17, 17, 30, 17, 17, 30],
        [14, 17, 16, 16, 16, 17, 14],
        [30, 17, 17, 17, 17, 17, 30],
        [31, 16, 16, 30, 16, 16, 31],
        [31, 16, 16, 30, 16, 16, 16],
        [14, 17, 16, 23, 17, 17, 14],
        [17, 17, 17, 31, 17, 17, 17],
        [14, 4, 4, 4, 4, 4, 14],
        [7, 2, 2, 2, 18, 18, 12],
        [17, 18, 20, 24, 20, 18, 17],
        [16, 16, 16, 16, 16, 16, 31],
        [17, 27, 21, 21, 17, 17, 17],
        [17, 25, 21, 19, 17, 17, 17],
        [14, 17, 17, 17, 17, 17, 14],
        [30, 17, 17, 30, 16, 16, 16],
        [14, 17, 17, 17, 21, 18, 13],
        [30, 17, 17, 30, 20, 18, 17],
        [15, 16, 16, 14, 1, 1, 30],
        [31, 4, 4, 4, 4, 4, 4],
        [17, 17, 17, 17, 17, 17, 14],
        [17, 17, 17, 17, 17, 10, 4],
        [17, 17, 17, 21, 21, 21, 10],
        [17, 17, 10, 4, 10, 17, 17],
        [17, 17, 10, 4, 4, 4, 4],
        [31, 1, 2, 4, 8, 16, 31], // Z
        [14, 17, 19, 21, 25, 17, 14], // 0
        [4, 12, 4, 4, 4, 4, 14],
        [14, 17, 1, 2, 4, 8, 31],
        [30, 1, 1, 14, 1, 1, 30],
        [2, 6, 10, 18, 31, 2, 2],
        [31, 16, 16, 30, 1, 1, 30],
        [6, 8, 16, 30, 17, 17, 14],
        [31, 1, 2, 4, 8, 8, 8],
        [14, 17, 17, 14, 17, 17, 14],
        [14, 17, 17, 15, 1, 2, 12], // 9
        [0, 0, 0, 31, 0, 0, 0], // -
        [12, 18, 20, 8, 21, 18, 13], // &
        [0, 4, 4, 31, 4, 4, 0] // +
    ];

    internal static byte[] Draw(int number, bool colored, string? label = null, StationPalette palette = StationPalette.Default)
    {
        var pixels = new byte[Height * ((Width * 4) + 1)];
        var (red, green, blue, accentRed, accentGreen, accentBlue) = palette switch
        {
            StationPalette.Television => (17, 54, 68, 69, 206, 195),
            StationPalette.Movies => (63, 38, 87, 204, 153, 255),
            StationPalette.Studio => (66, 46, 25, 255, 194, 107),
            StationPalette.International => (30, 53, 87, 129, 188, 253),
            _ when colored => (36, 66, 130, 87, 166, 236),
            _ => (42, 48, 60, 87, 166, 236)
        };
        Paint(8, 8, Width - 16, Height - 16, (byte)red, (byte)green, (byte)blue, 255);
        Paint(8, Height - 13, Width - 16, 5, (byte)accentRed, (byte)accentGreen, (byte)accentBlue, 255);

        var lines = LabelLines(label);
        if (lines.Count == 0)
        {
            var text = number.ToString(CultureInfo.InvariantCulture);
            var scale = Math.Clamp(112 / (text.Length * 9), 1, 4);
            var startX = (Width - (StationDigits.Width(text.Length) * scale)) / 2;
            var startY = (Height - (StationDigits.Height * scale)) / 2 - 2;
            foreach (var stroke in StationDigits.Draw(text, startX, startY, scale))
            {
                Paint(stroke.X, stroke.Y, stroke.Width, stroke.Height, 245, 248, 255, 255);
            }
        }
        else
        {
            var centerY = 37 - (9 * (lines.Count - 1));
            foreach (var line in lines)
            {
                var scale = Math.Clamp(108 / ((line.Length * 6) - 1), 1, 2);
                var x = (Width - (((line.Length * 6) - 1) * scale)) / 2;
                var y = centerY - (7 * scale / 2);
                foreach (var character in line)
                {
                    var index = Characters.IndexOf(character, StringComparison.Ordinal);
                    if (index >= 0)
                    {
                        var glyph = Glyphs[index];
                        for (var row = 0; row < glyph.Length; row++)
                        {
                            for (var column = 0; column < 5; column++)
                            {
                                if ((glyph[row] & (16 >> column)) != 0)
                                {
                                    Paint(x + (column * scale), y + (row * scale), scale, scale, 245, 248, 255, 255);
                                }
                            }
                        }
                    }

                    x += 6 * scale;
                }

                centerY += 18;
            }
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

    private static List<string> LabelLines(string? label)
    {
        var lines = new List<string>(3);
        if (string.IsNullOrWhiteSpace(label))
        {
            return lines;
        }

        var display = new string(label.ToUpperInvariant().Normalize(NormalizationForm.FormD)
            .Where(character => CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            .Select(character => Characters.Contains(character) ? character : ' ').ToArray());
        foreach (var word in display.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (lines.Count > 0 && lines[^1].Length + 1 + word.Length <= 9)
            {
                lines[^1] += " " + word;
            }
            else if (lines.Count == 3)
            {
                break;
            }
            else
            {
                lines.Add(word[..Math.Min(word.Length, 18)]);
            }
        }

        return lines;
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
