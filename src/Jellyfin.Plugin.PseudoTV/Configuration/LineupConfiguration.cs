using System.Runtime.CompilerServices;
using Jellyfin.Plugin.PseudoTV.LiveTv;
using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.Configuration;

public sealed record LineupConfiguration
{
    private static readonly ConditionalWeakTable<LineupConfiguration, Dictionary<Guid, ChannelDefinition>> PublishedChannels = new();

    public long Revision { get; init; }
    public ChannelDefinition[] Channels { get; init; } = [];
    public ChannelRules Defaults { get; init; } = new();
    public ScheduleSettings Schedule { get; init; } = new();
    public AutoTuneOptions AutoTune { get; init; } = new();
    public bool RefreshAutomaticChannels { get; init; } = true;
    public int AutomaticAdditionsPerRefresh { get; init; } = 25;
    public bool RefreshFutureProgrammingOnLibraryChange { get; init; } = true;
    public bool PublishGuideOnLineupRefresh { get; init; } = true;
    public NativeTvOptions Broadcast { get; init; } = new();

    internal IReadOnlyDictionary<Guid, ChannelDefinition> ActiveChannels() =>
        PublishedChannels.GetValue(this, static configuration =>
            global::PseudoTV.Core.AutoTune.ActiveChannels(configuration.Channels, configuration.AutoTune.MaximumChannels)
                .ToDictionary(channel => channel.Id));

    public void Validate()
    {
        if (Revision < 0 || Channels is null || Channels.Length > ConfigurationValidation.MaximumTotalChannels
            || Channels.Any(channel => channel is null)
            || Defaults is null || Schedule is null || AutoTune is null || Broadcast is null)
        {
            throw new ArgumentException("Invalid lineup configuration.");
        }

        if (Channels.Select(channel => channel.Id).Distinct().Count() != Channels.Length
            || Channels.Select(channel => channel.Number).Distinct().Count() != Channels.Length)
        {
            throw new ArgumentException("Channel IDs and numbers must be unique.");
        }

        if (AutomaticAdditionsPerRefresh is < 1 or > ConfigurationValidation.MaximumChannels)
        {
            throw new ArgumentException("Automatic additions per refresh must be between 1 and 500.");
        }

        Broadcast.Validate();
        if (Broadcast.Enabled && Broadcast.SharedLibraryIds.Length == 0)
        {
            throw new ArgumentException("Select at least one shared library to enable Live TV.");
        }

        var errors = ConfigurationValidation.Validate(Defaults)
            .Concat(ConfigurationValidation.Validate(Schedule))
            .Concat(ConfigurationValidation.Validate(AutoTune))
            .Concat(Channels.SelectMany(ConfigurationValidation.Validate))
            .Distinct()
            .Take(12)
            .ToArray();
        if (errors.Length > 0)
        {
            throw new ArgumentException(string.Join(" ", errors));
        }
    }
}
