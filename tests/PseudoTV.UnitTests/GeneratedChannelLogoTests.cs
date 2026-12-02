using System.Buffers.Binary;
using System.IO.Compression;
using Jellyfin.Plugin.PseudoTV.Artwork;

namespace PseudoTV.UnitTests;

public sealed class GeneratedChannelLogoTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(42)]
    [InlineData(999999)]
    public void DrawsStableTransparentPngForValidChannelNumbers(int number)
    {
        var image = GeneratedChannelLogo.Draw(number, false);
        Assert.Equal(image, GeneratedChannelLogo.Draw(number, false));
        Assert.False(image.SequenceEqual(GeneratedChannelLogo.Draw(number, true)));
        Assert.Equal(128, BinaryPrimitives.ReadInt32BigEndian(image.AsSpan(16)));
        Assert.Equal(80, BinaryPrimitives.ReadInt32BigEndian(image.AsSpan(20)));
        Assert.Equal(6, image[25]);

        var idatSize = BinaryPrimitives.ReadInt32BigEndian(image.AsSpan(33));
        using var compressed = new MemoryStream(image, 41, idatSize);
        using var inflate = new ZLibStream(compressed, CompressionMode.Decompress);
        using var bitmap = new MemoryStream();
        inflate.CopyTo(bitmap);
        var pixels = bitmap.ToArray();
        Assert.Equal(80 * 513, pixels.Length);
        Assert.Equal(0, pixels[4]);
        Assert.Equal(255, pixels[(40 * 513) + (60 * 4) + 4]);
    }
}
