import {appendFile} from 'node:fs/promises';

// Only run inside the release probes' disposable profiles. Keep keys, URLs and
// response content in the page. Count decoded bodies independently of headers,
// network compression and the browser's estimate for the whole origin.
export async function measureStorage(page, report, phase) {
    const snapshot = await page.evaluate(async () => {
        const stores = [];
        for (const name of await caches.keys()) {
            const store = {name, entries: null, readableBytes: 0, unknownEntries: null};
            stores.push(store);
            try {
                const cache = await caches.open(name);
                const keys = await cache.keys();
                store.entries = keys.length;
                store.unknownEntries = 0;
                for (const key of keys) {
                    try {
                        const response = await cache.match(key);
                        if (!response || response.type.startsWith('opaque') || response.type === 'error') {
                            store.unknownEntries++;
                            continue;
                        }
                        // Read one response at a time to bound peak memory.
                        store.readableBytes += (await response.arrayBuffer()).byteLength;
                    } catch {
                        store.unknownEntries++;
                    }
                }
            } catch {
                // Cache keys unavailable. Keep counts unknown rather than reporting an empty cache.
            }
        }
        let originUsageBytes = null;
        try {
            originUsageBytes = (await navigator.storage?.estimate())?.usage ?? null;
        } catch {
            // Origin quota estimates are optional.
        }
        return {stores, originUsageBytes};
    });
    (report.storage ??= []).push({phase, ...snapshot});

    const rows = snapshot.stores.map(store =>
        [store.name, store.entries, store.readableBytes, store.unknownEntries]
            .map(value => value ?? 'unknown').join(' | '));
    console.log(report.name, phase, rows);
    if (process.env.GITHUB_STEP_SUMMARY) {
        await appendFile(process.env.GITHUB_STEP_SUMMARY, [
            '', '### ' + report.name + ' — ' + phase, '',
            'Estimated whole-origin usage in bytes (includes other storage) — ' + (snapshot.originUsageBytes ?? 'unknown'), '',
            'Cache | Entries | Readable body bytes | Unknown sizes',
            '--- | ---: | ---: | ---:',
            ...rows, ''
        ].join('\n'));
    }
}
