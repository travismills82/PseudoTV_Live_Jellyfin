# Generating network and streaming channels

In **Network and Streaming Channels**, choose the generated channel types and set library and source restrictions in the main **Configuration** section. The requested production policy enables original TV networks, streaming TV, streaming movies, movie studios, premium movie networks, international networks, background enrichment and automatic growth. It disables current availability and historical reruns. The production target is 500 automatic channels. A fresh installation defaults to 250 automatic channels beginning at number 1. Manual channels are separate from the automatic maximum.

Keep the familiar genre and manual channels. Autotune maintains old IDs, numbers, channel logos and rules. New verified stations choose available numbers. A channel requires enough unique media and programming minutes. Per-relationship minimums can override the ordinary Autotune minimum. Sources are deduplicated by Jellyfin item ID. Equivalent pools can be suppressed without removing the media from their other legitimate channels.

Original television networks are evaluated first when assigning new channel
numbers. Enabled streaming TV and historical TV categories follow. Genre,
playlist and directory channels come next, ahead of the remaining categories.
This priority also applies to background additions when a refresh has fewer
available slots than qualifying channels.

Save the intended generation settings and choose **Preview network channels** to see the proposed stations, content counts, available programming hours and representative titles. The preview leaves the lineup unchanged. Turn off automatic creation while staging a preview that requires administrator review. Apply through the ordinary **Preview Autotune** and channel creation flow, or enable automatic creation for a bounded batch during the next lineup refresh. The current schedule and protected guide window retain their slots.

The same service can have distinct movie and television stations. For example, a series with a documented Netflix original release can feed Netflix TV. A film with explicit Netflix original release or verified Netflix distribution can feed Netflix Movies. Availability from a paid subscription belongs in a separate optional country-specific station. Premium movie networks need explicit movie-network evidence, never a TV network's studio affiliation.
