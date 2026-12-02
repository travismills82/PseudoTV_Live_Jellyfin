using Jellyfin.Plugin.PseudoTV.Streaming;
using PseudoTV.Core;

namespace PseudoTV.UnitTests;

public sealed class LiveSubtitleTests
{
    [Fact]
    public void KeepsAnActiveCueAndClipsItsEndToScheduledSegment()
    {
        const string source = """
            1
            00:00:00,000 --> 00:00:03,450
            Before

            2
            00:00:03,000 --> 00:00:08,000
            [Music] <i>Active dialogue</i>
            {\pos(0,0)}Next line

            3
            00:00:05,500 --> 00:00:06,000
            Later
            """;
        var cues = LiveSubtitleCues.Read(source);

        var result = cues.ForSegment(TimeSpan.FromMilliseconds(3450), TimeSpan.FromMilliseconds(2050));

        Assert.Equal("1\n00:00:00,000 --> 00:00:02,050\n[Music] Active dialogue\nNext line\n\n", result);
    }

    [Fact]
    public void LeavesAnUncaptionedSlotUntouched()
    {
        const string source = "1\n00:00:01,000 --> 00:00:02,000\nEarly\n";
        Assert.Null(LiveSubtitleCues.Read(source).ForSegment(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public void ReclaimsRecentRenderOrphansAfterAnInterruptedServer()
    {
        var directory = Directory.CreateTempSubdirectory("pseudotv-caption-orphans-");
        try
        {
            var cache = directory.CreateSubdirectory("pseudotv-subtitles-v1");
            var orphan = Path.Combine(cache.FullName, $"caption-{Guid.NewGuid():N}.srt");
            var unrelated = Path.Combine(cache.FullName, "notes.srt");
            File.WriteAllText(orphan, "interrupted result");
            File.WriteAllText(unrelated, "keep");
            using var files = new LiveSubtitleFiles(directory.FullName);
            using var current = files.Create("new caption");
            Assert.NotNull(current);
            Assert.False(File.Exists(orphan));
            Assert.True(File.Exists(current.Path));
            Assert.Equal("keep", File.ReadAllText(unrelated));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void RejectsNewRenderFilesWhileTheBoundedCacheContainsActiveReaders()
    {
        var directory = Directory.CreateTempSubdirectory("pseudotv-caption-test-");
        var readers = new List<LiveSubtitleFiles.RenderFile>();
        try
        {
            using var files = new LiveSubtitleFiles(directory.FullName);
            for (var i = 0; i < LiveSubtitleFiles.MaximumRenderFiles; i++)
            {
                var result = files.Create("test caption");
                readers.Add(Assert.IsType<LiveSubtitleFiles.RenderFile>(result));
            }

            Assert.Null(files.Create("one more"));
            Assert.All(readers, reader => Assert.Equal("test caption", File.ReadAllText(reader.Path)));

            readers[0].Dispose();
            using var next = files.Create("after one reader closes");
            Assert.NotNull(next);
        }
        finally
        {
            foreach (var reader in readers)
            {
                reader.Dispose();
            }

            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("en", true)]
    [InlineData("fra", true)]
    [InlineData("pt-BR", true)]
    [InlineData("zh-Hant-TW", true)]
    [InlineData("file:etc", false)]
    [InlineData("en/../../fixture", false)]
    [InlineData("eng-123456789", false)]
    public void RestrictsChannelSubtitleLanguageToLanguageTags(string language, bool valid)
    {
        var channel = new ChannelDefinition
        {
            Id = Guid.NewGuid(),
            Name = "Caption channel",
            Number = 7,
            Subtitles = new LiveSubtitleSettings { Mode = LiveSubtitleMode.Preferred, Language = language }
        };

        Assert.Equal(valid, ConfigurationValidation.Validate(channel).Count == 0);
    }
}
