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
        services.AddSingleton<PseudoTvBroadcast>();
        services.AddSingleton<PseudoTvNativeRegistration>();
        services.AddSingleton<FfmpegChannelStreamFactory>();
        services.Configure<MvcOptions>(options =>
        {
            options.Filters.Add<PseudoTvGuideResultFilter>();
            options.Filters.Add<PseudoTvStreamResultFilter>();
        });
        services.AddSingleton<ITunerHost, PseudoTvTuner>();
        services.AddSingleton<IListingsProvider, PseudoTvListings>();
    }
}
