namespace Jellyfin.Plugin.PseudoTV.Streaming;

/// <summary>Optional hardware H.264 encoder with a runtime-verified software fallback.</summary>
public enum HardwareAcceleration
{
    Software,
    Vaapi,
    QuickSync,
    Nvenc,
    Amf
}
