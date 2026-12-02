using Jellyfin.Plugin.PseudoTV.Migration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Controller.Playlists;
using Jellyfin.Data;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Model.Entities;
using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.Library;

public sealed record LibrarySource(Guid Id, string Name, string Kind);

public sealed record LibrarySnapshot(
    MediaItem[] Items,
    LibrarySource[] Sources,
    DateTimeOffset RefreshedAt,
    bool Truncated)
{
    public static LibrarySnapshot Empty { get; } = new([], [], DateTimeOffset.MinValue, false);
}

public sealed class LibraryIndex : IDisposable
{
    private const int ItemLimit = 150_000;
    private static readonly BaseItemKind[] MediaTypes =
        [BaseItemKind.Movie, BaseItemKind.Episode, BaseItemKind.MusicVideo, BaseItemKind.Audio, BaseItemKind.Video];
    private static readonly ImageType[] LogoTypes = [ImageType.Logo, ImageType.Primary, ImageType.Thumb];
    private static readonly BaseItemKind[] GroupTypes = [BaseItemKind.BoxSet, BaseItemKind.Playlist];
    private readonly ILibraryManager _library;
    private readonly object _changes = new();
    private readonly HashSet<Guid> _dirty = [];
    private bool _scanRequired = true;
    private LibrarySnapshot _snapshot = LibrarySnapshot.Empty;

    public LibraryIndex(ILibraryManager library)
    {
        _library = library;
        _library.ItemAdded += Invalidate;
        _library.ItemUpdated += Invalidate;
        _library.ItemRemoved += Invalidate;
    }

    public LibrarySnapshot Snapshot => Volatile.Read(ref _snapshot);

    // Refresh is serialized by the lineup coordinator.
    public LibrarySnapshot Refresh(bool force, CancellationToken cancellationToken)
    {
        Guid[] dirty;
        bool fullScan;
        lock (_changes)
        {
            fullScan = _scanRequired || force;
            dirty = _dirty.ToArray();
            _dirty.Clear();
            _scanRequired = false;
        }

        if (!fullScan && dirty.Length == 0)
        {
            return Snapshot;
        }

        try
        {
            var refreshed = fullScan ? Rebuild(cancellationToken) : Update(dirty, cancellationToken);
            Volatile.Write(ref _snapshot, refreshed);
            return refreshed;
        }
        catch
        {
            lock (_changes)
            {
                _scanRequired = true;
            }

            throw;
        }
    }

    internal IReadOnlyDictionary<string, KodiSourceMatch[]> ResolveKnownPaths(
        LibrarySnapshot snapshot, IReadOnlyList<string> paths, User user,
        KodiPathMapper mapper, CancellationToken cancellationToken)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var mapped = paths.ToDictionary(path => path, mapper.Map, StringComparer.Ordinal);
        var requested = mapped.Values.OfType<string>().Where(path => KodiPathMapper.ItemId(path) is null).ToHashSet(comparer);
        var hasArtworkRequests = requested.Any(IsLogoFile);
        var requestedIds = mapped.Values.Select(KodiPathMapper.ItemId).OfType<Guid>().ToHashSet();
        var pathMatches = new Dictionary<string, HashSet<KodiSourceMatch>>(comparer);
        var idMatches = new Dictionary<Guid, HashSet<KodiSourceMatch>>();
        var rootIds = snapshot.Sources.Where(source => source.Kind == "Library").Select(source => source.Id).ToHashSet();
        var blocked = user.GetPreferenceValues<Guid>(PreferenceKind.BlockedMediaFolders).ToHashSet();
        var enabled = user.GetPreferenceValues<Guid>(PreferenceKind.EnabledFolders).ToHashSet();
        var all = user.HasPermission(PermissionKind.EnableAllFolders);
        bool LibraryAllowed(Guid id) => !blocked.Contains(id) && (blocked.Count > 0 || all || enabled.Contains(id));

