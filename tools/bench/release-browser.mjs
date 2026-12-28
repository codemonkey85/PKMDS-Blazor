import assert from 'node:assert/strict';
import {chromium, webkit} from 'playwright';
import {readFile, writeFile, mkdir} from 'node:fs/promises';
import {setTimeout as delay} from 'node:timers/promises';
import {measureStorage, within} from './release-storage.mjs';
import {releaseProxy} from './release-proxy.mjs';

const timeout = 120000;
const welcome = '.welcome-empty-state';
const diagnostics = 'measurements/release';

// Playwright 1.66 checks the truthiness of a waitForFunction predicate
// before resolving a returned Promise. Poll the actual result instead.
async function waitForState(page, description, predicate, arg, limit = timeout) {
    const deadline = performance.now() + limit;
    while (performance.now() < deadline) {
        const result = await within(page.evaluate(predicate, arg), deadline - performance.now(), description);
        const remaining = deadline - performance.now();
        if (remaining <= 0) break;
        if (result === true) return;
        await delay(Math.min(100, remaining));
    }
    throw new Error('Timed out waiting for ' + description);
}

export async function session(engine, origin, label, run) {
    await mkdir(diagnostics, {recursive: true});
    const boundary = await releaseProxy(origin);
    let browser;
    try {
        browser = await engine.launch({proxy: boundary.proxy});
        await probe(browser, engine, origin, label, run);
    } finally {
        boundary.close();
        await browser?.close();
    }
}

async function probe(browser, engine, origin, label, run) {
    const name = label + '-' + engine.name();
    const errors = [];
    const events = [];
    const context = await browser.newContext();
    // Keep the probes read-only outside their disposable profile.
    await context.route('**/*', route => {
        const request = route.request();
        const url = new URL(request.url());
        return url.origin === origin && ['GET', 'HEAD'].includes(request.method())
            ? route.continue() : route.abort();
    });
    const page = await context.newPage();
    page.setDefaultTimeout(timeout);
    page.on('pageerror', error => errors.push(error.message));
    page.on('console', message => {
        if (/critical:|Unhandled exception rendering component|Service worker registration failed|Failed to start platform/i.test(message.text())) {
            errors.push(message.text());
        }
    });
    context.on('response', response => {
        const url = new URL(response.url());
        if (url.origin === origin && /\.wasm$|service-worker|\/$/.test(url.pathname)) {
            events.push({path: url.pathname, status: response.status(), serviceWorker: response.fromServiceWorker(),
                encoding: response.headers()['content-encoding'], length: response.headers()['content-length']});
        }
    });
    const report = {name, origin, version: browser.version(), events, errors};
    try {
        const start = performance.now();
        await page.goto(origin, {waitUntil: 'domcontentloaded'});
        await page.locator(welcome).waitFor();
        report.welcomeMs = performance.now() - start;
        await waitForState(page, 'worker activation',
            async () => (await navigator.serviceWorker.getRegistration())?.active?.state === 'activated');
        if (label === 'fresh') {
            report.install = await navigation(page);
            report.installResponses = report.events.length;
        }
        // A fresh profile's first document came from the network, even if
        // clients.claim() has since given it a controller. Navigate under
        // the active worker before relying on a version-specific lease.
        await page.reload({waitUntil: 'domcontentloaded'});
        await page.locator(welcome).waitFor();
        await run(page, report);
        assert.deepEqual(errors, []);
        console.log(name, report.version, report.welcomeMs, 'ms to welcome');
    } catch (error) {
        await measureStorage(page, report, 'failure', 5000).catch(() => {});
        await page.screenshot({path: diagnostics + '/' + name + '.png', timeout: 5000}).catch(() => {});
        report.failure = String(error);
        throw error;
    } finally {
        await writeFile(diagnostics + '/' + name + '.json', JSON.stringify(report, null, 2));
    }
}

