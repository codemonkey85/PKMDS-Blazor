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
        await bank.addPokemon(undefined, { sourceSave: 'Trainer' });
        return new TextDecoder().decode(await bank.exportAll());
    });
    const original = JSON.parse(backup);
    assert.equal(original.length, 5);

    const destination = await freshBank();
    const contents = page => page.evaluate(async () => JSON.parse(new TextDecoder().decode(await bank.exportAll())));
    await destination.evaluate(() => bank.addPokemon('BAUG', { ext: 'pk7' }));
    const existing = await contents(destination);
    const imported = await destination.evaluate(json => bank.importAll(new TextEncoder().encode(json)), backup);
    assert.equal(imported, original.length);
    const restored = await contents(destination);
    assert.deepEqual(restored[0], existing[0]);
    assert.deepEqual(restored.map(row => row.id), [1, 2, 3, 4, 5, 6]);
    const withoutId = ({ id, ...record }) => record;
    assert.deepEqual(restored.slice(1).map(withoutId), original.map(withoutId));

    // Untrusted imports require a rebuild. Even a hand-written summary cannot
    // override the bytes, and a partial repair must survive the next open.
    const indexed = await destination.evaluate(async () => {
        const parse = bytes => JSON.parse(new TextDecoder().decode(bytes));
        const initial = parse(await bank.readSummaries());
        const updates = [{id: 2, bytesBase64: 'changed', meta: {ext: 'pk9', species: 25}}];
        await bank.cacheSummaries(new TextEncoder().encode(JSON.stringify(updates)));
        const afterRace = parse(await bank.readSummaries());
        return {
            initial, afterRace,
            legacy: parse(await bank.readByIds([5, 2, 42])),
            batch: parse(await bank.readByIds([5, 2, 42], true))
        };
    });
    assert.ok(indexed.initial.rows.every(row => row.needsRepair && !('bytesBase64' in row)));
    assert.deepEqual(indexed.afterRace.rows, indexed.initial.rows);
    assert.deepEqual(indexed.legacy, [restored[4], restored[1], {id: 42}]);
    assert.deepEqual(indexed.batch, [restored[4], restored[1], null]);
    assert.deepEqual(await contents(destination), restored);

    const mixed = await freshBank();
    const result = await mixed.evaluate(async () => {
        const decode = bytes => JSON.parse(new TextDecoder().decode(bytes));
        const encode = value => new TextEncoder().encode(JSON.stringify(value));
        const meta = {species: 25, nickname: 'ピカチュウ', isShiny: true, ext: 'pk9', tag: 'évent'};
        await bank.addPokemon('AQID', meta);
        await bank.importAll(encode([{bytesBase64: 'BAUG', meta: {...meta, species: 133}}, {bytesBase64: 'BwgJ', meta}]));
        const before = await bank.exportAll();
        await bank.cacheSummaries(encode([{id: 2, bytesBase64: 'BAUG', meta}]));
        const rows = decode(await bank.readSummaries()).rows;
        const after = await bank.exportAll();
        await bank.deletePokemon(2);
        await bank.cacheSummaries(encode([{id: 2, bytesBase64: 'BAUG', meta}]));
        return {before: Array.from(before), after: Array.from(after), rows, remaining: decode(await bank.readSummaries()).rows};
    });
    assert.deepEqual(result.before, result.after);
    assert.equal(result.rows[0].nickname, 'ピカチュウ');
    assert.equal(result.rows[1].species, 25);
    assert.equal(result.rows[2].needsRepair, true);
    assert.ok(result.rows.every(row => !('bytesBase64' in row)));
    assert.deepEqual(result.remaining.map(row => row.id), [1, 3]);

    const reserved = await freshBank();
    const writes = await reserved.evaluate(async () => {
        const encode = rows => new TextEncoder().encode(JSON.stringify(rows));
        const meta = {ext: 'pk9', species: 25, nickname: 'Pika', isShiny: false};
        await bank.importAll(encode([{bytesBase64: 'AQID', meta, _pkmdsSearch: {keep: true}}]));
        const put = IDBObjectStore.prototype.put;
        let count = 0;
        try {
            IDBObjectStore.prototype.put = function (...args) {
                count++;
                return put.apply(this, args);
            };
            for (let i = 0; i < 2; i++) {
                await bank.cacheSummaries(encode([{id: 1, bytesBase64: 'AQID', meta}]));
            }
        } finally {
            IDBObjectStore.prototype.put = put;
        }
        return count;
    });
    assert.equal(writes, 0);
    assert.deepEqual((await contents(reserved))[0]._pkmdsSearch, {keep: true});

    // A mixed file with an unrelated object must fail before the first insert.
    await assert.rejects(destination.evaluate(rows =>
        bank.importAll(new TextEncoder().encode(JSON.stringify(rows))), [original[0], {}]), /Unrecognized Bank record/);
    assert.deepEqual(await contents(destination), restored);
});
