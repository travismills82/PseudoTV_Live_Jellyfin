using System.Buffers.Binary;
using System.IO.Compression;
using Jellyfin.Plugin.PseudoTV.Artwork;

namespace PseudoTV.UnitTests;

public sealed class GeneratedChannelLogoTests
{
    [Fact]
    public void ChannelNameIsStableAndChangesTheGeneratedArtwork()
    {
        var first = GeneratedChannelLogo.Draw(1, true, "Action Movies");
        Assert.Equal(first, GeneratedChannelLogo.Draw(1, true, "ACTION MOVIES"));
        Assert.False(first.SequenceEqual(GeneratedChannelLogo.Draw(1, true, "Comedy Movies")));
        Assert.Equal(GeneratedChannelLogo.Draw(1, true), GeneratedChannelLogo.Draw(1, true, "播送"));
        Assert.NotEmpty(GeneratedChannelLogo.Draw(1, true, new string('A', 128)));
    }

    [Fact]
    public void StreamingStationBadgesDistinguishMoviesAndTelevisionAndPreservePlus()
    {
        var television = GeneratedChannelLogo.Draw(5, false, "Apple TV+", StationPalette.Television);
        Assert.False(television.SequenceEqual(GeneratedChannelLogo.Draw(5, false, "Apple TV+", StationPalette.Movies)));
        Assert.False(television.SequenceEqual(GeneratedChannelLogo.Draw(5, false, "Apple TV", StationPalette.Television)));
    }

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
