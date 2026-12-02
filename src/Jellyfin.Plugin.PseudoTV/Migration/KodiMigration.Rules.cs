using System.Globalization;
using System.Text.Json;
using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.Migration;

public static partial class KodiMigration
{
    // Numeric IDs from constants.py in the pinned PseudoTV Live nightly (Lunatixz, GPL-3.0-or-later).
    private static readonly Dictionary<int, int> LegacyIds = new()
    {
        [2] = 100, [50] = 101, [51] = 102, [52] = 103, [53] = 104, [54] = 105, [55] = 106,
        [1] = 200, [3] = 201, [4] = 202, [3000] = 300, [497] = 400,
        [950] = 505, [951] = 506, [800] = 600, [999] = 605, [998] = 700,
        [1000] = 701, [2999] = 706, [505] = 1100
    };

    private static KodiRuleDialect DetectDialect(JsonElement channels)
    {
        var legacy = false;
        var nightly = false;
        foreach (var channel in channels.EnumerateArray())
        {
            var rules = Property(channel, "rules");
            if (rules.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            foreach (var rule in rules.EnumerateObject())
            {
                if (!TryRuleId(rule.Name, out var id) || id == 505)
                {
                    continue;
                }

                legacy |= LegacyIds.ContainsKey(id);
                nightly |= LegacyIds.ContainsValue(id) || id is 1101 or 1102 or 1103 or 1104;
            }
        }

        return (legacy, nightly) switch
        {
            (true, false) => KodiRuleDialect.Legacy,
            (false, true) => KodiRuleDialect.Nightly,
            _ => KodiRuleDialect.Auto
        };
    }

    private static (ChannelRules Rules, ScheduleBlock[] Blocks, bool ShowInGuide, ChannelExportRules? ExportRules) ReadRules(
        JsonElement input, int index, Guid channelId, KodiRuleDialect dialect,
        IReadOnlyDictionary<string, KodiSourceMatch[]> matches, List<KodiMigrationIssue> issues,
        List<int> supported, ref Guid? logo)
    {
        var rules = new ChannelRules();
        var showInGuide = true;
        var blocks = new List<ScheduleBlock>();
        var fillers = new List<FillerPool>();
        var hasFillerOverride = false;
        ChannelExportRules? exportRules = null;
        if (input.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return (rules, [], true, null);
        }

        if (input.ValueKind != JsonValueKind.Object || input.EnumerateObject().Take(65).Count() > 64)
        {
            issues.Add(new(index, "RuleShape", "Channel rules must be an object containing up to 64 rules.", true));
            return (rules, [], true, null);
        }

        var mapped = new SortedDictionary<int, JsonElement>();
        foreach (var property in input.EnumerateObject())
        {
            if (!TryRuleId(property.Name, out var id))
            {
                issues.Add(new(index, "RuleId", "A Kodi rule has an invalid numeric ID.", true));
                continue;
            }

            if (id == 505 && dialect == KodiRuleDialect.Auto)
            {
                issues.Add(new(index, "RuleDialect", "Select a rule dialect to interpret ambiguous rule 505.", RuleId: id));
                continue;
            }

            if ((dialect == KodiRuleDialect.Legacy || dialect == KodiRuleDialect.Auto) && LegacyIds.TryGetValue(id, out var replacement))
            {
                id = replacement;
            }

            var values = Property(property.Value, "values");
            if (values.ValueKind != JsonValueKind.Object || !mapped.TryAdd(id, values))
            {
                issues.Add(new(index, "RuleShape", FormattableString.Invariant($"Rule {id} has invalid or duplicate options."), true, id));
            }
        }

        foreach (var (id, values) in mapped)
        {
            var firstIssue = issues.Count;
            var first = Property(values, "0");
            switch (id)
            {
                case 502 when KnownOptions(values, "0", "1", "2", "3", "4", "5"):
                    AddFillers(values, preRoll: true);
                    break;
                case 503 when KnownOptions(values, "0", "1", "2", "3", "4", "5", "6", "7"):
                    AddFillers(values, preRoll: false);
                    break;
                case 505 when TryPlaybackOrder(values, out var order):
                    rules = rules with { Order = order };
                    break;
                case 603 when ReadNumber(first, 0, 0, 0, out _) && KnownOptions(values, "0", "1") &&
                    ReadHiddenGroups(Property(values, "1"), out var excludedGenres):
                    rules = rules with { Filter = (rules.Filter ?? new()) with { ExcludeGenres = excludedGenres } };
                    break;
                case 604 when ReadNumber(first, 0, 0, 1440, out var min) &&
                    ReadNumber(Property(values, "1"), 0, 0, 1440, out var max) &&
                    (max == 0 || min <= max) && KnownOptions(values, "0", "1"):
                    rules = rules with
                    {
                        Filter = (rules.Filter ?? new()) with { MinimumSeconds = ToSeconds(min), MaximumSeconds = ToSeconds(max) }
                    };
                    break;
                case 605 when ReadFlag(first, true, out var shuffle) && KnownOptions(values, "0"):
                    if (shuffle)
                    {
                        rules = rules with { Order = PlaybackOrder.Shuffle };
                    }

                    break;
                case 700 when ReadFlag(first, false, out var orderedEpisodes) && KnownOptions(values, "0"):
                    if (orderedEpisodes)
                    {
                        rules = rules with { Order = PlaybackOrder.InterleavedSeries };
                    }

                    break;
                case 701 when ReadNumber(first, 0, 0, 1, out var chunk) && KnownOptions(values, "0", "1", "2") &&
                    ReadFlag(Property(values, "1"), true, out var forceEpisode) &&
                    ReadFlag(Property(values, "2"), false, out var forceRandom) && (chunk == 0 || forceEpisode && !forceRandom):
                    if (chunk == 1)
                    {
                        rules = rules with { Order = PlaybackOrder.InterleavedSeries };
                    }

                    break;
                case 703 when ReadNumber(first, 0, 0, 25, out var seriesRunLimit) && KnownOptions(values, "0"):
                    rules = rules with { SeriesRunLimit = seriesRunLimit };
                    break;
                case 704 when ReadNumber(first, 0, 0, 365, out var recentFirstDays) && KnownOptions(values, "0"):
                    rules = rules with { RecentFirstDays = recentFirstDays };
                    break;
                case 705 when KnownOptions(values, "0", "1") &&
                    ReadNumber(Property(values, "1"), 1, 1, 3, out var boost) &&
                    (StringValue(first, 100) is not null || !HasValue(first)):
                    var genre = StringValue(first, 100);
                    rules = rules with { GenreWeight = new GenreWeight(genre ?? string.Empty, genre is null ? 1 : boost) };
                    break;
                case 706 when ReadFlag(first, true, out var repeat) && KnownOptions(values, "0"):
                    rules = rules with { Repeat = repeat };
                    break;
                case 1100 when ReadFlag(first, false, out var hidden) && KnownOptions(values, "0"):
                    showInGuide = !hidden;
                    break;
                case 1101 when KnownOptions(values, "0") && ReadHiddenGroups(first, out var groups):
                    exportRules = (exportRules ?? new()) with { HiddenGroups = groups };
                    break;
                case 1102 when KnownOptions(values, "0") && ReadOptionalText(first, MaximumPathLength, out var logoPath):
                    if (logoPath is not null)
                    {
                        if (ResolveArtwork(logoPath, matches) is { } artwork)
                        {
                            logo = artwork.Id;
                        }
                        else
                        {
                            issues.Add(new(index, "RuleArtwork", "The Kodi logo override has no unique indexed Jellyfin artwork match.", RuleId: id));
                        }
                    }

                    break;
                case 1103 when KnownOptions(values, "0") &&
                    ReadNumber(first, 0, 0, ConfigurationValidation.MaximumPlaylistStartNumber, out var startNumber):
                    exportRules = (exportRules ?? new()) with { PlaylistStartNumber = startNumber };
                    break;
                case 1104 when KnownOptions(values, "0") &&
                    ReadOptionalText(first, ConfigurationValidation.MaximumExportLabelLength, out var label):
                    exportRules = (exportRules ?? new()) with { Label = label };
                    break;
                case 507 when ReadNumber(Property(values, "2"), 22, 0, 23, out var nightStart) &&
                    ReadNumber(Property(values, "3"), 6, 0, 23, out var nightEnd) &&
                    nightStart != nightEnd && KnownOptions(values, "0", "1", "2", "3"):
                    AddDaypart(first, nightEnd, nightStart, "day");
                    AddDaypart(Property(values, "1"), nightStart, nightEnd, "night");
                    break;
                default:
                    issues.Add(new(index, "RuleUnsupported",
                        FormattableString.Invariant($"Rule {id} or its options require manual review."), RuleId: id));
                    break;
            }

            if (issues.Count == firstIssue)
            {
                supported.Add(id);
            }
        }

        if (hasFillerOverride)
        {
            rules = rules with { Fillers = new FillerSettings { Pools = fillers.ToArray() } };
        }

        return (rules, blocks.ToArray(), showInGuide, exportRules);

        void AddFillers(JsonElement values, bool preRoll)
        {
            var ruleId = preRoll ? 502 : 503;
            if (!ReadNumber(Property(values, "0"), -1, -1, preRoll ? 0 : 3, out var count) ||
                !ReadNumber(Property(values, "1"), 25, 0, 100, out var chance))
            {
                issues.Add(new(index, "RuleFillerOptions", "The filler count or chance is invalid.", true, ruleId));
                return;
            }

            hasFillerOverride = true;
            if (count == 0 || chance == 0)
            {
                return;
            }

            var position = preRoll ? FillerPosition.PreRoll : FillerPosition.PostRoll;
            var primary = Property(values, preRoll ? "4" : "3");
            var secondary = Property(values, "5");
            var sources = ReadSources(primary, index, "FillerSource", matches, issues)
                .Concat(ReadSources(secondary, index, "FillerSource", matches, issues)).Distinct().ToArray();
            if (sources.Length > 0)
            {
                fillers.Add(new FillerPool { Position = position, Sources = Filter(sources),
                    EveryNthProgramme = (int)Math.Round(100d / chance, MidpointRounding.AwayFromZero) });
            }

            if (chance != 100 || count > 1 || sources.Length == 0 ||
                HasValue(Property(values, "2")) || HasValue(Property(values, preRoll ? "3" : "4")) ||
                !preRoll && (!ReadFlag(Property(values, "6"), false, out var trailers) || trailers ||
                    !ReadFlag(Property(values, "7"), false, out var extras) || extras))
            {
                issues.Add(new(index, "RuleFillerOptions",
                    "Review bounded single-clip playout, deterministic cadence, missing folders and Kodi provider options.", RuleId: ruleId));
            }
        }

        void AddDaypart(JsonElement source, int start, int end, string slot)
        {
            if (!HasValue(source))
            {
                return;
            }

            var sources = ReadSources(source, index, "RuleDaypart", matches, issues);
            if (sources.Length == 0)
            {
                issues.Add(new(index, "RuleDaypart", "A configured daypart requires a known Jellyfin source."));
                return;
            }

            blocks.Add(new ScheduleBlock
            {
                Id = StableGuid("daypart", channelId.ToString("N"), slot),
                StartTime = new(start, 0),
                EndTime = new(end, 0),
                Sources = Filter(sources)
            });
        }
    }

    private static bool TryPlaybackOrder(JsonElement values, out PlaybackOrder order)
    {
        order = PlaybackOrder.Sequential;
        if (!KnownOptions(values, "0", "1", "2", "3") ||
            !ReadFlag(Property(values, "2"), true, out var articles) ||
            !ReadFlag(Property(values, "3"), true, out _))
        {
            return false;
        }

        var methodValue = Property(values, "0");
        var directionValue = Property(values, "1");
        var method = StringValue(methodValue, 40);
        var direction = StringValue(directionValue, 12);
        if (method is null && methodValue.ValueKind != JsonValueKind.Undefined ||
            direction is null && directionValue.ValueKind != JsonValueKind.Undefined)
        {
            return false;
        }

        method ??= "random";
        direction ??= "ascending";
        var mapped = (method.ToLowerInvariant(), direction.ToLowerInvariant()) switch
        {
            ("random", "ascending" or "descending") => PlaybackOrder.Shuffle,
            ("title", "ascending") when !articles => PlaybackOrder.Sequential,
            ("episode", "ascending") => PlaybackOrder.EpisodeOrder,
            ("dateadded", "descending") => PlaybackOrder.RecentlyAdded,
            ("premiered", "ascending") => PlaybackOrder.PremiereDate,
            _ => (PlaybackOrder?)null
        };
        order = mapped ?? PlaybackOrder.Sequential;
        return mapped.HasValue;
    }

    private static bool TryRuleId(string input, out int id) =>
        int.TryParse(input, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id >= 0;

    private static bool KnownOptions(JsonElement values, params string[] names) =>
        values.EnumerateObject().All(option => names.Contains(option.Name, StringComparer.Ordinal));

    private static bool ReadNumber(JsonElement value, int fallback, int minimum, int maximum, out int number)
    {
        number = fallback;
        return value.ValueKind == JsonValueKind.Undefined ||
            TryInt(value, out number) && number >= minimum && number <= maximum;
    }

    private static bool ReadFlag(JsonElement value, bool fallback, out bool enabled)
    {
        enabled = fallback;
        return value.ValueKind == JsonValueKind.Undefined || TryBoolean(value, out enabled);
    }

    private static bool ReadHiddenGroups(JsonElement value, out string[] groups)
    {
        groups = [];
        if (!ReadOptionalText(value, 500, out var text))
        {
            return false;
        }

        if (text is not null)
        {
            groups = text.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        return groups.Length <= 128 && groups.All(group => group.Length <= ConfigurationValidation.MaximumLabelLength);
    }

    private static bool ReadOptionalText(JsonElement value, int maximumLength, out string? text)
    {
        text = StringValue(value, maximumLength);
        return value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined || text is not null ||
            value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString());
    }

    private static int? ToSeconds(int minutes) => minutes == 0 ? null : minutes * 60;
}
