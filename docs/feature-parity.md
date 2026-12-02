# PseudoTV Live feature parity

This matrix follows source at the revisions in [upstream versions](upstream-versions.md). The behavior inventory includes the pinned nightly even where the older master lacks a feature. Status applies to the current development branch. Test descriptions identify the required evidence where execution remains open. Runtime validation is recorded in [project progress](progress.md).

| Status | Meaning |
| --- | --- |
| Implemented | An equivalent is implemented and its associated test has passed at the stated scope. |
| Partially implemented | A reusable implementation exists and the row identifies outstanding behavior or qualification. |
| Pending | An applicable implementation is outstanding. |
| Not applicable to Jellyfin | It operates on Kodi-specific internals, or the design is replaced by the central Jellyfin model. |
| Blocked by a documented upstream limitation | The exact behavior depends on an extension point unavailable in the pinned Jellyfin or Kodi integration. |

## Channel and server capabilities

| Upstream feature | Jellyfin mapping and outstanding scope | Status | Associated test |
| --- | --- | --- | --- |
| Library discovery and source validation | Jellyfin item/parent IDs, type and playability checks and mounted-file reads. | Partially implemented | Isolated media discovery, multiple libraries, missing and deleted items. |
| Kodi JSON-RPC, VFS, `plugin://`, UPnP, remote and `.strm` handlers | Local server-managed library items and mounts are the compatible source model. Kodi add-on execution and VFS handlers require Kodi. | Not applicable to Jellyfin | Migration rejects unsupported schemes without evaluating or fetching them. |
| Kodi smart playlists, smart nodes, `xsp` and multipath | Supported playlist, collection, folder and filter selectors. Kodi-specific query dialect needs explicit translation or a migration report. | Partially implemented | Direct playlist/collection expansion, source fixtures and unsupported-node report. |
| Basic playlist and saved PVR searches | Jellyfin playlists map by item reference. Kodi saved searches require re-expression as Jellyfin filters. | Partially implemented | Library playlist changes and unsupported PVR search migration. |
| Upstream recommended channels, add-on catalogue, service nodes and provisional plug-in sources | Administrator selects Jellyfin items and sources. Plugin discovery and recommendations inside Kodi depend on the Kodi add-on ecosystem. | Not applicable to Jellyfin | Managed item-source allowlist and migration report. |
| Automatic channel categories and thresholds | Jellyfin metadata-based Autotune. Sources include movies, episodes, genres, labels, decades, networks, studios, series, music, recently added, seasonal, collections and playlists. Mixed/all category semantics and refresh require parity review. | Partially implemented | Deterministic candidates, nonempty thresholds, source filters, numbering and isolated dashboard Autotune. |
| Stable IDs, numbering, icons, enable and grouping | Durable plugin identifiers, number allocation, channel fields and Jellyfin item artwork. Channel favorites use native user preferences where available. | Partially implemented | Number collision and rerun tests, native guide and artwork checks, favorite integration. |
| Native manager creation, edit, move, clear, manual numbering, previews and smart source builder | Embed the Jellyfin manager. Verify complete CRUD, duplicate, bulk and selector workflows. | Pending | Dashboard administration browser workflow and request validation. |
| Quick setup wizard, context creation and node/playlist editor | Jellyfin dashboard onboarding and item-source controls cover equivalent task. Kodi context injection is tracked separately. | Pending | New-user setup and source selection from the embedded page. |
| Browser manager settings, guide, library, resume, diagnostics, backups, imports, calendar and groups | Embedded Jellyfin plugin page and authorized endpoints. Resume and calendar retain distinct requirements. | Pending | Browser workflows and admin-only endpoint matrix. |
| Export, import, backup and recovery | Versioned plugin state and migration preview. Kodi path resolution requires known Jellyfin item IDs. | Pending | Round-trip, interrupted writes, backup restore, invalid inputs and older exports. |
| Automatic logos, manual selection, fallbacks and image cache | Jellyfin item art plus original generated or administrator-authorized branding. Review fallback selection and cache bounds. | Partially implemented | Protected artwork, overrides, defaults and storage bounds. |
| Automatic remote art, source logos from Kodi resource packages and AI artwork | Optional lookup surface requires its own source-rights and network security design. Local Jellyfin art is the initial source. | Pending | Remote fetch and authorization policy before any integration. |
| Source include/exclude, order, sorting, paging, shuffle, interleave and duration resolution | Pure C# library selection, schedule ordering and rule merging. Kodi JSON-RPC query semantics remain a migration concern. | Partially implemented | Rule suites, persisted paging equivalent and deterministic schedules. |
| Rolling schedule, station persistence and change detection | Protected snapshots and incremental extension. Ensure predictable behavior across DST, server restart and library changes. | Partially implemented | Generation API, time boundary, restart and safe refresh cases. |
| Seasonal calendar, queries, nearest holiday and overrides | Jellyfin tags/genres, calendar-pinned rule sources and admin seasonal editing. | Partially implemented | Calendar DST and leap-day tests, nearest choice and live seasonal transitions. |
| Live TV and seek tolerance | Jellyfin native channel and wall-clock stream. Kodi `startoffset` has a native stream-engine equivalent. | Pending | Native Jellyfin tune, multiple offsets and no client restart at programme transitions. |
| Continuous playlist-style playback | Server streams timestamped programme and filler transitions to clients. The Kodi playlist and player callbacks are local to Kodi. | Pending | Codec, format and mixed-content transition matrix. |
| Catch-up and start-over, resume and VOD | Native Jellyfin media playback and recordings may cover part of the experience. A schedule-consistent replay endpoint remains open. | Pending | VOD alignment, time shift, restart and ACL checks. |
| Pause-channel single-client behavior | Kodi can persist a watch-queue timeline that advances only with playback. A shared linear Jellyfin channel has a single wall-clock timeline. | Not applicable to Jellyfin | Migration reports the rule and retains linear behavior. |
| Radio and audio playlists | Audio media selection and properly defined native radio output where verified. | Partially implemented | Audio-only guide metadata, decoding and multi-hour tune. |
| Kodi programme information, library match/browse and PVR context commands | Jellyfin provides native guide cards. Extending Jellyfin clients with these Kodi custom context commands requires a client hook. | Blocked by a documented upstream limitation | Native guide metadata check. Client command parity requires a suitable client extension point. |
| Simulated recordings and clean recording references | Native DVR recording through Jellyfin's default service if qualified. Virtual references to existing Kodi files are Kodi-specific. | Pending | Native one-time and series DVR, playback and access checks. |
| Native programme guide and healthy station fallback | Native listings plus exported XMLTV with matching station IDs. Scheduled fallback cells require source and rights checks. | Pending | Native refresh, XMLTV format, timestamp and metadata audit. |
| Served M3U export, groups, tags and catch-up metadata | Authenticated, administrator-controlled M3U export. Keep external exports disabled until suitable auth and limits are verified. | Pending | M3U attributes and escaping, matching IDs and access denial. |
| Fillers including ratings, bumpers, trailers, extras, commercials and genre/channel matching | Global/per-channel selection of authorized local Jellyfin items, persisted as schedule entries. | Pending | Selection, repeat/frequency/duration tests and live transitions. |
| Automatic filler folders, optional resource pack and YouTube trailer probing | Filler source picker and metadata from Jellyfin. Kodi resource/add-on downloading and unlicensed sample assets are outside the native runtime. | Pending | Local source and duration qualification. Report unsupported external resource migration. |
| Playback next-up graphics/audio, replay button, OSD, subtitles and overlay controls | Native Jellyfin overlays and user preferences. Arbitrary Kodi UI callbacks lack an equivalent portable Jellyfin client API. | Blocked by a documented upstream limitation | Actual client overlays and subtitles. See [audit](upstream-audit.md#jellyfin-124-integration-evidence). |
| Channel bug, vignette, background and graphic assets | Optional original server-side watermark and slate using the normalized output path. Respect display profile and runtime tests. | Pending | Default overlay-off, authorized logo, active watermark and generated slate. |
| Memory/disk caching, corruption recovery and separate duration data | Bounded metadata indexes and stable schedule storage. Use Jellyfin-provided duration metadata where available. | Pending | Interrupted write, corrupt cache, bounded growth and regeneration benchmarks. |
| Queued background jobs, reconnection, log throttling, PVR repair and diagnostics | Jellyfin scheduled refresh, client cancellation, stream supervision and sanitized dashboard evidence. Replacing Kodi PVR repair requires verification of native guide refresh paths. | Pending | Failure, resume, restart, idle worker count, operator controls and logs. |
| Multi-room shared channels and playback | Multiple Jellyfin clients of one server use its centrally owned schedules. Peer discovery, PVR replication and cross-server edits are separate capabilities. | Pending | Concurrent viewers with shared and isolated session lifetime. |
| Multi-server discovery, peer calendar synchronization, cached offline remote editor and Kodi UUID mutation auth | Jellyfin clients and dashboard connect to a configured Jellyfin server. Any future federated editing must use explicit remote identity and permissions. | Not applicable to Jellyfin | Server authentication and cross-instance isolation. |
| Upstream localization, language-sensitive parsing and translation tool | Localizable dashboard labels and user-selected locale, with original translations for supported languages. | Pending | Locale string coverage, date and guide output validation. |
| Kodi settings editor, reload toggles, debug integration, QR links and maintenance utilities | Jellyfin host settings own startup, playback preferences and log access. Plugin-specific settings and diagnostics remain applicable. | Partially implemented | Administrator configuration, diagnostics and error telemetry. |
| Optional AI contextual/indexing and generative image integrations | Operates outside basic native channel generation. External AI integrations remain open with independent licensing, privacy and key-handling requirements. | Pending | Opt-in service registration and secret handling before use. |

## Rule mapping

IDs and names come from `RulesList` and individual rule classes in the pinned nightly `rules.py`. The migration needs to report unsupported options within mapped rules. An ID can be recognized for migration while its semantics remain unimplemented.

| ID | Upstream behavior | Jellyfin mapping and outstanding scope | Status | Associated test |
| --- | --- | --- | --- | --- |
| 100 | `ShowOnNext` player next-up modes and position | Native guide next item, with optional server-rendered information. Forced Kodi overlay modes require a client hook. | Blocked by a documented upstream limitation | Actual client guide/player behavior. |
| 101 | `DisableOverlay` player overlay toggle | Server watermark toggle only controls plugin-generated graphics. Native client overlay state belongs to the client. | Blocked by a documented upstream limitation | Overlay off / on and client settings. |
| 102 | `ForceSubtitles` changes and restores Kodi player state | Native client subtitle preference and separately verified stream subtitle policies. | Blocked by a documented upstream limitation | Client subtitle matrix and optional burned-in text. |
| 103 | `DisableTrakt` Kodi Trakt add-on state | Jellyfin installations manage optional scrobbling separately. | Not applicable to Jellyfin | No changes to external plugin or library playstate. |
| 104 | `RollbackPlaycount` undoes Kodi VOD watched updates | Native Live TV must avoid mutating source item history. | Not applicable to Jellyfin | Source play-count before and after live tune. |
| 105 | `DisableRestart` controls replay threshold | Native timeshift/start-over requires a verified client path. | Blocked by a documented upstream limitation | Start-over at threshold per available client. |
| 106 | `DisableOnChange` controls Kodi information OSD | Native client handles OSD and guide state. | Blocked by a documented upstream limitation | Actual client tune OSD. |
| 107 | `PinLockRule` Kodi prompt and grace interval | Jellyfin identity, permissions and age restrictions. Kodi-specific PIN dialog requires a client hook. | Blocked by a documented upstream limitation | Restricted viewer and cross-user permission suite. |
| 200 | `ShowChannelBug` position, tint and transparency | Original watermark with position, opacity and size. | Pending | Profile and overlay rendering tests. |
| 201 | `SetScreenVingette` configurable player image effect | Optional original video overlay where supported by the runtime. | Pending | Streaming effect and no-effect profiles. |
| 202 | `MST3k` animated licensed-character silhouette and timer | Kodi skin animation and third-party MST3K images. Original animation requires its own branding feature. | Not applicable to Jellyfin | No asset in the package, migration reports omission. |
| 300 | `PauseRule` persisted Kodi viewer queue and resume | Shared channel schedules advance continuously. Server time shift is separately tracked. | Not applicable to Jellyfin | Migration reports omission and linear behavior persists. |
| 400 | `ForceRebuild` marks changed channel for rebuild | Authorized schedule regeneration with protected published entries. | Partially implemented | Cutoff preservation and rebuild after changes. |
| 500 | `DurationOptions` source duration, persist and seek tolerance | Jellyfin duration metadata and explicit seek acceptance. Kodi duration-write/probe modes require separate treatment. | Partially implemented | Changed runtime, missing metadata and mid-programme tune. |
| 501 | `IncludeOptions` extras, `.strm`, 3D and detail selection | Typed Jellyfin filters, explicit supported-source eligibility, extras and 3D classification. | Pending | Secure exclusions and supported media variants. |
| 502 | `PreRoll` bumpers and ratings pools, chance and paths | Global/per-channel authorized filler pre-roll settings. | Pending | Valid picks and timing through actual playback. |
| 503 | `PostRoll` ads, trailers, extras, chance and paths | Global/per-channel authorized filler post-roll settings. | Pending | Filler count, pool, duration and playback. |
| 504 | `InterleaveValue` source chunk size and repeating short sources | C# interleave order with explicit repeat semantics. | Partially implemented | Two unequal sources, chunk size and source iteration. |
| 505 | `HandleMethodOrder` sort method/direction and title options | Typed programme ordering and import option validation. | Partially implemented | Direction, order fixtures and legacy 505 ambiguity. |
| 506 | `HandleLimits` page, duration and item limits | Bounded candidate queries and per-channel limits. | Partially implemented | Boundary candidates and deterministic limit. |
| 507 | `Dayparting` day/night source swap keyed to local build hour | Calendar-aware scheduled window sources. | Partially implemented | Overnight range, DST and protected boundary. |
| 600 | `SeasonalRule` holiday query/source bypass | Local timezone calendar and approved media queries. | Partially implemented | Date-based source switch and imported options. |
| 601 | `PathKeywordFilter` include or exclude by path substring | Approved item and folder filters. A path keyword comparison remains a server-internal option. | Partially implemented | Include/exclude and path confidentiality. |
| 602 | `AudioLangPreference` audio/subtitle matching | Typed language filtering and optional track choice. | Partially implemented | Language code normalization and track fixture. |
| 603 | `RatingFilter` inclusion/exclusion by classification | Rating metadata filtering within live access checks. | Partially implemented | Exact/unrated/unknown classifications and parental restrictions. |
| 604 | `DurationRangeFilter` programme length bounds | Core duration filters. | Partially implemented | Inclusive boundaries and missing duration. |
| 605 | `ForceRandom` list and sort shuffling | Deterministic C# shuffle rules. | Partially implemented | Seed stability and changed seeds. |
| 700 | `ForceEpisodeOrder` grouping and chronological order | Ordered episodes by series, season and episode. | Partially implemented | Specials and mixed programme fixture. |
| 701 | `EvenShowsRule` balance, forced episode/random knobs | Interleaved series and explicit ordering controls. | Partially implemented | Mixed cluster sizes and per-channel isolation. |
| 702 | `UnwatchedFirst` Kodi viewer data sorting | A designated audience-independent library rule would need an explicit, authorized preference policy. | Pending | Multiuser watched-state isolation and no writeback. |
| 703 | `SeriesMarathon` consecutive series blocks | Grouped series blocks with priorities and ordering. | Partially implemented | Repeated/marathon sequence and fallback. |
| 704 | `RecentFirst` recent programmes first | Date-added filters and order. | Partially implemented | Recent-first order with deterministic ties. |
| 705 | `GenreWeighting` increases representation by genre | Explicit deterministic weighted selection. | Pending | Frequency, no starvation and repeat consistency. |
| 706 | `PadScheduling` aligns programming and offsets | Scheduled bounded filler/slate padding. | Partially implemented | Pad alignment and delivered wall-clock output. |
| 707 | `ProgrammeSpacing` inserts an optional bumper interval | Scheduled gap intervals and authorized filler selection. | Partially implemented | Boundaries, guide timing and playback. |
| 708 | `PrimeTimeBlock` reorders preferred programmes by local slot | Priority time-of-day blocks with timezone policy. | Partially implemented | Prime-time selection, DST transitions and overlap rules. |
| 1100 | `ChannelFilter` hides channel in served guide/playlist | Export/guide visibility settings with independent access controls. | Pending | Both outputs omit the same channel. |
| 1101 | `GroupHide` removes served groups | Export group filtering. | Pending | Group normalization and matched M3U/XMLTV. |
| 1102 | `LogoOverride` updates guide and playlist logo | Jellyfin artwork references and authorized image output. | Pending | Valid/invalid logos and metadata access checks. |
| 1103 | `RenumberRule` overrides M3U channel number | Consistent scoped export or native channel numbering. | Pending | Uniqueness, native IDs and output ordering. |
| 1104 | `GuideLabel` custom served station name | Guide/playlist label override with field validation. | Pending | Markup escaping and guide/M3U projection. |
| 1200 | `ExternalFeed` remote candidate lookup, TTL and fallback | Separate authenticated trust and SSRF design required before external fetches. | Pending | Network egress security and unavailable fallback once implemented. |

Boilerplate ID `0` is a rule template. The pinned source runs active rule handlers in ascending numeric order per action. Legacy ID translation is documented in the [source audit](upstream-audit.md#rule-dispatch-and-migration-hazards).
