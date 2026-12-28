// Caution! Be sure you understand the caveats before publishing an application with
// offline support. See https://aka.ms/blazor-offline-considerations

self.importScripts('./service-worker-assets.js');
self.addEventListener('install', event => {
    event.waitUntil((async () => {
        await onInstall(event);

        // Keep healthy updates waiting until existing pages close or explicitly apply them.
        // The one exception is a legacy cache that cannot boot after deployment because it did
        // not pre-cache its fingerprinted native runtime. Such a page can only ever serve the
        // old recovery code, while this complete worker remains waiting behind it. Activate the
        // complete worker so the user's next reload escapes that loop. Do not navigate/reload
        // clients here: an already-running editor may contain unsaved changes.
        if (await hasLegacyCacheWithoutNativeRuntime()) {
            console.warn('SW: Legacy cache is missing its native runtime; activating recovery worker.');
            const cache = await caches.open(cacheName);
            await cache.put(legacyRecoveryMarkerUrl, new Response('true'));
            await self.skipWaiting();
        }
    })());
});

self.addEventListener('activate', event => {
    event.waitUntil((async () => {
        const shouldClaimClients = await onActivate(event);
        // Explicit updates wait for controllerchange before reloading. Claiming here completes
        // that handoff; natural activation normally has no existing clients to claim.
        if (shouldClaimClients) {
            await self.clients.claim();
        }
    })());
});
self.addEventListener('message', event => {
    if (event.data?.type === 'SKIP_WAITING') {
        event.waitUntil(self.skipWaiting());
    } else if (event.data?.type === 'PKMDS_DOCUMENT_LOADED' && event.source?.type === 'window') {
        // The client is visible to matchAll now. The controller receiving
        // this message may have changed since the navigation. Never use it
        // to infer which release the tab loaded.
        event.waitUntil(pruneUnusedAppCaches());
    }
});
self.addEventListener('fetch', event => {
    event.respondWith(onFetch(event));
});

const cacheNamePrefix = 'offline-cache-';
const cacheLeaseName = 'pkmds-client-cache-leases-v1';
const cacheLeasePathPrefix = '/__pkmds-client-cache-lease__/';
const spriteCacheName = 'pkmds-sprites-v2';
// Keep in sync with SpriteSource.PokemonBaseUrl. Cache only this collection.
const spritePathPrefix = 'https://sprites.pkmds.app/collections/a7a3d62bb80a654ab5e01b488659929af0077c31/pokemon/';
const maxSpriteCacheEntries = 512;
const maxSpriteCacheBytes = 128 * 1024 * 1024;
let spriteCacheMaintenance = Promise.resolve();
let spriteCacheIndex = null;
const pendingSpriteRequests = new Map();
const CACHE_VERSION = '%%CACHE_VERSION%%'
const cacheName = `${cacheNamePrefix}${self.assetsManifest.version}${CACHE_VERSION}`;
const obsoleteSpriteCache = 'pokeapi-sprites-v1';

