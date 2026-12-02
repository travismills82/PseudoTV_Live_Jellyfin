namespace Jellyfin.Plugin.PseudoTV.Migration;

/// <summary>A translation between an exported Kodi root and a Jellyfin server path.</summary>
public sealed record KodiPathMapping(string KodiRoot, string JellyfinRoot);

/// <summary>Normalizes migration references as strings. The caller only searches the Jellyfin index.</summary>
internal sealed class KodiPathMapper
{
    private const int MaximumMappings = 32;
    private const int MaximumPathLength = 1_024;
    private readonly (RootedPath Kodi, RootedPath? Server, Guid? Item)[] _mappings;
    private readonly bool _windowsServer;

    public KodiPathMapper(IReadOnlyList<KodiPathMapping>? mappings, bool windowsServer)
    {
        _windowsServer = windowsServer;
        mappings ??= [];
        if (mappings.Count > MaximumMappings)
        {
            throw new ArgumentException("Kodi migration supports up to 32 path mappings.");
        }

        var roots = new List<(RootedPath Kodi, RootedPath? Server, Guid? Item)>(mappings.Count);
        foreach (var mapping in mappings)
        {
            if (mapping is null || Parse(mapping.KodiRoot) is not { } kodi || roots.Any(root => root.Kodi.EqualsPath(kodi)))
            {
                throw new ArgumentException("Each mapping needs a unique rooted Kodi path.");
            }

            var item = ItemId(mapping.JellyfinRoot);
            var server = Parse(mapping.JellyfinRoot);
            if (!item.HasValue && (server is null || !IsServerPath(server.Value)))
            {
                throw new ArgumentException("Each mapping needs a native Jellyfin path or an explicit Jellyfin item ID.");
            }

            roots.Add((kodi, server, item));
        }

        _mappings = roots.OrderByDescending(pair => pair.Kodi.Value.Length).ToArray();
    }

    public static bool IsReference(string path) => Parse(path) is not null || ItemId(path) is not null;

    public static Guid? ItemId(string? path) => path?.StartsWith("jellyfin:", StringComparison.OrdinalIgnoreCase) == true &&
        Guid.TryParse(path.AsSpan(9), out var id) && id != Guid.Empty ? id : null;

    public string? Map(string source)
    {
        if (ItemId(source) is Guid requestedId)
        {
            return $"jellyfin:{requestedId:D}";
        }

        if (Parse(source) is not { } reference)
        {
            return null;
        }

        foreach (var (kodi, server, item) in _mappings)
        {
            if (reference.Kind != kodi.Kind || !reference.Value.StartsWith(kodi.Value, kodi.Comparison) ||
                reference.Value.Length > kodi.Value.Length && !kodi.Value.EndsWith('/') &&
                    reference.Value[kodi.Value.Length] != '/')
            {
                continue;
            }

            var suffix = reference.Value[kodi.Value.Length..].TrimStart('/');
            if (item is Guid id)
            {
                if (suffix.Length == 0)
                {
                    return $"jellyfin:{id:D}";
                }

                continue;
            }

            var target = server!.Value.Value;
            var mapped = suffix.Length == 0 ? target : target.TrimEnd('/') + "/" + suffix;
            return mapped.Length <= MaximumPathLength ? mapped : null;
        }

        return !reference.NetworkUri && IsServerPath(reference) ? reference.Value : null;
    }

    public string? NormalizeIndexedPath(string? value) => Parse(value) is { } path && IsServerPath(path) ? path.Value : null;

    private bool IsServerPath(RootedPath path) => !path.NetworkUri && (path.Kind != PathKind.Unix) == _windowsServer;

    private static RootedPath? Parse(string? path)
    {
        if (path is not { Length: > 0 and <= MaximumPathLength } || path.Any(char.IsControl))
        {
            return null;
        }

        if (path.StartsWith("smb://", StringComparison.OrdinalIgnoreCase))
        {
            return ParseNetworkUri(path[6..]);
        }

        if (path.Contains("://", StringComparison.Ordinal))
        {
            return null;
        }

        if (path.StartsWith("\\\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
        {
            return Build(PathKind.Network, "//", path.Replace('\\', '/')[2..]);
        }

        if (path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '/' or '\\')
        {
            return Build(PathKind.Drive, char.ToUpperInvariant(path[0]) + ":/", path.Replace('\\', '/')[3..]);
        }

        return path[0] == '/' ? Build(PathKind.Unix, "/", path[1..]) : null;
    }

    private static RootedPath? ParseNetworkUri(string remainder)
    {
        if (remainder.IndexOfAny(['\\', '?', '#']) >= 0)
        {
            return null;
        }

        var parts = Split(remainder);
        if (parts.Length < 2)
        {
            return null;
        }

        for (var i = 0; i < parts.Length; i++)
        {
            var segment = parts[i];
            for (var offset = 0; offset < segment.Length; offset++)
            {
                if (segment[offset] == '%' && (offset + 2 >= segment.Length ||
                    !Uri.IsHexDigit(segment[offset + 1]) || !Uri.IsHexDigit(segment[offset + 2])))
                {
                    return null;
                }
            }

            parts[i] = Uri.UnescapeDataString(segment);
            if (parts[i].IndexOfAny(['/', '\\', '?', '#', '%']) >= 0 || parts[i].Any(char.IsControl))
            {
                return null;
            }
        }

        return Build(PathKind.Network, "//", string.Join('/', parts)) is { } rooted
            ? rooted with { NetworkUri = true }
            : null;
    }

    private static RootedPath? Build(PathKind kind, string prefix, string remainder)
    {
        var parts = Split(remainder);
        if (parts.Any(part => part is "." or "..") ||
            kind != PathKind.Unix && parts.Any(part => part.IndexOfAny([':', '?', '*', '<', '>', '|', '"']) >= 0) ||
            kind == PathKind.Network && (parts.Length < 2 || parts[0].Contains('@')))
        {
            return null;
        }

        return new RootedPath(kind, prefix + string.Join('/', parts));
    }

    private static string[] Split(string path) => path.Split('/', StringSplitOptions.RemoveEmptyEntries);

    private enum PathKind { Unix, Drive, Network }

    private readonly record struct RootedPath(PathKind Kind, string Value, bool NetworkUri = false)
    {
        public StringComparison Comparison => Kind == PathKind.Unix ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

        public bool EqualsPath(RootedPath other) => Kind == other.Kind && string.Equals(Value, other.Value, Comparison);
    }
}
