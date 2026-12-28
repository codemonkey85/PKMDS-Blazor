import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import test from 'node:test';
import vm from 'node:vm';
import {measureStorage} from '../bench/release-storage.mjs';

const source = readFileSync(new URL('../../Pkmds.Web/wwwroot/service-worker.published.js', import.meta.url), 'utf8');
const legacy = 'pokeapi-sprites-v1';
const sprites = 'pkmds-sprites-v2';
const leases = 'pkmds-client-cache-leases-v1';

function profile() {
    const stores = new Map();
    const clients = new Set();
    const registration = {installing: null, waiting: null};
    const caches = {
        keys: async () => [...stores.keys()],
        delete: async name => stores.delete(name),
        open: async name => {
            if (!stores.has(name)) stores.set(name, new Map());
            const store = stores.get(name);
            return {
                keys: async () => [...store.keys()].map(key => new Request(key)),
                match: async request => store.get(request.url)?.clone(),
                put: async (request, response) => store.set(request.url, response),
                delete: async request => store.delete(request.url)
            };
        }
    };

    function activate(version) {
        const listeners = {};
        const serviceWorker = {};
        const self = {
            serviceWorker, registration,
            origin: 'https://example.test',
            assetsManifest: {version, assets: []},
            clients: {
                matchAll: async options => {
                    assert.equal(options.includeUncontrolled, true);
                    return Array.from(clients, id => ({id}));
                },
                get: async id => clients.has(id) ? {id} : undefined,
                claim: async () => {}
            },
            importScripts() {},
            addEventListener(type, callback) { listeners[type] = callback; }
        };
        registration.active = serviceWorker;
        const context = vm.createContext({self, caches, URL, Response, Request, console});
        vm.runInContext(source, context);
        const name = vm.runInContext('cacheName', context);
        stores.set(name, new Map());
        return {
            name,
            prune: context.pruneUnusedAppCaches,
            activate: () => context.onActivate(),
            async load(id) {
                await context.serveCachedResponse({request: {mode: 'navigate'}, resultingClientId: id}, new Response('shell'));
                clients.add(id);
                await this.notify(id);
            },
            async notify(id) {
                let completion;
                listeners.message({
                    source: {type: 'window', id}, data: {type: 'PKMDS_DOCUMENT_LOADED'},
                    waitUntil(promise) { completion = promise; }
                });
                assert.ok(completion);
                await completion;
            }
        };
    }
    return {stores, caches, clients, registration, activate};
}

test('successive updates protect live editors and retire only unused releases and known legacy sprites', async () => {
    const {stores, clients, activate} = profile();
    const first = activate('a');
    await first.load('old');
    const keep = [sprites, 'pokeapi-sprites-v10', 'unrelated'];
    for (const name of [...keep, legacy]) stores.set(name, new Map([['sprite', 'cached']]));
    stores.get(first.name).set('bundled', 'offline');
    const second = activate('b');
    await second.load('middle');
    const third = activate('c');
    await third.load('new');
    // Delayed work from the replaced worker must not collect the active cache.
    await first.prune();
    await third.notify('old');
    assert.equal(stores.get(first.name).get('bundled'), 'offline');
    assert.ok(stores.has(second.name) && stores.has(third.name) && stores.has(legacy));
    clients.delete('middle');
    await third.prune();
    assert.ok(!stores.has(second.name) && stores.has(first.name) && stores.has(legacy));
    assert.equal(stores.get(leases).size, 2);
    clients.delete('old');
    await third.prune();
    await third.prune();
    assert.ok(!stores.has(first.name) && !stores.has(legacy) && stores.has(third.name));
    assert.equal(stores.get(leases).size, 1);
    for (const name of keep) assert.equal(stores.get(name).get('sprite'), 'cached');
});

test('unidentified clients block cleanup until a later controlled navigation', async () => {
    const {stores, clients, activate} = profile();
    const current = activate('current');
    clients.add('unknown');
    stores.set('offline-cache-old', new Map());
    stores.set(legacy, new Map());
    await current.load('new');
    assert.ok(stores.has('offline-cache-old') && stores.has(legacy));
    clients.delete('unknown');
    await current.load('next');
    assert.ok(!stores.has('offline-cache-old') && !stores.has(legacy));
});

test('navigation during installation and waiting cannot evict the pending version', async () => {
    const {stores, registration, activate} = profile();
    const current = activate('active');
    const pending = 'offline-cache-candidate';
    stores.set(pending, new Map());
    registration.installing = {};
    await current.load('one');
    assert.ok(stores.has(pending));
    registration.installing = null;
    registration.waiting = {};
    await current.load('two');
    assert.ok(stores.has(pending));
});

test('failed deletion does not reject activation and a later navigation retries', async () => {
    const {caches, stores, activate} = profile();
    const current = activate('active');
    stores.set(legacy, new Map());
    const remove = caches.delete;
    caches.delete = async () => { throw new Error('Storage unavailable'); };
    assert.equal(await current.activate(), true);
    assert.ok(stores.has(legacy));
    caches.delete = remove;
    await current.load('later');
    assert.ok(!stores.has(legacy));
});

test('storage diagnostics time out even when browser evaluation never settles', async () => {
    const page = {evaluate: () => new Promise(() => {})};
    const report = {};
    await assert.rejects(measureStorage(page, report, 'failure', 10), /Timed out waiting for storage snapshot/);
    assert.deepEqual(report, {});
});
