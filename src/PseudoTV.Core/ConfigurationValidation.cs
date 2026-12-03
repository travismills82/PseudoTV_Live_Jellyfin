namespace PseudoTV.Core;

public static class ConfigurationValidation
{
    public const int MaximumLabelLength = 128;
    public const int MaximumChannelNumber = 999_999;
    public const int MaximumExportLabelLength = 200;
    public const int MaximumPlaylistStartNumber = 999;
    public const int MaximumChannels = 500;
    public const int MaximumTotalChannels = 1_000;
    public const int MaximumLineupEntries = 750_000;
    internal const int MaximumRepeatMinutes = 10_080;

    public static IReadOnlyList<string> Validate(ChannelDefinition channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        var errors = new List<string>();
        if (channel.Id == Guid.Empty)
        {
            errors.Add("Channel ID is required.");
        }

        Range(errors, channel.Number, 1, MaximumChannelNumber, "Channel number");
        Label(errors, channel.Name, "Channel name", required: true);
        Label(errors, channel.Group, "Channel group");
        Label(errors, channel.AutoKey, "Automatic channel key", maximumLength: 512);
        if (channel.LogoItemId == Guid.Empty)
        {
            errors.Add("Logo item ID is invalid.");
        }

        if (channel.Watermark is { } watermark)
        {
            if (!Enum.IsDefined(watermark.Position))
            {
                errors.Add("Station watermark position is invalid.");
            }

            Range(errors, watermark.OpacityPercent, 10, 100, "Station watermark opacity");
            Range(errors, watermark.SizePercent, 5, 20, "Station watermark size");
        }
        else
        {
            errors.Add("Station watermark must be an object.");
        }

        if (channel.GraphicWatermark is { } graphic)
        {
            if (!Enum.IsDefined(graphic.Position) || graphic.UploadId == Guid.Empty
                || (graphic.UseChannelArtwork && graphic.UploadId.HasValue))
            {
                errors.Add("Graphic watermark source or position is invalid.");
            }

            Range(errors, graphic.OpacityPercent, 10, 100, "Graphic watermark opacity");
            Range(errors, graphic.SizePercent, 5, 40, "Graphic watermark size");
            Range(errors, graphic.HorizontalMarginPercent, 0, 25, "Graphic watermark horizontal margin");
            Range(errors, graphic.VerticalMarginPercent, 0, 25, "Graphic watermark vertical margin");
        }

        if (channel.ExportRules is { } export)
        {
            Labels(errors, export.HiddenGroups, "Hidden export groups");
            Range(errors, export.PlaylistStartNumber, 0, MaximumPlaylistStartNumber, "Playlist starting number");
            Label(errors, export.Label, "Export label", maximumLength: MaximumExportLabelLength);
        }

        if (channel.Subtitles is { } subtitles)
        {
            if (!Enum.IsDefined(subtitles.Mode))
            {
                errors.Add("Live subtitle mode is invalid.");
            }

            if (subtitles.Language is { } language
                && (language.Length > 16 || !IsSubtitleLanguage(language)))
            {
                errors.Add("Live subtitle language must be a language tag such as en, eng or pt-BR.");
            }
        }

        Filter(errors, channel.Sources, "Channel sources");
        Rules(errors, channel.Rules, "Channel rules");
        if (channel.Blocks is null || channel.Blocks.Length > 64)
        {
            errors.Add("A channel supports up to 64 schedule blocks.");
            return errors;
        }

        var blockIds = new HashSet<Guid>();
        foreach (var block in channel.Blocks)
        {
            if (block is null || block.Id == Guid.Empty || !blockIds.Add(block.Id))
            {
                errors.Add("Each schedule block requires a unique ID.");
                continue;
            }

            Range(errors, block.Priority, -1000, 1000, "Block priority");
            Range(errors, block.Month, 1, 12, "Block month");
            Range(errors, block.DayOfMonth, 1, 31, "Block day");
            if (block.Days is null || block.Days.Length > 7 || block.Days.Any(day => !Enum.IsDefined(day)))
            {
                errors.Add("Block days must be valid days of the week.");
            }

            if (block.Holiday is Holiday holiday && !Enum.IsDefined(holiday))
            {
                errors.Add("Block holiday is invalid.");
            }

            if (block.FirstDate > block.LastDate)
            {
                errors.Add("Block date range is reversed.");
            }

            if (block.Sources is not null)
            {
                Filter(errors, block.Sources, "Block sources");
            }

            Rules(errors, block.Rules, "Block rules");
        }

        return errors;
    }

