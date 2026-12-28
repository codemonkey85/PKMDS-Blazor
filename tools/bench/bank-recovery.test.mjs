// Exercise the published module against real IndexedDB in disposable browser contexts.
// Every request is intercepted. This never opens an installed PKMDS app or a user profile.
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { chromium } from 'playwright';

test('Bank JSON restores unreadable records without losing payloads or overwriting existing IDs', async t => {
    const browser = await chromium.launch();
    t.after(() => browser.close());

    async function freshBank() {
        const page = await browser.newPage({ serviceWorkers: 'block' });
        await page.route('**/*', route => {
            switch (route.request().url()) {
                case 'http://127.0.0.1/':
                    return route.fulfill({ contentType: 'text/html', body: '<!doctype html>' });
                case 'http://127.0.0.1/js/bank.js':
                    return route.fulfill({ contentType: 'text/javascript', path: 'release/wwwroot/js/bank.js' });
                default:
                    return route.abort();
            }
        });
        await page.goto('http://127.0.0.1/');
        await page.evaluate(async () => {
            window.bank = await import('/js/bank.js');
        });
        return page;
    }

    const source = await freshBank();
    const backup = await source.evaluate(async () => {
        await bank.addPokemon('invalid!', { ext: 'pk9', tag: 'évent 🎮', sourceSave: 'Trainer' });
        await bank.addPokemon('AQID', { ext: 'future', extra: 'keep this' });
        await bank.addPokemon('AQID', {});
        await bank.addPokemon('', { ext: 'pk5' });
        return new TextDecoder().decode(await bank.exportAll());
    });
    const original = JSON.parse(backup);
    assert.equal(original.length, 4);

    const destination = await freshBank();
    const contents = page => page.evaluate(async () => JSON.parse(new TextDecoder().decode(await bank.exportAll())));
    await destination.evaluate(() => bank.addPokemon('BAUG', { ext: 'pk7' }));
    const existing = await contents(destination);
    const imported = await destination.evaluate(json => bank.importAll(new TextEncoder().encode(json)), backup);
    assert.equal(imported, original.length);
    const restored = await contents(destination);
    assert.deepEqual(restored[0], existing[0]);
    assert.deepEqual(restored.map(row => row.id), [1, 2, 3, 4, 5]);
    const withoutId = ({ id, ...record }) => record;
    assert.deepEqual(restored.slice(1).map(withoutId), original.map(withoutId));

    // A mixed file with an unrelated object must fail before the first insert.
    await assert.rejects(destination.evaluate(rows =>
        bank.importAll(new TextEncoder().encode(JSON.stringify(rows))), [original[0], {}]), /Unrecognized Bank record/);
    assert.deepEqual(await contents(destination), restored);
});
