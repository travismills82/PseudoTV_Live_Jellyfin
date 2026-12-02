using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.LiveTv;

namespace Jellyfin.Plugin.PseudoTV.LiveTv;

/// <summary>Supplies Jellyfin's native EPG using the same schedule as the tuner.</summary>
public sealed class PseudoTvListings(PseudoTvBroadcast broadcast) : IListingsProvider
{
    public const string ProviderType = "pseudotv-live-listings";
    public string Name => PseudoTvTuner.DisplayName;
    public string Type => ProviderType;

    public Task<IEnumerable<ProgramInfo>> GetProgramsAsync(
        ListingsProviderInfo info, string channelId, DateTime startDateUtc, DateTime endDateUtc, CancellationToken cancellationToken)
    {
        IEnumerable<ProgramInfo> programmes = IsScopedToTuner(info) && PseudoTvBroadcast.TryParseExternalId(channelId, out var id)
            ? broadcast.GetProgrammes(id, AsUtc(startDateUtc), AsUtc(endDateUtc), cancellationToken).ToArray()
            : [];
        return Task.FromResult(programmes);
    }

    public Task Validate(ListingsProviderInfo info, bool validateLogin, bool validateListings)
        => IsScopedToTuner(info) ? Task.CompletedTask : Task.FromException(
            new ArgumentException("The PseudoTV guide must be scoped to its own tuner."));

    public Task<List<NameIdPair>> GetLineups(ListingsProviderInfo info, string country, string location)
        => Task.FromResult<List<NameIdPair>>([]);

    public Task<List<ChannelInfo>> GetChannels(ListingsProviderInfo info, CancellationToken cancellationToken)
        => Task.FromResult(IsScopedToTuner(info) ? broadcast.GetChannels(cancellationToken) : []);

    private bool IsScopedToTuner(ListingsProviderInfo info)
        => !info.EnableAllTuners && broadcast.GetTuner() is { } tuner && info.EnabledTuners.SequenceEqual([tuner.Id]);

    private static DateTimeOffset AsUtc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