    private static bool IsSubtitleLanguage(string language)
    {
        var parts = language.Split('-');
        return parts[0].Length is 2 or 3 && parts[0].All(char.IsAsciiLetter)
            && parts.Skip(1).All(part => part.Length is >= 2 and <= 8 && part.All(char.IsAsciiLetterOrDigit));
    }

    public static IReadOnlyList<string> Validate(ChannelRules rules)
    {
        var errors = new List<string>();
        Rules(errors, rules, "Rules");
        return errors;
    }

    public static IReadOnlyList<string> Validate(MediaFilter sourceFilter)
    {
        var errors = new List<string>();
        Filter(errors, sourceFilter, "Media filter");
        return errors;
    }

    public static IReadOnlyList<string> Validate(ScheduleSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var errors = new List<string>();
        Range(errors, settings.GuideDays, 1, 31, "Guide days");
        Range(errors, settings.ProtectedMinutes, 0, 1440, "Protected minutes");
        Range(errors, settings.HistoryHours, 0, 48, "History hours");
        Range(errors, settings.FallbackMinutes, 1, 120, "Fallback minutes");
        Range(errors, settings.MaximumEntriesPerChannel, 500, 100_000, "Maximum schedule entries per channel");

        if (string.IsNullOrWhiteSpace(settings.TimeZoneId) || settings.TimeZoneId.Length > MaximumLabelLength ||
            !TimeZoneInfo.TryFindSystemTimeZoneById(settings.TimeZoneId, out _))
        {
            errors.Add("Schedule time zone must be a valid system time zone.");
        }

        return errors;
    }

    public static IReadOnlyList<string> Validate(AutoTuneOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var errors = new List<string>();
        Range(errors, options.MinimumItems, 1, 100_000, "Minimum items");
        Range(errors, options.MinimumMinutes, 0, 10_000_000, "Minimum minutes");
        Range(errors, options.MaximumChannels, 1, MaximumChannels, "Maximum automatic channels");
        Range(errors, options.StartingNumber, 1, MaximumChannelNumber, "Starting number");
        Range(errors, options.NumberStep, 1, 1000, "Channel number step");
        Range(errors, options.RecentDays, 1, 3650, "Recently added days");
        Ids(errors, options.IncludedLibraries, "Included libraries");
        Ids(errors, options.ExcludedLibraries, "Excluded libraries");
        Kinds(errors, options.IncludedKinds, "Included kinds");
        if (options.IncludedCategories is null || options.IncludedCategories.Length > Enum.GetValues<AutoTuneCategory>().Length ||
            options.IncludedCategories.Any(category => !Enum.IsDefined(category)) ||
            options.IncludedCategories.Distinct().Count() != options.IncludedCategories.Length)
        {
            errors.Add("Included automatic channel categories must be distinct and valid.");
        }
        Labels(errors, options.ExcludedGenres, "Excluded genres");
        Label(errors, options.NamePrefix, "Channel name prefix", maximumLength: 48);
        Label(errors, options.NameSuffix, "Channel name suffix", maximumLength: 48);
        if (options.NamePrefix is null || options.NameSuffix is null || options.SourceNames is null)
        {
            errors.Add("Automatic channel name settings cannot be null.");
        }

        Range(errors, options.AvailabilityMaximumAgeDays, 1, 365, "Availability evidence age");
        if (!MediaAffiliations.IsCountryCode(options.AvailabilityCountryCode) || !MediaAffiliations.IsCountryCode(options.HomeCountryCode))
        {
            errors.Add("Affiliation countries must use two-letter codes.");
        }

        if (options.AffiliationThresholds is null || options.AffiliationThresholds.Length > Enum.GetValues<MediaAffiliationKind>().Length ||
            options.AffiliationThresholds.Any(threshold => threshold is null || !Enum.IsDefined(threshold.Kind)) ||
            options.AffiliationThresholds.Select(threshold => threshold.Kind).Distinct().Count() != options.AffiliationThresholds.Length)
        {
            errors.Add("Affiliation thresholds must have distinct valid relationship types.");
        }
        else
        {
            foreach (var threshold in options.AffiliationThresholds)
            {
                Range(errors, threshold.MinimumItems, 1, 100_000, "Affiliation minimum items");
                Range(errors, threshold.MinimumMinutes, 0, 10_000_000, "Affiliation minimum minutes");
            }
        }

        if (options.AffiliationAliases is null || options.AffiliationAliases.Length > 128 ||
            options.AffiliationAliases.Any(alias => alias is null || !Enum.IsDefined(alias.Kind) ||
                !MediaAffiliations.ValidLabel(alias.Name, MaximumLabelLength) ||
                !MediaAffiliations.ValidLabel(alias.CanonicalName, MaximumLabelLength) ||
                (alias.EntityId is not null && !MediaAffiliations.ValidLabel(alias.EntityId, MaximumLabelLength))))
        {
            errors.Add("Affiliation aliases must contain no more than 128 valid mappings.");
        }
        else
        {
            var sourceNames = new Dictionary<(MediaAffiliationKind, string), (MediaAffiliationKind, string)>();
            var targets = new Dictionary<(MediaAffiliationKind, string), string?>();
            foreach (var alias in options.AffiliationAliases)
            {
                var source = (alias.Kind, MediaAffiliations.Normalize(alias.Name));
                var target = (alias.Kind, MediaAffiliations.Normalize(alias.CanonicalName));
                var entity = alias.EntityId is { } id ? MediaAffiliations.Normalize(id) : null;
                if (!sourceNames.TryAdd(source, target) || (targets.TryGetValue(target, out var previous) && previous != entity))
                {
                    errors.Add("Affiliation aliases cannot have duplicate names or conflicting canonical identities.");
                    break;
                }

                targets[target] = entity;
            }

            if (sourceNames.Values.Any(target => sourceNames.TryGetValue(target, out var redirect) && target != redirect))
            {
                errors.Add("Affiliation aliases must point directly to a canonical name.");
            }
        }

        Affiliations(errors, options.ExcludedAffiliations, "Excluded affiliations");
        return errors;
    }

