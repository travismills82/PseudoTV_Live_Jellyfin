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
    public long Revision { get; init; }
    public bool FullScan { get; init; }
    public int ItemsInspected { get; init; }
    public int GroupsInspected { get; init; }
}

public sealed class LibraryIndex : IDisposable
{
    private const int ItemLimit = 150_000;
    private const int GroupLimit = 10_000;
    private const int MaximumPendingChanges = 4096;
    private const int MaximumScopedItems = 25_000;
    private static readonly BaseItemKind[] MediaTypes =
        [BaseItemKind.Movie, BaseItemKind.Episode, BaseItemKind.MusicVideo, BaseItemKind.Audio, BaseItemKind.Video];
    private static readonly ImageType[] LogoTypes = [ImageType.Logo, ImageType.Primary, ImageType.Thumb];
    private static readonly BaseItemKind[] GroupTypes = [BaseItemKind.BoxSet, BaseItemKind.Playlist];
    private readonly ILibraryManager _library;
    private readonly AffiliationStore _affiliations;
    private readonly TvMazeNetworkProvider _tvMaze;
    private readonly WikidataDistributorProvider _wikidata;
    private readonly TvdbAffiliationProvider _theTvdb;
    private readonly ImdbCompanyProvider _imdb;
    private readonly object _changes = new();
    private readonly Dictionary<Guid, ChangeKind> _dirty = [];
    private bool _scanRequired = true;
    private LibraryRoot[] _roots = [];
    private Dictionary<Guid, IndexedGroup> _groups = [];
    private Dictionary<Guid, Membership> _memberships = [];
    private Dictionary<Guid, AffiliationConflict[]> _affiliationConflicts = [];
    private AffiliationSettings? _classifiedWith;
    private LibrarySnapshot _snapshot = LibrarySnapshot.Empty;

    internal LibraryIndex(ILibraryManager library, AffiliationStore affiliations, TvMazeNetworkProvider tvMaze,
        WikidataDistributorProvider wikidata, TvdbAffiliationProvider theTvdb, ImdbCompanyProvider imdb)
    {
        _library = library;
        _affiliations = affiliations;
        _tvMaze = tvMaze;
        _wikidata = wikidata;
        _theTvdb = theTvdb;
        _imdb = imdb;
        _library.ItemAdded += Invalidate;
        _library.ItemUpdated += Invalidate;
        _library.ItemRemoved += Invalidate;
    }

    public LibrarySnapshot Snapshot => Volatile.Read(ref _snapshot);
    internal bool TheTvdbConfigured => _theTvdb.Configured;
    internal bool ImdbConfigured => _imdb.Configured;

    internal IReadOnlyDictionary<Guid, string> DirectoryNames(IEnumerable<Guid> ancestorIds, CancellationToken cancellationToken)
    {
        var locations = _roots.SelectMany(root => root.Locations)
            .Where(Path.IsPathFullyQualified)
            .Select(Path.TrimEndingDirectorySeparator)
            .ToArray();
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var directories = new Dictionary<Guid, string>();
        foreach (var ids in ancestorIds.Where(id => id != Guid.Empty).Distinct().Chunk(400))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var items = _library.GetItemList(new InternalItemsQuery
            {
                ItemIds = ids,
                IncludeItemTypes = [BaseItemKind.Folder],
                IsVirtualItem = false,
                EnableTotalRecordCount = false
            });
            foreach (var item in items)
            {
                if (item is Folder { IsFileProtocol: true, Path: { Length: > 0 } path } &&
                    locations.Any(location => path.Length > location.Length &&
                        path.StartsWith(Path.EndsInDirectorySeparator(location) ? location : location + Path.DirectorySeparatorChar,
                            comparison) &&
                        !string.Equals(Path.TrimEndingDirectorySeparator(path), location, comparison)))
                {
                    directories.Add(item.Id, item.Name);
                }
            }
        }

