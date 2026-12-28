import assert from 'node:assert/strict';
import {mkdtemp, readFile, rm, writeFile} from 'node:fs/promises';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
import {chromium} from 'playwright';
import {releaseAt} from './release-delivery.mjs';
import {releaseProxy} from './release-proxy.mjs';
import {marker, summarize, verifyNavigation} from './install-transfers.mjs';
import {within} from './release-storage.mjs';

const release = await releaseAt('release/wwwroot');
const paths = release.wasm.map(asset => '/' + asset.url);
const fixture = JSON.parse(await readFile('measurements/smoke-fixture.json', 'utf8'));
const hosts = ['pkmds.app', 'staging.pkmds.app'];
const samples = [];

async function edit(context, origin) {
    const page = await context.newPage();
    page.setDefaultTimeout(120000);
    const start = performance.now();
    const navigation = await page.goto(origin, {waitUntil: 'domcontentloaded'});
    const input = page.locator('.welcome-empty-state input[type=file]').first();
    await input.waitFor({state: 'attached'});
    const welcomeMs = Math.round(performance.now() - start);
    await input.setInputFiles({name: 'main', mimeType: 'application/octet-stream', buffer: Buffer.from(fixture.save, 'base64')});
    await page.locator('.save-file-outer-tabs').getByText('Trainer', {exact: true}).first().click();
    const money = page.locator('.trainer-tab-content').getByLabel('Money', {exact: true});
    await money.fill('1234');
    await money.press('Tab');
    assert.equal((await money.inputValue()).replace(/\D/g, ''), '1234');
    const editMs = Math.round(performance.now() - start);
    // Prove that binding committed the edit, beyond the input's DOM value.
    const tabs = page.locator('.save-file-outer-tabs');
    await tabs.getByText('Party / Box', {exact: true}).first().click();
    await money.waitFor({state: 'detached'});
    await tabs.getByText('Trainer', {exact: true}).first().click();
    assert.equal((await money.inputValue()).replace(/\D/g, ''), '1234');
    const cache = await within(page.evaluate(async () => {
        await navigator.serviceWorker.ready;
        return (await caches.keys()).filter(name => name.startsWith('offline-cache-'));
    }), 120000, 'offline installation');
    assert.deepEqual(cache, [release.cache], 'Expected the same deployed build on both hosts');
    const readyMs = Math.round(performance.now() - start);
    await verifyNavigation(navigation, origin, release.shell.get('/'));
    return {page, timing: {welcomeMs, editMs, readyMs}};
}

async function sample(host) {
    const origin = 'https://' + host;
    const boundary = await releaseProxy(origin);
    const dir = await mkdtemp(join(tmpdir(), 'pkmds-netlog-'));
    const file = join(dir, 'netlog.json');
    try {
        // Browser-wide logging includes service worker requests. No Playwright
        // routing or CDP interception, both of which can affect the HTTP cache.
        const browser = await chromium.launch({proxy: boundary.proxy, args: [
            '--disable-quic', '--log-net-log=' + file
        ]});
        const version = browser.version();
        let cold, warm;
        try {
            const context = await browser.newContext();
            cold = await edit(context, origin);
            await within(cold.page.evaluate(async path => {
                const response = await fetch(path, {cache: 'no-store'});
                if (!response.ok) throw new Error('Install boundary failed');
                await response.arrayBuffer();
            }, marker), 30000, 'install boundary');
            warm = await edit(context, origin);
            assert.ok(await warm.page.evaluate(() => !!navigator.serviceWorker.controller));
            await context.close();
        } finally {
            await browser.close();
        }
        const traffic = summarize(JSON.parse(await readFile(file, 'utf8')), host, paths);
        return {host, version, cold: {...cold.timing, ...traffic.cold}, warm: {...warm.timing, ...traffic.warm}};
    } finally {
        boundary.close();
        await rm(dir, {recursive: true, force: true});
    }
}

for (let run = 0; run < 4; run++) {
    for (const host of run % 2 ? hosts.toReversed() : hosts) {
        const result = await sample(host);
        samples.push(result);
        console.log(host, JSON.stringify(result));
    }
}
await writeFile('measurements/install-transfers.json', JSON.stringify({cache: release.cache, samples}, null, 2));