    private static void Rules(List<string> errors, ChannelRules? rules, string scope)
    {
        if (rules is null)
        {
            errors.Add(scope + " must be an object.");
            return;
        }

        if (rules.Order is PlaybackOrder order && !Enum.IsDefined(order))
        {
            errors.Add(scope + " playback order is invalid.");
        }

        Range(errors, rules.MinimumRepeatMinutes, 0, MaximumRepeatMinutes, scope + " minimum repeat minutes");
        Range(errors, rules.PadToMinutes, 0, 120, scope + " padding minutes");
        Range(errors, rules.SeriesRunLimit, 0, 25, scope + " series run limit");
        Range(errors, rules.RecentFirstDays, 0, 365, scope + " recent-first days");
        if (rules.Filter is not null)
        {
            Filter(errors, rules.Filter, scope + " media filter");
        }

        if (rules.GenreWeight is { } weight)
        {
            Label(errors, weight.Keyword, scope + " genre weight keyword", required: weight.Multiplier > 1, maximumLength: 100);
            Range(errors, weight.Multiplier, 1, 3, scope + " genre weight multiplier");
        }

        if (rules.Fillers is null)
        {
            return;
        }

        Range(errors, rules.Fillers.MidRollAfterMinutes, 1, 1440, scope + " mid-roll position");
        if (rules.Fillers.Pools is null || rules.Fillers.Pools.Length > 16)
        {
            errors.Add(scope + " supports up to 16 filler pools.");
            return;
        }

        foreach (var pool in rules.Fillers.Pools)
        {
            if (pool is null || !Enum.IsDefined(pool.Position))
            {
                errors.Add(scope + " filler pool position is invalid.");
                continue;
            }

            Filter(errors, pool.Sources, scope + " filler media sources");
            if (pool.Sources?.HasExplicitSources != true && (pool.Sources?.RequiredLibraryIds?.Length ?? 0) == 0)
            {
                errors.Add(scope + " filler media requires explicit source IDs.");
            }

            Labels(errors, pool.ProgrammeGenres, scope + " filler genres");
            Range(errors, pool.EveryNthProgramme, 1, 1000, scope + " filler frequency");
            Range(errors, pool.MaximumSeconds, 1, 3600, scope + " maximum filler seconds");
            Range(errors, pool.MinimumRepeatMinutes, 0, MaximumRepeatMinutes, scope + " filler repeat minutes");
        }
    }