async function controlled(page, cache, handoff = false, legacyWorker = false) {
    // The first navigation during clients.claim() can observe "activating"
    // even while the worker is already serving fetches. Require its exact
    // cache lease before disconnecting and full activation on the next load.
    await page.waitForFunction(allowHandoff => {
        const state = navigator.serviceWorker.controller?.state;
        return state === 'activated' || (allowHandoff && state === 'activating');
    }, handoff, {timeout, polling: 100});
    const release = await page.evaluate(async () => {
        const sw = navigator.serviceWorker.controller;
        const names = (await caches.keys()).filter(key => key.startsWith('offline-cache-'));
        return {active: sw?.state, url: sw?.scriptURL, names};
    });
    if (!handoff) assert.equal(release.active, 'activated');
    assert.equal(release.url, new URL('/service-worker.js', page.url()).href);
    assert.ok(release.names.includes(cache), 'Expected ' + cache + ', saw ' + release.names.join(', '));
    if (legacyWorker) {
        // The outgoing pre-#1490 worker can lose a lease before its page
        // commits. Only accept an unambiguous prior build in that case.
        assert.deepEqual(release.names, [cache]);
        return;
    }
    await waitForState(page, 'document lease for ' + cache, async expected => {
        const leases = await caches.open('pkmds-client-cache-leases-v1');
        for (const request of await leases.keys()) {
            if (await (await leases.match(request))?.text() === expected) return true;
        }
        return false;
    }, cache);
}

async function offline(page, cache) {
    await controlled(page, cache, true);
    await page.context().setOffline(true);
    await page.reload({waitUntil: 'domcontentloaded'});
    await page.locator(welcome).waitFor();
    await controlled(page, cache);
    await page.context().setOffline(false);
}

// Worker-only fetches may be missing from Resource Timing. Keep the
// response events as a separate duplicate-request signal.
async function navigation(page) {
    return page.evaluate(() => {
        const entries = [...performance.getEntriesByType('navigation'), ...performance.getEntriesByType('resource')]
            .filter(entry => new URL(entry.name).origin === location.origin);
        const assemblies = entries.filter(entry => new URL(entry.name).pathname.endsWith('.wasm'));
        return {
            transferBytes: entries.reduce((total, entry) => total + entry.transferSize, 0),
            assemblies: assemblies.map(entry => ({path: new URL(entry.name).pathname,
                transferBytes: entry.transferSize, encodedBytes: entry.encodedBodySize}))
        };
    });
}

export async function fresh(origin, release) {
    for (const engine of [chromium, webkit]) {
        await session(engine, origin, 'fresh', async (page, report) => {
            await controlled(page, release.cache, true);
            await measureStorage(page, report, 'fresh install');
            const start = performance.now();
            await page.reload({waitUntil: 'domcontentloaded'});
            await page.locator(welcome).waitFor();
            report.warmWelcomeMs = performance.now() - start;
            report.warm = await navigation(page);
            console.log(report.name, 'install and warm document transfer bytes',
                report.install.transferBytes, report.warm.transferBytes, 'warm ms', report.warmWelcomeMs);
            await offline(page, release.cache);
            await measureStorage(page, report, 'fresh offline reload');
        });
    }
}

async function seed(page, fixture) {
    await page.locator(welcome + ' input[type=file]').first().setInputFiles({
        name: 'main', mimeType: 'application/octet-stream', buffer: Buffer.from(fixture.save, 'base64')
    });
    await page.locator('.save-file-outer-tabs').getByText('Trainer', {exact: true}).first().click();
    const money = page.locator('.trainer-tab-content').getByLabel('Money', {exact: true});
    await money.fill('1234');
    await money.press('Tab');
    return page.evaluate(async ({save, pokemon}) => {
        const bank = await import('/js/bank.js');
        const backups = await import('/js/backup.js');
        await bank.addPokemon(pokemon, {species: 25, ext: 'pk7', tag: 'release-smoke'});
        const id = await backups.addBackup(save, {fileName: 'main'}, 'release-smoke');
        return {id, rows: await bank.getAllPokemonJson(), backup: await backups.getBackupJson(id)};
    }, fixture);
}

async function verifySeed(page, snapshot) {
    const current = await page.evaluate(async id => ({
        rows: await (await import('/js/bank.js')).getAllPokemonJson(),
        backup: await (await import('/js/backup.js')).getBackupJson(id)
    }), snapshot.id);
    assert.ok(current.rows === snapshot.rows && current.backup === snapshot.backup, 'Synthetic Bank or backup changed');
}

