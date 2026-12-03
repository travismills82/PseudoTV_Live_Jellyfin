using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.Migration;

public enum KodiRuleDialect { Auto, Legacy, Nightly }

public enum KodiSourceKind { Item, Library, Folder, Series, Season, Playlist, Collection, Artwork }

public sealed record KodiMigrationRequest(string ChannelsJson, string? SettingsXml, KodiRuleDialect Dialect)
{
    public KodiPathMapping[]? PathMappings { get; init; }
}

public sealed record KodiSourceMatch(Guid Id, KodiSourceKind Kind);

public sealed record KodiMigrationIssue(int? ChannelIndex, string Code, string Message, bool IsError = false, int? RuleId = null);

public enum KodiChannelAction { Add, Update, NumberConflict, CapacityExceeded, Invalid }

public sealed record KodiChannelDecision(int ChannelIndex, string? Name, int? Number, Guid? Id,
    KodiChannelAction Action, int[] SupportedRules);

public sealed record KodiSettingsPreview(bool? AutoTune, int? GuideDays, ChannelRules Defaults)
{
    public bool HasChanges => AutoTune.HasValue || GuideDays.HasValue || Defaults.Order.HasValue || Defaults.Fillers is not null;
}

public sealed record KodiMigrationPreview(
    ChannelDefinition[] Channels, KodiSettingsPreview Settings, KodiMigrationIssue[] Issues, KodiChannelDecision[] Decisions)
{
    public long? Revision { get; init; }
    public bool CanRollback { get; init; }
    public string? PlanId { get; init; }
}

/// <summary>Builds a dry-run proposal from Kodi exports using only a caller-supplied media index.</summary>
public static partial class KodiMigration
{
    public const int MaximumInputBytes = 1_048_576;
    private const int MaximumReferences = 2_000;
    private const int MaximumChannelReferences = 128;
    private const int MaximumPathLength = 1_024;