    private static void Filter(List<string> errors, MediaFilter? filter, string scope)
    {
        if (filter is null)
        {
            errors.Add(scope + " must be an object.");
            return;
        }

        Ids(errors, filter.ItemIds, scope + " item IDs");
        Ids(errors, filter.LibraryIds, scope + " library IDs");
        Ids(errors, filter.RequiredLibraryIds, scope + " required library IDs");
        Ids(errors, filter.ExcludeLibraryIds, scope + " excluded library IDs");
        Ids(errors, filter.FolderIds, scope + " folder IDs");
        Ids(errors, filter.CollectionIds, scope + " collection IDs");
        Ids(errors, filter.PlaylistIds, scope + " playlist IDs");
        Ids(errors, filter.SeriesIds, scope + " series IDs");
        Ids(errors, filter.SeasonIds, scope + " season IDs");
        Kinds(errors, filter.Kinds, scope + " media types");
        Labels(errors, filter.IncludeGenres, scope + " included genres");
        Labels(errors, filter.ExcludeGenres, scope + " excluded genres");
        Labels(errors, filter.Tags, scope + " tags");
        Labels(errors, filter.Studios, scope + " studios");
        Labels(errors, filter.Networks, scope + " networks");
        Affiliations(errors, filter.Affiliations, scope + " affiliations");
        Affiliations(errors, filter.ExcludedAffiliations, scope + " excluded affiliations", maximumSourceIdentities: 512);
        if (filter.ExcludedAffiliations is { Length: > 0 } && filter.Affiliations is not { Length: > 0 })
        {
            errors.Add(scope + " requires affiliation selectors when relationship exclusions are present.");
        }
        Labels(errors, filter.Languages, scope + " languages");
        Labels(errors, filter.Ratings, scope + " ratings");
        Range(errors, filter.MinimumYear, 1800, 2200, scope + " minimum year");
        Range(errors, filter.MaximumYear, 1800, 2200, scope + " maximum year");
        Range(errors, filter.MinimumSeconds, 1, 86_400, scope + " minimum duration");
        Range(errors, filter.MaximumSeconds, 1, 86_400, scope + " maximum duration");
        Range(errors, filter.AddedWithinDays, 1, 3650, scope + " added within days");

        if (filter.MinimumYear > filter.MaximumYear || filter.MinimumSeconds > filter.MaximumSeconds)
        {
            errors.Add(scope + " contains a reversed range.");
        }
    }

    private static void Affiliations(List<string> errors, MediaAffiliationFilter[]? filters, string scope, int maximumSourceIdentities = 256)
    {
        if (filters is null || filters.Length > 128 || filters.Any(filter => filter is null || !Enum.IsDefined(filter.Kind) ||
            !MediaAffiliations.ValidLabel(filter.Identity, MaximumLabelLength + 5) ||
            filter.SourceIdentities is null || filter.SourceIdentities.Length > maximumSourceIdentities ||
            filter.SourceIdentities.Any(identity => !MediaAffiliations.ValidLabel(identity, MaximumLabelLength + 5)) ||
            (filter.CountryCode is not null && !MediaAffiliations.IsCountryCode(filter.CountryCode)) ||
            (filter.CountryCode is not null && filter.RequireNoCountry) ||
            (filter.RequireStreamingOutlet && filter.Kind != MediaAffiliationKind.Distributor) ||
            (filter.MaximumAgeDays is < 1 or > 365)))
        {
            errors.Add(scope + " must contain no more than 128 valid relationship selectors.");
        }
    }

    private static void Range(List<string> errors, int? value, int min, int max, string field)
    {
        if (value < min || value > max)
        {
            errors.Add(FormattableString.Invariant($"{field} must be in the range {min}–{max}."));
        }
    }

    private static void Label(List<string> errors, string? value, string field, bool required = false,
        int maximumLength = MaximumLabelLength)
    {
        if ((required && string.IsNullOrWhiteSpace(value)) || value?.Length > maximumLength ||
            value?.Any(char.IsControl) == true)
        {
            errors.Add(field + " contains an invalid label.");
        }
    }

    private static void Kinds(List<string> errors, MediaKind[]? values, string field)
    {
        if (values is null || values.Length > 32 || values.Any(value => !Enum.IsDefined(value)))
        {
            errors.Add(field + " contains invalid media types.");
        }
    }

    private static void Ids(List<string> errors, Guid[]? values, string field)
    {
        if (values is null || values.Length > 10_000 || values.Contains(Guid.Empty))
        {
            errors.Add(field + " must contain no more than 10,000 valid IDs.");
        }
    }

    private static void Labels(List<string> errors, string[]? values, string field)
    {
        if (values is null || values.Length > 128 ||
            values.Any(value => string.IsNullOrWhiteSpace(value) || value.Length > MaximumLabelLength || value.Any(char.IsControl)))
        {
            errors.Add(field + " must contain no more than 128 valid labels.");
        }
    }
}
