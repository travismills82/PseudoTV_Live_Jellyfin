using System.Runtime.InteropServices;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

[assembly: Guid("d6e690ae-2c3b-44fb-b983-ef57483bfee0")]

namespace Jellyfin.Plugin.PseudoTV;

public sealed class Plugin(IApplicationPaths paths, IXmlSerializer serializer)
    : BasePlugin<BasePluginConfiguration>(paths, serializer), IHasWebPages
{
    public const string PluginName = "PseudoTV Live for Jellyfin";

    public override string Name => PluginName;

    public override string Description => "Schedule Jellyfin library media into continuously programmed Live TV channels.";

    public IEnumerable<PluginPageInfo> GetPages()
    {
        yield return new PluginPageInfo
        {
            Name = "PseudoTV",
            EmbeddedResourcePath = "Jellyfin.Plugin.PseudoTV.Web.configuration.html"
        };

        foreach (var name in new[] { "PseudoTV.Networks.js", "PseudoTV.Lineup.js", "PseudoTV.Dashboard.js", "PseudoTV.js" })
        {
            yield return new PluginPageInfo
            {
                Name = name,
                EmbeddedResourcePath = "Jellyfin.Plugin.PseudoTV.Web.configuration.js"
            };
        }
    }
}