        return directories;
    }

    public bool HasPendingChanges
    {
        get
        {
            lock (_changes)
            {
                return _scanRequired || _dirty.Count > 0 || !ReferenceEquals(Volatile.Read(ref _classifiedWith), _affiliations.State);
            }
        }
    }

    // Refresh is serialized by the lineup coordinator.
    public LibrarySnapshot Refresh(bool force, CancellationToken cancellationToken)
    {
        KeyValuePair<Guid, ChangeKind>[] dirty;
        bool fullScan;
        lock (_changes)
        {
            fullScan = _scanRequired || force;
            dirty = _dirty.ToArray();
            _dirty.Clear();
            _scanRequired = false;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var roots = ReadRoots();
            var affiliationSettings = _affiliations.State;
            fullScan |= !SameRoots(roots, compareNames: false) || _classifiedWith is null;
            if (!fullScan && _classifiedWith is { } previous && !ReferenceEquals(previous, affiliationSettings))
            {
                fullScan = previous.EnableTvMaze != affiliationSettings.EnableTvMaze
                    || previous.EnableWikidata != affiliationSettings.EnableWikidata
                    || previous.EnableTheTvdb != affiliationSettings.EnableTheTvdb
                    || previous.EnableImdb != affiliationSettings.EnableImdb
                    || !previous.Aliases.AsSpan().SequenceEqual(affiliationSettings.Aliases);
                if (!fullScan)
                {
                    IncludeOverrideChanges(previous, affiliationSettings, ref dirty, cancellationToken);
                    fullScan = dirty.Length > MaximumPendingChanges;
                }
            }

            if (!fullScan && dirty.Length == 0 && SameRoots(roots, compareNames: true))
            {
                Volatile.Write(ref _classifiedWith, affiliationSettings);
                return Snapshot;
            }

            var projection = new AffiliationProjection(affiliationSettings, _tvMaze, _wikidata, _theTvdb, _imdb);
            return fullScan ? Rebuild(roots, projection, cancellationToken) : Update(roots, dirty, projection, cancellationToken);
        }
        catch
        {
            lock (_changes)
            {
                if (fullScan || _scanRequired)
                {
                    RequireScan();
                }
                else
                {
                    foreach (var (id, kind) in dirty)
                    {
                        if (_dirty.Count == MaximumPendingChanges && !_dirty.ContainsKey(id))
                        {
                            RequireScan();
                            break;
                        }

                        _dirty.TryAdd(id, kind);
                    }
                }
            }

            throw;
        }
    }

    private void IncludeOverrideChanges(AffiliationSettings previous, AffiliationSettings current,
        ref KeyValuePair<Guid, ChangeKind>[] dirty, CancellationToken cancellationToken)
    {
        var old = previous.Overrides.ToDictionary(entry => entry.ItemId);
        var changed = new HashSet<Guid>();
        foreach (var entry in current.Overrides)
        {
            if (!old.Remove(entry.ItemId, out var prior) || !ReferenceEquals(entry, prior))
            {
                changed.Add(entry.ItemId);
            }
        }

        changed.UnionWith(old.Keys);
        if (changed.Count == 0)
        {
            return;
        }

        var affected = dirty.ToDictionary();
        foreach (var item in Snapshot.Items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (changed.Contains(item.Id) || item.SeriesId is Guid series && changed.Contains(series)
                || item.SeasonId is Guid season && changed.Contains(season))
            {
                affected.TryAdd(item.Id, ChangeKind.Item);
                if (affected.Count > MaximumPendingChanges)
                {
                    break;
                }
            }
        }

        dirty = affected.ToArray();
    }

    internal async Task<bool> RefreshExternalAffiliationsAsync(LibrarySnapshot snapshot, IReadOnlySet<Guid> sharedLibraries,
        Func<bool> mayAccessSharedLibraries, CancellationToken cancellationToken)
    {
        var settings = _affiliations.State;
        if (!settings.HasEnabledProvider || sharedLibraries.Count == 0 || snapshot.Truncated)
        {
            return false;
        }

        var eligible = snapshot.Items.Where(item => sharedLibraries.Contains(item.LibraryId)
                && item.Kind is MediaKind.Episode or MediaKind.Movie)
            .OrderByDescending(item => item.DateAdded).ThenBy(item => item.Id).ToArray();
        IReadOnlyList<TvMazeSeriesIds> changedSeries = [];
        IReadOnlyList<ImdbTitleId> changedMovies = [];
        IReadOnlySet<TvdbTitle>? changedTvdb = null;
        IReadOnlySet<ImdbTitleId>? changedImdb = null;
        try
        {
            if (settings.EnableImdb)
            {
                changedImdb = await _imdb.RefreshAsync(eligible.SelectMany(ImdbTitleId.ForItem), cancellationToken,
                    () => _affiliations.State.EnableImdb && mayAccessSharedLibraries()).ConfigureAwait(false);
            }

            if (settings.EnableTvMaze)
            {
                var series = eligible.Where(item => item.Kind == MediaKind.Episode && item.SeriesId.HasValue)
                    .DistinctBy(item => item.SeriesId).Select(item => TvMazeSeriesIds.From(item.SeriesProviderIds))
                    .OfType<TvMazeSeriesIds>().ToArray();
                if (series.Length > 0)
                {
                    changedSeries = await _tvMaze.RefreshAsync(series, cancellationToken,
                        () => _affiliations.State.EnableTvMaze && mayAccessSharedLibraries()).ConfigureAwait(false);
                }
            }

            if (settings.EnableWikidata && _affiliations.State.EnableWikidata)
            {
                var movies = eligible.Where(item => item.Kind == MediaKind.Movie)
                    .Select(item => ImdbTitleId.From(item.ProviderIds)).OfType<ImdbTitleId>().ToArray();
                if (movies.Length > 0)
                {
                    changedMovies = await _wikidata.RefreshAsync(movies, cancellationToken,
                        () => _affiliations.State.EnableWikidata && mayAccessSharedLibraries()).ConfigureAwait(false);
                }
            }

            if (settings.EnableTheTvdb && _theTvdb.Configured)
            {
                var titles = eligible.Select(TvdbTitle.From).Where(title => title.HasValue).Select(title => title.GetValueOrDefault());
                changedTvdb = await _theTvdb.RefreshAsync(titles, cancellationToken,
                    () => _affiliations.State.EnableTheTvdb && mayAccessSharedLibraries()).ConfigureAwait(false);
            }
        }
        finally
        {
            // A provider that completed before another request was canceled still changed its cache.
            if (Changed())
            {
                QueueExternalChanges(changedSeries, changedMovies, changedTvdb, changedImdb);
            }
        }

        return Changed();

        bool Changed() => changedSeries.Count > 0 || changedMovies.Count > 0 || changedTvdb is { Count: > 0 } || changedImdb is { Count: > 0 };
    }

    private void QueueExternalChanges(IReadOnlyList<TvMazeSeriesIds> changedSeries, IReadOnlyList<ImdbTitleId> changedMovies,
        IReadOnlySet<TvdbTitle>? changedTvdb, IReadOnlySet<ImdbTitleId>? changedImdb)
    {
        var seriesKeys = changedSeries.Select(ids => ids.Key).ToHashSet(StringComparer.Ordinal);
        var movieKeys = changedMovies.ToHashSet();
        var revised = Snapshot.Items.Where(item => (item.Kind switch
            {
                MediaKind.Episode => seriesKeys.Count > 0 && TvMazeSeriesIds.From(item.SeriesProviderIds) is { } ids
                    && seriesKeys.Contains(ids.Key),
                MediaKind.Movie => movieKeys.Count > 0 && ImdbTitleId.From(item.ProviderIds) is { } ids
                    && movieKeys.Contains(ids),
                _ => false
            }) || (changedTvdb is { Count: > 0 } && TvdbTitle.From(item) is { } title && changedTvdb.Contains(title))
            || (changedImdb is { Count: > 0 } && ImdbTitleId.ForItem(item).Any(changedImdb.Contains)))
            .Select(item => item.Id).ToArray();
        lock (_changes)
        {
            foreach (var id in revised)
            {
                AddDirty(id, ChangeKind.Item);
            }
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
        if (change.Item is not { SourceType: SourceType.Library } item || item is LiveTvChannel or LiveTvProgram || item.Id == Guid.Empty)
        {
            return;
        }

        var kind = item switch
        {
            BoxSet or Playlist => ChangeKind.Group,
            CollectionFolder or UserRootFolder or AggregateFolder => ChangeKind.Root,
            Folder => ChangeKind.Folder,
            Video or Audio => ChangeKind.Item,
            _ => ChangeKind.None
        };
        if (kind == ChangeKind.None || kind == ChangeKind.Folder && change.UpdateReason is ItemUpdateType.None or ItemUpdateType.ImageUpdate)
        {
            return;
        }

        lock (_changes)
        {
            AddDirty(item.Id, kind);
        }
    }

    private void AddDirty(Guid id, ChangeKind kind)
    {
        if (!_scanRequired && _dirty.Count == MaximumPendingChanges && !_dirty.ContainsKey(id))
        {
            RequireScan();
        }
        else if (!_scanRequired)
        {
            _dirty[id] = kind;
        }
    }

    private void RequireScan()
    {
        _scanRequired = true;
        _dirty.Clear();
    }

    private LibraryRoot[] ReadRoots() => _library.GetVirtualFolders()
        .Where(folder => Guid.TryParse(folder.ItemId, out _))
        .Select(folder => new LibraryRoot(new LibrarySource(Guid.Parse(folder.ItemId), folder.Name, "Library"),
            folder.Locations.Order(StringComparer.Ordinal).ToArray()))
        .OrderBy(root => root.Source.Id)
        .ToArray();

    private bool SameRoots(LibraryRoot[] roots, bool compareNames) =>
        roots.Length == _roots.Length && roots.Zip(_roots).All(pair => pair.First.Source.Id == pair.Second.Source.Id
            && (!compareNames || pair.First.Source.Name == pair.Second.Source.Name)
            && pair.First.Locations.AsSpan().SequenceEqual(pair.Second.Locations));

    private LibrarySnapshot Rebuild(LibraryRoot[] roots, AffiliationProjection projection, CancellationToken cancellationToken)
    {
        var items = new Dictionary<Guid, MediaItem>();
        var parents = new Dictionary<Guid, Guid[]>();
        var truncated = false;
        var inspected = 0;
        foreach (var root in roots)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var rows = _library.GetItemList(Query(MediaTypes, root.Source.Id, ItemLimit + 1));
            truncated |= rows.Count > ItemLimit;
            foreach (var item in rows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                inspected++;
                if (items.ContainsKey(item.Id) || Map(item, root.Source.Id, parents, projection) is not { } media)
                {
                    continue;
                }

                if (items.Count == ItemLimit)
                {
                    truncated = true;
                    break;
                }

                items.Add(media.Id, media);
            }
        }

        var rowsByGroup = _library.GetItemList(Query(GroupTypes, Guid.Empty, GroupLimit + 1)).OfType<Folder>().ToArray();
        var groups = new Dictionary<Guid, IndexedGroup>();
        foreach (var group in rowsByGroup.Take(GroupLimit))
        {
            cancellationToken.ThrowIfCancellationRequested();
            groups[group.Id] = ReadGroup(group, cancellationToken);
        }

        return Publish(roots, items, groups, projection, null, truncated || rowsByGroup.Length > GroupLimit, true,
            inspected, groups.Count, cancellationToken);
    }

    private LibrarySnapshot Update(LibraryRoot[] roots, KeyValuePair<Guid, ChangeKind>[] dirty, AffiliationProjection projection,
        CancellationToken cancellationToken)
    {
        var old = Snapshot;
        if (old.Truncated)
        {
            return Rebuild(roots, projection, cancellationToken);
        }

        var folders = dirty.Where(change => change.Value == ChangeKind.Folder).Select(change => change.Key).ToHashSet();
        var changedGroups = dirty.Where(change => change.Value == ChangeKind.Group).Select(change => change.Key).ToHashSet();
        var affected = dirty.Where(change => change.Value == ChangeKind.Item).Select(change => change.Key).ToHashSet();
        var replacements = new Dictionary<Guid, BaseItem>();
        if (folders.Count > 0)
        {
            foreach (var media in old.Items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (media.AncestorIds.Any(folders.Contains))
                {
                    affected.Add(media.Id);
                }
            }

            if (affected.Count > MaximumScopedItems)
            {
                return Rebuild(roots, projection, cancellationToken);
            }

            foreach (var id in folders)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_library.GetItemById(id) is not Folder folder || folder.GetParents().Any(parent => folders.Contains(parent.Id)))
                {
                    continue;
                }

                var descendants = _library.GetItemList(Query(MediaTypes, id, MaximumScopedItems + 1));
                if (descendants.Count > MaximumScopedItems)
                {
                    return Rebuild(roots, projection, cancellationToken);
                }

                foreach (var item in descendants)
                {
                    affected.Add(item.Id);
                    replacements[item.Id] = item;
                }

                if (affected.Count > MaximumScopedItems)
                {
                    return Rebuild(roots, projection, cancellationToken);
                }
            }
        }

        var items = old.Items.ToDictionary(item => item.Id);
        var parents = new Dictionary<Guid, Guid[]>();
        var libraryIds = roots.Select(root => root.Source.Id).ToHashSet();
        var libraryByParent = new Dictionary<Guid, Guid>();
        var changedAncestors = new HashSet<Guid>(folders);
        foreach (var id in affected)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (items.TryGetValue(id, out var previous))
            {
                changedAncestors.UnionWith(previous.AncestorIds);
            }

            var item = replacements.GetValueOrDefault(id) ?? _library.GetItemById(id);
            if (item is null || FindLibrary(item) is not { } libraryId || Map(item, libraryId, parents, projection) is not { } media)
            {
                items.Remove(id);
                continue;
            }

            changedAncestors.UnionWith(media.AncestorIds);
            items[id] = media;
        }

        if (items.Count > ItemLimit)
        {
            return Rebuild(roots, projection, cancellationToken);
        }

        if (affected.Count > 0 || folders.Count > 0 || changedGroups.Count > 0)
        {
            foreach (var (id, group) in _groups)
            {
                if (group.NeedsLinkRecheck || group.FolderLinks.Overlaps(changedAncestors))
                {
                    changedGroups.Add(id);
                }
            }
        }

        var groups = changedGroups.Count == 0 ? _groups : new Dictionary<Guid, IndexedGroup>(_groups);
        foreach (var id in changedGroups)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_library.GetItemById(id) is Folder group && group is BoxSet or Playlist)
            {
                groups[id] = ReadGroup(group, cancellationToken);
            }
            else
            {
                groups.Remove(id);
            }
        }

        return groups.Count > GroupLimit
            ? Rebuild(roots, projection, cancellationToken)
            : Publish(roots, items, groups, projection, affected, false, false, affected.Count, changedGroups.Count,
                cancellationToken);

        Guid? FindLibrary(BaseItem item)
        {
            var parentId = item.GetParent() is null or AggregateFolder ? item.Id : item.ParentId;
            if (!libraryByParent.TryGetValue(parentId, out var libraryId))
            {
                libraryId = _library.GetCollectionFolders(item).Select(folder => folder.Id)
                    .Where(libraryIds.Contains).Order().FirstOrDefault();
                libraryByParent[parentId] = libraryId;
            }

            return libraryId == Guid.Empty ? null : libraryId;
        }
    }

    private IndexedGroup ReadGroup(Folder group, CancellationToken cancellationToken)
    {
        var linked = group.GetLinkedChildren();
        var members = new HashSet<Guid>();
        var folders = new HashSet<Guid>();
        var needsLinkRecheck = linked.Count != group.LinkedChildren.Length;
        foreach (var entry in linked)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry is not Folder)
            {
                members.Add(entry.Id);
                continue;
            }

            folders.Add(entry.Id);
            // These virtual folders can expand through Jellyfin links instead of physical ancestry.
            needsLinkRecheck |= entry is BoxSet or Playlist or CollectionFolder or UserView;
            foreach (var member in _library.GetItemList(Query(MediaTypes, entry.Id, ItemLimit)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                members.Add(member.Id);
            }
        }

        return new IndexedGroup(new LibrarySource(group.Id, group.Name, group is BoxSet ? "Collection" : "Playlist"),
            members, folders, needsLinkRecheck);
    }

    private LibrarySnapshot Publish(LibraryRoot[] roots, Dictionary<Guid, MediaItem> items, Dictionary<Guid, IndexedGroup> groups,
        AffiliationProjection projection, IReadOnlySet<Guid>? affected, bool truncated, bool fullScan, int inspected,
        int groupsInspected, CancellationToken cancellationToken)
    {
        var old = Snapshot;
        var memberships = ReferenceEquals(groups, _groups) ? _memberships : GetMemberships(groups, cancellationToken);
        var indexed = new MediaItem[items.Count];
        var position = 0;
        var previousPosition = 0;
        foreach (var (id, item) in items.OrderBy(pair => pair.Key))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var membership = memberships.GetValueOrDefault(id);
            var collections = membership?.Collections ?? [];
            var playlists = membership?.Playlists ?? [];
            var media = ReferenceEquals(item.CollectionIds, collections) && ReferenceEquals(item.PlaylistIds, playlists)
                ? item : item with { CollectionIds = collections, PlaylistIds = playlists };
            while (previousPosition < old.Items.Length && old.Items[previousPosition].Id.CompareTo(id) < 0)
            {
                previousPosition++;
            }

            indexed[position++] = previousPosition < old.Items.Length && old.Items[previousPosition].Id == id
                ? PreserveReference(old.Items[previousPosition], media) : media;
        }

        var sources = roots.Select(root => root.Source).Concat(groups.Values.Select(group => group.Source))
            .OrderBy(source => source.Name, StringComparer.OrdinalIgnoreCase).ThenBy(source => source.Id).ToArray();
        var itemsChanged = indexed.Length != old.Items.Length ||
            indexed.Zip(old.Items).Any(pair => !ReferenceEquals(pair.First, pair.Second));
        var sourcesChanged = !sources.AsSpan().SequenceEqual(old.Sources);
        var revision = itemsChanged || sourcesChanged || truncated != old.Truncated ? old.Revision + 1 : old.Revision;
        var snapshot = new LibrarySnapshot(itemsChanged ? indexed : old.Items, sourcesChanged ? sources : old.Sources,
            DateTimeOffset.UtcNow, truncated)
        {
            Revision = revision,
            FullScan = fullScan,
            ItemsInspected = inspected,
            GroupsInspected = groupsInspected
        };
        var conflicts = affected is null ? new Dictionary<Guid, AffiliationConflict[]>() :
            _affiliationConflicts.Where(pair => !affected.Contains(pair.Key)).ToDictionary();
        foreach (var (id, evidence) in projection.Conflicts)
        {
            if (items.ContainsKey(id))
            {
                conflicts[id] = evidence;
            }
        }

        var audit = BuildAudit(snapshot, conflicts, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        _roots = roots;
        _groups = groups;
        _memberships = memberships;
        _affiliationConflicts = conflicts;
        _affiliations.Observe(audit);
        Volatile.Write(ref _snapshot, snapshot);
        Volatile.Write(ref _classifiedWith, projection.Settings);
        return snapshot;
    }

    private static Dictionary<Guid, Membership> GetMemberships(
        Dictionary<Guid, IndexedGroup> groups, CancellationToken cancellationToken)
    {
        var byItem = new Dictionary<Guid, (List<Guid>? Collections, List<Guid>? Playlists)>();
        foreach (var group in groups.Values.OrderBy(group => group.Source.Id))
        {
            var collection = group.Source.Kind == "Collection";
            foreach (var id in group.Members)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var member = byItem.GetValueOrDefault(id);
                if (collection)
                {
                    (member.Collections ??= []).Add(group.Source.Id);
                }
                else
                {
                    (member.Playlists ??= []).Add(group.Source.Id);
                }

                byItem[id] = member;
            }
        }

        return byItem.ToDictionary(pair => pair.Key,
            pair => new Membership(pair.Value.Collections?.ToArray() ?? [], pair.Value.Playlists?.ToArray() ?? []));
    }

    private static MediaItem PreserveReference(MediaItem previous, MediaItem current)
    {
        if (ReferenceEquals(previous, current))
        {
            return previous;
        }

        var value = current with
        {
            Genres = Reuse(previous.Genres, current.Genres),
            Tags = Reuse(previous.Tags, current.Tags),
            Studios = Reuse(previous.Studios, current.Studios),
            Networks = Reuse(previous.Networks, current.Networks),
            Languages = Reuse(previous.Languages, current.Languages),
            AncestorIds = Reuse(previous.AncestorIds, current.AncestorIds),
            CollectionIds = Reuse(previous.CollectionIds, current.CollectionIds),
            PlaylistIds = Reuse(previous.PlaylistIds, current.PlaylistIds),
            Affiliations = Reuse(previous.Affiliations, current.Affiliations),
            ProviderIds = SameProviderIds(previous.ProviderIds, current.ProviderIds) ? previous.ProviderIds : current.ProviderIds,
            SeriesProviderIds = SameProviderIds(previous.SeriesProviderIds, current.SeriesProviderIds)
                ? previous.SeriesProviderIds : current.SeriesProviderIds
        };
        return previous == value ? previous : value;

        static T[] Reuse<T>(T[] previous, T[] candidate) => previous.AsSpan().SequenceEqual(candidate) ? previous : candidate;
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

    private AffiliationAudit BuildAudit(LibrarySnapshot snapshot, Dictionary<Guid, AffiliationConflict[]> conflicts,
        CancellationToken cancellationToken)
    {
        var previous = _affiliations.Audit;
        var entries = new Dictionary<Guid, AffiliationAuditEntry>();
        var changed = previous.LastRefresh is null || previous.Truncated != snapshot.Truncated;
        foreach (var media in snapshot.Items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var itemConflicts = conflicts.GetValueOrDefault(media.Id) ?? [];
            if (media.Affiliations.Length == 0 && media.ProviderIds.Count == 0
                && media.SeriesProviderIds.Count == 0 && itemConflicts.Length == 0)
            {
                continue;
            }

            if (previous.Items.TryGetValue(media.Id, out var entry)
                && entry.SeriesId == media.SeriesId && entry.SeasonId == media.SeasonId
                && entry.Affiliations.AsSpan().SequenceEqual(media.Affiliations)
                && SameProviderIds(entry.ProviderIds, media.ProviderIds)
                && SameProviderIds(entry.SeriesProviderIds, media.SeriesProviderIds)
                && entry.Conflicts.Length == itemConflicts.Length
                && entry.Conflicts.Zip(itemConflicts).All(pair => pair.First.Kind == pair.Second.Kind
                    && pair.First.Evidence.AsSpan().SequenceEqual(pair.Second.Evidence)))
            {
                entries.Add(media.Id, entry);
                continue;
            }

            changed = true;
            entries.Add(media.Id, new AffiliationAuditEntry(media.Id, media.SeriesId, media.SeasonId,
                media.ProviderIds, media.SeriesProviderIds, media.Affiliations, itemConflicts) { LastRefresh = snapshot.RefreshedAt });
        }

        return changed || entries.Count != previous.Items.Count
            ? new AffiliationAudit(snapshot.RefreshedAt, entries, snapshot.Truncated) : previous;
    }

    private static bool SameProviderIds(IReadOnlyDictionary<string, string> left, IReadOnlyDictionary<string, string> right) =>
        ReferenceEquals(left, right) || (left.Count == right.Count
            && left.All(pair => right.TryGetValue(pair.Key, out var value) && pair.Value == value));

    private static MediaItem? Map(BaseItem item, Guid libraryId, Dictionary<Guid, Guid[]> parents, AffiliationProjection projection)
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
        var media = new MediaItem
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
            Genres = (item.Genres.Length > 0 ? item.Genres : series?.Genres ?? []).ToArray(),
            Tags = item.Tags.ToArray(),
            Studios = item.Studios.ToArray(),
            Networks = series?.Studios.ToArray() ?? [],
            Languages = string.IsNullOrWhiteSpace(originalLanguage) ? [] : [originalLanguage],
            AncestorIds = ancestors
        };
        return projection.Apply(media, item, episode?.Season, series);
    }

    private enum ChangeKind { None, Item, Folder, Group, Root }
    private sealed record LibraryRoot(LibrarySource Source, string[] Locations);
    private sealed record IndexedGroup(LibrarySource Source, HashSet<Guid> Members, HashSet<Guid> FolderLinks, bool NeedsLinkRecheck);
    private sealed record Membership(Guid[] Collections, Guid[] Playlists);
}
