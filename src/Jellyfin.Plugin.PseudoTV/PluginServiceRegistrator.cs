using Jellyfin.Plugin.PseudoTV.Artwork;
using Jellyfin.Plugin.PseudoTV.Library;
using Jellyfin.Plugin.PseudoTV.LiveTv;
using Jellyfin.Plugin.PseudoTV.Services;
using Jellyfin.Plugin.PseudoTV.Storage;
using Jellyfin.Plugin.PseudoTV.Streaming;
using MediaBrowser.Controller;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.PseudoTV;

public sealed class PluginServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection services, IServerApplicationHost applicationHost)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<LineupStore>();
        services.AddSingleton<LibraryIndex>();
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