        var ids = snapshot.Items.SelectMany(item => item.AncestorIds.Prepend(item.Id))
            .Concat(snapshot.Sources.Select(source => source.Id)).Distinct();
        foreach (var id in ids)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_library.GetItemById(id) is not { } item)
            {
                continue;
            }

            // Index image metadata only for matching artwork references. Imported values never open a file.
            var hasRequestedId = requestedIds.Contains(id);
            var known = mapper.NormalizeIndexedPath(item.Path);
            var hit = known is not null && requested.Contains(known);
            var artwork = hasRequestedId || hasArtworkRequests ? FindLogoPath(item, mapper) : null;
            var artworkHit = artwork is not null && requested.Contains(artwork);
            if ((!hasRequestedId && !hit && !artworkHit) || !item.IsVisibleStandalone(user) ||
                rootIds.Contains(id) && !LibraryAllowed(id))
            {
                continue;
            }

            var kind = item switch
            {
                _ when rootIds.Contains(id) => KodiSourceKind.Library,
                BoxSet => KodiSourceKind.Collection,
                Playlist => KodiSourceKind.Playlist,
                Series => KodiSourceKind.Series,
                Season => KodiSourceKind.Season,
                Folder => KodiSourceKind.Folder,
                _ => KodiSourceKind.Item
            };
            if (hit)
            {
                Add(pathMatches, known!, new(id, kind));
            }

            if (artworkHit)
            {
                Add(pathMatches, artwork!, new(id, KodiSourceKind.Artwork));
            }

            if (hasRequestedId)
            {
                Add(idMatches, id, new(id, kind));
                if (artwork is not null)
                {
                    Add(idMatches, id, new(id, KodiSourceKind.Artwork));
                }
            }
        }

        var roots = new Dictionary<string, HashSet<KodiSourceMatch>>(comparer);
        foreach (var folder in _library.GetVirtualFolders())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Guid.TryParse(folder.ItemId, out var id) || !rootIds.Contains(id) || !LibraryAllowed(id) ||
                _library.GetItemById(id)?.IsVisibleStandalone(user) != true)
            {
                continue;
            }

            foreach (var location in folder.Locations)
            {
                if (mapper.NormalizeIndexedPath(location) is { } path && requested.Contains(path))
                {
                    // A configured library root takes priority over the folder at that path.
                    Add(roots, path, new(id, KodiSourceKind.Library));
                }
            }
        }

        foreach (var (path, libraries) in roots)
        {
            pathMatches[path] = libraries;
        }

        return paths.ToDictionary(path => path, path =>
            (KodiPathMapper.ItemId(mapped[path]) is Guid id ? idMatches.GetValueOrDefault(id) :
                mapped[path] is { } normalized ? pathMatches.GetValueOrDefault(normalized) : null)?.ToArray() ?? [],
            StringComparer.Ordinal);
    }

    private static string? FindLogoPath(BaseItem item, KodiPathMapper mapper)
    {
        foreach (var type in LogoTypes)
        {
            if (item.GetImageInfo(type, 0) is { IsLocalFile: true } image &&
                IsLogoFile(image.Path) &&
                mapper.NormalizeIndexedPath(image.Path) is { } path)
            {
                return path;
            }
        }

        return null;
    }

    private static bool IsLogoFile(string path) => Path.GetExtension(path).ToUpperInvariant() is ".PNG" or ".JPG" or ".JPEG" or ".WEBP";

    private static void Add<TKey>(Dictionary<TKey, HashSet<KodiSourceMatch>> entries, TKey key, KodiSourceMatch match)
        where TKey : notnull
    {
        if (!entries.TryGetValue(key, out var matches))
        {
            matches = [];
            entries.Add(key, matches);
        }

        matches.Add(match);
    }

    public void Dispose()
    {
        _library.ItemAdded -= Invalidate;
        _library.ItemUpdated -= Invalidate;
        _library.ItemRemoved -= Invalidate;
    }

    private void Invalidate(object? sender, ItemChangeEventArgs change)
    {
        if (change.Item is not { } item || item is LiveTvChannel or LiveTvProgram)
        {
            return;
        }

        lock (_changes)
        {
            if (item is Folder || _dirty.Count >= 4096)
            {
                _scanRequired = true;
                _dirty.Clear();
            }
            else
            {
                _dirty.Add(item.Id);
            }
        }
    }

    private LibrarySnapshot Rebuild(CancellationToken cancellationToken)
    {
        var sources = _library.GetVirtualFolders()
            .Where(folder => Guid.TryParse(folder.ItemId, out _))
            .Select(folder => new LibrarySource(Guid.Parse(folder.ItemId), folder.Name, "Library"))
            .OrderBy(source => source.Id)
            .ToList();
        var items = new Dictionary<Guid, MediaItem>();
        var parents = new Dictionary<Guid, Guid[]>();
        var truncated = false;
        foreach (var source in sources)
        {
            foreach (var item in _library.GetItemList(Query(MediaTypes, source.Id, ItemLimit + 1)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (items.Count == ItemLimit)
                {
                    truncated = true;
                    break;
                }

                if (!items.ContainsKey(item.Id) && Map(item, source.Id, parents) is { } media)
                {
                    items.Add(media.Id, media);
                }
            }
        }

        foreach (var group in _library.GetItemList(Query(GroupTypes, Guid.Empty, 10_000)).OfType<Folder>())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var collection = group is BoxSet;
            sources.Add(new LibrarySource(group.Id, group.Name, collection ? "Collection" : "Playlist"));
            foreach (var entry in group.GetLinkedChildren())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var members = entry is Folder
                    ? _library.GetItemList(Query(MediaTypes, entry.Id, ItemLimit))
                    : [entry];
                foreach (var member in members)
                {
                    if (items.TryGetValue(member.Id, out var media))
                    {
                        items[member.Id] = collection
                            ? media with { CollectionIds = AddId(media.CollectionIds, group.Id) }
                            : media with { PlaylistIds = AddId(media.PlaylistIds, group.Id) };
                    }
                }
            }
        }

        return new LibrarySnapshot(items.Values.OrderBy(item => item.Id).ToArray(),
            sources.OrderBy(source => source.Name, StringComparer.OrdinalIgnoreCase).ToArray(),
            DateTimeOffset.UtcNow, truncated);
    }

    private LibrarySnapshot Update(Guid[] dirty, CancellationToken cancellationToken)
    {
        var old = Snapshot;
        if (old.Truncated)
        {
            return Rebuild(cancellationToken);
        }

        var items = old.Items.ToDictionary(item => item.Id);
        var parents = new Dictionary<Guid, Guid[]>();
        foreach (var id in dirty)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_library.GetItemById(id) is not { } item)
            {
                items.Remove(id);
                continue;
            }

            var libraryId = _library.GetCollectionFolders(item).Select(folder => folder.Id).Order().FirstOrDefault();
            if (libraryId == Guid.Empty || Map(item, libraryId, parents) is not { } updated)
            {
                items.Remove(id);
                continue;
            }

            if (!items.TryGetValue(id, out var previous))
            {
                return Rebuild(cancellationToken);
            }

            items[id] = updated with { CollectionIds = previous.CollectionIds, PlaylistIds = previous.PlaylistIds };
        }

        return old with
        {
            Items = items.Values.OrderBy(item => item.Id).ToArray(),
            RefreshedAt = DateTimeOffset.UtcNow
        };
    }

    private static InternalItemsQuery Query(BaseItemKind[] types, Guid parentId, int limit) => new()
    {
        IncludeItemTypes = types,
        ParentId = parentId,
        Recursive = true,
        IsVirtualItem = false,
        IsMissing = false,
        EnableTotalRecordCount = false,
        Limit = limit
    };

    private static MediaItem? Map(BaseItem item, Guid libraryId, Dictionary<Guid, Guid[]> parents)
    {
        if (item.IsFolder || item.IsVirtualItem || !item.IsFileProtocol || item.RunTimeTicks is not long duration
            || duration < TimeSpan.TicksPerSecond || duration > TimeSpan.TicksPerDay)
        {
            return null;
        }

        var kind = item switch
        {
            Movie => MediaKind.Movie,
            Episode => MediaKind.Episode,
            MusicVideo => MediaKind.MusicVideo,
            Audio => MediaKind.Audio,
            Video => MediaKind.Video,
            _ => (MediaKind?)null
        };

        if (kind is null)
        {
            return null;
        }

        var episode = item as Episode;
        var series = episode?.Series;
        if (!parents.TryGetValue(item.ParentId, out var ancestors))
        {
            ancestors = item.GetParents().Select(parent => parent.Id).ToArray();
            parents.Add(item.ParentId, ancestors);
        }

        var originalLanguage = item.GetInheritedOriginalLanguage();
        return new MediaItem
        {
            Id = item.Id,
            LibraryId = libraryId,
            Kind = kind.Value,
            Title = item.Name,
            OriginalTitle = item.OriginalTitle,
            Description = item.Overview,
            Duration = TimeSpan.FromTicks(duration),
            SeriesId = episode?.SeriesId,
            SeasonId = episode?.SeasonId,
            SeriesTitle = series?.Name,
            SeasonNumber = episode?.ParentIndexNumber,
            EpisodeNumber = episode?.IndexNumber,
            Year = item.ProductionYear,
            Rating = item.OfficialRating ?? series?.OfficialRating,
            PremiereDate = item.PremiereDate is { } premiere ? new DateTimeOffset(premiere.ToUniversalTime()) : null,
            DateAdded = new DateTimeOffset(item.DateCreated.ToUniversalTime()),
            ArtworkItemId = item.HasImage(MediaBrowser.Model.Entities.ImageType.Primary) ? item.Id : null,
            Genres = item.Genres.Length > 0 ? item.Genres : series?.Genres ?? [],
            Tags = item.Tags,
            Studios = item.Studios,
            Networks = series?.Studios ?? [],
            Languages = string.IsNullOrWhiteSpace(originalLanguage) ? [] : [originalLanguage],
            AncestorIds = ancestors
        };
    }

    private static Guid[] AddId(Guid[] ids, Guid id) => ids.Contains(id) ? ids : [.. ids, id];
}
