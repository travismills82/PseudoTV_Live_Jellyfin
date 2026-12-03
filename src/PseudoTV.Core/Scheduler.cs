namespace PseudoTV.Core;

public static class Scheduler
{
    private const int MaximumEntriesPerProgramme = 7;

    public static ChannelSchedule Extend(ChannelDefinition channel, ChannelRules defaults, IReadOnlyList<MediaItem> library,
        ChannelSchedule? previous, ScheduleSettings settings, DateTimeOffset now, bool regenerate = false,
        CancellationToken cancellationToken = default)
        => Extend(channel, defaults, new SchedulingLibrary(library), previous, settings, now, regenerate, cancellationToken);

    public static Dictionary<Guid, ChannelSchedule> ExtendAll(IEnumerable<ChannelDefinition> channels, ChannelRules defaults,
        IReadOnlyList<MediaItem> library, IReadOnlyDictionary<Guid, ChannelSchedule>? previous, ScheduleSettings settings,
        DateTimeOffset now, bool regenerate = false, CancellationToken cancellationToken = default,
        IReadOnlyList<MediaItem>? changedItems = null)
    {
        var index = new SchedulingLibrary(library);
        var changedIds = changedItems?.Select(item => item.Id).ToHashSet();
        var schedules = new Dictionary<Guid, ChannelSchedule>();
        var programmeCount = 0;
        foreach (var channel in channels)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var prior = previous?.GetValueOrDefault(channel.Id);
            var rebuild = regenerate || changedItems is { Count: > 0 } && prior is not null
                && IncludesChangedMedia(channel, defaults, prior, changedItems, changedIds!, now);
            var schedule = Extend(channel, defaults, index, prior, settings, now, rebuild, cancellationToken);
            programmeCount += schedule.Programmes.Length;
            if (programmeCount > ConfigurationValidation.MaximumLineupEntries)
            {
                throw new ArgumentException("The lineup exceeds its programme budget. Reduce the guide window or enabled channels.");
            }

            schedules.Add(channel.Id, schedule);
        }

