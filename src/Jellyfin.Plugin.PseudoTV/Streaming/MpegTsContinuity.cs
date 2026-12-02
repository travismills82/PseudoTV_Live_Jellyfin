namespace Jellyfin.Plugin.PseudoTV.Streaming;

/// <summary>Keeps TS continuity counters across encoders with the same programme and PID layout.</summary>
internal sealed class MpegTsContinuity
{
    internal const int PacketSize = 188;
    private const long PcrWrap = 1L << 33;
    private readonly byte[] _counters = new byte[8192];
    private readonly bool[] _seen = new bool[8192];

    internal TimeSpan Normalize(Span<byte> packets, TimeSpan expectedStart)
    {
        var last = TimeSpan.Zero;
        var expectedTicks = (long)(expectedStart.TotalSeconds * 90_000);
        for (var offset = 0; offset < packets.Length; offset += PacketSize)
        {
            var packet = packets.Slice(offset, PacketSize);
            if (packet[0] != 0x47)
            {
                throw new InvalidDataException("FFmpeg emitted an unaligned transport stream.");
            }

            var pid = ((packet[1] & 0x1f) << 8) | packet[2];
            if (pid == 8191)
            {
                continue;
            }

            var hasPayload = (packet[3] & 0x10) != 0;
            var hasAdaptation = (packet[3] & 0x20) != 0;
            if (_seen[pid] && hasPayload)
            {
                _counters[pid] = (byte)((_counters[pid] + 1) & 0x0f);
            }

            _seen[pid] = true;
            packet[3] = (byte)((packet[3] & 0xf0) | _counters[pid]);
            if (hasAdaptation && packet[4] >= 7 && (packet[5] & 0x10) != 0)
            {
                var pcr = ((long)packet[6] << 25) | ((long)packet[7] << 17)
                    | ((long)packet[8] << 9) | ((long)packet[9] << 1) | ((long)packet[10] >> 7);
                var wrapDistance = expectedTicks - pcr;
                var adjustedPcr = pcr + (long)Math.Round((double)wrapDistance / PcrWrap) * PcrWrap;
                last = TimeSpan.FromSeconds((double)adjustedPcr / 90_000);
            }
        }

        return last;
    }
}
