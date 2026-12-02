using System.Globalization;
using System.Text;
using System.Xml;

namespace PseudoTV.Core;

public static class GuideExports
{
    public static void WriteM3u(TextWriter writer, IReadOnlyList<ChannelDefinition> channels,
        Func<ChannelDefinition, Uri> streamUri, Func<Guid, Uri?>? artworkUri = null, Uri? guideUri = null,
        bool includeChannelDetails = true)
    {
        writer.Write("#EXTM3U");
        if (guideUri is not null)
        {
            WriteAttribute(writer, "url-tvg", RequireHttp(guideUri).AbsoluteUri);
        }

        writer.Write('\n');
        var number = Eligible(channels)
            .Where(channel => channel.ExportRules?.PlaylistStartNumber > 0)
            .MaxBy(channel => (channel.Number, channel.Id))?.ExportRules?.PlaylistStartNumber;
        foreach (var channel in GetListedChannels(channels))
        {
            var name = DisplayName(channel, includeChannelDetails);
            writer.Write("#EXTINF:-1");
            WriteAttribute(writer, "tvg-id", ChannelKey(channel));
            WriteAttribute(writer, "tvg-name", name);
            WriteAttribute(writer, "tvg-chno", (number ?? channel.Number).ToString(CultureInfo.InvariantCulture));
            number += 1;
            if (includeChannelDetails && channel.Group is not null)
            {
                WriteAttribute(writer, "group-title", channel.Group);
            }

            if (includeChannelDetails && Artwork(channel.LogoItemId, artworkUri) is string logo)
            {
                WriteAttribute(writer, "tvg-logo", logo);
            }

            writer.Write(',');
            writer.WriteLine(OneLine(name));
            writer.WriteLine(RequireHttp(streamUri(channel)).AbsoluteUri);
        }
    }

    public static void WriteXmlTv(Stream destination, IReadOnlyList<ChannelDefinition> channels,
        IReadOnlyDictionary<Guid, ChannelSchedule> schedules, DateTimeOffset start, DateTimeOffset end,
        Func<Guid, Uri?>? artworkUri = null, CancellationToken cancellationToken = default,
        bool includeChannelDetails = true)
    {
        using var writer = XmlWriter.Create(destination, new XmlWriterSettings { Encoding = new UTF8Encoding(false) });
        writer.WriteStartDocument();
        writer.WriteStartElement("tv");
        writer.WriteAttributeString("generator-info-name", "PseudoTV Live for Jellyfin");
        var all = GetListedChannels(channels).ToArray();
        foreach (var channel in all)
        {
            writer.WriteStartElement("channel");
            writer.WriteAttributeString("id", ChannelKey(channel));
            Element(writer, "display-name", DisplayName(channel, includeChannelDetails));
            if (includeChannelDetails)
            {
                Icon(writer, Artwork(channel.LogoItemId, artworkUri));
            }
            writer.WriteEndElement();
        }

        foreach (var channel in all)
        {
            if (!schedules.TryGetValue(channel.Id, out var schedule))
            {
                continue;
            }

            DateTimeOffset? previousEnd = null;
            foreach (var programme in schedule.Between(start, end))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (programme.End <= programme.Start || programme.Start < previousEnd)
                {
                    throw new InvalidDataException("Programme guide contains an empty or overlapping entry.");
                }

                WriteProgramme(writer, channel, programme, artworkUri);
                previousEnd = programme.End;
            }
        }