        return schedules;
    }

    private static bool IncludesChangedMedia(ChannelDefinition channel, ChannelRules defaults, ChannelSchedule prior,
        IReadOnlyList<MediaItem> changes, HashSet<Guid> changedIds, DateTimeOffset now)
    {
        // A removed or reclassified item can still appear in previously projected programming.
        if (prior.Programmes.Any(entry => entry.End > now && entry.MediaId is Guid id && changedIds.Contains(id)))
        {
            return true;
        }

        var rules = channel.Rules.Inherit(defaults);
        return Matches(channel.Sources, rules)
            || channel.Blocks.Any(block => Matches(block.Sources ?? channel.Sources, block.Rules.Inherit(rules)));

        bool Matches(MediaFilter sources, ChannelRules scope)
        {
            var selected = sources.Select(changes, now);
            return (scope.Filter?.Select(selected, now) ?? selected).Any()
                || scope.Fillers?.Pools.Any(pool => pool.Sources.Select(changes, now).Any()) == true;
        }
    }

    private static ChannelSchedule Extend(ChannelDefinition channel, ChannelRules defaults, SchedulingLibrary library,
        ChannelSchedule? previous, ScheduleSettings settings, DateTimeOffset now, bool regenerate, CancellationToken cancellationToken)
    {
        EnsureValid(ConfigurationValidation.Validate(channel), nameof(channel));
        EnsureValid(ConfigurationValidation.Validate(defaults), nameof(defaults));
        EnsureValid(ConfigurationValidation.Validate(settings), nameof(settings));
        if (previous is not null && previous.ChannelId != channel.Id)
        {
            throw new ArgumentException("The schedule belongs to a different channel.", nameof(previous));
        }

        if (!channel.Enabled)
        {
            return new ChannelSchedule { ChannelId = channel.Id };
        }

        now = now.ToUniversalTime();
        var start = StartOfMinute(now);
        var horizon = now.AddDays(settings.GuideDays);
        var cutoff = now.AddMinutes(settings.ProtectedMinutes);
        var history = now.AddHours(-settings.HistoryHours);
        var priorSequences = previous is null ? [] : new Dictionary<Guid, long>(previous.PriorSequences);
        var priorMediaAirs = previous is null ? [] : new Dictionary<Guid, DateTimeOffset>(previous.PriorMediaAirs);
        var priorFillerAirs = previous is null ? [] : new Dictionary<Guid, DateTimeOffset>(previous.PriorFillerAirs);
        var programmes = new List<Programme>();
        if (previous is not null)
        {
            Preserve(previous, programmes, start, history, cutoff, regenerate, priorSequences, priorMediaAirs, priorFillerAirs);
        }

        if (programmes.Count > 0 && programmes[0].Start > now)
        {
            // A backward clock correction can temporarily move the clock before the retained timeline.
            programmes.Insert(0, Slate(channel, start, programmes[0].Start, null, 0));
        }

        if (programmes.Count > 0 && (programmes[^1].End >= horizon || programmes.Count >= settings.MaximumEntriesPerChannel - MaximumEntriesPerProgramme))
        {
            return Snapshot(channel.Id, programmes, priorSequences, priorMediaAirs, priorFillerAirs, now);
        }

        var sequences = new Dictionary<Guid, long>(priorSequences);
        var mediaAirs = new Dictionary<Guid, DateTimeOffset>(priorMediaAirs);
        var fillerAirs = new Dictionary<Guid, DateTimeOffset>(priorFillerAirs);
        foreach (var programme in programmes)
        {
            Track(programme, sequences, mediaAirs, fillerAirs);
        }

        var cursor = programmes.Count == 0 ? start : programmes[^1].End;
        var zone = TimeZoneInfo.FindSystemTimeZoneById(settings.TimeZoneId);
        var calendar = new ProgrammingCalendar(channel.Blocks, zone, cursor, horizon);
        var scopes = new Dictionary<Guid, Scope>();
        var channelRules = channel.Rules.Inherit(defaults);
        while (cursor < horizon && programmes.Count < settings.MaximumEntriesPerChannel - MaximumEntriesPerProgramme)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (block, boundary) = calendar.At(cursor);
            var scopeId = block?.Id ?? Guid.Empty;
            if (!scopes.TryGetValue(scopeId, out var scope))
            {
                var rules = block?.Rules.Inherit(channelRules) ?? channelRules;
                var sources = block?.Sources ?? channel.Sources;
                scope = CreateScope(channel.Id, block, sources, rules, library, now);
                scopes[scopeId] = scope;
            }

            var sequence = sequences.GetValueOrDefault(scopeId);
            var item = scope.Content.Select(sequence, cursor, scope.IsCommercial ? fillerAirs : mediaAirs);
            if (item is null)
            {
                var end = Min(cursor.AddMinutes(settings.FallbackMinutes), boundary);
                programmes.Add(Slate(channel, cursor, end, block?.Id, sequence));
                cursor = end;
                continue;
            }

            var (next, advanced) = Append(channel, block, scope, item, sequence, cursor, boundary, programmes, mediaAirs, fillerAirs);
            cursor = next;
            // A pre-roll can fill a hard-boundary interval before the feature has begun.
            if (advanced)
            {
                sequences[scopeId] = checked(sequence + 1);
            }
        }

        return Snapshot(channel.Id, programmes, priorSequences, priorMediaAirs, priorFillerAirs, now);
    }

    private static Scope CreateScope(Guid channelId, ScheduleBlock? block, MediaFilter sources, ChannelRules rules,
        SchedulingLibrary library, DateTimeOffset now)
    {
        var fillers = block?.CommercialBlock == true ? [] : (rules.Fillers?.Pools ?? [])
            .Select(pool => new PreparedFiller(pool, library.Select(pool.Sources, now)
                .DistinctBy(item => item.Id).OrderBy(item => item.Id).ToArray()))
            .ToArray();
        var reserved = fillers.SelectMany(filler => filler.Items).Select(item => item.Id).ToHashSet();
        var items = library.Order(sources, rules, reserved, now);
        return new Scope(new PlaybackPool(channelId, block?.Id ?? Guid.Empty, items, rules, now), rules, fillers,
            block?.CommercialBlock == true);
    }

    private static (DateTimeOffset End, bool Advanced) Append(ChannelDefinition channel, ScheduleBlock? block, Scope scope, MediaItem item,
        long sequence, DateTimeOffset cursor, DateTimeOffset? boundary, List<Programme> programmes,
        Dictionary<Guid, DateTimeOffset> mediaAirs, Dictionary<Guid, DateTimeOffset> fillerAirs)
    {
        if (scope.IsCommercial)
        {
            var end = Min(cursor + item.Duration, boundary);
            programmes.Add(WithMedia(channel.Id, block?.Id, item, ProgrammeKind.Filler, cursor, end, TimeSpan.Zero, sequence,
                fillerAirs.ContainsKey(item.Id), advancesSequence: true));
            fillerAirs[item.Id] = cursor;
            return (end, true);
        }

        cursor = AddFiller(channel.Id, block?.Id, scope.Fillers, FillerPosition.PreRoll, item, sequence, cursor, boundary, programmes, fillerAirs);
        if (cursor == boundary)
        {
            return (cursor, false);
        }

        var alreadyAired = mediaAirs.ContainsKey(item.Id);
        mediaAirs[item.Id] = cursor;
        var contentEnd = Min(cursor + item.Duration, boundary);
        var offset = TimeSpan.Zero;
        if (scope.Rules.Fillers?.MidRollAfterMinutes is int midAfter)
        {
            var midPosition = TimeSpan.FromMinutes(midAfter);
            var mid = cursor + midPosition;
            if (mid < contentEnd && PickFiller(channel.Id, block?.Id, scope.Fillers, FillerPosition.MidRoll, item,
                    sequence, mid, boundary, fillerAirs) is MediaItem midRoll)
            {
                programmes.Add(WithMedia(channel.Id, block?.Id, item, ProgrammeKind.Media, cursor, mid, TimeSpan.Zero,
                    sequence, alreadyAired, advancesSequence: true));
                cursor = AppendFiller(channel.Id, block?.Id, midRoll, sequence, mid, programmes, fillerAirs);
                offset = midPosition;
                contentEnd = Min(cursor + (item.Duration - offset), boundary);
            }
        }

        if (cursor < contentEnd)
        {
            programmes.Add(WithMedia(channel.Id, block?.Id, item, ProgrammeKind.Media, cursor, contentEnd, offset,
                sequence, alreadyAired, advancesSequence: offset == TimeSpan.Zero));
            cursor = contentEnd;
        }

        if (cursor == boundary)
        {
            return (cursor, true);
        }

        cursor = AddFiller(channel.Id, block?.Id, scope.Fillers, FillerPosition.PostRoll, item, sequence, cursor, boundary, programmes, fillerAirs);
        if (scope.Rules.PadToMinutes is int pad and > 0)
        {
            var interval = TimeSpan.FromMinutes(pad).Ticks;
            var remainder = cursor.UtcTicks % interval;
            if (remainder > 0)
            {
                var padEnd = Min(cursor.AddTicks(interval - remainder), boundary);
                cursor = AddFiller(channel.Id, block?.Id, scope.Fillers, FillerPosition.Padding, item, sequence,
                    cursor, padEnd, programmes, fillerAirs);
                if (cursor < padEnd)
                {
                    programmes.Add(Slate(channel, cursor, padEnd, block?.Id, sequence));
                    cursor = padEnd;
                }
            }
        }

        return (cursor, true);
    }

    private static DateTimeOffset AddFiller(Guid channelId, Guid? blockId, PreparedFiller[] pools, FillerPosition position,
        MediaItem programme, long sequence, DateTimeOffset cursor, DateTimeOffset? end, List<Programme> programmes,
        Dictionary<Guid, DateTimeOffset> aired)
    {
        var filler = PickFiller(channelId, blockId, pools, position, programme, sequence, cursor, end, aired);
        return filler is null ? cursor : AppendFiller(channelId, blockId, filler, sequence, cursor, programmes, aired);
    }

    private static MediaItem? PickFiller(Guid channelId, Guid? blockId, PreparedFiller[] pools, FillerPosition position,
        MediaItem programme, long sequence, DateTimeOffset cursor, DateTimeOffset? end, Dictionary<Guid, DateTimeOffset> aired)
    {
        foreach (var pool in pools.Where(pool => pool.Definition.Position == position && pool.Items.Length > 0))
        {
            var rule = pool.Definition;
            if (sequence % rule.EveryNthProgramme != rule.EveryNthProgramme - 1 ||
                (rule.ProgrammeGenres.Length > 0 && !programme.Genres.Intersect(rule.ProgrammeGenres, StringComparer.OrdinalIgnoreCase).Any()))
            {
                continue;
            }

            var maximumDuration = TimeSpan.FromSeconds(rule.MaximumSeconds);
            if (end is not null && end - cursor < maximumDuration)
            {
                maximumDuration = end.Value - cursor;
            }

            var repeatInterval = TimeSpan.FromMinutes(rule.MinimumRepeatMinutes);
            var first = (int)(StableIdentity.Seed(channelId, blockId ?? Guid.Empty, sequence, (ulong)position + 2) % (ulong)pool.Items.Length);
            for (var index = 0; index < pool.Items.Length; index++)
            {
                var item = pool.Items[(first + index) % pool.Items.Length];
                if (item.Duration <= maximumDuration && (!aired.TryGetValue(item.Id, out var last) || cursor - last >= repeatInterval))
                {
                    return item;
                }
            }
        }

        return null;
    }

    private static DateTimeOffset AppendFiller(Guid channelId, Guid? blockId, MediaItem filler, long sequence,
        DateTimeOffset cursor, List<Programme> programmes, Dictionary<Guid, DateTimeOffset> aired)
    {
        var end = cursor + filler.Duration;
        programmes.Add(WithMedia(channelId, blockId, filler, ProgrammeKind.Filler, cursor, end, TimeSpan.Zero,
            sequence, aired.ContainsKey(filler.Id), advancesSequence: false));
        aired[filler.Id] = cursor;
        return end;
    }

    private static Programme WithMedia(Guid channelId, Guid? blockId, MediaItem item, ProgrammeKind kind, DateTimeOffset start,
        DateTimeOffset end, TimeSpan offset, long sequence, bool repeat, bool advancesSequence) => new()
    {
        Id = StableIdentity.ForProgramme(channelId, start),
        Kind = kind,
        MediaId = item.Id,
        Start = start,
        End = end,
        MediaOffset = offset,
        Title = item.Title,
        OriginalTitle = item.OriginalTitle,
        SeriesTitle = item.SeriesTitle,
        Description = item.Description,
        Genres = item.Genres,
        SeasonNumber = item.SeasonNumber,
        EpisodeNumber = item.EpisodeNumber,
        Year = item.Year,
        Rating = item.Rating,
        PremiereDate = item.PremiereDate,
        ArtworkItemId = item.ArtworkItemId,
        IsRepeat = repeat,
        BlockId = blockId,
        Sequence = sequence,
        AdvancesSequence = advancesSequence
    };

    private static Programme Slate(ChannelDefinition channel, DateTimeOffset start, DateTimeOffset end, Guid? block, long sequence) =>
        new()
        {
            Id = StableIdentity.ForProgramme(channel.Id, start),
            Kind = ProgrammeKind.Slate,
            Title = channel.Name,
            Start = start,
            End = end,
            BlockId = block,
            Sequence = sequence
        };

    private static void Preserve(ChannelSchedule previous, List<Programme> retained, DateTimeOffset anchor, DateTimeOffset history,
        DateTimeOffset cutoff, bool regenerate, Dictionary<Guid, long> priorSequences,
        Dictionary<Guid, DateTimeOffset> priorMediaAirs, Dictionary<Guid, DateTimeOffset> priorFillerAirs)
    {
        Programme? last = null;
        foreach (var item in previous.Programmes)
        {
            if (item.End <= history)
            {
                Track(item, priorSequences, priorMediaAirs, priorFillerAirs);
                continue;
            }

            if (regenerate && item.Start >= cutoff && !SharesProgrammingRun(last, item))
            {
                break;
            }

            last = item;
            retained.Add(item);
        }

        if (retained.Count > 0 && retained[^1].End < anchor)
        {
            foreach (var item in retained)
            {
                Track(item, priorSequences, priorMediaAirs, priorFillerAirs);
            }

            retained.Clear();
        }
    }

    private static bool SharesProgrammingRun(Programme? previous, Programme current) =>
        previous is not null && previous.BlockId == current.BlockId && previous.Sequence == current.Sequence &&
        (previous.Kind != ProgrammeKind.Slate || current.Kind != ProgrammeKind.Slate);

    private static void Track(Programme programme, Dictionary<Guid, long> sequences, Dictionary<Guid, DateTimeOffset> mediaAirs,
        Dictionary<Guid, DateTimeOffset> fillerAirs)
    {
        if (programme.AdvancesSequence)
        {
            var scopeId = programme.BlockId ?? Guid.Empty;
            sequences[scopeId] = Math.Max(sequences.GetValueOrDefault(scopeId), checked(programme.Sequence + 1));
        }

        if (programme.MediaId is Guid id)
        {
            var airs = programme.Kind == ProgrammeKind.Filler ? fillerAirs : mediaAirs;
            if ((programme.Kind == ProgrammeKind.Filler || programme.MediaOffset == TimeSpan.Zero) &&
                (!airs.TryGetValue(id, out var air) || air < programme.Start))
            {
                airs[id] = programme.Start;
            }
        }
    }

    private static ChannelSchedule Snapshot(Guid channelId, List<Programme> programmes, Dictionary<Guid, long> priorSequences,
        Dictionary<Guid, DateTimeOffset> mediaAirs, Dictionary<Guid, DateTimeOffset> fillerAirs, DateTimeOffset now)
    {
        var oldestRelevant = now.AddMinutes(-ConfigurationValidation.MaximumRepeatMinutes);
        return new ChannelSchedule
        {
            ChannelId = channelId,
            Programmes = programmes.ToArray(),
            PriorSequences = priorSequences,
            PriorMediaAirs = mediaAirs.Where(pair => pair.Value >= oldestRelevant).ToDictionary(),
            PriorFillerAirs = fillerAirs.Where(pair => pair.Value >= oldestRelevant).ToDictionary()
        };
    }

    private static DateTimeOffset Min(DateTimeOffset timestamp, DateTimeOffset? boundary) =>
        boundary is DateTimeOffset earlier && earlier < timestamp ? earlier : timestamp;

    private static DateTimeOffset StartOfMinute(DateTimeOffset utc) =>
        utc.AddTicks(-(utc.UtcTicks % TimeSpan.TicksPerMinute));

    private static void EnsureValid(IReadOnlyList<string> errors, string parameter)
    {
        if (errors.Count > 0)
        {
            throw new ArgumentException(string.Join(" ", errors), parameter);
        }
    }

    private sealed record PreparedFiller(FillerPool Definition, MediaItem[] Items);

    private sealed record Scope(PlaybackPool Content, ChannelRules Rules, PreparedFiller[] Fillers, bool IsCommercial);
}
