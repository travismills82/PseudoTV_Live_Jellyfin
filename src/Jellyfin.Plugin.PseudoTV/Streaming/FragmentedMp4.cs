using System.Buffers.Binary;

namespace Jellyfin.Plugin.PseudoTV.Streaming;

/// <summary>Frames and times the bounded fragmented MP4 output of the supervised FFmpeg worker.</summary>
internal sealed class FragmentedMp4(Stream input)
{
    internal const int MaximumBoxBytes = 16 * 1024 * 1024;
    private const uint Ftyp = 0x66747970;
    private const uint Moov = 0x6d6f6f76;
    private const uint Moof = 0x6d6f6f66;
    private const uint Mdat = 0x6d646174;
    private const uint Trak = 0x7472616b;
    private const uint Tkhd = 0x746b6864;
    private const uint Mdia = 0x6d646961;
    private const uint Mdhd = 0x6d646864;
    private const uint Hdlr = 0x68646c72;
    private const uint Vide = 0x76696465;
    private const uint Minf = 0x6d696e66;
    private const uint Stbl = 0x7374626c;
    private const uint Stsd = 0x73747364;
    private const uint Avc3 = 0x61766333;
    private const uint AvcC = 0x61766343;
    private const uint Traf = 0x74726166;
    private const uint Tfhd = 0x74666864;
    private const uint Tfdt = 0x74666474;
    private const uint Trun = 0x7472756e;
    private const uint Mvex = 0x6d766578;
    private const uint Trex = 0x74726578;

    private readonly byte[] _header = new byte[8];
    private uint _videoTrack;
    private uint _timescale;
    private uint _defaultSampleDuration;
    private double _previousEnd;

    public string VideoCodec { get; private set; } = string.Empty;

    public async Task<byte[]> ReadInitializationAsync(CancellationToken cancellationToken)
    {
        var first = await ReadBoxAsync(Ftyp, cancellationToken).ConfigureAwait(false);
        var movie = await ReadBoxAsync(Moov, cancellationToken).ConfigureAwait(false);
        Configure(movie.AsSpan(8));
        return Combine(first, movie);
    }

    public async Task<MediaFragment> ReadFragmentAsync(CancellationToken cancellationToken)
    {
        var fragment = await ReadBoxAsync(Moof, cancellationToken).ConfigureAwait(false);
        var media = await ReadBoxAsync(Mdat, cancellationToken).ConfigureAwait(false);
        var (start, duration, discontinuity) = GetTiming(fragment.AsSpan(8));
        return new MediaFragment(Combine(fragment, media), start, duration, discontinuity);
    }

    private async Task<byte[]> ReadBoxAsync(uint expected, CancellationToken cancellationToken)
    {
        await input.ReadExactlyAsync(_header, cancellationToken).ConfigureAwait(false);
        var length = ReadUInt32(_header, 0);
        if (length is < 8 or > MaximumBoxBytes || ReadUInt32(_header, 4) != expected)
        {
            throw new InvalidDataException("FFmpeg emitted an invalid fragmented MP4 box.");
        }

        var result = new byte[length];
        _header.CopyTo(result, 0);
        await input.ReadExactlyAsync(result.AsMemory(8), cancellationToken).ConfigureAwait(false);
        return result;
    }

    private void Configure(ReadOnlySpan<byte> movie)
    {
        var boxes = new Mp4Boxes(movie);
        while (boxes.MoveNext(out var type, out var payload))
        {
            if (type != Trak)
            {
                continue;
            }

            var media = Find(payload, Mdia);
            if (ReadUInt32(Find(media, Hdlr), 8) != Vide)
            {
                continue;
            }

            var trackHeader = Find(payload, Tkhd);
            var mediaHeader = Find(media, Mdhd);
            _videoTrack = ReadUInt32(trackHeader, trackHeader[0] == 1 ? 20 : 12);
            _timescale = ReadUInt32(mediaHeader, mediaHeader[0] == 1 ? 20 : 12);
            var sampleDescriptions = Find(Find(Find(media, Minf), Stbl), Stsd);
            var avc = Find(Find(sampleDescriptions[8..], Avc3)[78..], AvcC);
            VideoCodec = "avc3." + Convert.ToHexString(avc.Slice(1, 3));
            break;
        }

        if (_videoTrack == 0 || _timescale == 0)
        {
            throw new InvalidDataException("FFmpeg omitted timing for its video track.");
        }

        var defaults = new Mp4Boxes(Find(movie, Mvex));
        while (defaults.MoveNext(out var type, out var payload))
        {
            if (type == Trex && ReadUInt32(payload, 4) == _videoTrack)
            {
                _defaultSampleDuration = ReadUInt32(payload, 12);
                break;
            }
        }
    }