    public static KodiMigrationPreview Preview(
        string channelsJson,
        string? settingsXml,
        KodiRuleDialect dialect,
        Func<IReadOnlyList<string>, IReadOnlyDictionary<string, KodiSourceMatch[]>> resolvePaths,
        IReadOnlyList<ChannelDefinition>? existingChannels = null)
    {
        ArgumentNullException.ThrowIfNull(channelsJson);
        ArgumentNullException.ThrowIfNull(resolvePaths);
        if (!Enum.IsDefined(dialect) || channelsJson.Length > MaximumInputBytes ||
            settingsXml?.Length > MaximumInputBytes || Encoding.UTF8.GetByteCount(channelsJson) +
            (settingsXml is null ? 0 : Encoding.UTF8.GetByteCount(settingsXml)) > MaximumInputBytes)
        {
            throw new ArgumentException("Invalid migration dialect or migration input exceeds 1 MiB.");
        }

        using var document = ParseChannels(channelsJson);
        var root = document.RootElement;
        var channelArray = root.GetProperty("channels");
        var issues = new List<KodiMigrationIssue>();
        var settings = ReadSettings(settingsXml, issues);
        var paths = channelArray.EnumerateArray().SelectMany(PotentialPaths).Distinct(StringComparer.Ordinal)
            .Take(MaximumReferences + 1).ToArray();
        if (paths.Length > MaximumReferences)
        {
            throw new ArgumentException("A migration supports up to 2,000 distinct local source references.");
        }

        var matches = paths.Length > 0
            ? resolvePaths(paths)
            : new Dictionary<string, KodiSourceMatch[]>(StringComparer.Ordinal);
        var selectedDialect = dialect == KodiRuleDialect.Auto ? DetectDialect(channelArray) : dialect;
        var channels = new List<ChannelDefinition>(channelArray.GetArrayLength());
        var decisions = new List<KodiChannelDecision>(channelArray.GetArrayLength());
        var existing = (existingChannels ?? []).ToDictionary(channel => channel.Id);
        var existingNumbers = existing.Values.ToDictionary(channel => channel.Number, channel => channel.Id);
        var freeSlots = ConfigurationValidation.MaximumTotalChannels - existing.Count;
        var numbers = new HashSet<int>();
        var ids = new HashSet<Guid>();
        var instance = StringValue(Property(root, "uuid"), MaximumPathLength) ?? string.Empty;
        var index = 0;
        foreach (var source in channelArray.EnumerateArray())
        {
            index++;
            if (source.ValueKind != JsonValueKind.Object || StringValue(Property(source, "name"),
                ConfigurationValidation.MaximumLabelLength) is not { } name || !TryInt(Property(source, "number"), out var number) ||
                number is < 1 or > ConfigurationValidation.MaximumChannelNumber)
            {
                issues.Add(new(index, "ChannelDefinition", "A valid channel name and number are required.", true));
                decisions.Add(new(index, null, null, null, KodiChannelAction.Invalid, []));
                continue;
            }

            var originalId = StringValue(Property(source, "id"), MaximumPathLength) ?? number.ToString(CultureInfo.InvariantCulture);
            var id = StableChannelId(instance, originalId);
            if (numbers.Contains(number) || ids.Contains(id))
            {
                issues.Add(new(index, "DuplicateChannel", "The source repeats a channel ID or number.", true));
                decisions.Add(new(index, name, number, id, KodiChannelAction.Invalid, []));
                continue;
            }

            var supported = new List<int>();
            var channel = ReadChannel(source, index, id, number, name, selectedDialect, matches, issues, supported);
            if (channel is null)
            {
                decisions.Add(new(index, name, number, id, KodiChannelAction.Invalid, supported.ToArray()));
                continue;
            }

            channels.Add(channel);
            ids.Add(id);
            numbers.Add(number);
            var action = KodiChannelAction.Add;
            if (existingNumbers.TryGetValue(number, out var ownerId) && ownerId != id)
            {
                action = KodiChannelAction.NumberConflict;
            }
            else if (existing.ContainsKey(id))
            {
                action = KodiChannelAction.Update;
            }
            else if (freeSlots == 0)
            {
                action = KodiChannelAction.CapacityExceeded;
            }
            else
            {
                freeSlots--;
            }

            decisions.Add(new(index, name, number, id, action, supported.ToArray()));
        }

        if (Property(root, "plugins") is { ValueKind: JsonValueKind.Array } plugins &&
            plugins.EnumerateArray().Any(plugin => HasValue(Property(plugin, "name")) || HasValue(Property(plugin, "vod")) ||
                HasValue(Property(plugin, "live"))))
        {
            issues.Add(new(null, "KodiPlugins", "Kodi plug-in recommendations require replacement Jellyfin sources."));
        }

        return new(channels.ToArray(), settings, issues.ToArray(), decisions.ToArray());
    }