        writer.WriteEndElement();
        writer.WriteEndDocument();
    }

    private static void WriteProgramme(XmlWriter writer, ChannelDefinition channel, Programme programme, Func<Guid, Uri?>? artworkUri)
    {
        writer.WriteStartElement("programme");
        writer.WriteAttributeString("channel", ChannelKey(channel));
        writer.WriteAttributeString("start", XmlTvTime(programme.Start));
        writer.WriteAttributeString("stop", XmlTvTime(programme.End));

        Element(writer, "title", programme.SeriesTitle ?? programme.Title);
        if (programme.SeriesTitle is not null)
        {
            Element(writer, "sub-title", programme.Title);
        }
        else if (!string.Equals(programme.Title, programme.OriginalTitle, StringComparison.Ordinal) &&
                 !string.IsNullOrWhiteSpace(programme.OriginalTitle))
        {
            Element(writer, "title", programme.OriginalTitle);
        }

        Element(writer, "desc", programme.Description);
        var date = programme.PremiereDate?.ToString("yyyyMMdd", CultureInfo.InvariantCulture) ??
                   programme.Year?.ToString("0000", CultureInfo.InvariantCulture);
        Element(writer, "date", date);
        foreach (var genre in programme.Genres)
        {
            Element(writer, "category", genre);
        }

        Icon(writer, Artwork(programme.ArtworkItemId, artworkUri));
        if (programme.SeasonNumber is int season && programme.EpisodeNumber is int episode && season >= 0 && episode > 0)
        {
            writer.WriteStartElement("episode-num");
            writer.WriteAttributeString("system", "onscreen");
            writer.WriteString(FormattableString.Invariant($"S{season:00}E{episode:00}"));
            writer.WriteEndElement();
            if (season > 0)
            {
                writer.WriteStartElement("episode-num");
                writer.WriteAttributeString("system", "xmltv_ns");
                writer.WriteString(FormattableString.Invariant($"{season - 1}.{episode - 1}."));
                writer.WriteEndElement();
            }
        }

        if (programme.IsRepeat)
        {
            writer.WriteStartElement("previously-shown");
            writer.WriteEndElement();
        }
        else if (programme.PremiereDate is DateTimeOffset premiere && premiere.Date == programme.Start.Date)
        {
            writer.WriteStartElement("premiere");
            writer.WriteEndElement();
        }

        if (!string.IsNullOrWhiteSpace(programme.Rating))
        {
            writer.WriteStartElement("rating");
            Element(writer, "value", programme.Rating);
            writer.WriteEndElement();
        }

        writer.WriteEndElement();
    }

    public static IEnumerable<ChannelDefinition> GetListedChannels(IReadOnlyList<ChannelDefinition> channels)
    {
        var hidden = Eligible(channels)
            .SelectMany(channel => channel.ExportRules?.HiddenGroups ?? [])
            .Select(group => group.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Eligible(channels)
            .Where(channel => hidden.Count == 0 || channel.Group is null || !hidden.Contains(channel.Group.Trim()))
            .OrderBy(channel => channel.Number)
            .ThenBy(channel => channel.Id);
    }

    private static IEnumerable<ChannelDefinition> Eligible(IEnumerable<ChannelDefinition> channels) =>
        channels.Where(channel => channel.Enabled && channel.ShowInGuide);

    private static string DisplayName(ChannelDefinition channel, bool includeChannelDetails) =>
        includeChannelDetails && !string.IsNullOrWhiteSpace(channel.ExportRules?.Label)
            ? channel.ExportRules.Label
            : channel.Name;

    private static string ChannelKey(ChannelDefinition channel) => channel.Id.ToString("N");

    private static string XmlTvTime(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + " +0000";

    private static string? Artwork(Guid? id, Func<Guid, Uri?>? resolve) =>
        id is Guid itemId && resolve?.Invoke(itemId) is Uri uri ? RequireHttp(uri).AbsoluteUri : null;

    private static Uri RequireHttp(Uri uri)
    {
        if (!uri.IsAbsoluteUri || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new ArgumentException("Guide URLs must be absolute HTTP or HTTPS URLs without user information.", nameof(uri));
        }

        return uri;
    }

    private static void WriteAttribute(TextWriter writer, string key, string value)
    {
        writer.Write(' ');
        writer.Write(key);
        writer.Write("=\"");
        writer.Write(OneLine(value).Replace('"', '\''));
        writer.Write('"');
    }

    private static string OneLine(string value)
    {
        var result = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            result.Append(char.IsControl(character) ? ' ' : character);
        }

        return result.ToString();
    }

    private static void Element(XmlWriter writer, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            var text = new StringBuilder(value.Length);
            foreach (var rune in value.EnumerateRunes())
            {
                if (!rune.IsBmp || XmlConvert.IsXmlChar((char)rune.Value))
                {
                    text.Append(rune.ToString());
                }
            }

            writer.WriteElementString(name, text.ToString());
        }
    }

    private static void Icon(XmlWriter writer, string? uri)
    {
        if (uri is not null)
        {
            writer.WriteStartElement("icon");
            writer.WriteAttributeString("src", uri);
            writer.WriteEndElement();
        }
    }
}
