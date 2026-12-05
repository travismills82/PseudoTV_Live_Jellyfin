const orders = ['Sequential', 'Shuffle', 'Random', 'EpisodeOrder', 'InterleavedSeries', 'PremiereDate', 'RecentlyAdded'];
const watermarkPositions = ['TopLeft', 'TopRight', 'BottomLeft', 'BottomRight'];
const graphicPositions = [...watermarkPositions, 'Center'];
const liveSubtitleModes = ['Off', 'Default', 'ForcedOnly', 'Preferred', 'ViewerPreference'];
const accelerators = ['Software', 'Vaapi', 'QuickSync', 'Nvenc', 'Amf'];
const tuneFields = ['MinimumItems', 'MinimumMinutes', 'MaximumChannels', 'StartingNumber', 'NumberStep'];
const tuneCategories = ['Overview', 'RecentlyAdded', 'Genres', 'Mixed', 'Networks', 'Studios', 'Seasonal', 'Decades',
    'Series', 'Collections', 'Playlists', 'StreamingTelevision', 'StreamingMovies', 'MovieNetworks',
    'International', 'Distributors', 'Availability', 'HistoricalNetworks', 'Directories'];
const networkCategories = {
    Networks: 'Original television networks', StreamingTelevision: 'Streaming-service TV',
    StreamingMovies: 'Streaming-service movies', Studios: 'Movie studios', MovieNetworks: 'Premium movie networks',
    International: 'International networks', Distributors: 'Movie distributors', Availability: 'Current streaming availability',
    HistoricalNetworks: 'Historical networks and syndication'
};
const affiliationRoles = ['OriginalNetwork', 'OriginalStreamingService', 'ProductionStudio', 'Distributor',
    'OriginalMovieNetwork', 'CurrentAvailability', 'HistoricalNetwork'];
const availabilityFields = ['HomeCountryCode', 'AvailabilityCountryCode', 'AvailabilityMaximumAgeDays'];
const networkListFields = ['AffiliationThresholds', 'ExcludedAffiliations'];
const categoryLabel = category => networkCategories[category] ?? (category === 'RecentlyAdded' ? 'Recently added' : category);
const tuneKinds = ['Movie', 'Episode', 'MusicVideo', 'Audio', 'Video'];
const channelPageSize = 25;
const hlsFields = ['PlaylistSegments', 'RetentionSeconds', 'IdleTimeoutSeconds', 'CleanupIntervalSeconds',
    'MaximumChannelMiB', 'MaximumTotalMiB', 'MinimumFreeMiB'];
const profileFields = ['Width', 'Height', 'FramesPerSecond', 'MaximumStreams'];
const scopeFields = { Library: 'LibraryIds', Collection: 'CollectionIds', Playlist: 'PlaylistIds' };
const textFilters = ['IncludeGenres', 'ExcludeGenres', 'Languages', 'Ratings'];
const numericFilters = ['MinimumSeconds', 'MaximumSeconds', 'MinimumYear', 'MaximumYear'];
const json = value => JSON.stringify(value, null, 2);

function element(tag, text) {
    const node = document.createElement(tag);
    if (text !== undefined) node.textContent = text;
    return node;
}

function button(label, action) {
    const node = element('button', label);
    node.type = 'button';
    node.addEventListener('click', action);
    return node;
}

function options(select, choices, selected) {
    const identifiers = new Set(selected);
    select.replaceChildren(...choices.map(([id, label]) => new Option(label, id, false, identifiers.has(id))));
}

function selection(select) {
    return Array.from(select.selectedOptions, option => option.value);
}

function enumValue(value, names) {
    const label = typeof value === 'number' ? names[value] : value;
    return label ?? '';
}

function optionalNumber(field) {
    return field.value === '' ? undefined : Number(field.value);
}

function csv(field) {
    return field.value.split(',').map(value => value.trim()).filter(Boolean);
}

function channelId() {
    const bytes = crypto.getRandomValues(new Uint8Array(16));
    bytes[6] = (bytes[6] & 15) | 64;
    bytes[8] = (bytes[8] & 63) | 128;
    const hex = Array.from(bytes, byte => byte.toString(16).padStart(2, '0')).join('');
    return [hex.slice(0, 8), hex.slice(8, 12), hex.slice(12, 16), hex.slice(16, 20), hex.slice(20)].join('-');
}

function download(filename, data, type) {
    const target = URL.createObjectURL(new Blob([data], { type }));
    const anchor = element('a');
    anchor.href = target;
    anchor.download = filename;
    anchor.click();
    window.setTimeout(() => URL.revokeObjectURL(target), 1000);
}