    private static JsonDocument ParseChannels(string input)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(input, new JsonDocumentOptions { MaxDepth = 24 });
        }
        catch (JsonException)
        {
            throw new ArgumentException("Kodi channel input must be valid JSON.");
        }

        if (Property(document.RootElement, "channels") is not { ValueKind: JsonValueKind.Array } channels ||
            channels.GetArrayLength() > ConfigurationValidation.MaximumTotalChannels || HasDuplicateProperties(document.RootElement))
        {
            document.Dispose();
            throw new ArgumentException("A Kodi export must contain up to 500 channels and unique JSON property names.");
        }

        return document;
    }

    private static ChannelDefinition? ReadChannel(JsonElement source, int index, Guid id, int number, string name,
        KodiRuleDialect dialect, IReadOnlyDictionary<string, KodiSourceMatch[]> matches, List<KodiMigrationIssue> issues,
        List<int> supportedRules)
    {
        var firstIssue = issues.Count;
        var resolvedPaths = ReadSources(Property(source, "path"), index, "ChannelSource", matches, issues);
        if (resolvedPaths.Length == 0)
        {
            issues.Add(new(index, "NoSources", "The channel has no resolved Jellyfin source.", true));
            return null;
        }

        var programSources = Filter(resolvedPaths);
        var groups = StringList(Property(source, "group"), ConfigurationValidation.MaximumLabelLength).ToArray();
        if (groups.Length > 1)
        {
            issues.Add(new(index, "MultipleGroups", "The first channel group is proposed. Additional groups require review."));
        }

        if (TryBoolean(Property(source, "radio"), out var radio) && radio)
        {
            programSources = programSources with { Kinds = [MediaKind.Audio] };
        }

        if (TryBoolean(Property(source, "favorite"), out var favorite) && favorite)
        {
            issues.Add(new(index, "Favorite", "Kodi favorites are personal settings. Set favorites in Jellyfin for each viewer."));
        }

        if (StringValue(Property(source, "catchup"), 32) is { } catchup && catchup != "none" ||
            HasValue(Property(source, "catchup-source")))
        {
            issues.Add(new(index, "Catchup", "Review the Kodi catch-up setting against native playback and recordings."));
        }

        Guid? logo = null;
        if (StringValue(Property(source, "logo"), MaximumPathLength) is { } logoPath)
        {
            if (ResolveArtwork(logoPath, matches) is { } artwork)
            {
                logo = artwork.Id;
            }
            else
            {
                issues.Add(new(index, "Logo", "The logo has no unique indexed Jellyfin artwork match."));
            }
        }

        var enableProperty = Property(source, "enable");
        if (enableProperty.ValueKind == JsonValueKind.Undefined)
        {
            enableProperty = Property(source, "enabled");
        }

        var enabled = enableProperty.ValueKind == JsonValueKind.Undefined;
        if (!enabled && !TryBoolean(enableProperty, out enabled))
        {
            issues.Add(new(index, "Enable", "The channel enabled flag is invalid.", true));
        }

        var (rules, blocks, showInGuide, exportRules) = ReadRules(Property(source, "rules"), index, id, dialect, matches, issues,
            supportedRules, ref logo);
        var channel = new ChannelDefinition
        {
            Id = id,
            Number = number,
            Name = name,
            Group = groups.FirstOrDefault(),
            Enabled = enabled && !issues.Skip(firstIssue).Any(NeedsReview),
            ShowInGuide = showInGuide,
            ExportRules = exportRules,
            LogoItemId = logo,
            Sources = programSources,
            Rules = rules,
            Blocks = blocks
        };

        if (ConfigurationValidation.Validate(channel).Count > 0)
        {
            issues.Add(new(index, "Validation", "The mapped channel failed the Jellyfin plugin configuration limits.", true));
            return null;
        }

        return channel;
    }

    private static bool NeedsReview(KodiMigrationIssue issue) => issue.IsError ||
        issue.Code.StartsWith("Rule", StringComparison.Ordinal) || issue.Code is "ChannelSource" or "FillerSource";

    private static KodiSourceMatch[] ReadSources(JsonElement paths, int index, string code,
        IReadOnlyDictionary<string, KodiSourceMatch[]> matches, List<KodiMigrationIssue> issues)
    {
        var list = StringList(paths, MaximumPathLength).Take(MaximumChannelReferences + 1).ToArray();
        if (HasValue(paths) && paths.ValueKind is not (JsonValueKind.String or JsonValueKind.Array) ||
            paths.ValueKind == JsonValueKind.String && HasValue(paths) && list.Length == 0)
        {
            issues.Add(new(index, code, "The source contains an invalid path value.", true));
            return [];
        }

        if (list.Length > MaximumChannelReferences)
        {
            issues.Add(new(index, code, "A source list supports up to 128 paths.", true));
            return [];
        }

        if (paths.ValueKind == JsonValueKind.Array && paths.GetArrayLength() != list.Length)
        {
            issues.Add(new(index, code, "The source list contains an invalid path value.", true));
        }

        var result = new List<KodiSourceMatch>();
        foreach (var (path, pathIndex) in list.Select((path, pathIndex) => (path, pathIndex + 1)))
        {
            if (!KodiPathMapper.IsReference(path))
            {
                issues.Add(new(index, code, FormattableString.Invariant($"Source {pathIndex} uses an unsupported Kodi path or URI.")));
                continue;
            }

            if (Resolve(path, matches, match => match.Kind != KodiSourceKind.Artwork) is not { } match)
            {
                issues.Add(new(index, code, FormattableString.Invariant($"Source {pathIndex} has no unique known Jellyfin match.")));
                continue;
            }

            result.Add(match);
        }

        return result.Distinct().ToArray();
    }

    private static KodiSourceMatch? ResolveArtwork(string path, IReadOnlyDictionary<string, KodiSourceMatch[]> matches) =>
        Resolve(path, matches, match => match.Kind == KodiSourceKind.Artwork);

    private static KodiSourceMatch? Resolve(string path, IReadOnlyDictionary<string, KodiSourceMatch[]> matches,
        Func<KodiSourceMatch, bool> allowed) =>
        matches.TryGetValue(path, out var mapped) && mapped.Where(allowed).ToArray() is [{ } match] &&
        match.Id != Guid.Empty && Enum.IsDefined(match.Kind) ? match : null;

    private static MediaFilter Filter(IEnumerable<KodiSourceMatch> matches)
    {
        var byType = matches.ToLookup(match => match.Kind, match => match.Id);
        return new MediaFilter
        {
            ItemIds = byType[KodiSourceKind.Item].ToArray(),
            LibraryIds = byType[KodiSourceKind.Library].ToArray(),
            FolderIds = byType[KodiSourceKind.Folder].ToArray(),
            CollectionIds = byType[KodiSourceKind.Collection].ToArray(),
            PlaylistIds = byType[KodiSourceKind.Playlist].ToArray(),
            SeriesIds = byType[KodiSourceKind.Series].ToArray(),
            SeasonIds = byType[KodiSourceKind.Season].ToArray()
        };
    }

    private static IEnumerable<string> PotentialPaths(JsonElement channel)
    {
        var path = StringList(Property(channel, "path"), MaximumPathLength);
        var logo = StringList(Property(channel, "logo"), MaximumPathLength);
        var rules = Property(channel, "rules");
        var fillerPaths = new[] { ("502", "4", "5"), ("503", "3", "5"), ("507", "0", "1"), ("1102", "0", "0") }
            .SelectMany(rule => new[] { rule.Item2, rule.Item3 }.SelectMany(value =>
                StringList(Property(Property(Property(rules, rule.Item1), "values"), value), MaximumPathLength)));
        return path.Concat(logo).Concat(fillerPaths).Where(KodiPathMapper.IsReference);
    }

    private static Guid StableChannelId(string instance, string source) => StableGuid("channel", instance, source);

    private static Guid StableGuid(string prefix, string scope, string key)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"PseudoTV/Kodi/{prefix}/v1\n{scope}\n{key}"));
        hash[6] = (byte)((hash[6] & 0x0f) | 0x80);
        hash[8] = (byte)((hash[8] & 0x3f) | 0x80);
        return new Guid(hash.AsSpan(0, 16), bigEndian: true);
    }

    private static bool HasDuplicateProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            return element.EnumerateArray().Any(HasDuplicateProperties);
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var keys = new HashSet<string>(StringComparer.Ordinal);
        return element.EnumerateObject().Any(property => !keys.Add(property.Name) || HasDuplicateProperties(property.Value));
    }

    private static JsonElement Property(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;

    private static string? StringValue(JsonElement value, int limit) =>
        value.ValueKind == JsonValueKind.String && value.GetString()?.Trim() is { Length: > 0 } text &&
        text.Length <= limit && !text.Any(char.IsControl) ? text : null;

    private static IEnumerable<string> StringList(JsonElement value, int limit)
    {
        if (value.ValueKind == JsonValueKind.Array)
        {
            return value.EnumerateArray().Select(item => StringValue(item, limit)).OfType<string>();
        }

        return StringValue(value, limit) is { } text ? [text] : [];
    }

    private static bool HasValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => false,
        JsonValueKind.Array => value.GetArrayLength() > 0,
        JsonValueKind.String => !string.IsNullOrWhiteSpace(value.GetString()),
        _ => true
    };

    private static bool TryInt(JsonElement value, out int result) => value.ValueKind == JsonValueKind.Number
        ? value.TryGetInt32(out result)
        : int.TryParse(StringValue(value, 16), NumberStyles.Integer, CultureInfo.InvariantCulture, out result);

    private static bool TryBoolean(JsonElement value, out bool result)
    {
        result = value.ValueKind == JsonValueKind.True;
        return value.ValueKind is JsonValueKind.True or JsonValueKind.False ||
            bool.TryParse(StringValue(value, 5), out result);
    }

    private static KodiSettingsPreview ReadSettings(string? xml, List<KodiMigrationIssue> issues)
    {
        if (string.IsNullOrWhiteSpace(xml))
        {
            return new(null, null, new());
        }

        XDocument document;
        try
        {
            using var input = new StringReader(xml);
            using var reader = XmlReader.Create(input, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaximumInputBytes
            });
            document = XDocument.Load(reader);
        }
        catch (XmlException)
        {
            throw new ArgumentException("Kodi settings input must be valid local settings XML without a document type.");
        }

        if (document.Root is not { Name.LocalName: "settings" } root || root.Elements().Take(513).Count() > 512)
        {
            throw new ArgumentException("Kodi settings must contain up to 512 setting records.");
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        bool? autoTune = null;
        int? guideDays = null;
        int? interleave = null;
        bool? episodeOrder = null;
        bool? randomOrder = null;
        var defaults = new ChannelRules();
        foreach (var setting in root.Elements())
        {
            var key = setting.Attribute("id")?.Value;
            if (setting.Name != "setting" || setting.HasElements || key is not { Length: > 0 and <= 80 } ||
                key.Any(character => !(char.IsAsciiLetterOrDigit(character) || character == '_')) || !names.Add(key))
            {
                issues.Add(new(null, "SettingShape", "A Kodi setting has an invalid or duplicate ID or structure.", true));
                continue;
            }

            var value = setting.Attribute("value")?.Value ?? setting.Value;
            switch (key)
            {
                case "Enable_Autotune" when bool.TryParse(value, out var enabled):
                    autoTune = enabled;
                    break;
                case "Max_Days" when int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var days) &&
                    days is >= 1 and <= 31:
                    guideDays = days;
                    break;
                case "Enable_Fillers" when bool.TryParse(value, out var fillers):
                    if (!fillers)
                    {
                        defaults = defaults with { Fillers = new FillerSettings() };
                    }
                    else
                    {
                        issues.Add(new(null, "UnsupportedSetting", "Enabled Kodi defaults need explicit Jellyfin filler sources."));
                    }

                    break;
                case "Enable_Even" when int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var chunk) && chunk is >= 0 and <= 25:
                    interleave = chunk;
                    break;
                case "Enable_Even_Force_Episode" when bool.TryParse(value, out var episode):
                    episodeOrder = episode;
                    break;
                case "Enable_Even_Force_Random" when bool.TryParse(value, out var random):
                    randomOrder = random;
                    break;
                case "Enable_Autotune":
                case "Max_Days":
                case "Enable_Fillers":
                case "Enable_Even":
                case "Enable_Even_Force_Episode":
                case "Enable_Even_Force_Random":
                    issues.Add(new(null, "SettingValue", $"Kodi setting {key} has an invalid value.", true));
                    break;
                default:
                    issues.Add(new(null, "UnsupportedSetting", $"Kodi setting {key} needs review and was omitted from the proposal."));
                    break;
            }
        }

        if (interleave == 1 && episodeOrder != false && randomOrder != true)
        {
            defaults = defaults with { Order = PlaybackOrder.InterleavedSeries };
        }
        else if (interleave > 0)
        {
            issues.Add(new(null, "UnsupportedSetting", "The Kodi episode distribution settings need manual review."));
        }

        return new(autoTune, guideDays, defaults);
    }
}
