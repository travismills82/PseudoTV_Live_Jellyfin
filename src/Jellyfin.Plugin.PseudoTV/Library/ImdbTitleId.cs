using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.Library;

internal sealed record ImdbTitleId
{
    private ImdbTitleId(string imdb) => Imdb = imdb;

    internal string Imdb { get; }

    internal static ImdbTitleId? From(IReadOnlyDictionary<string, string> providerIds)
    {
        var candidates = providerIds.Where(pair => pair.Key.Equals("Imdb", StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Value?.Trim().ToLowerInvariant()).Distinct(StringComparer.Ordinal).Take(2).ToArray();
        return candidates is [string id] && IsValid(id) ? new ImdbTitleId(id) : null;
    }

    internal static bool IsValid(string? value) => value is { Length: >= 9 and <= 14 }
        && value.StartsWith("tt", StringComparison.Ordinal) && value[2..].All(char.IsAsciiDigit);

    internal static IEnumerable<ImdbTitleId> ForItem(MediaItem item)
    {
        if (item.Kind is MediaKind.Movie or MediaKind.Episode && From(item.ProviderIds) is { } direct)
        {
            yield return direct;
        }

        if (item.Kind == MediaKind.Episode && From(item.SeriesProviderIds) is { } series)
        {
            yield return series;
        }
    }
}