async function waitForStorage(page, previous, current, {waiting = false, legacyWorker = false} = {}) {
    // The old lease may still exist when the reload finishes rendering.
    // Give the worker time to complete its asynchronous maintenance.
    await waitForState(page, 'cache and lease state for ' + current, async ({previous, current, waiting, legacyWorker}) => {
        const names = await caches.keys();
        const apps = names.filter(name => name.startsWith('offline-cache-'));
        if (!apps.includes(current) || apps.length !== (previous ? 2 : 1)) return false;
        if (previous && !apps.includes(previous)) return false;
        if (names.includes('pokeapi-sprites-v1') !== !!previous) return false;

        const leases = await caches.open('pkmds-client-cache-leases-v1');
        const versions = [];
        for (const key of await leases.keys()) {
            const response = await leases.match(key);
            if (!response) return false;
            versions.push(await response.text());
        }
        if (versions.filter(v => v === current).length !== (waiting ? 0 : 1)) return false;
        if (!previous) return versions.length === 1;
        if (versions.some(v => v !== previous && v !== current)) return false;
        // The pre-#1490 worker sometimes removed a tab's lease before
        // navigation committed. Still require both caches during migration.
        const old = versions.filter(v => v === previous).length;
        return legacyWorker ? old <= 2 : old === (waiting ? 2 : 1);
    }, {previous, current, waiting, legacyWorker}, 15000);
}

// Hold both live pages open across the deployment. A waiting worker must
// leave unsaved editor input alone until the user explicitly reloads.
export async function upgrade(origin, release, deploy, previousCache, legacyWorker = false) {
    assert.ok(origin === 'https://staging.pkmds.app' || /^http:\/\/127\.0\.0\.1:\d+$/.test(origin));
    const fixture = JSON.parse(await readFile('measurements/smoke-fixture.json', 'utf8'));
    await session(chromium, origin, 'upgrade', async (chromePage, chromeReport) => {
        const chromeSeed = await seed(chromePage, fixture);
        await session(webkit, origin, 'upgrade', async (webkitPage, webkitReport) => {
            const webkitSeed = await seed(webkitPage, fixture);
            const sessions = [
                {page: chromePage, report: chromeReport, snapshot: chromeSeed},
                {page: webkitPage, report: webkitReport, snapshot: webkitSeed}
            ];
            for (const session of sessions) {
                const {page, report} = session;
                session.other = await page.context().newPage();
                await session.other.goto(origin, {waitUntil: 'domcontentloaded'});
                await session.other.locator(welcome).waitFor();
                await page.evaluate(async () => {
                    const legacy = await caches.open('pokeapi-sprites-v1');
                    await legacy.put('/synthetic-sprite', new Response('legacy'));
                });
                await measureStorage(page, report, 'previous build');
                await controlled(page, previousCache, true, legacyWorker);
                await session.other.evaluate(() => {
                    const original = navigator.serviceWorker.controller;
                    if (!original) throw new Error('Old tab has no controller');
                    window.previousController = original;
                });
                assert.equal(await page.evaluate(cache => caches.has(cache), release.cache), false,
                    'The candidate cache was already present before deployment');
            }
            await deploy();
            for (const {page, report, snapshot, other} of sessions) {
                report.updateResult = await within(page.evaluate(() => window.checkForUpdates()), timeout, 'update check');
                await waitForState(page, 'installed update (check returned ' + report.updateResult + ')',
                    async () => !!(await navigator.serviceWorker.getRegistration())?.waiting);
                await waitForStorage(page, previousCache, release.cache, {waiting: true, legacyWorker});
                await measureStorage(page, report, 'update waiting');
                const value = await page.locator('.trainer-tab-content').getByLabel('Money', {exact: true}).inputValue();
                assert.equal(value.replace(/\D/g, ''), '1234');
                await verifySeed(page, snapshot);
                await page.getByRole('button', {name: 'Reload', exact: true}).first().click();
                await page.locator(welcome).waitFor();
                await controlled(page, release.cache, true);
                // The newly active worker now receives the older tab's requests.
                // This fetch must not silently migrate that tab's lease.
                await waitForState(other, 'new controller on the old document', async () => {
                    const registration = await navigator.serviceWorker.getRegistration();
                    const controller = navigator.serviceWorker.controller;
                    return !!window.previousController && controller !== window.previousController &&
                        controller?.state === 'activated' && controller === registration?.active;
                });
                await other.evaluate(async () => {
                    const response = await fetch('/index.html');
                    if (!response.ok) throw new Error('Old tab request failed');
                    await response.text();
                });
                await waitForStorage(page, previousCache, release.cache, {legacyWorker});
                await measureStorage(page, report, 'explicit reload with old tab open');
                await other.close();
                await offline(page, release.cache);
                await verifySeed(page, snapshot);
                await waitForStorage(page, null, release.cache);
                await measureStorage(page, report, 'offline after old tab closed');
            }
        });
    });
}