export default function (view) {
    const query = selector => view.querySelector(selector);
    const status = query('[data-status]');
    const form = query('[data-channel-form]');
    const settings = query('[data-settings]');
    const settingsPanel = query('[data-settings-panel]');
    const networkPanel = query('[data-network-panel]');
    const networkSettings = query('[data-network-settings]');
    const networkGeneration = query('[data-network-generation]');
    const networkOverride = query('[data-network-override]');
    const chosen = new Set();
    let config;
    let sourceChoices = [];
    let graphicChoices = [];
    let choicesLoaded = false;
    let editing;
    let pickedItems = new Set();
    let migration;
    let tunePreview;
    let channelPage = 0;
    let busy = false;
    let providerSettings;
    let classifiedItem;
    let reviewOffset = 0;

    function api(path, method = 'GET', input, text = false) {
        const request = { url: ApiClient.getUrl('PseudoTV/' + path), type: method };
        if (text) request.dataType = 'text';
        else if (!['RefreshGuide'].includes(path)) request.dataType = 'json';
        if (input !== undefined) {
            request.contentType = 'application/json';
            request.data = JSON.stringify(input);
        }
        return ApiClient.ajax(request);
    }

    async function graphics(path = '', method = 'GET', file) {
        const headers = { Authorization: 'MediaBrowser Token="' + ApiClient.accessToken() + '"' };
        if (file) headers['Content-Type'] = 'application/octet-stream';
        const response = await fetch(ApiClient.getUrl('PseudoTV/Watermarks' + path), {
            method, body: file, headers, cache: 'no-store'
        });
        if (!response.ok) throw response;
        return response;
    }

    function setGraphicOptions(select, selected, extra) {
        const rows = graphicChoices.map(entry => [entry.Id, 'Graphic ' + entry.Id.slice(0, 8)]);
        if (selected && !extra.some(([value]) => value === selected) && !rows.some(([value]) => value === selected)) {
            rows.push([selected, 'Unavailable graphic ' + selected.slice(0, 8)]);
        }
        options(select, [...extra, ...rows], [selected ?? '']);
    }

    async function loadGraphics() {
        graphicChoices = await (await graphics()).json();
    }

    async function run(action, message) {
        if (busy) return;
        busy = true;
        view.setAttribute('aria-busy', 'true');
        status.textContent = 'Working…';
        try {
            await action();
            status.textContent = message ?? '';
        } catch (error) {
            let reason = error?.message ?? error?.statusText;
            if (typeof error?.text === 'function') {
                try {
                    const raw = await error.text();
                    if (raw && raw.length < 1024 && !raw.startsWith('<')) reason = raw;
                } catch {
                    // The server response may already have been consumed by the client.
                }
            }
            status.textContent = 'Request failed. ' + (reason ?? 'Reload the page and try again.');
        } finally {
            busy = false;
            view.removeAttribute('aria-busy');
        }
    }

    function bind(selector, handler) {
        query(selector).addEventListener('click', handler);
    }

    function renderChannels() {
        const nameFilter = query('[data-channel-search]').value.trim().toLocaleLowerCase();
        const enabled = query('[data-channel-state]').value;
        const origin = query('[data-channel-origin]').value;
        const sort = query('[data-channel-sort]').value;
        const isAutomatic = channel => channel.AutoKey != null;
        const automatic = config.Channels.filter(channel => channel.Enabled && isAutomatic(channel))
            .sort((left, right) => left.Number - right.Number);
        const limit = config.AutoTune.MaximumChannels;
        const paused = new Set(automatic.slice(limit).map(channel => channel.Id));
        const channels = config.Channels.filter(channel =>
            (enabled === 'all' || enabled === 'paused' && paused.has(channel.Id) ||
                enabled === 'enabled' && channel.Enabled && !paused.has(channel.Id) ||
                enabled === 'disabled' && !channel.Enabled) &&
            (origin === 'all' || isAutomatic(channel) === (origin === 'automatic')) &&
            (channel.Number + ' ' + channel.Name + ' ' + (channel.Group ?? '')).toLocaleLowerCase().includes(nameFilter));
        channels.sort((left, right) =>
            (sort === 'name' ? left.Name.localeCompare(right.Name) :
                sort === 'group' ? (left.Group ?? '').localeCompare(right.Group ?? '') : 0) || left.Number - right.Number);
        const pageCount = Math.max(1, Math.ceil(channels.length / channelPageSize));
        channelPage = Math.min(channelPage, pageCount - 1);
        const activeCount = config.Channels.filter(channel => channel.Enabled).length - paused.size;
        query('[data-overview]').textContent = activeCount + ' active of ' + config.Channels.length +
            ' channels · ' + (automatic.length - paused.size) + ' of ' + limit + ' automatic' +
            (paused.size ? ' · ' + paused.size + ' paused by limit' : '');
        query('[data-channel-prev]').disabled = channelPage === 0;
        query('[data-channel-next]').disabled = channelPage >= pageCount - 1;
        query('[data-channel-page]').textContent = 'Page ' + (channelPage + 1) + ' of ' + pageCount;
        const list = query('[data-channels]');
        list.replaceChildren();
        if (channels.length === 0) list.append(element('p', 'No channels found.'));
        for (const channel of channels.slice(channelPage * channelPageSize, (channelPage + 1) * channelPageSize)) {
            const row = element('div');
            row.className = 'listItem pseudotv-channel';
            const select = element('input');
            select.type = 'checkbox';
            select.checked = chosen.has(channel.Id);
            select.setAttribute('aria-label', 'Select ' + channel.Name);
            select.onchange = () => select.checked ? chosen.add(channel.Id) : chosen.delete(channel.Id);
            const name = element('strong', channel.Number + ' · ' + channel.Name +
                (paused.has(channel.Id) ? ' (paused by limit)' : channel.Enabled ? '' : ' (disabled)'));
            const label = element('label');
            label.append(select, name);
            const actions = element('div');
            actions.className = 'pseudotv-actions';
            const previewButton = button('Preview', () => run(() => preview(channel.Id)));
            previewButton.disabled = !channel.Enabled || paused.has(channel.Id);
            actions.append(button('Edit', () => openEditor(channel)), button('Duplicate', () => openEditor({
                ...channel, Id: channelId(), Number: nextNumber(), Name: (channel.Name + ' copy').slice(0, 128), AutoKey: undefined
            })), previewButton, button('Delete', () => {
                if (busy) return;
                if (window.confirm('Delete ' + channel.Name + '?')) {
                    run(() => save({ ...config, Channels: config.Channels.filter(item => item.Id !== channel.Id) }), 'Channel deleted.');
                }
            }));
            row.append(label, actions);
            list.append(row);
        }
    }

    function openEditor(channel) {
        run(async () => {
            await loadChoices();
            edit(channel);
        });
    }

    function nextNumber() {
        const occupied = new Set(config.Channels.map(channel => channel.Number));
        let number = 1;
        while (occupied.has(number)) number++;
        return number;
    }

    function edit(channel) {
        editing = channel;
        query('[data-editor]').hidden = false;
        query('[data-editor-title]').textContent = channel.Name ? 'Edit ' + channel.Name : 'Create channel';
        const fields = form.elements;
        for (const name of ['Name', 'Number', 'Group', 'LogoItemId']) fields[name].value = channel[name] ?? '';
        fields.Enabled.checked = channel.Enabled;
        fields.ShowInGuide.checked = channel.ShowInGuide;
        fields.WatermarkEnabled.checked = channel.Watermark?.Enabled ?? false;
        fields.WatermarkPosition.value = enumValue(channel.Watermark?.Position, watermarkPositions) || 'TopRight';
        fields.WatermarkOpacity.value = channel.Watermark?.OpacityPercent ?? 70;
        fields.WatermarkSize.value = channel.Watermark?.SizePercent ?? 10;
        const graphic = channel.GraphicWatermark;
        fields.GraphicEnabled.checked = graphic?.Enabled ?? false;
        setGraphicOptions(fields.GraphicChoice, graphic?.UseChannelArtwork ? 'artwork' : graphic?.UploadId,
            [['', 'Default station graphic'], ['artwork', 'Channel artwork']]);
        fields.GraphicPosition.value = enumValue(graphic?.Position, graphicPositions) || 'TopRight';
        fields.GraphicOpacity.value = graphic?.OpacityPercent ?? 75;
        fields.GraphicSize.value = graphic?.SizePercent ?? 18;
        fields.GraphicHorizontalMargin.value = graphic?.HorizontalMarginPercent ?? 3;
        fields.GraphicVerticalMargin.value = graphic?.VerticalMarginPercent ?? 3;
        fields.GraphicSuppressFillers.checked = graphic?.SuppressFillers ?? false;
        query('[data-graphic-file]').value = '';
        query('[data-graphic-preview]').hidden = true;
        fields.ExportLabel.value = channel.ExportRules?.Label ?? '';
        fields.HiddenExportGroups.value = (channel.ExportRules?.HiddenGroups ?? []).join('\n');
        fields.PlaylistStartNumber.value = channel.ExportRules?.PlaylistStartNumber ?? '';
        fields.LiveSubtitleMode.value = enumValue(channel.Subtitles?.Mode, liveSubtitleModes);
        fields.LiveSubtitleLanguage.value = channel.Subtitles?.Language ?? '';
        fields.LiveSubtitleSdh.checked = channel.Subtitles?.PreferHearingImpaired ?? false;
        const sources = channel.Sources ?? {};
        pickedItems = new Set(sources.ItemIds ?? []);
        const selectedScopes = Object.values(scopeFields).flatMap(name => sources[name] ?? []);
        options(fields.Sources, sourceChoices.map(source => [source.Id, source.Name + ' (' + source.Kind + ')']), selectedScopes);
        options(fields.Order, [['', 'Use default'], ...orders.map(order => [order, order])], [enumValue(channel.Rules?.Order, orders)]);
        fields.Repeat.value = channel.Rules?.Repeat == null ? '' : String(channel.Rules.Repeat);
        for (const name of ['MinimumRepeatMinutes', 'PadToMinutes']) fields[name].value = channel.Rules?.[name] ?? '';
        for (const name of textFilters) fields[name].value = (sources[name] ?? []).join(', ');
        for (const name of numericFilters) fields[name].value = sources[name] ?? '';
        fields.SourceFilters.value = json(sources);
        fields.Rules.value = json(channel.Rules ?? {});
        fields.Blocks.value = json(channel.Blocks ?? []);
        fields.GenreWeightKeyword.value = channel.Rules?.GenreWeight?.Keyword ?? '';
        fields.GenreWeightMultiplier.value = channel.Rules?.GenreWeight?.Multiplier ?? '';
        query('[data-items]').replaceChildren();
        renderPicked();
        fields.Name.focus();
    }

    function renderPicked() {
        query('[data-selected-items]').textContent = pickedItems.size + ' selected media items';
    }

    function renderSettings() {
        const fields = settings.elements;
        for (const name of tuneFields) fields[name].value = config.AutoTune[name];
        for (const name of ['GuideDays', 'ProtectedMinutes', 'TimeZoneId']) fields[name].value = config.Schedule[name];
        fields.NativeGuideDays.value = config.Broadcast.NativeGuideDays ?? 3;
        fields.AutomaticAdditionsPerRefresh.value = config.AutomaticAdditionsPerRefresh;
        fields.RefreshAutomaticChannels.checked = config.RefreshAutomaticChannels;
        fields.RefreshFutureProgrammingOnLibraryChange.checked = config.RefreshFutureProgrammingOnLibraryChange;
        fields.PublishGuideOnLineupRefresh.checked = config.PublishGuideOnLineupRefresh;
        fields.SkipDuplicateLineups.checked = config.AutoTune.SkipDuplicateLineups;
        options(fields.IncludedCategories, tuneCategories.map(category => [category, categoryLabel(category)]),
            config.AutoTune.IncludedCategories.map(category => enumValue(category, tuneCategories)));
        options(fields.IncludedKinds, tuneKinds.map((kind, index) => [kind, ['Movies', 'TV episodes', 'Music videos', 'Music', 'Other videos'][index]]),
            config.AutoTune.IncludedKinds.map(kind => enumValue(kind, tuneKinds)));
        fields.ExcludedGenres.value = config.AutoTune.ExcludedGenres.join(', ');
        fields.BroadcastEnabled.checked = config.Broadcast.Enabled;
        fields.PublishProgrammeMetadata.checked = config.Broadcast.PublishProgrammeMetadata;
        fields.EnableAuthenticatedExports.checked = config.Broadcast.EnableAuthenticatedExports;
        fields.AllowNativeRecordings.checked = config.Broadcast.AllowNativeRecordings;
        fields.UseViewerSubtitlePreferences.checked = config.Broadcast.UseViewerSubtitlePreferences ?? false;
        setGraphicOptions(fields.DefaultGraphic, config.Broadcast.DefaultGraphicWatermarkId, [['', 'No default graphic']]);
        const libraries = sourceChoices.filter(source => source.Kind === 'Library').map(source => [source.Id, source.Name]);
        options(fields.SharedLibraryIds, libraries, config.Broadcast.SharedLibraryIds);
        options(fields.IncludedLibraries, libraries, config.AutoTune.IncludedLibraries);
        options(fields.ExcludedLibraries, libraries, config.AutoTune.ExcludedLibraries);
        options(fields.HardwareAcceleration, accelerators.map(mode => [mode, mode]), [enumValue(config.Broadcast.HardwareAcceleration, accelerators)]);
        for (const name of profileFields) fields[name].value = config.Broadcast[name];
        const hls = config.Broadcast.Hls;
        query('[data-hls-settings]').hidden = !hls;
        if (hls) {
            fields.HlsEnabled.checked = hls.Enabled;
            for (const name of hlsFields) fields[name].value = hls[name];
        }
        for (const name of ['AutoTune', 'Defaults', 'Broadcast']) fields[name].value = json(config[name]);
    }

    async function loadChoices() {
        if (choicesLoaded) return;
        const [index] = await Promise.all([api('Sources'), loadGraphics()]);
        sourceChoices = index.Sources;
        choicesLoaded = true;
    }

    async function showSettings() {
        await loadChoices();
        renderSettings();
        settings.hidden = false;
    }

    async function load() {
        config = await api('Configuration');
        renderChannels();
        query('[data-workspace]').hidden = false;
        if (settingsPanel.open) await showSettings();
        if (networkPanel.open) await showNetworkSettings();
    }

    async function save(next) {
        config = await api('Configuration', 'PUT', next);
        renderChannels();
        if (choicesLoaded && settingsPanel.open) renderSettings();
        if (networkPanel.open) renderNetworkGeneration();
    }

    async function preview(id) {
        renderPreview(await api('Preview/' + encodeURIComponent(id)));
    }

    function renderPreview(entries) {
        const display = query('[data-programmes]');
        display.replaceChildren(...entries.slice(0, 100).map(entry => element('li',
            new Date(entry.Start).toLocaleString() + ' · ' + entry.Title)));
        if (entries.length === 0) display.append(element('li', 'No upcoming programmes.'));
        query('[data-preview]').hidden = false;
    }

    for (const jump of view.querySelectorAll('[data-jump]')) {
        jump.addEventListener('click', () => {
            const panel = query(jump.dataset.jump);
            if (panel instanceof HTMLDetailsElement) panel.open = true;
            panel.scrollIntoView({ block: 'start' });
            panel.querySelector('summary, h3')?.focus({ preventScroll: true });
        });
    }
    view.addEventListener('viewshow', () => run(load));
    settingsPanel.addEventListener('toggle', () => {
        if (settingsPanel.open && config && settings.hidden) run(showSettings);
    });
    function renderNetworkGeneration() {
        const fields = networkGeneration.elements;
        const enabled = config.AutoTune.IncludedCategories.map(category => enumValue(category, tuneCategories));
        const categories = Object.entries(networkCategories).map(([category, name]) => {
            const label = element('label');
            const toggle = element('input');
            toggle.type = 'checkbox';
            toggle.value = category;
            toggle.checked = enabled.includes(category);
            label.append(toggle, document.createTextNode(name));
            return label;
        });
        query('[data-network-categories]').replaceChildren(...categories);
        for (const name of ['MaximumChannels', ...availabilityFields]) fields[name].value = config.AutoTune[name];
        for (const name of networkListFields) fields[name].value = json(config.AutoTune[name] ?? []);
        fields.RefreshAutomaticChannels.checked = config.RefreshAutomaticChannels;
        networkGeneration.hidden = false;
    }

    async function showNetworkSettings() {
        providerSettings = await api('Networks/Settings');
        renderProviderSettings();
        networkSettings.hidden = false;
        renderNetworkGeneration();
    }

    const providerToggles = ['EnableTvMaze', 'EnableWikidata', 'EnableTheTvdb', 'EnableImdb'];

    function renderProviderSettings() {
        for (const name of providerToggles) {
            networkSettings.elements[name].checked = providerSettings[name] ?? false;
        }
        networkSettings.elements.Aliases.value = json(providerSettings.Aliases);
        query('[data-tvdb-setup]').hidden = providerSettings.TheTvdbConfigured;
        query('[data-imdb-setup]').hidden = providerSettings.ImdbConfigured;
    }

    function clearNetworkPreview() {
        query('[data-network-preview-status]').textContent = '';
        query('[data-network-preview-list]').replaceChildren();
    }

    networkPanel.addEventListener('toggle', () => {
        if (networkPanel.open && config && networkSettings.hidden) run(showNetworkSettings);
    });

    networkSettings.addEventListener('submit', event => {
        event.preventDefault();
        run(async () => {
            const fields = networkSettings.elements;
            providerSettings = await api('Networks/Settings', 'PUT', {
                Revision: providerSettings.Revision, Aliases: JSON.parse(fields.Aliases.value),
                ...Object.fromEntries(providerToggles.map(name => [name, fields[name].checked]))
            });
            renderProviderSettings();
            clearNetworkPreview();
        }, 'Metadata settings saved. Providers run during the scheduled enrichment task.');
    });

    networkGeneration.addEventListener('submit', event => {
        event.preventDefault();
        run(async () => {
            const fields = networkGeneration.elements;
            const autoTune = { ...config.AutoTune, MaximumChannels: Number(fields.MaximumChannels.value) };
            autoTune.HomeCountryCode = fields.HomeCountryCode.value.toUpperCase();
            autoTune.AvailabilityCountryCode = fields.AvailabilityCountryCode.value.toUpperCase();
            autoTune.AvailabilityMaximumAgeDays = Number(fields.AvailabilityMaximumAgeDays.value);
            const retained = config.AutoTune.IncludedCategories.map(category => enumValue(category, tuneCategories))
                .filter(category => !Object.hasOwn(networkCategories, category));
            autoTune.IncludedCategories = [...retained, ...Array.from(
                view.querySelectorAll('[data-network-categories] :checked'), input => input.value)];
            for (const name of networkListFields) autoTune[name] = JSON.parse(fields[name].value);
            await save({ ...config, AutoTune: autoTune, RefreshAutomaticChannels: fields.RefreshAutomaticChannels.checked });
            clearNetworkPreview();
        }, 'Network channel settings saved.');
    });

    bind('[data-network-preview]', () => run(async () => {
        const result = await api('Networks/Preview?revision=' + encodeURIComponent(config.Revision));
        query('[data-network-preview-status]').textContent = result.Channels.length + ' new network channels qualify. ' +
            result.ExistingChannels + ' existing channels keep their IDs and numbers.';
        query('[data-network-preview-list]').replaceChildren(...result.Channels.map(channel => {
            const row = element('li');
            row.append(element('strong', channel.Number + ' · ' + channel.Name),
                element('p', categoryLabel(enumValue(channel.Category, tuneCategories)) + ' · ' + channel.UniqueMovies + ' movies · ' +
                    channel.UniqueSeries + ' series · ' + channel.Episodes + ' episodes · ' + channel.ProgrammingHours + ' hours'),
                element('p', channel.RepresentativeTitles.join(', ')));
            return row;
        }));
    }));

    function showNetworkResults(items) {
        const buttons = items.map(item => {
            const title = [item.SeriesTitle, item.Title, item.Year].filter(Boolean).join(' · ');
            return button(title, () => run(() => showClassification(item.Id)));
        });
        const display = query('[data-network-results]');
        display.className = 'pseudotv-actions';
        display.replaceChildren(...(buttons.length ? buttons : [element('p', 'No matches found.')]));
        query('[data-network-item]').hidden = true;
        networkOverride.hidden = true;
    }

    async function showClassification(id) {
        classifiedItem = await api('Networks/Items/' + encodeURIComponent(id));
        const item = classifiedItem;
        query('[data-network-item-title]').textContent = [item.SeriesTitle, item.Title, item.Year].filter(Boolean).join(' · ');
        const list = query('[data-network-evidence]');
        list.replaceChildren(...item.Affiliations.map(({ Evidence: evidence, Identity: identity }) => {
            const row = element('li', [
                enumValue(evidence.Kind, affiliationRoles) + ' · ' + evidence.Name, evidence.Service, evidence.CountryCode,
                enumValue(evidence.Confidence, ['Unverified', 'Inferred', 'Verified']),
                enumValue(evidence.Granularity, ['Unknown', 'Movie', 'Series', 'Season', 'Episode']), identity
            ].filter(Boolean).join(' · '));
            const sourceUrl = evidence.SourceId ?? '';
            if (/^https:\/\/www\.(tvmaze\.com\/shows\/|wikidata\.org\/wiki\/)/.test(sourceUrl)
                || /^https:\/\/(thetvdb\.com\/\?tab=(movie|series)&id=\d+|www\.imdb\.com\/title\/tt\d{7,12}\/companycredits\/)$/u.test(sourceUrl)) {
                const source = element('a', 'Source');
                source.href = sourceUrl;
                source.target = '_blank';
                source.rel = 'noopener noreferrer';
                row.append(document.createTextNode(' · '), source);
            }
            return row;
        }));
        if (!item.Affiliations.length) list.append(element('li', 'No verified relationship found.'));
        query('[data-network-assigned]').textContent = item.AssignedChannels.length
            ? 'Matches channel rules for ' + item.AssignedChannels.map(channel => channel.Number + ' ' + channel.Name).join(', ')
            : 'No existing channel rules match this item.';
        query('[data-network-conflicts]').textContent = item.Conflicts.length + ' conflicting relationships · ' +
            item.Overrides.length + ' administrator corrections for this item, season or series.';
        const fields = networkOverride.elements;
        options(fields.Kind, affiliationRoles.map(kind => [kind, kind.replace(/([a-z])([A-Z])/g, '$1 $2')]), [affiliationRoles[0]]);
        fields.Scope.value = 'Item';
        fields.Scope.options[1].disabled = !item.SeasonId;
        fields.Scope.options[2].disabled = !item.SeriesId;
        fields.Mode.value = 'Assign';
        fields.Name.value = '';
        fields.CountryCode.value = '';
        query('[data-network-item]').hidden = false;
        networkOverride.hidden = false;
    }

    async function showReview(offset) {
        const review = await api('Networks/Review?offset=' + offset);
        reviewOffset = offset;
        showNetworkResults(review.Items);
        query('[data-network-review-previous]').hidden = offset === 0;
        query('[data-network-review-next]').hidden = !review.HasMore;
    }

    bind('[data-network-find]', () => run(async () => {
        const search = query('[data-network-search]').value.trim();
        if (search.length < 2) throw new Error('Enter at least two characters to search.');
        const result = await api('Items?search=' + encodeURIComponent(search));
        showNetworkResults(result.Items.filter(item => ['Movie', 'Episode'].includes(enumValue(item.Kind, tuneKinds))));
        query('[data-network-review-previous]').hidden = true;
        query('[data-network-review-next]').hidden = true;
    }));
    bind('[data-network-review]', () => run(() => showReview(0)));
    bind('[data-network-review-previous]', () => run(() => showReview(Math.max(0, reviewOffset - 50))));
    bind('[data-network-review-next]', () => run(() => showReview(reviewOffset + 50)));

    networkOverride.addEventListener('submit', event => {
        event.preventDefault();
        run(async () => {
            const fields = networkOverride.elements;
            providerSettings = await api('Networks/Override', 'PUT', {
                Revision: providerSettings.Revision, ItemId: classifiedItem.Id, Scope: fields.Scope.value, Kind: fields.Kind.value,
                Mode: fields.Mode.value, Name: fields.Name.value.trim() || undefined,
                CountryCode: fields.CountryCode.value.toUpperCase() || undefined
            });
            clearNetworkPreview();
            await showClassification(classifiedItem.Id);
        }, 'Classification correction saved.');
    });

    function resetChannelPage() {
        channelPage = 0;
        renderChannels();
    }
    query('[data-channel-search]').addEventListener('input', resetChannelPage);
    query('[data-channel-sort]').addEventListener('change', resetChannelPage);
    query('[data-channel-state]').addEventListener('change', resetChannelPage);
    query('[data-channel-origin]').addEventListener('change', resetChannelPage);
    bind('[data-channel-prev]', () => { channelPage = Math.max(0, channelPage - 1); renderChannels(); });
    bind('[data-channel-next]', () => { channelPage++; renderChannels(); });
    bind('[data-create]', () => openEditor({ Id: channelId(), Number: nextNumber(), Name: '', Enabled: true, ShowInGuide: true }));
    bind('[data-cancel]', () => { query('[data-editor]').hidden = true; });
    bind('[data-autotune]', () => run(async () => {
        tunePreview = await api('Autotune/Preview?revision=' + config.Revision);
        const decisions = tunePreview.Decisions;
        const created = decisions.filter(decision => decision.Disposition === 'Create').length;
        const kept = decisions.filter(decision => decision.Disposition === 'Keep').length;
        query('[data-autotune-summary]').textContent = created + ' to create, ' + kept + ' preserved, ' +
            (decisions.length - created - kept) + ' skipped' + (tunePreview.HasMoreDecisions ? ' in this preview.' : '.');
        query('[data-autotune-decisions]').replaceChildren(...decisions.map(decision => element('li',
            decision.Disposition + ' · ' + (decision.Number ? decision.Number + ' · ' : '') + decision.Name +
            (decision.Reason ? ' · ' + decision.Reason : ''))));
        query('[data-autotune-apply]').disabled = created === 0;
        query('[data-autotune-plan]').hidden = false;
    }));
    bind('[data-autotune-apply]', () => run(async () => {
        config = await api('Autotune?revision=' + tunePreview.Revision, 'POST');
        renderChannels();
        query('[data-autotune-plan]').hidden = true;
    }, 'Automatic channels added.'));
    for (const [selector, enabled] of [['[data-bulk-enable]', true], ['[data-bulk-disable]', false]]) {
        bind(selector, () => run(() => save({
            ...config, Channels: config.Channels.map(channel => chosen.has(channel.Id) ? { ...channel, Enabled: enabled } : channel)
        }), 'Selected channels updated.'));
    }

    bind('[data-find-items]', () => run(async () => {
        const result = await api('Items?search=' + encodeURIComponent(query('[data-item-search]').value));
        const list = query('[data-items]');
        list.replaceChildren();
        for (const item of result.Items) {
            const label = element('label');
            const select = element('input');
            select.type = 'checkbox';
            select.checked = pickedItems.has(item.Id);
            select.onchange = () => {
                if (select.checked) pickedItems.add(item.Id);
                else pickedItems.delete(item.Id);
                renderPicked();
            };
            label.append(select, document.createTextNode(' ' + (item.SeriesTitle ? item.SeriesTitle + ' · ' : '') + item.Title));
            const row = element('div');
            row.append(label);
            list.append(row);
        }
        if (result.Items.length === 0) list.append(element('p', 'No playable items found.'));
        if (result.HasMore) list.append(element('p', 'Use a more specific search to see other matches.'));
    }));

    function readGraphic() {
        const fields = form.elements;
        const image = fields.GraphicChoice.value;
        return {
            Enabled: fields.GraphicEnabled.checked, UploadId: image && image !== 'artwork' ? image : undefined,
            UseChannelArtwork: image === 'artwork', Position: fields.GraphicPosition.value,
            OpacityPercent: optionalNumber(fields.GraphicOpacity) ?? 75, SizePercent: optionalNumber(fields.GraphicSize) ?? 18,
            HorizontalMarginPercent: optionalNumber(fields.GraphicHorizontalMargin) ?? 3,
            VerticalMarginPercent: optionalNumber(fields.GraphicVerticalMargin) ?? 3,
            SuppressFillers: fields.GraphicSuppressFillers.checked
        };
    }

    function updateGraphicChoices(selected) {
        setGraphicOptions(form.elements.GraphicChoice, selected, [['', 'Default station graphic'], ['artwork', 'Channel artwork']]);
        setGraphicOptions(settings.elements.DefaultGraphic, settings.elements.DefaultGraphic.value, [['', 'No default graphic']]);
    }

    bind('[data-graphic-upload]', () => run(async () => {
        const file = query('[data-graphic-file]').files[0];
        if (!file || file.size > 2097152) throw new Error('Select a station graphic up to 2 MiB.');
        const uploaded = await (await graphics('', 'POST', file)).json();
        await loadGraphics();
        updateGraphicChoices(uploaded.Id);
        query('[data-graphic-file]').value = '';
    }, 'Graphic uploaded. Save the channel to use it.'));

    bind('[data-graphic-delete]', () => run(async () => {
        const selected = form.elements.GraphicChoice.value;
        if (!graphicChoices.some(entry => entry.Id === selected) ||
            !window.confirm('Delete this station graphic? Channels using it will lose the overlay.')) return;
        await graphics('/' + encodeURIComponent(selected), 'DELETE');
        await loadGraphics();
        updateGraphicChoices('');
        query('[data-graphic-preview]').hidden = true;
    }));

    bind('[data-graphic-preview-button]', () => {
        if (!form.reportValidity()) return;
        run(async () => {
            const graphic = readGraphic();
            const canvas = query('[data-graphic-preview]');
            canvas.hidden = true;
            if (!graphic.Enabled) throw new Error('Enable the graphic to preview its placement.');
            const id = graphic.UploadId ?? config.Broadcast.DefaultGraphicWatermarkId;
            const fields = form.elements;
            const params = new URLSearchParams({ number: fields.Number.value });
            if (fields.LogoItemId.value.trim()) params.set('itemId', fields.LogoItemId.value.trim());
            if (!graphic.UseChannelArtwork && !id) throw new Error('Select or upload a graphic first.');
            const response = await graphics(graphic.UseChannelArtwork ? '/ChannelArtwork?' + params : '/' + encodeURIComponent(id));
            const picture = await createImageBitmap(await response.blob());
            try {
                const { Width: width, Height: height } = config.Broadcast;
                const middle = graphic.Position === 'Center';
                const marginX = middle ? 0 : Math.floor(width * graphic.HorizontalMarginPercent / 100);
                const marginY = middle ? 0 : Math.floor(height * graphic.VerticalMarginPercent / 100);
                const scale = Math.min((width - 2 * marginX) / picture.width,
                    (height - 2 * marginY) / picture.height, (height * graphic.SizePercent / 100) / picture.height);
                const imageWidth = Math.round(picture.width * scale);
                const imageHeight = Math.round(picture.height * scale);
                const x = middle ? (width - imageWidth) / 2 : graphic.Position.endsWith('Right') ? width - imageWidth - marginX : marginX;
                const y = middle ? (height - imageHeight) / 2 : graphic.Position.startsWith('Bottom') ? height - imageHeight - marginY : marginY;
                canvas.width = width;
                canvas.height = height;
                const brush = canvas.getContext('2d');
                brush.fillStyle = '#182638';
                brush.fillRect(0, 0, width, height);
                brush.globalAlpha = graphic.OpacityPercent / 100;
                brush.drawImage(picture, x, y, imageWidth, imageHeight);
                canvas.hidden = false;
            } finally {
                picture.close();
            }
        });
    });

    function readEditor() {
        const fields = form.elements;
        const sources = JSON.parse(fields.SourceFilters.value);
        const rules = JSON.parse(fields.Rules.value);
        const blocks = JSON.parse(fields.Blocks.value);
        const selected = new Set(selection(fields.Sources));
        for (const [kind, key] of Object.entries(scopeFields)) {
            const visible = new Set(sourceChoices.filter(source => source.Kind === kind).map(source => source.Id));
            const existing = editing.Sources?.[key] ?? [];
            const edited = sourceChoices.filter(source => source.Kind === kind && selected.has(source.Id)).map(source => source.Id);
            if (existing.filter(id => visible.has(id)).sort().join(',') !== edited.sort().join(',')) {
                sources[key] = [...(sources[key] ?? []).filter(id => !visible.has(id)), ...edited];
            }
        }
        if ([...pickedItems].sort().join(',') !== (editing.Sources?.ItemIds ?? []).slice().sort().join(',')) {
            sources.ItemIds = [...pickedItems];
        }
        for (const name of textFilters) {
            const values = csv(fields[name]);
            if (json(values) !== json(editing.Sources?.[name] ?? [])) sources[name] = values;
        }
        for (const name of numericFilters) {
            const value = optionalNumber(fields[name]);
            if (value !== (editing.Sources?.[name] ?? undefined)) sources[name] = value;
        }
        if (fields.Order.value !== enumValue(editing.Rules?.Order, orders)) rules.Order = fields.Order.value || undefined;
        const repeat = fields.Repeat.value === '' ? undefined : fields.Repeat.value === 'true';
        if (repeat !== (editing.Rules?.Repeat ?? undefined)) rules.Repeat = repeat;
        for (const name of ['MinimumRepeatMinutes', 'PadToMinutes']) {
            const number = optionalNumber(fields[name]);
            if (number !== (editing.Rules?.[name] ?? undefined)) rules[name] = number;
        }
        const keyword = fields.GenreWeightKeyword.value.trim();
        const multiplier = optionalNumber(fields.GenreWeightMultiplier);
        if (keyword !== (editing.Rules?.GenreWeight?.Keyword ?? '') ||
            multiplier !== editing.Rules?.GenreWeight?.Multiplier) {
            rules.GenreWeight = keyword || multiplier ? { Keyword: keyword, Multiplier: multiplier ?? 1 } : undefined;
        }
        const exportLabel = fields.ExportLabel.value.trim();
        const hiddenGroups = fields.HiddenExportGroups.value.split('\n').map(group => group.trim()).filter(Boolean);
        const playlistStartNumber = optionalNumber(fields.PlaylistStartNumber);
        const exportRules = exportLabel || hiddenGroups.length || playlistStartNumber !== undefined
            ? { Label: exportLabel || undefined, HiddenGroups: hiddenGroups, PlaylistStartNumber: playlistStartNumber }
            : undefined;
        return {
            ...editing, Name: fields.Name.value.trim(), Number: Number(fields.Number.value),
            Group: fields.Group.value.trim() || undefined, LogoItemId: fields.LogoItemId.value.trim() || undefined,
            Enabled: fields.Enabled.checked, ShowInGuide: fields.ShowInGuide.checked,
            Watermark: {
                Enabled: fields.WatermarkEnabled.checked, Position: fields.WatermarkPosition.value,
                OpacityPercent: Number(fields.WatermarkOpacity.value), SizePercent: Number(fields.WatermarkSize.value)
            },
            GraphicWatermark: fields.GraphicEnabled.checked || editing.GraphicWatermark ? readGraphic() : undefined,
            Subtitles: fields.LiveSubtitleMode.value === '' ? undefined : {
                Mode: fields.LiveSubtitleMode.value, Language: fields.LiveSubtitleLanguage.value.trim() || undefined,
                PreferHearingImpaired: fields.LiveSubtitleSdh.checked
            },
            Sources: sources, Rules: rules, Blocks: blocks, ExportRules: exportRules
        };
    }

    bind('[data-preview-changes]', () => {
        if (form.reportValidity()) {
            run(async () => renderPreview(await api('Preview', 'POST', { Revision: config.Revision, Channel: readEditor() })));
        }
    });

    form.addEventListener('submit', event => {
        event.preventDefault();
        run(async () => {
            const channel = readEditor();
            await save({ ...config, Channels: [...config.Channels.filter(item => item.Id !== channel.Id), channel] });
            query('[data-editor]').hidden = true;
        }, 'Channel saved.');
    });

    settings.addEventListener('submit', event => {
        event.preventDefault();
        run(async () => {
            const fields = settings.elements;
            const autoTune = JSON.parse(fields.AutoTune.value);
            const broadcast = JSON.parse(fields.Broadcast.value);
            const schedule = { ...config.Schedule };
            for (const name of tuneFields) {
                const value = Number(fields[name].value);
                if (value !== config.AutoTune[name]) autoTune[name] = value;
            }
            for (const name of ['IncludedCategories', 'IncludedKinds', 'IncludedLibraries', 'ExcludedLibraries', 'ExcludedGenres']) {
                const value = name === 'ExcludedGenres' ? csv(fields[name]) : selection(fields[name]);
                if (JSON.stringify(value) !== JSON.stringify(config.AutoTune[name])) autoTune[name] = value;
            }
            if (fields.SkipDuplicateLineups.checked !== config.AutoTune.SkipDuplicateLineups) {
                autoTune.SkipDuplicateLineups = fields.SkipDuplicateLineups.checked;
            }
            for (const name of profileFields) {
                const value = Number(fields[name].value);
                if (value !== config.Broadcast[name]) broadcast[name] = value;
            }
            for (const name of ['GuideDays', 'ProtectedMinutes']) schedule[name] = Number(fields[name].value);
            const nativeGuideDays = Number(fields.NativeGuideDays.value);
            if (nativeGuideDays !== (config.Broadcast.NativeGuideDays ?? 3)) broadcast.NativeGuideDays = nativeGuideDays;
            schedule.TimeZoneId = fields.TimeZoneId.value.trim();
            if (config.Broadcast.Hls) {
                broadcast.Hls ??= { ...config.Broadcast.Hls };
                if (fields.HlsEnabled.checked !== config.Broadcast.Hls.Enabled) broadcast.Hls.Enabled = fields.HlsEnabled.checked;
                for (const name of hlsFields) {
                    const value = Number(fields[name].value);
                    if (value !== config.Broadcast.Hls[name]) broadcast.Hls[name] = value;
                }
            }
            broadcast.Enabled = fields.BroadcastEnabled.checked;
            broadcast.PublishProgrammeMetadata = fields.PublishProgrammeMetadata.checked;
            broadcast.EnableAuthenticatedExports = fields.EnableAuthenticatedExports.checked;
            broadcast.AllowNativeRecordings = fields.AllowNativeRecordings.checked;
            if (fields.UseViewerSubtitlePreferences.checked !== (config.Broadcast.UseViewerSubtitlePreferences ?? false)) {
                broadcast.UseViewerSubtitlePreferences = fields.UseViewerSubtitlePreferences.checked;
            }
            broadcast.DefaultGraphicWatermarkId = fields.DefaultGraphic.value || undefined;
            broadcast.SharedLibraryIds = selection(fields.SharedLibraryIds);
            broadcast.HardwareAcceleration = fields.HardwareAcceleration.value;
            await save({ ...config, Broadcast: broadcast, Schedule: schedule, AutoTune: autoTune,
                Defaults: JSON.parse(fields.Defaults.value), RefreshAutomaticChannels: fields.RefreshAutomaticChannels.checked,
                AutomaticAdditionsPerRefresh: Number(fields.AutomaticAdditionsPerRefresh.value),
                RefreshFutureProgrammingOnLibraryChange: fields.RefreshFutureProgrammingOnLibraryChange.checked,
                PublishGuideOnLineupRefresh: fields.PublishGuideOnLineupRefresh.checked });
        }, 'Settings saved.');
    });

    bind('[data-export]', () => download('pseudotv-configuration.json', json(config), 'application/json'));
    bind('[data-import]', () => run(async () => {
        const file = query('[data-import-file]').files[0];
        if (!file || file.size > 4 * 1024 * 1024) throw new Error('Select a configuration file up to 4 MiB.');
        const imported = JSON.parse(await file.text());
        if (!window.confirm('Replace the current channel configuration?')) return;
        await save({ ...imported, Revision: config.Revision, Broadcast: { ...imported.Broadcast, Enabled: false } });
    }, 'Import processed.'));
    bind('[data-xmltv]', () => run(async () => download('pseudotv.xml', await api('Export/Xmltv', 'GET', undefined, true), 'application/xml')));
    bind('[data-m3u]', () => run(async () => download('pseudotv.m3u', await api('Export/M3u', 'GET', undefined, true), 'audio/x-mpegurl')));
    const kodiActions = ['Add', 'Update', 'NumberConflict', 'CapacityExceeded', 'Invalid'];
    const kodiActionLabels = {
        Add: 'Add', Update: 'Update', NumberConflict: 'Number already in use',
        CapacityExceeded: 'Channel limit reached', Invalid: 'Review required'
    };
    function updateMigrationButton() {
        const update = query('[data-kodi-updates]').checked;
        const settings = query('[data-kodi-apply-settings]').checked;
        query('[data-kodi-apply]').disabled = !migration || !(migration.plan.Decisions.some(decision => {
            const action = enumValue(decision.Action, kodiActions);
            return action === 'Add' || (update && action === 'Update');
        }) || settings && migration.plan.Settings.HasChanges);
    }

    function renderMigration(plan) {
        query('[data-kodi-decisions]').replaceChildren(...(plan?.Decisions ?? []).map(decision => {
            const action = enumValue(decision.Action, kodiActions);
            return element('li', kodiActionLabels[action] + ' · ' + (decision.Name ?? 'Channel ' + decision.ChannelIndex) +
                (decision.Number == null ? '' : ' · ' + decision.Number));
        }));
        query('[data-kodi-summary]').textContent = plan ? plan.Decisions.length + ' channel decisions, ' + plan.Issues.length + ' review issues' : '';
        query('[data-kodi-details]').hidden = !plan;
        query('[data-kodi-proposal]').textContent = plan ? json({ Channels: plan.Channels, Settings: plan.Settings,
            Issues: plan.Issues, Decisions: plan.Decisions }) : '';
        updateMigrationButton();
    }

    for (const selector of ['[data-kodi-updates]', '[data-kodi-apply-settings]']) {
        query(selector).addEventListener('change', updateMigrationButton);
    }
    bind('[data-kodi-preview]', () => run(async () => {
        migration = undefined;
        query('[data-kodi-updates]').checked = false;
        query('[data-kodi-apply-settings]').checked = false;
        renderMigration();
        const channels = query('[data-kodi-channels]').files[0];
        const settingsFile = query('[data-kodi-settings]').files[0];
        if (!channels || channels.size + (settingsFile?.size ?? 0) > 1048576) {
            throw new Error('Select a channel export and optional settings file totaling up to 1 MiB.');
        }
        const mappings = query('[data-kodi-mappings]').value.split(/\r?\n/).map(line => line.trim()).filter(Boolean).map(line => {
            const parts = line.split('=>').map(part => part.trim());
            if (parts.length !== 2 || parts.some(part => !part)) throw new Error('Enter a Kodi path and a Jellyfin path on each mapping line.');
            return { KodiRoot: parts[0], JellyfinRoot: parts[1] };
        });
        const input = { ChannelsJson: await channels.text(), SettingsXml: await settingsFile?.text(),
            Dialect: query('[data-kodi-dialect]').value, PathMappings: mappings };
        const plan = await api('Migration/Preview', 'POST', input);
        migration = { input, plan };
        renderMigration(plan);
    }, 'Migration preview generated.'));
    bind('[data-kodi-apply]', () => {
        if (busy || !migration || !window.confirm('Apply the reviewed Kodi migration with the selected update and settings options?')) return;
        run(async () => {
            config = await api('Migration/Apply', 'POST', { Revision: migration.plan.Revision, PlanId: migration.plan.PlanId,
                Input: migration.input, AllowUpdates: query('[data-kodi-updates]').checked,
                ApplySettings: query('[data-kodi-apply-settings]').checked });
            migration = undefined;
            renderMigration();
            renderChannels();
            renderSettings();
        }, 'Migration applied.');
    });
    bind('[data-kodi-rollback]', () => run(async () => {
        const rollback = await api('Migration/Rollback');
        if (!rollback.Available) throw new Error('There is no Kodi import to roll back at the current revision.');
        if (!window.confirm('Restore the channel configuration and settings from before the last Kodi migration?')) return;
        config = await api('Migration/Rollback', 'POST', { Revision: rollback.Revision });
        migration = undefined;
        renderMigration();
        renderChannels();
        renderSettings();
    }));
    bind('[data-diagnostics]', () => run(async () => { query('[data-report]').textContent = json(await api('Diagnostics')); }));
    bind('[data-scan]', () => run(async () => {
        await api('Refresh?scanLibrary=true', 'POST');
        choicesLoaded = false;
        settings.hidden = true;
        await load();
    }, 'Library refreshed.'));
    bind('[data-regenerate]', () => run(async () => { await api('Refresh?regenerate=true', 'POST'); await load(); }, 'Schedules regenerated.'));
    bind('[data-guide]', () => run(() => api('RefreshGuide', 'POST'), 'Jellyfin guide refresh queued.'));
}
