using Jellyfin.Plugin.PseudoTV.Migration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Controller.Playlists;
using Jellyfin.Data.Enums;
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

    public IReadOnlyDictionary<string, KodiSourceMatch[]> ResolveKnownPaths(
        LibrarySnapshot snapshot, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var requested = paths.ToHashSet(comparer);
        var matches = new Dictionary<string, HashSet<KodiSourceMatch>>(comparer);
        var ids = snapshot.Items.SelectMany(item => item.AncestorIds.Prepend(item.Id))
            .Concat(snapshot.Sources.Select(source => source.Id)).Distinct();
        foreach (var id in ids)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = _library.GetItemById(id);
            if (item?.Path is not { } path || !requested.Contains(path))
            {
                continue;
            }

            var kind = item switch
            {
                BoxSet => KodiSourceKind.Collection,
                Playlist => KodiSourceKind.Playlist,
                Series => KodiSourceKind.Series,
                Season => KodiSourceKind.Season,
                Folder => KodiSourceKind.Folder,
                _ => KodiSourceKind.Item
            };
            Add(path, new(id, kind));
        }

        var roots = new Dictionary<string, HashSet<KodiSourceMatch>>(comparer);
        foreach (var folder in _library.GetVirtualFolders())
        {
            if (Guid.TryParse(folder.ItemId, out var id))
            {
                foreach (var location in folder.Locations.Where(requested.Contains))
                {
                    // The configured media root belongs to its library even if Jellyfin also indexes it as a folder.
                    if (!roots.TryGetValue(location, out var known))
                    {
                        known = [];
                        roots.Add(location, known);
                    }

                    known.Add(new(id, KodiSourceKind.Library));
                }
            }
        }

        foreach (var (path, libraries) in roots)
        {
            matches[path] = libraries;
        }

        return matches.ToDictionary(entry => entry.Key, entry => entry.Value.ToArray(), comparer);

        void Add(string path, KodiSourceMatch match)
        {
            if (!matches.TryGetValue(path, out var known))
            {
                known = [];
                matches.Add(path, known);
            }

            known.Add(match);
        }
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
