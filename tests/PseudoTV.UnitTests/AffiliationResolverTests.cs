using Jellyfin.Plugin.PseudoTV.Library;
using PseudoTV.Core;

namespace PseudoTV.UnitTests;

public class AffiliationResolverTests
{
    [Fact]
    public void BareStudiosAndGenericTagsNeverBecomeNetworks()
    {
        var resolver = new AffiliationResolver(new AffiliationSettings());
        var episode = Level(MediaAffiliationGranularity.Episode, ["Network: BBC One"], []);
        var series = Level(MediaAffiliationGranularity.Series, [], ["Netflix", "Working Title"]);
        var movie = Level(MediaAffiliationGranularity.Movie, [], ["Netflix"]);

        var (episodeClaims, episodeConflicts) = resolver.Resolve([episode, series], []);
        Assert.Empty(episodeConflicts);
        Assert.Equal(2, episodeClaims.Length);
        Assert.All(episodeClaims, claim =>
        {
            Assert.Equal(MediaAffiliationKind.ProductionStudio, claim.Kind);
            Assert.Equal(MediaAffiliationConfidence.Unverified, claim.Confidence);
        });
        Assert.Equal(MediaAffiliationKind.ProductionStudio, Assert.Single(resolver.Resolve([movie], []).Affiliations).Kind);
    }

    [Fact]
    public void EpisodesAndSeasonsResolveBeforeSeriesWhenEvidenceIsAvailable()
    {
        var resolver = new AffiliationResolver(new AffiliationSettings());
        var episode = Level(MediaAffiliationGranularity.Episode, ["Original Network: Episode TV"], []);
        var season = Level(MediaAffiliationGranularity.Season, ["Original Network: Season TV"], []);
        var series = Level(MediaAffiliationGranularity.Series, ["Original Network: Series TV"], []);
        var provider = new MediaAffiliation
        {
            Name = "External Season TV",
            Kind = MediaAffiliationKind.OriginalNetwork,
            Granularity = MediaAffiliationGranularity.Season,
            Service = "TVmaze",
            Confidence = MediaAffiliationConfidence.Verified
        };

        Assert.Equal("Episode TV", Assert.Single(resolver.Resolve([episode, season, series], [provider]).Affiliations).Name);
        Assert.Equal("Season TV", Assert.Single(resolver.Resolve([season, series], [provider]).Affiliations).Name);
        Assert.Equal("External Season TV", Assert.Single(resolver.Resolve([series], [provider]).Affiliations).Name);
        Assert.Equal("Series TV", Assert.Single(resolver.Resolve([series], []).Affiliations).Name);
    }

    [Fact]
    public void AmbiguousOriginalOutletRequiresADeliberateCorrection()
    {
        var episode = Level(MediaAffiliationGranularity.Episode,
            ["Original Network: Network A", "Original Network: Network B", "Distributor: Separate Distributor"], []);
        var (initial, conflicts) = new AffiliationResolver(new()).Resolve([episode], []);
        Assert.Equal(MediaAffiliationKind.Distributor, Assert.Single(initial).Kind);
        Assert.Equal(2, Assert.Single(conflicts).Evidence.Length);

        var confirmedAt = new DateTimeOffset(2026, 12, 2, 15, 0, 0, TimeSpan.Zero);
        var settings = new AffiliationSettings
        {
            Overrides = [new(episode.ItemId, [MediaAffiliationKind.OriginalNetwork],
                [new MediaAffiliation { Kind = MediaAffiliationKind.OriginalNetwork, Name = "Network B", ObservedAt = confirmedAt }])]
        };
        var (corrected, unresolved) = new AffiliationResolver(settings).Resolve([episode], []);
        Assert.Empty(unresolved);
        var network = Assert.Single(corrected, item => item.Kind == MediaAffiliationKind.OriginalNetwork);
        Assert.Equal("Network B", network.Name);
        Assert.Equal("Administrator", network.Service);
        Assert.Equal(confirmedAt, network.ObservedAt);

        var suppressed = settings with { Overrides = [settings.Overrides[0] with { Values = [] }] };
        var (remaining, suppressedConflicts) = new AffiliationResolver(suppressed).Resolve([episode], []);
        Assert.Equal(MediaAffiliationKind.Distributor, Assert.Single(remaining).Kind);
        Assert.Empty(suppressedConflicts);
    }

