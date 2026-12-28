const pluginId = '6a1f1c0e-5d5b-4b7e-9d0a-3c1f7e2b8a46';

const texts = {
    en: {
        intro: 'Foyarr reaches Seerr through this plugin: for requests, their progress, and rows such as “Coming soon”. The address and the key stay on this server.',
        seerrTitle: 'Seerr',
        address: 'Address of Seerr',
        addressHelp: 'As this Jellyfin server reaches it. An address inside your home network is enough; Seerr does not have to be open to the internet.',
        key: 'API key',
        keyHelp: 'In Seerr under Settings → General. It is saved in Jellyfin’s plugin configuration and never shown again.',
        keySaved: 'A key is saved. Leave the field empty to keep it.',
        keyMissing: 'No key is saved yet.',
        keyAgain: 'With a new address, please enter the key again.',
        test: 'Test connection',
        testing: 'Asking Seerr …',
        inSeerrTitle: 'In Seerr itself',
        inSeerrUsers: 'Import your Jellyfin users (Users → Import Jellyfin Users). Whoever is missing there cannot request anything, and requests always count for the person who makes them.',
        inSeerrImages: 'Turn on “Enable Image Caching” (Settings → General). Without it there are no posters.',
        inSeerrScan: 'Turn on “Enable Scan” for each Radarr and Sonarr server (Settings → Services). Without it there is no download progress.',
        cacheTitle: 'How long answers are kept',
        cacheHelp: 'Longer means less work for Seerr, shorter means news shows up sooner. The defaults suit most homes.',
        progress: 'Requests and downloads, in seconds (5 to 30, default 30)',
        search: 'Search results, in minutes (1 to 60, default 5)',
        rows: 'Rows such as “Coming soon”, in minutes (5 to 60, default 60)',
        titles: 'Names, descriptions and dates of titles, in hours (1 to 168, default 24)',
        trends: 'Trends for the top 10, in hours (1 to 24, default 24)',
        save: 'Save',
        saveFailed: 'Could not be saved. Please check the address and the key.',
        testFailed: 'The test itself did not work. Jellyfin’s log may say more.',
        ok: 'Connected to Seerr {version}.',
        unsaved: 'Do not forget to save.',
        imagesOff: 'Posters are missing: “Enable Image Caching” is off in Seerr.',
        otherServer: 'This Seerr is not connected to Jellyfin, so it cannot know your Jellyfin users.',
        tooOld: 'This version is older than 3.0 and was never tried with the plugin.',
        no_address: 'Please enter the address of Seerr.',
        bad_address: 'This is not a valid address. It should look like http://seerr.example.com:5055.',
        no_key: 'Please enter the API key.',
        unreachable: 'Jellyfin cannot reach Seerr at this address: {reason}.',
        not_seerr: 'Something answers at this address, but it is not Seerr. Is a sign-in page in front of it?',
        key_rejected: 'Seerr {version} answers, but does not accept this API key.',
        key_rejected_plain: 'This does not look like an API key.',
        not_set_up: 'Seerr {version} answers, but its setup has not been finished yet.',
        error: 'Seerr answers with an error: {reason}.',
        reasons: {}
    },
    de: {
        intro: 'Foyarr erreicht Seerr über dieses Plugin: für Anfragen, deren Fortschritt und Reihen wie „Demnächst“. Adresse und Schlüssel bleiben auf diesem Server.',
        seerrTitle: 'Seerr',
        address: 'Adresse von Seerr',
        addressHelp: 'So, wie dieser Jellyfin-Server Seerr erreicht. Eine Adresse in deinem Heimnetz genügt; Seerr muss nicht aus dem Internet erreichbar sein.',
        key: 'API-Schlüssel',
        keyHelp: 'Du findest ihn in Seerr unter Einstellungen → Allgemein. Er wird in Jellyfins Plugin-Konfiguration gespeichert und nie wieder angezeigt.',
        keySaved: 'Ein Schlüssel ist gespeichert. Lass das Feld leer, um ihn zu behalten.',
        keyMissing: 'Es ist noch kein Schlüssel gespeichert.',
        keyAgain: 'Gib bei einer neuen Adresse bitte auch den Schlüssel neu ein.',
        test: 'Verbindung testen',
        testing: 'Seerr wird gefragt …',
        inSeerrTitle: 'In Seerr selbst',
        inSeerrUsers: 'Importiere deine Jellyfin-Benutzer (Benutzer → Jellyfin-Benutzer importieren). Wer dort fehlt, kann nichts anfragen, und Anfragen zählen immer für die Person, die sie stellt.',
        inSeerrImages: 'Schalte „Bild-Caching aktivieren“ ein (Einstellungen → Allgemein). Ohne das gibt es keine Poster.',
        inSeerrScan: 'Schalte bei jedem Radarr- und Sonarr-Server „Scannen aktivieren“ ein (Einstellungen → Dienste). Ohne das gibt es keinen Download-Fortschritt.',
        cacheTitle: 'Wie lange Antworten behalten werden',
        cacheHelp: 'Länger heißt weniger Arbeit für Seerr, kürzer heißt, dass Neues früher erscheint. Die Vorgaben passen für die meisten.',
        progress: 'Anfragen und Downloads, in Sekunden (5 bis 30, Vorgabe 30)',
        search: 'Suchergebnisse, in Minuten (1 bis 60, Vorgabe 5)',
        rows: 'Reihen wie „Demnächst“, in Minuten (5 bis 60, Vorgabe 60)',
        titles: 'Namen, Beschreibungen und Termine von Titeln, in Stunden (1 bis 168, Vorgabe 24)',
        trends: 'Trends für die Top 10, in Stunden (1 bis 24, Vorgabe 24)',
        save: 'Speichern',
        saveFailed: 'Das Speichern hat nicht geklappt. Prüfe bitte Adresse und Schlüssel.',
        testFailed: 'Der Test selbst hat nicht geklappt. Vielleicht steht mehr in Jellyfins Protokoll.',
        ok: 'Verbunden mit Seerr {version}.',
        unsaved: 'Vergiss das Speichern nicht.',
        imagesOff: 'Poster fehlen: „Bild-Caching aktivieren“ ist in Seerr ausgeschaltet.',
        otherServer: 'Dieses Seerr ist nicht mit Jellyfin verbunden und kann deine Jellyfin-Benutzer deshalb nicht kennen.',
        tooOld: 'Diese Version ist älter als 3.0 und wurde nie mit dem Plugin ausprobiert.',
        no_address: 'Gib bitte die Adresse von Seerr ein.',
        bad_address: 'Das ist keine gültige Adresse. Sie sollte aussehen wie http://seerr.example.com:5055.',
        no_key: 'Gib bitte den API-Schlüssel ein.',
        unreachable: 'Jellyfin erreicht Seerr unter dieser Adresse nicht: {reason}.',
        not_seerr: 'Unter dieser Adresse antwortet etwas, aber nicht Seerr. Ist eine Anmeldeseite davor?',
        key_rejected: 'Seerr {version} antwortet, nimmt diesen API-Schlüssel aber nicht an.',
        key_rejected_plain: 'Das sieht nicht nach einem API-Schlüssel aus.',
        not_set_up: 'Seerr {version} antwortet, ist aber noch nicht fertig eingerichtet.',
        error: 'Seerr antwortet mit einem Fehler: {reason}.',
        reasons: {
            'no answer in time': 'keine Antwort innerhalb der Zeit',
            'its name cannot be resolved': 'der Name lässt sich nicht auflösen',
            'its certificate is not accepted': 'das Zertifikat wird nicht angenommen',
            'no connection': 'keine Verbindung',
            'the answer is too large': 'die Antwort ist zu groß',
            'the connection broke': 'die Verbindung ist abgebrochen'
        }
    }
};

