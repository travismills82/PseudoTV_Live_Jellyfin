# Architecture

```mermaid
flowchart LR
    A[Jellyfin library] --> B[Plugin library index]
    B --> C[Deterministic scheduling core]
    D[Administrator configuration] --> C
    C --> E[Versioned lineup snapshot]
    E --> F[Native tuner and listings]
    E --> G[On-demand FFmpeg]
    F --> H[Jellyfin Live TV]
    G --> H
```

The Jellyfin plugin registers `ITunerHost` and `IListingsProvider` through
`IPluginServiceRegistrator`. A plugin-owned tuner and guide are registered
through Jellyfin managers when the administrator enables broadcasting.
The native default Live TV service consumes both. The plugin identifies its
entries by its tuner type and stable device ID.

The library index holds Jellyfin IDs and scheduling metadata. The scheduler
has no Jellyfin dependency. After generation, the coordinator publishes a
single versioned snapshot. Guide and stream lookups both read this snapshot.
Library change notifications invalidate the metadata index. A Jellyfin
scheduled task extends the timeline every two hours by default.

The stream engine resolves allowed media at execution time. It creates
bounded MPEG-TS readers on demand and uses Jellyfin's FFmpeg for encoding.
Jellyfin handles playback delivery and its own HLS remuxing where requested
by clients. See [streaming](streaming.md) and [security](security.md).
