import {appendFile} from 'node:fs/promises';

// Playwright's page.evaluate has no built-in deadline. A stalled browser
// must not prevent the probe from writing its existing diagnostics.
export async function within(promise, milliseconds, description) {
    let timer;
    try {
        return await Promise.race([
            promise,
            new Promise((_, reject) => {
                timer = setTimeout(() => reject(new Error('Timed out waiting for ' + description)), milliseconds);
            })
        ]);
    } finally {
        clearTimeout(timer);
    }
}

// Only run inside the release probes' disposable profiles. Keep keys, URLs and
// response content in the page. Count decoded bodies independently of headers,
// network compression and the browser's estimate for the whole origin.
export async function measureStorage(page, report, phase, limit = 30000) {
    const snapshot = await within(page.evaluate(async () => {
        const stores = [];
        // Grab all handles up front. Opening a stale name after reading a
        // large assembly could otherwise recreate a cache just evicted.
        const names = await caches.keys();
        const handles = await Promise.allSettled(names.map(name => caches.open(name)));
        for (const [index, name] of names.entries()) {
            const store = {name, entries: null, readableBytes: null, unknownEntries: null};
            stores.push(store);
            try {
                if (handles[index].status !== 'fulfilled') continue;
                const cache = handles[index].value;
                const keys = await cache.keys();
                store.entries = keys.length;
                store.readableBytes = 0;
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
    }), limit, 'storage snapshot at ' + phase);
    (report.storage ??= []).push({phase, ...snapshot});

    const rows = snapshot.stores.map(store =>
        [store.name.replace(/[^a-zA-Z0-9.+/_=-]/g, '?'), store.entries, store.readableBytes, store.unknownEntries]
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
