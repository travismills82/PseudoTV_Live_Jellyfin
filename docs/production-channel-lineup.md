# Production channel lineup

The inspected catalogue contained 1,489 movies, 367 series with 33,134
episodes, and 3,607 songs. Six libraries were configured. The shared movie,
television and music sources cover the lineup below. Library-specific
access checks still run when serving an item.

Autotune generated the initial movie and television candidates and the
Music Mix channel. Rock, Pop and Alternative channels use genre filters
on the existing shared music library. Numbers 1–26 retained their
original IDs when the initial lineup was renumbered.

| Channels | Programming |
|---|---|
| 1–2 | All Movies, All Television |
| 3–11 | Action, Comedy, Science Fiction, Horror, Drama, Family, Animated, Adventure and Thriller Movies |
| 12–13 | Classic Movies and Recently Added Movies |
| 14–21 | Classic Television, Comedy, Sci-Fi & Fantasy, Crime, Drama, Cartoons, Documentaries and Recently Added Television |
| 22–26 | Movies and Television, Movie Documentaries, Western Movies, Family Television and Mystery Movies |
| 27–30 | Music Mix, Rock Music, Pop Music and Alternative Music |

The native guide is configured for 14 days. All 30 channels had a current
slot and their sampled guide windows contained 30,853 entries, with no
gaps or overlaps. Movie and series metadata remains private to eligible
viewers. [Production qualification](production-qualification.md)

## Controlled expansion

The first two expansion stages reached 50 and 100 channels. Autotune added
qualifying television, movie, mixed and network stations. Existing native
channel IDs remained stable through both guide refreshes. The configured
maximum applies to automatic stations. The three manually configured
genre-specific music stations are counted separately.

The completed expansion has **153 enabled channels**, including
**150 automatic channels** and the three manual genre-specific music
channels. The guide includes 22 movie channels, 28 television channels,
18 mixed channels, four music channels and 81 network channels.
The Autotune maximum stays at 150 and scheduled additions are enabled.

Original channel identities, numbers and protected programme slots
were carried through the expansion. Existing programme covers stay in
programme details. Broad stations now show their own names in generated
guide badges.

## Read-only network metadata audit

| Production observation | Result |
| --- | ---: |
| Movies | 1,489 |
| Series | 367 |
| Seasons | 1,712 |
| Episodes | 33,134 |
| Movies with existing provider IDs | 1,484 |
| Series with existing provider IDs | 366 |
| Movies with nonempty Studios | 1,438 |
| Series with nonempty Studios | 365 |
| Distinct movie Studios labels | 2,513 |
| Distinct series Studios labels | 225 |
| Recognized explicit relationship tags | 0 |

Jellyfin's series Studios values include networks and companies. Those counts
are raw labels. Confirmed original-network, streaming-service, distributor
and network-specific lineup counts require role-specific indexing. Potential
channel counts and representative production titles are reviewed in the
private preview. The audit supplied no library identifiers to a third party.
The standing production lineup is 150 automatic and three manual music
channels. The configured 150-channel maximum is a cap. It does not measure
the number of qualifying network lineups. The requested next production cap
is 500 automatic channels with existing station numbers and IDs kept.

## 0.2.0.14 network rollout

The installed 0.2.0.14 package preserved all 153 existing channel IDs,
numbers, enabled states, source settings and manual music channels. Three
bounded additions took the lineup through 178, 203 and 228 channels.
There were 225 automatic and three manual channels at the 228-channel
checkpoint. The separate automatic maximum is 500, numbering starts at 1,
and future additions run during normal refresh.

The 75 new stations included 65 with verified relationships. These
comprised nine original networks, two international networks, 53
production studios and one streaming-movie channel. The remaining ten
additions came from existing Autotune categories. Existing genre channels
and manual settings were preserved. Current-availability channels and
historical syndication channels are disabled.

TVmaze and Wikidata enrichment are enabled using the existing shared
library policy. The two first production provider tasks took 87 and
70 seconds. The production classification index keeps lookup evidence
and representative titles private. Streaming-TV and premium movie-network
stations need enough verified content in their own roles. Read the
[provider limitations](metadata-enrichment.md) and
[network settings](network-channel-generation.md) for how coverage grows.

A third production enrichment pass completed in 66 seconds and advanced
the lineup to 253 channels, including 250 automatic and three manual
stations. The 100 additions now include 70 typed stations. The verified
groups contain 11 original networks, four international networks, 53
production studios, Netflix Movies and Netflix TV. An eight-hour sample
contained five movie slots on Netflix Movies and 19 episode slots on
Netflix TV. The existing four production batches did not change any of
the original 153 configurations.

The stock guide contained one current programme for every one of the
253 stations. The authorized native guide returned contiguous future entries with
descriptions for the sampled ABC Network, TBS and Netflix Movies
channels. On Android, two new stations successfully played through the
native application. There were zero PseudoTV FFmpeg workers, readers,
reservations or playlists after playback closed.