    [Fact]
    public void AliasesUnifyOnlyTheExplicitlyNamedRole()
    {
        var movie = Level(MediaAffiliationGranularity.Movie,
            ["Movie Network: TCM", "Original Movie Network: Turner Classic Movies", "Distributor: TCM"], []);
        var settings = new AffiliationSettings
        {
            Aliases = [new MediaAffiliationAlias { Kind = MediaAffiliationKind.OriginalMovieNetwork,
                Name = "TCM", CanonicalName = "Turner Classic Movies", EntityId = "local:tcm" }]
        };

        var (affiliations, conflicts) = new AffiliationResolver(settings).Resolve([movie], []);
        Assert.Empty(conflicts);
        var network = Assert.Single(affiliations, item => item.Kind == MediaAffiliationKind.OriginalMovieNetwork);
        Assert.Equal("Turner Classic Movies", network.Name);
        Assert.Equal("local:tcm", network.EntityId);
        Assert.Equal("TCM", Assert.Single(affiliations, item => item.Kind == MediaAffiliationKind.Distributor).Name);
    }

    [Theory]
    [InlineData(MediaAffiliationKind.OriginalNetwork, "Home Box Office", "HBO")]
    [InlineData(MediaAffiliationKind.OriginalNetwork, "National Broadcasting Company", "NBC")]
    [InlineData(MediaAffiliationKind.OriginalNetwork, "American Broadcasting Company", "ABC")]
    [InlineData(MediaAffiliationKind.HistoricalNetwork, "Columbia Broadcasting System", "CBS")]
    [InlineData(MediaAffiliationKind.OriginalStreamingService, "Netflix, Inc.", "Netflix")]
    [InlineData(MediaAffiliationKind.OriginalStreamingService, "Amazon Prime Video", "Prime Video")]
    [InlineData(MediaAffiliationKind.OriginalStreamingService, "Apple TV Plus", "Apple TV+")]
    [InlineData(MediaAffiliationKind.OriginalStreamingService, "Max", "Max")]
    [InlineData(MediaAffiliationKind.OriginalNetwork, "Nick Jr", "Nick Jr")]
    [InlineData(MediaAffiliationKind.OriginalNetwork, "Disney Channel", "Disney Channel")]
    [InlineData(MediaAffiliationKind.OriginalStreamingService, "Disney+", "Disney+")]
    [InlineData(MediaAffiliationKind.ProductionStudio, "Netflix, Inc.", "Netflix, Inc.")]
    public void BuiltInAliasesPreserveRolesAndProviderIdentity(MediaAffiliationKind kind, string name, string expected)
    {
        var evidence = new MediaAffiliation { Kind = kind, Name = name, EntityId = "provider:regional:123", CountryCode = "US" };
        var (affiliations, conflicts) = new AffiliationResolver(new()).Resolve([], [evidence]);

        Assert.Empty(conflicts);
        Assert.Equal(evidence with { Name = expected, SourceName = expected == name ? null : name }, Assert.Single(affiliations));
    }

    [Fact]
    public void BuiltInAliasesRespectTerritoryAndAdministratorChoices()
    {
        var broadcast = new MediaAffiliation { Kind = MediaAffiliationKind.OriginalNetwork,
            Name = "American Broadcasting Company", EntityId = "provider:regional:au", CountryCode = "AU" };
        var streaming = new MediaAffiliation { Kind = MediaAffiliationKind.OriginalStreamingService,
            Name = "Amazon Prime Video", EntityId = "provider:outlet:2" };
        var settings = new AffiliationSettings
        {
            Aliases = [new MediaAffiliationAlias { Kind = MediaAffiliationKind.OriginalStreamingService,
                Name = "Prime Video", CanonicalName = "My Prime Station", EntityId = "local:prime" }]
        };
        var (affiliations, conflicts) = new AffiliationResolver(settings).Resolve([], [broadcast, streaming]);

        Assert.Empty(conflicts);
        Assert.Contains(broadcast, affiliations);
        Assert.Contains(streaming with { Name = "My Prime Station", EntityId = "local:prime", SourceName = "Amazon Prime Video" }, affiliations);
    }

    private static AffiliationLevel Level(MediaAffiliationGranularity granularity, string[] tags, string[] studios) =>
        AffiliationLevel.Create(Guid.NewGuid(), granularity, tags, studios);
}
