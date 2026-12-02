using MediaBrowser.Model.Dto;
using MediaBrowser.Model.MediaInfo;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Jellyfin.Plugin.PseudoTV.Streaming;

/// <summary>Removes the encoder's loopback input from Jellyfin's client copies of media sources.</summary>
public sealed class PseudoTvStreamResultFilter : IResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is not ObjectResult result)
        {
            return;
        }

        switch (result.Value)
        {
            case LiveStreamResponse opened:
                HideTransport(opened.MediaSource);
                break;
            case PlaybackInfoResponse playback:
                foreach (var source in playback.MediaSources)
                {
                    HideTransport(source);
                }

                break;
        }
    }

    public void OnResultExecuted(ResultExecutedContext context)
    {
    }

    private static void HideTransport(MediaSourceInfo source)
    {
        if (source?.Path is { } path && Uri.TryCreate(path, UriKind.Absolute, out var uri)
            && uri.IsLoopback && uri.AbsolutePath.Contains("/PseudoTv/Transport/", StringComparison.Ordinal))
        {
            source.Path = null;
        }
    }
}
