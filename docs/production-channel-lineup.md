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