    private (double Start, double Duration, bool Discontinuity) GetTiming(ReadOnlySpan<byte> fragment)
    {
        var tracks = new Mp4Boxes(fragment);
        while (tracks.MoveNext(out var type, out var track))
        {
            if (type != Traf)
            {
                continue;
            }

            var header = Find(track, Tfhd);
            if (ReadUInt32(header, 4) != _videoTrack)
            {
                continue;
            }

            var flags = ReadUInt32(header, 0);
            var offset = 8 + ((flags & 1) == 0 ? 0 : 8) + ((flags & 2) == 0 ? 0 : 4);
            var defaultDuration = (flags & 8) == 0 ? _defaultSampleDuration : ReadUInt32(header, offset);
            long ticks = 0;
            var boxes = new Mp4Boxes(track);
            while (boxes.MoveNext(out var entry, out var run))
            {
                if (entry == Trun)
                {
                    ticks += RunDuration(run, defaultDuration);
                }
            }

            var decode = Find(track, Tfdt);
            var startTicks = decode[0] == 1
                ? BinaryPrimitives.ReadUInt64BigEndian(decode.Slice(4, 8))
                : ReadUInt32(decode, 4);
            var duration = ticks / (double)_timescale;
            var start = startTicks / (double)_timescale;
            if (duration <= 0 || duration > 2.49)
            {
                throw new InvalidDataException("FFmpeg emitted a fragment with an unsupported duration.");
            }

            var discontinuity = _previousEnd != 0 && Math.Abs(start - _previousEnd) > 0.1;
            _previousEnd = start + duration;
            return (start, duration, discontinuity);
        }

        throw new InvalidDataException("FFmpeg emitted a fragment without video timing.");
    }

    private static long RunDuration(ReadOnlySpan<byte> run, uint defaultDuration)
    {
        var flags = ReadUInt32(run, 0);
        var count = ReadUInt32(run, 4);
        if (count is 0 or > 10_000)
        {
            throw new InvalidDataException("FFmpeg emitted an invalid MP4 sample count.");
        }

        if ((flags & 0x100) == 0)
        {
            return (long)count * defaultDuration;
        }

        var offset = 8 + ((flags & 1) == 0 ? 0 : 4) + ((flags & 4) == 0 ? 0 : 4);
        var stride = 4 + ((flags & 0x200) == 0 ? 0 : 4) + ((flags & 0x400) == 0 ? 0 : 4) + ((flags & 0x800) == 0 ? 0 : 4);
        long sum = 0;
        for (var index = 0; index < count; index++, offset += stride)
        {
            sum += ReadUInt32(run, offset);
        }

        return sum;
    }

    private static ReadOnlySpan<byte> Find(ReadOnlySpan<byte> source, uint target)
    {
        var boxes = new Mp4Boxes(source);
        while (boxes.MoveNext(out var type, out var payload))
        {
            if (type == target)
            {
                return payload;
            }
        }

        throw new InvalidDataException("FFmpeg omitted a required fragmented MP4 field.");
    }

    private static uint ReadUInt32(ReadOnlySpan<byte> bytes, int offset)
        => BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(offset, 4));

    private static byte[] Combine(byte[] first, byte[] second)
    {
        if (first.Length + second.Length > MaximumBoxBytes)
        {
            throw new InvalidDataException("FFmpeg exceeded its HLS fragment size limit.");
        }

        var result = new byte[first.Length + second.Length];
        first.CopyTo(result, 0);
        second.CopyTo(result, first.Length);
        return result;
    }

    private ref struct Mp4Boxes(ReadOnlySpan<byte> source)
    {
        private ReadOnlySpan<byte> _remaining = source;

        public bool MoveNext(out uint type, out ReadOnlySpan<byte> payload)
        {
            type = 0;
            payload = default;
            if (_remaining.IsEmpty)
            {
                return false;
            }

            var length = ReadUInt32(_remaining, 0);
            if (length < 8 || length > _remaining.Length)
            {
                throw new InvalidDataException("FFmpeg emitted a malformed MP4 child box.");
            }

            type = ReadUInt32(_remaining, 4);
            payload = _remaining.Slice(8, (int)length - 8);
            _remaining = _remaining[(int)length..];
            return true;
        }
    }
}

internal sealed record MediaFragment(byte[] Bytes, double Start, double Duration, bool Discontinuity);
