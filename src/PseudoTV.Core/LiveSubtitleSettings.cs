namespace PseudoTV.Core;

public enum LiveSubtitleMode
{
    Off,
    Default,
    ForcedOnly,
    Preferred,
    ViewerPreference
}

public sealed record LiveSubtitleSettings
{
    public LiveSubtitleMode Mode { get; init; }
    public string? Language { get; init; }
    public bool PreferHearingImpaired { get; init; }
}
