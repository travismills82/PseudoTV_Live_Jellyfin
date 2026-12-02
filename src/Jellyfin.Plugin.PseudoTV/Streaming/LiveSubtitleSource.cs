using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Globalization;
using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.Streaming;

/// <summary>A single eligible local subtitle track from the authorized media source.</summary>
internal static class LiveSubtitleSource
{
    private const long MaximumSidecarBytes = 4 * 1024 * 1024;

    internal static LiveSubtitleInput? Resolve(
        MediaSourceInfo media, LiveSubtitleSettings settings, User? viewer, ILocalizationManager languages)
    {
        var streams = media.MediaStreams;
        var mode = settings.Mode == LiveSubtitleMode.ViewerPreference
            ? viewer?.SubtitleMode switch
            {
                SubtitlePlaybackMode.None => LiveSubtitleMode.Off,
                SubtitlePlaybackMode.OnlyForced => LiveSubtitleMode.ForcedOnly,
                SubtitlePlaybackMode.Always or SubtitlePlaybackMode.Smart => LiveSubtitleMode.Preferred,
                _ => LiveSubtitleMode.Default
            }
            : settings.Mode;
        if (mode == LiveSubtitleMode.Off)
        {
            return null;
        }

        var preferred = Normalize(settings.Mode == LiveSubtitleMode.ViewerPreference
            ? viewer?.SubtitleLanguagePreference ?? settings.Language
            : settings.Language);
        if (settings.Mode == LiveSubtitleMode.ViewerPreference && viewer?.SubtitleMode == SubtitlePlaybackMode.Smart
            && preferred is not null
            && string.Equals(preferred, Normalize(streams.FirstOrDefault(track => track.Type == MediaStreamType.Audio && !track.IsExternal)?.Language),
                StringComparison.OrdinalIgnoreCase))
        {
            mode = LiveSubtitleMode.ForcedOnly;
        }

        return streams
            .Where(track => track.Type == MediaStreamType.Subtitle && track.Index >= 0 && IsTextCodec(track.Codec))
            .Where(track => preferred is null || string.Equals(preferred, Normalize(track.Language), StringComparison.OrdinalIgnoreCase))
            .Where(track => mode == LiveSubtitleMode.Preferred || track.IsForced || (mode == LiveSubtitleMode.Default && track.IsDefault))
            .OrderByDescending(track => mode != LiveSubtitleMode.Preferred && track.IsForced)
            .ThenByDescending(track => track.IsHearingImpaired == settings.PreferHearingImpaired)
            .ThenByDescending(track => track.IsDefault)
            .ThenBy(track => track.IsForced && mode == LiveSubtitleMode.Preferred)
            .ThenBy(track => track.Index)
            .Select(track => track.IsExternal ? Sidecar(media.Path, track.Path) : Embedded(media, track))
            .OfType<LiveSubtitleInput>()
            .FirstOrDefault();

        string? Normalize(string? language)
        {
            if (string.IsNullOrWhiteSpace(language))
            {
                return null;
            }

            var separator = language.IndexOf('-');
            var root = separator < 0 ? language : language[..separator];
            return languages.FindLanguageInfo(root)?.TwoLetterISOLanguageName ?? root;
        }
    }

    private static LiveSubtitleInput? Embedded(MediaSourceInfo media, MediaStream track)
    {
        // Jellyfin 12.4 indexes sidecars before file streams. Map the indexed
        // track back to its container index using Jellyfin's encoding helper.
        var index = EncodingHelper.GetSubtitleStreamIndexForFfmpeg(media, track);
        return index < 0 ? null : new LiveSubtitleInput(media.Path, index, null);
    }

    private static LiveSubtitleInput? Sidecar(string mediaPath, string? path)
    {
        if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path))
        {
            return null;
        }

        try
        {
            var local = Path.GetFullPath(path);
            var media = Path.GetFullPath(mediaPath);
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var extension = Path.GetExtension(local);
            var format = extension.ToLowerInvariant() switch
            {
                ".srt" => "srt",
                ".ass" or ".ssa" => "ass",
                ".vtt" => "webvtt",
                _ => null
            };
            if (format is null || !string.Equals(Path.GetDirectoryName(local), Path.GetDirectoryName(media), comparison)
                || !Path.GetFileName(local).StartsWith(Path.GetFileNameWithoutExtension(media) + ".", comparison))
            {
                return null;
            }

            var file = new FileInfo(local);
            return file.Exists && (file.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0
                && file.Length is > 0 and <= MaximumSidecarBytes
                ? new LiveSubtitleInput(local, 0, format)
                : null;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool IsTextCodec(string? codec) =>
        codec?.ToLowerInvariant() is "subrip" or "srt" or "ass" or "ssa" or "webvtt" or "vtt" or "mov_text";
}