const numbers = {
    fcProgress: 'ProgressCacheSeconds',
    fcSearch: 'SearchCacheMinutes',
    fcRows: 'RowsCacheMinutes',
    fcTitles: 'TitlesCacheHours',
    fcTrends: 'TrendsCacheHours'
};

export default function (view) {
    const language = (document.documentElement.lang || navigator.language || 'en').toLowerCase();
    const t = language.startsWith('de') ? texts.de : texts.en;
    const find = selector => view.querySelector(selector);
    const address = find('#fcAddress');
    const key = find('#fcKey');
    const keyState = find('.fcKeyState');
    const result = find('.fcResult');
    let saved = null;

    view.querySelectorAll('[data-text]').forEach(element => {
        element.textContent = t[element.dataset.text];
    });

    const trimmed = text => text.trim().replace(/\/+$/, '');
    const isNewAddress = () => saved && trimmed(address.value) !== trimmed(saved.SeerrAddress || '');

    function showKeyState() {
        const hasKey = saved && saved.HasSeerrApiKey;
        keyState.textContent = !hasKey ? t.keyMissing : isNewAddress() ? t.keyAgain : t.keySaved;
        key.placeholder = hasKey && !isNewAddress() ? '••••••••' : '';
    }

    function fill(configuration) {
        saved = configuration;
        address.value = configuration.SeerrAddress || '';
        key.value = '';
        Object.entries(numbers).forEach(([id, name]) => {
            find('#' + id).value = configuration[name];
        });
        showKeyState();
    }

    async function load() {
        Dashboard.showLoadingMsg();
        try {
            fill(await ApiClient.getPluginConfiguration(pluginId));
        } finally {
            Dashboard.hideLoadingMsg();
        }
    }

    function describe(answer) {
        const isPlain = answer.result === 'key_rejected' && !answer.version;
        const lines = [(t[isPlain ? 'key_rejected_plain' : answer.result] || t.error)
            .replace('{version}', answer.version || '')
            .replace('{reason}', t.reasons[answer.reason] || answer.reason || '?')];
        if (answer.result === 'ok') {
            if (isNewAddress() || key.value) {
                lines.push(t.unsaved);
            }
            ['otherServer', 'imagesOff', 'tooOld'].filter(name => answer[name]).forEach(name => lines.push('⚠ ' + t[name]));
        }
        return (answer.result === 'ok' ? '✓ ' : '✗ ') + lines.join('\n');
    }

    async function test() {
        const button = find('.fcTest');
        button.disabled = true;
        result.textContent = t.testing;
        try {
            const answer = await ApiClient.ajax({
                type: 'POST',
                url: ApiClient.getUrl('FoyarrCompanion/settings/test'),
                data: JSON.stringify({ address: address.value, apiKey: key.value }),
                contentType: 'application/json',
                dataType: 'json'
            });
            result.textContent = describe(answer);
        } catch {
            result.textContent = '✗ ' + t.testFailed;
        } finally {
            button.disabled = false;
        }
    }

    async function save() {
        Dashboard.showLoadingMsg();
        try {
            // Everything the page does not know stays as it is.
            const configuration = await ApiClient.getPluginConfiguration(pluginId);
            configuration.SeerrAddress = address.value.trim();
            configuration.NewSeerrApiKey = key.value.trim() || null;
            Object.entries(numbers).forEach(([id, name]) => {
                configuration[name] = parseInt(find('#' + id).value, 10);
            });
            Dashboard.processPluginConfigurationUpdateResult(
                await ApiClient.updatePluginConfiguration(pluginId, configuration));
            result.textContent = '';
            await load();
        } catch {
            Dashboard.hideLoadingMsg();
            result.textContent = '✗ ' + t.saveFailed;
        }
    }

    address.addEventListener('input', showKeyState);
    find('.fcTest').addEventListener('click', test);
    find('.fcForm').addEventListener('submit', event => {
        event.preventDefault();
        save();
    });
    view.addEventListener('viewshow', load);
}
