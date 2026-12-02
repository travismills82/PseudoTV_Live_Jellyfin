namespace Jellyfin.Plugin.PseudoTV.Artwork;

internal static class StationDigits
{
    internal const int Height = 13;
    private const int Advance = 9;
    private static readonly byte[] Digits = [0x3f, 0x06, 0x5b, 0x4f, 0x66, 0x6d, 0x7d, 0x07, 0x7f, 0x6f];
    private static readonly (int X, int Y, int Width, int Height)[] Strokes =
    [
        (1, 0, 5, 1), (6, 1, 1, 5), (6, 7, 1, 5), (1, 12, 5, 1), (0, 7, 1, 5), (0, 1, 1, 5), (1, 6, 5, 1)
    ];

    internal static int Width(int digits) => (digits * Advance) - 2;

    internal static IEnumerable<(int X, int Y, int Width, int Height)> Draw(
        string digits, int x, int y, int scale)
    {
        foreach (var digit in digits)
        {
            var pattern = Digits[digit - '0'];
            for (var i = 0; i < Strokes.Length; i++)
            {
                if ((pattern & (1 << i)) == 0)
                {
                    continue;
                }

                var stroke = Strokes[i];
                yield return (x + (stroke.X * scale), y + (stroke.Y * scale),
                    stroke.Width * scale, stroke.Height * scale);
            }

            x += Advance * scale;
        }
    }
}
