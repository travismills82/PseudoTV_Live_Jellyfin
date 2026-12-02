using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.LiveTv;

namespace Jellyfin.Plugin.PseudoTV.LiveTv;

/// <summary>Creates the plugin-owned tuner and listings entries through Jellyfin's managers.</summary>
public sealed class PseudoTvNativeRegistration(
    IConfigurationManager configuration, ITunerHostManager tuners, IListingsManager listings)
{
    public const string DeviceId = "pseudotv-live-jellyfin";
    internal const string ConfigurationKey = "livetv";
    private readonly SemaphoreSlim _lock = new(1);

    public async Task EnsureRegisteredAsync(CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var config = (LiveTvOptions)configuration.GetConfiguration(ConfigurationKey);
            var tuner = FindTuner(config);
            if (tuner is null)
            {
                tuner = await tuners.SaveTunerHost(new TunerHostInfo
                {
                    Type = PseudoTvTuner.TunerType,
                    DeviceId = DeviceId,
                    FriendlyName = PseudoTvTuner.DisplayName,
                    AllowStreamSharing = false
                }, false).ConfigureAwait(false);
            }

            if (!config.ListingProviders.Any(provider => provider.Type == PseudoTvListings.ProviderType
                    && !provider.EnableAllTuners && provider.EnabledTuners.SequenceEqual([tuner.Id])))
            {
                await listings.SaveListingProvider(new ListingsProviderInfo
                {
                    Type = PseudoTvListings.ProviderType,
                    EnableAllTuners = false,
                    EnabledTuners = [tuner.Id]
                }, false, false).ConfigureAwait(false);
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    internal static TunerHostInfo? FindTuner(LiveTvOptions config)
        => config.TunerHosts.FirstOrDefault(candidate => candidate.Type == PseudoTvTuner.TunerType
            && candidate.DeviceId == DeviceId);
}
