# Configuring metadata providers

Open **Dashboard → Plugins → PseudoTV Live for Jellyfin → Networks & streaming**. The metadata switches default to off so a new server uses local metadata until its administrator opts in.

- Enable **TVmaze** for original TV outlets. Its public ID lookups require no API key. The source links and data adaptations are covered by CC BY-SA 4.0. [TVmaze API and licensing](https://www.tvmaze.com/api#licensing)
- Enable **Wikidata** for verified movie distributor relationships. Its public structured data requires no API key. PseudoTV preserves the source entity link. [Wikidata licensing](https://www.wikidata.org/wiki/Wikidata:Licensing)
- Under **Dashboard → Scheduled Tasks**, run **Enrich PseudoTV network and streaming metadata** to start a bounded enrichment pass. A single pass may not cover a large library. Use the classification and unresolved views to see which relationships have evidence.
- Set the current availability region independently from the home territory for international network organization. `US` is the initial value. Automatic regional watch availability stays unconfigured without a supported provider and is disabled for the current production profile.
- Define aliases with relationship kind, source name, canonical name, and optional canonical provider identity. Configure exclusions with the relationship kind and identity shown in item classification. A per-item correction can replace an unreliable affiliation or suppress the role.

TheTVDB and IMDb options are available starting with 0.2.0.18. Existing
Jellyfin provider credentials remain separate.

Built-in spelling aliases standardize Netflix, Prime Video and Apple TV+ for explicit streaming relationships. Regional network evidence from the United States or with an unspecified country can display familiar HBO, NBC, ABC and CBS abbreviations. These display aliases keep provider identity, territory and relationship type. Administrator aliases take precedence. [Netflix annual report](https://www.sec.gov/Archives/edgar/data/1065280/000106528026000034/nflx-20251231.htm) · [Prime Video terms](https://digprjsurvey.amazon.com/csad/help/node/G202095490) · [Apple style guide](https://help.apple.com/pdf/applestyleguide/en_US/apple-style-guide.pdf#page=28) · [Broadcast archives at the Library of Congress](https://www.loc.gov/static/programs/national-film-preservation-board/documents/tvmbc.pdf#page=12) · [ABC and CBS abbreviations in the Library of Congress collection](https://tile.loc.gov/storage-services/master/gdc/gdcebookspublic/20/21/75/89/72/2021758972/2021758972.pdf#page=11)

## TheTVDB

1. Obtain authorization and a v4 API key for your use of the integration.
   A subscriber-supported key also needs a subscriber PIN. [TheTVDB API licensing](https://www.thetvdb.com/api-information) · [v4 authentication](https://thetvdb.github.io/v4-api/)
2. Set `PSEUDOTV_TVDB_API_KEY` in the Jellyfin service environment. For a
   subscriber-supported key, also set `PSEUDOTV_TVDB_PIN`. Restart Jellyfin
   to load service environment changes. Keep both values in the host's
   administrator-controlled service or container configuration. The plugin's
   dashboard and metadata caches contain no API keys, PINs or session tokens.
3. Enable **TheTVDB** under **Metadata enrichment** and save. Run **Enrich
   PseudoTV network and streaming metadata** to start a lookup pass.

The provider matches Jellyfin's movie and series TVDB IDs. It imports a
series' original network when there is no known network change, plus typed
studio, production and distributor credits for movies. TVmaze's season
outlet takes precedence. TheTVDB network evidence describes affiliation
at the series level. Metadata provided by [TheTVDB](https://thetvdb.com/).

## IMDb

1. Obtain a licensed IMDb title export that includes `companies.production`
   and `companies.distribution`. The free IMDb datasets do not include these
   company credits. [IMDb data licensing](https://data.imdb.com/documentation/bulk-data-documentation/) · [IMDb title fields](https://data.imdb.com/documentation/bulk-data-documentation/data-dictionary/titles/)
2. Place an uncompressed UTF-8 JSON Lines export at
   `pseudotv/imdb-title-companies.jsonl` under Jellyfin's data path. Use a
   file readable by the Jellyfin service account with one title per line,
   keyed by `titleId`. If the export is larger than 512 MiB, filter it to
   the titles in your library before placing it there. Keep records under
   1 MiB each and replace the file atomically when updating the export.
3. Enable **IMDb** under **Metadata enrichment** and save. Run **Enrich
   PseudoTV network and streaming metadata** to load the credits.

The provider indexes up to 25,000 eligible IMDb IDs per pass. It links
production and distribution evidence to [IMDb](https://www.imdb.com/) and
uses episode credits before matching series credits. A distribution credit
can describe a later release. The file stays local to Jellyfin and PseudoTV
requires no IMDb credentials for the import.
