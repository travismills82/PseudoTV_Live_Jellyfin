using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.PseudoTV.Streaming;

internal sealed partial class LiveSubtitleCues
{
    internal const int MaximumExtractedBytes = 4 * 1024 * 1024;
    private const int MaximumCues = 20_000;
    private readonly Cue[] _cues;

    private LiveSubtitleCues(Cue[] cues) => _cues = cues;

    internal static LiveSubtitleCues Read(string extracted)
    {
        var cues = new List<Cue>();
        foreach (var entry in extracted.ReplaceLineEndings("\n").Split("\n\n"))
        {
            if (cues.Count == MaximumCues)
            {
                break;
            }

            var first = entry.IndexOf('\n');
            var second = first < 0 ? -1 : entry.IndexOf('\n', first + 1);
            if (second < 0)
            {
                continue;
            }

            var timing = entry.AsSpan(first + 1, second - first - 1);
            var arrow = timing.IndexOf(" --> ", StringComparison.Ordinal);
            if (arrow < 0 || !ReadTime(timing[..arrow], out var start) || !ReadTime(timing[(arrow + 5)..], out var end)
                || end <= start)
            {
                continue;
            }

            // Permit readable text, line breaks and shaping. Discard styling and drawing
            // overrides from the source before passing the generated text to libass.
            var plainText = Styling().Replace(entry[(second + 1)..], string.Empty).Trim().Replace("\\", "＼")
                .Replace("{", "｛").Replace("}", "｝").Replace("<", "＜").Replace(">", "＞");
            if (!string.IsNullOrWhiteSpace(plainText))
            {
                cues.Add(new Cue(start, end, plainText));
            }
        }

        return new LiveSubtitleCues(cues.OrderBy(cue => cue.Start).ToArray());
    }

    internal string? ForSegment(TimeSpan seek, TimeSpan duration)
    {
        var output = new StringBuilder();
        var earliest = seek.Ticks / TimeSpan.TicksPerMillisecond;
        var latest = (seek + duration).Ticks / TimeSpan.TicksPerMillisecond;
        var id = 0;
        foreach (var cue in _cues)
        {
            if (cue.Start >= latest)
            {
                break;
            }

            if (cue.End <= earliest)
            {
                continue;
            }

            var start = Math.Max(cue.Start, earliest) - earliest;
            var end = Math.Min(cue.End, latest) - earliest;
            output.Append(++id).Append('\n').Append(FormatTime(start)).Append(" --> ").Append(FormatTime(end))
                .Append('\n').Append(cue.Text).Append("\n\n");
        }

        return id == 0 ? null : output.ToString();
    }

    private static bool ReadTime(ReadOnlySpan<char> value, out long milliseconds)
    {
        milliseconds = 0;
        return TimeSpan.TryParseExact(value, @"hh\:mm\:ss\,fff", CultureInfo.InvariantCulture, out var time)
            && (milliseconds = time.Ticks / TimeSpan.TicksPerMillisecond) >= 0;
    }

    private static string FormatTime(long value) => TimeSpan.FromMilliseconds(value).ToString(@"hh\:mm\:ss\,fff", CultureInfo.InvariantCulture);

    [GeneratedRegex(@"<[^>\r\n]{0,80}>|\{[^}\r\n]{0,120}\}", RegexOptions.NonBacktracking)]
    private static partial Regex Styling();

    private sealed record Cue(long Start, long End, string Text);
}