const offlineAssetsInclude = [/\.dll$/, /\.pdb$/, /\.wasm/, /\.html/, /\.js$/, /\.json$/, /\.css$/, /\.woff$/, /\.woff2$/, /\.png$/, /\.jpe?g$/, /\.gif$/, /\.ico$/, /\.svg$/, /\.webp$/, /\.blat$/, /\.dat$/];
// appsettings*.json is intentionally NOT excluded: our appsettings.json is
// static (just the Azure function URL) and excluding it caused 429 failures
// for users on iCloud Private Relay / GitHub Pages rate-limited IPs, crashing
// the Blazor bootstrap before the app could start (issue #910).
//
// dotnet.native.*.wasm used to be excluded when AOT made it roughly 44 MB.
// AOT is disabled now and the runtime is roughly 3 MB. It must be cached: an
// old app version cannot boot after a deploy removes its fingerprinted runtime
// from the server, which caused the recurring 98% startup failures (#1142+).
// Bundled sprites are cached on demand below. Pre-caching thousands of them can
// trigger transient GitHub Pages 503 responses and reject the whole worker install.
const offlineAssetsExclude = [/^service-worker\.js$/, /^staticwebapp\.config\.json$/, /^_content\/Pkmds\.Rcl\/sprites\//];

// Replace with your base path if you are hosting on a subfolder. Ensure there is a trailing '/'.
const base = "/";
const baseUrl = new URL(base, self.origin);
const manifestUrlList = self.assetsManifest.assets.map(asset => new URL(asset.url, baseUrl).href);
const bundledSpritePathPrefix = new URL('_content/Pkmds.Rcl/sprites/', baseUrl).href;
const nativeRuntimePath = /\/_framework\/dotnet\.native\.[^/]+\.wasm$/;
const legacyRecoveryMarkerUrl = new URL('__legacy-cache-recovery__', baseUrl).href;

async function onInstall(event) {
    console.info('Service worker: Install');

    // A worker must not install with a partial version cache. That creates a mixed app where
    // some boot resources are served from this deployment and missing ones fall through to the
    // network (or a newer deployment). Reject the install instead; the previous worker/cache
    // stays healthy and the browser can retry once the deployment has propagated.
    const assetsRequests = self.assetsManifest.assets
        .filter(asset => offlineAssetsInclude.some(pattern => pattern.test(asset.url)))
        .filter(asset => !offlineAssetsExclude.some(pattern => pattern.test(asset.url)))
        .map(asset => new Request(asset.url, {integrity: asset.hash, cache: 'no-cache'}));
    const cache = await caches.open(cacheName);
    try {
        await Promise.all(assetsRequests.map(req => cache.add(req)));
    } catch (err) {
        await caches.delete(cacheName);
        console.error('SW: Version cache install failed; keeping the previous worker active.', err);
        throw err;
    }
}

async function hasLegacyCacheWithoutNativeRuntime() {
    // A stale cache by itself must not bypass the normal waiting-worker handoff. Workers from
    // before cache leases can only strand a client when such an unleased client is still live.
    const {hasUnleasedClients} = await getLiveClientCacheLeases();
    if (!hasUnleasedClients) {
        return false;
    }

    const cacheKeys = await caches.keys();
    const legacyCacheKeys = cacheKeys.filter(key => key.startsWith(cacheNamePrefix) && key !== cacheName);

    for (const legacyCacheKey of legacyCacheKeys) {
        const legacyCache = await caches.open(legacyCacheKey);
        const cachedRequests = await legacyCache.keys();
        if (!cachedRequests.some(request => nativeRuntimePath.test(new URL(request.url).pathname))) {
            return true;
        }
    }

    return false;
}

async function onActivate(event) {
    console.info('Service worker: Activate');

    const currentCache = await caches.open(cacheName);
    const isLegacyRecovery = Boolean(await currentCache.match(legacyRecoveryMarkerUrl));
    if (isLegacyRecovery) {
        // Do not claim or prune a successfully running legacy tab. Its next deliberate reload
        // will use this now-active worker, while its current editor and cache remain untouched.
        console.warn('SW: Preserving legacy clients and cache until their next navigation.');
        await currentCache.delete(legacyRecoveryMarkerUrl);
        return false;
    }

    await pruneUnusedAppCaches();
    return true;
}

function canPruneCaches() {
    // An installing or waiting build has no window leases yet. An old
    // worker finishing a navigation must also yield to its replacement.
    const {active, installing, waiting} = self.registration;
    return active && !installing && !waiting &&
        (!self.serviceWorker || self.serviceWorker === active);
}

async function pruneUnusedAppCaches() {
    try {
        if (!canPruneCaches()) return;
        // Take the deletion candidates first. Never sweep a new install that
        // appeared while we were reading leases.
        const cacheKeys = await caches.keys();
        const {leasedCacheNames, hasUnleasedClients, stale, leaseCache} = await getLiveClientCacheLeases();
        if (!canPruneCaches()) return;
        await Promise.all(stale.map(request => leaseCache.delete(request)));

        // Unknown clients include uncontrolled first loads and legacy editors.
        // Retry after a later controlled page load instead of guessing.
        if (hasUnleasedClients || !canPruneCaches()) return;
        const unused = cacheKeys.filter(key => key.startsWith(cacheNamePrefix) && !leasedCacheNames.has(key));
        // Only the current app is known to have stopped using the old sprite
        // store. Be conservative while any older document is still open.
        if (leasedCacheNames.size === 1 && cacheKeys.includes(obsoleteSpriteCache)) {
            unused.push(obsoleteSpriteCache);
        }
        await Promise.all(unused.map(key => caches.delete(key)));
    } catch (err) {
        // Maintenance failures must not prevent activation or offline use.
        console.warn('SW: Cache cleanup deferred.', err);
    }
}

async function serveCachedResponse(event, response) {
    if (event.request.mode === 'navigate' && event.resultingClientId) {
        // Only the worker returning this cached document knows its release.
        // Finish the write before the page can run or another worker claim it.
        try {
            const leases = await caches.open(cacheLeaseName);
            await leases.put(getClientCacheLeaseRequest(event.resultingClientId),
                new Response(cacheName, {headers: {'Content-Type': 'text/plain'}}));
        } catch (err) {
            // Unknown clients prevent eviction. Still serve the offline page.
            console.warn('SW: Failed to record document cache lease.', err);
        }
    }
    return response;
}

async function getLiveClientCacheLeases() {
    // Snapshot keys before clients so a document arriving during the scan
    // cannot have its new lease mistaken for a stale one. Installation only
    // reads this snapshot for the legacy recovery check.
    const leaseCache = await caches.open(cacheLeaseName);
    const leaseRequests = await leaseCache.keys();
    const liveClients = await self.clients.matchAll({type: 'window', includeUncontrolled: true});
    const liveClientIds = new Set(liveClients.map(client => client.id));
    const leasedClientIds = new Set();
    const leasedCacheNames = new Set([cacheName]);
    const stale = [];

    await Promise.all(leaseRequests.map(async request => {
        const clientId = getClientIdFromLeaseRequest(request);
        if (!clientId) return;
        // A reserved navigation can have a lease before matchAll sees it.
        // get() waits for that client to finish creation or disappear.
        if (!liveClientIds.has(clientId) && !await self.clients.get(clientId)) {
            stale.push(request);
            return;
        }

        const response = await leaseCache.match(request);
        const leasedCacheName = response && await response.text();
        if (leasedCacheName && leasedCacheName.startsWith(cacheNamePrefix)) {
            leasedClientIds.add(clientId);
            leasedCacheNames.add(leasedCacheName);
        }
    }));

    return {
        leasedCacheNames, leaseCache, stale,
        hasUnleasedClients: liveClients.some(client => !leasedClientIds.has(client.id)),
    };
}

function getClientCacheLeaseRequest(clientId) {
    const url = new URL(`${cacheLeasePathPrefix}${encodeURIComponent(clientId)}`, self.origin);
    return new Request(url.href);
}

function getClientIdFromLeaseRequest(request) {
    const pathname = new URL(request.url).pathname;
    if (!pathname.startsWith(cacheLeasePathPrefix)) return null;
    return decodeURIComponent(pathname.slice(cacheLeasePathPrefix.length));
}

async function onFetch(event) {
    // Cache bundled sprites lazily in the current version cache instead of requesting thousands
    // during worker installation. Hosted sprites use a separate cache that survives app updates.
    // Return the promise rather than calling event.respondWith() here: the outer 'fetch' listener
    // already wraps onFetch(event) in respondWith, and double-calling it throws InvalidStateError
    // (and on iOS Safari surfaces as `FetchEvent.respondWith received an error: TypeError: ...`).
    const isHostedSprite = event.request.url.startsWith(spritePathPrefix);
    const isBundledSprite = event.request.url.startsWith(bundledSpritePathPrefix);
    if (event.request.method === 'GET' && (isHostedSprite || isBundledSprite)) {
        // A full box can request the same URL concurrently. Share one fetch/cache operation,
        // but clone its response so each image receives its own consumable body.
        const key = event.request.url;
        if (!pendingSpriteRequests.has(key)) {
            const pending = fetchSprite(event.request, isHostedSprite)
                .finally(() => pendingSpriteRequests.delete(key));
            pendingSpriteRequests.set(key, pending);
        }
        return (await pendingSpriteRequests.get(key)).clone();
    }

    let cachedResponse = null;
    if (event.request.method === 'GET') {
        // For all navigation requests, try to serve index.html from cache,
        // unless that request is for an offline resource.
        // If you need some URLs to be server-rendered, edit the following check to exclude those URLs
        const requestUrl = new URL(event.request.url);
        // Navigation requests can retain fragments, while manifest/cache keys do
        // not. Match the resource URL so fallback guidance is served offline too.
        requestUrl.hash = '';
        const shouldServeIndexHtml = event.request.mode === 'navigate'
            && !manifestUrlList.some(url => url === requestUrl.href);

        const request = shouldServeIndexHtml ? 'index.html' : event.request;
        const cache = await caches.open(cacheName);
        cachedResponse = await cache.match(request);
    }

    if (cachedResponse) return serveCachedResponse(event, cachedResponse);

    // Network fallback — catch the rejection so respondWith doesn't surface
    // `TypeError: Load failed` on iOS Safari when the request fails mid-boot.
    // For navigations, fall back to cached index.html so the SPA shell still loads offline.
    try {
        return await fetch(event.request);
    } catch {
        if (event.request.mode === 'navigate') {
            const cache = await caches.open(cacheName);
            const shellResponse = await cache.match('index.html');
            if (shellResponse) return serveCachedResponse(event, shellResponse);
        }
        return new Response('', {status: 504, statusText: 'Network unavailable'});
    }
}

async function fetchSprite(request, isHostedSprite) {
    let cache;
    try {
        cache = await caches.open(isHostedSprite ? spriteCacheName : cacheName);
        const cached = await cache.match(request);
        if (cached) return cached;
    } catch {
        // Private browsing, quota pressure or unavailable Cache Storage must not block images.
        cache = null;
    }

    let response;
    try {
        // Hosted cache misses must revalidate the HTTP cache: browsers can retain a 404
        // from an unfinished upload for hours. Successful sprites still use our cache first.
        response = await fetch(isHostedSprite ? new Request(request, {cache: 'no-cache'}) : request);
    } catch {
        // Image error handlers keep the bundled fallback visible when offline or unavailable.
        return new Response('', {status: 504, statusText: 'Sprite fetch failed (offline)'});
    }

    // Anonymous CORS image requests produce readable responses. Never cache opaque responses,
    // 404s, or an HTML error page returned with status 200.
    if (cache && response.ok && response.headers.get('Content-Type')?.startsWith('image/')) {
        try {
            // Await writes within respondWith's promise so the worker stays alive until done.
            if (isHostedSprite) {
                // Serialize writes and eviction so concurrent downloads cannot exceed the budget.
                // Revisioned URLs isolate updated bytes while sharing a bounded cache across releases.
                const copy = response.clone();
                const maintenance = spriteCacheMaintenance.then(() => cacheHostedSprite(cache, request, copy));
                spriteCacheMaintenance = maintenance.catch(() => {});
                await maintenance;
            } else {
                await cache.put(request, response.clone());
            }
        } catch {
            // A failed cache write must still return the successfully downloaded image.
        }
    }
    return response;
}

async function getSpriteResponseSize(response) {
    const length = Number(response.headers.get('Content-Length'));
    return Number.isSafeInteger(length) && length > 0
        ? length
        : (await response.clone().arrayBuffer()).byteLength;
}

async function readSpriteCacheIndex(cache) {
    const keys = await cache.keys();
    const entries = await Promise.all(keys.map(async key => {
        const cached = await cache.match(key);
        return cached ? [key.url, await getSpriteResponseSize(cached)] : null;
    }));
    const sizes = new Map(entries.filter(entry => entry !== null));
    return {sizes, totalBytes: [...sizes.values()].reduce((total, size) => total + size, 0)};
}

async function cacheHostedSprite(cache, request, response) {
    try {
        // A worker restart reads existing entries once. Subsequent writes update the index,
        // avoiding a full Cache Storage scan for every image in a newly viewed box.
        spriteCacheIndex ??= await readSpriteCacheIndex(cache);
        const index = spriteCacheIndex;
        const size = await getSpriteResponseSize(response);
        await cache.put(request, response);

        const previousSize = index.sizes.get(request.url);
        if (previousSize !== undefined) {
            index.totalBytes -= previousSize;
            index.sizes.delete(request.url);
        }
        index.sizes.set(request.url, size);
        index.totalBytes += size;

        while (index.sizes.size > maxSpriteCacheEntries || index.totalBytes > maxSpriteCacheBytes) {
            const oldest = index.sizes.keys().next().value;
            await cache.delete(oldest);
            index.totalBytes -= index.sizes.get(oldest);
            index.sizes.delete(oldest);
        }
    } catch (error) {
        // A failed write/delete may leave storage partly updated. Rebuild on the next attempt.
        spriteCacheIndex = null;
        throw error;
    }
}
