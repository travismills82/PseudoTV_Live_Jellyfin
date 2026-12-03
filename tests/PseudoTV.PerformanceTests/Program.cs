using System.Diagnostics;
using System.Globalization;
using PseudoTV.Core;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
var matrix = args.Contains("--full", StringComparer.Ordinal);
var stress = args.Contains("--stress", StringComparer.Ordinal);
var typed = args.Contains("--typed-affiliations", StringComparer.Ordinal);
int[] itemCounts = stress ? [250_000] : matrix ? [1_000, 10_000, 50_000, 100_000] : typed ? [100_000] : [1_000, 10_000];
int[] channelCounts = stress ? [1_000] : matrix ? [10, 50, 100, 250, 500] : typed ? [500] : [10, 50];
string[] genres = ["Action", "Comedy", "Science Fiction", "Drama", "Family", "Western", "Horror", "Documentary"];
var libraries = Enumerable.Range(1, 10).Select(index => Id(1, index)).ToArray();
var settings = new ScheduleSettings();

Console.WriteLine("items,channels,autotune_ms,autotune_count,initial_ms,incremental_ms,xmltv_ms,xmltv_bytes,entries,managed_delta_bytes");
foreach (var itemCount in itemCounts)
{
    var items = Enumerable.Range(1, itemCount).Select(index => new MediaItem
    {
        Id = Id(2, index),
        LibraryId = libraries[index % libraries.Length],
        Title = $"Generated programme {index}",
        Duration = TimeSpan.FromMinutes(25 + index % 85),
        Kind = index % 3 == 0 ? MediaKind.Episode : MediaKind.Movie,
        SeriesId = index % 3 == 0 ? Id(3, index % 1200) : null,
        Genres = [genres[index % genres.Length]],
        Year = 1940 + index % 87,
        Studios = [$"Studio {index % 31}"],
        DateAdded = now.AddDays(-(index % 60)),
        Affiliations = typed ? [new MediaAffiliation
        {
            Kind = index % 3 == 0 ? MediaAffiliationKind.OriginalNetwork : MediaAffiliationKind.ProductionStudio,
            Name = $"Affiliation {index % 300}",
            Service = "Synthetic benchmark",
            Confidence = MediaAffiliationConfidence.Verified
        }] : []
    }).ToArray();

    foreach (var count in channelCounts)
    {
        Measure(items, count, now, libraries, settings, typed);
    }
}

static void Measure(MediaItem[] items, int count, DateTimeOffset now, Guid[] libraries, ScheduleSettings settings, bool typed)
{
    var baseline = GC.GetTotalMemory(forceFullCollection: true);
    var stopwatch = Stopwatch.StartNew();
    var tune = new AutoTuneOptions { MaximumChannels = Math.Min(count, ConfigurationValidation.MaximumChannels) };
    if (typed)
    {
        tune = tune with { IncludedCategories = [AutoTuneCategory.Networks, AutoTuneCategory.Studios] };
    }

    var automatic = AutoTune.Generate(items, tune, [], now);
    var tuneTime = stopwatch.Elapsed.TotalMilliseconds;
    var typedChannels = typed ? automatic : [];
    var channels = typedChannels.Concat(Enumerable.Range(typedChannels.Length + 1, count - typedChannels.Length).Select(number => new ChannelDefinition
    {
        Id = Id(4, number),
        Number = number,
        Name = $"Channel {number}",
        Sources = new MediaFilter { LibraryIds = [libraries[number % libraries.Length]] },
        Rules = new ChannelRules { Order = PlaybackOrder.Shuffle }
    })).ToArray();
    var defaults = new ChannelRules();

    stopwatch.Restart();
    var initial = Scheduler.ExtendAll(channels, defaults, items, null, settings, now);
    var initialTime = stopwatch.Elapsed.TotalMilliseconds;
    var later = now.AddHours(2);

    stopwatch.Restart();
    var next = Scheduler.ExtendAll(channels, defaults, items, initial, settings, later);
    var incremental = stopwatch.Elapsed.TotalMilliseconds;

    stopwatch.Restart();
    using var destination = new CountingStream();
    GuideExports.WriteXmlTv(destination, channels, next, later, later.AddDays(settings.GuideDays));
    var guide = stopwatch.Elapsed.TotalMilliseconds;
    var entries = next.Values.Sum(schedule => schedule.Programmes.Length);
    var allocated = GC.GetTotalMemory(forceFullCollection: true) - baseline;
    GC.KeepAlive(initial);
    GC.KeepAlive(next);
    Console.WriteLine($"{items.Length},{count},{tuneTime:F1},{automatic.Length},{initialTime:F1},{incremental:F1},{guide:F1},{destination.Length},{entries},{allocated}");
}

static Guid Id(int scope, int value) => new(value, checked((short)scope), 0, 0, 0, 0, 0, 0, 0, 0, 1);

sealed class CountingStream : Stream
{
    private long _length;

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => _length;
    public override long Position { get => _length; set => throw new NotSupportedException(); }

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => _length += count;
    public override void Write(ReadOnlySpan<byte> buffer) => _length += buffer.Length;
}
