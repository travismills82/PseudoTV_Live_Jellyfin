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
        IReadOnlyDictionary<string, KodiSourceMatch[]> matches, List<KodiMigrationIssue> issues)
    {
        var rules = new ChannelRules();
        var showInGuide = true;
        var blocks = new List<ScheduleBlock>();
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
                issues.Add(new(index, "RuleDialect", "Select a rule dialect to interpret ambiguous rule 505."));
                continue;
            }

            if ((dialect == KodiRuleDialect.Legacy || dialect == KodiRuleDialect.Auto) && LegacyIds.TryGetValue(id, out var replacement))
            {
                id = replacement;
            }

            var values = Property(property.Value, "values");
            if (values.ValueKind != JsonValueKind.Object || !mapped.TryAdd(id, values))
            {
                issues.Add(new(index, "RuleShape", FormattableString.Invariant($"Rule {id} has invalid or duplicate options."), true));
            }
        }

        foreach (var (id, values) in mapped)
        {
            var first = Property(values, "0");
            switch (id)
            {
                case 604 when ReadNumber(first, 0, 0, 1440, out var min) &&
                    ReadNumber(Property(values, "1"), 0, 0, 1440, out var max) &&
                    (max == 0 || min <= max) && KnownOptions(values, "0", "1"):
                    rules = rules with
                    {
                        Filter = new MediaFilter { MinimumSeconds = ToSeconds(min), MaximumSeconds = ToSeconds(max) }
                    };
                    break;
                case 605 when ReadFlag(first, true, out var shuffle) && KnownOptions(values, "0"):
                    if (shuffle)
                    {
                        rules = rules with { Order = PlaybackOrder.Shuffle };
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
                        FormattableString.Invariant($"Rule {id} or its options require manual review.")));
                    break;
            }
        }

        return (rules, blocks.ToArray(), showInGuide, exportRules);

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
