using Jellyfin.Plugin.PseudoTV.Artwork;
using Jellyfin.Plugin.PseudoTV.Library;
using Jellyfin.Plugin.PseudoTV.LiveTv;
using Jellyfin.Plugin.PseudoTV.Services;
using Jellyfin.Plugin.PseudoTV.Storage;
using Jellyfin.Plugin.PseudoTV.Streaming;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.PseudoTV;

public sealed class PluginServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection services, IServerApplicationHost applicationHost)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(provider => new TvMazeNetworkProvider(
            Path.Combine(provider.GetRequiredService<IApplicationPaths>().DataPath, "pseudotv", "tvmaze-network-cache.json"),
            provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton(provider => new WikidataDistributorProvider(
            Path.Combine(provider.GetRequiredService<IApplicationPaths>().DataPath, "pseudotv", "wikidata-distributor-cache.json"),
            provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton(provider => new TvdbAffiliationProvider(
            Path.Combine(provider.GetRequiredService<IApplicationPaths>().DataPath, "pseudotv", "tvdb-affiliation-cache.json"),
            provider.GetRequiredService<TimeProvider>(), Environment.GetEnvironmentVariable("PSEUDOTV_TVDB_API_KEY"),
            Environment.GetEnvironmentVariable("PSEUDOTV_TVDB_PIN")));
        services.AddSingleton(provider => new ImdbCompanyProvider(
            Path.Combine(provider.GetRequiredService<IApplicationPaths>().DataPath, "pseudotv", "imdb-title-companies.jsonl"),
            provider.GetRequiredService<ILogger<ImdbCompanyProvider>>()));
        services.AddSingleton<LineupStore>();
        services.AddSingleton<AffiliationStore>();
        services.AddSingleton(provider => new LibraryIndex(
            provider.GetRequiredService<ILibraryManager>(),
            provider.GetRequiredService<AffiliationStore>(),
            provider.GetRequiredService<TvMazeNetworkProvider>(),
            provider.GetRequiredService<WikidataDistributorProvider>(),
            provider.GetRequiredService<TvdbAffiliationProvider>(),
            provider.GetRequiredService<ImdbCompanyProvider>()));
        services.AddSingleton<LineupCoordinator>();
        services.AddSingleton<IPseudoTvLineup>(provider => provider.GetRequiredService<LineupCoordinator>());
        services.AddHttpContextAccessor();
        services.AddSingleton<SharedTvAccess>();
        services.AddSingleton<RecordingSecurity>();
        services.AddSingleton<PseudoTvArtwork>();
        services.AddSingleton<GraphicWatermarks>();
        services.AddSingleton<PseudoTvArtworkSessions>();
        services.AddSingleton<PseudoTvBroadcast>();
        services.AddSingleton<PseudoTvNativeRegistration>();
        services.AddSingleton<FfmpegChannelStreamFactory>();
        services.AddSingleton<PseudoTvHlsManager>();
        services.AddHostedService(provider => provider.GetRequiredService<PseudoTvHlsManager>());
        services.Configure<MvcOptions>(options =>
        {
            options.Filters.Add<NativeRecordingAccessFilter>();
            options.Filters.Add<NativeGuideAccessFilter>();
            options.Filters.Add<NativeStreamAccessFilter>();
            options.Filters.Add<PseudoTvArtworkFilter>();
            options.Filters.Add<PseudoTvGuideResultFilter>();
            options.Filters.Add<PseudoTvStreamResultFilter>();
            options.Filters.Add<PseudoTvNativeHlsFilter>();
        });
        services.AddSingleton<ITunerHost, PseudoTvTuner>();
        services.AddSingleton<IListingsProvider, PseudoTvListings>();
    }
}
