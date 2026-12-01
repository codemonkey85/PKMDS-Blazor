import assert from 'node:assert/strict';
import {execFileSync, spawnSync} from 'node:child_process';
import {mkdtempSync, mkdirSync, readFileSync, rmSync, writeFileSync} from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
import test from 'node:test';
import {gameSets, isConsumedSprite} from '../sprites/selection.mjs';

const root = fileURLToPath(new URL('../../', import.meta.url));
const sets = gameSets(readFileSync(path.join(root, 'Pkmds.Core/Utilities/PokeApiSpriteUrls.cs'), 'utf8'));
const gen5 = 'sprites/pokemon/versions/generation-v/black-white/';
const laterGen5Paths = ['10301.png', 'shiny/10301.png', '10034.png', '493-fairy.png',
    '10247.png', '869-vanilla-cream-strawberry-sweet.png'];

test('monitor and exporter include front variants and exclude unused back sprites/formats', () => {
    for (const file of ['other/home/shiny/female/25.png', 'other/home/869-rainbow-swirl-ribbon-sweet.png',
        'versions/generation-ii/crystal/transparent/25.png', 'versions/generation-ix/scarlet-violet/shiny/female/25.webp']) {
        assert.equal(isConsumedSprite('sprites/pokemon/' + file, sets), true, file);
    }
    for (const file of ['other/official-artwork/25.png', 'versions/generation-ix/scarlet-violet/back/25.webp',
        'versions/generation-ix/scarlet-violet/25.png', 'versions/generation-v/black-white/animated/25.gif']) {
        assert.equal(isConsumedSprite('sprites/pokemon/' + file, sets), false, file);
    }
});

test('Black/White paths must come from the Gen V roster and app filename mappings', () => {
    for (const file of ['25.png', 'shiny/female/25.png', '201-question.png', '10019.png', '649-shock.png']) {
        assert.equal(isConsumedSprite(gen5 + file, sets), true, file);
    }
    for (const file of laterGen5Paths) {
        assert.equal(isConsumedSprite(gen5 + file, sets), false, file);
    }
    assert.equal(isConsumedSprite('sprites/pokemon/versions/generation-ix/legends-za/10301.webp', sets), true);
});

test('upstream report detects additions, patches and removals without downloading image blobs', () => {
    const temporary = mkdtempSync(path.join(os.tmpdir(), 'pkmds-sprites-'));
    try {
        const git = (...args) => execFileSync('git', ['-C', temporary, ...args], {encoding: 'utf8'}).trim();
        const put = (relative, contents) => {
            const file = path.join(temporary, relative);
            mkdirSync(path.dirname(file), {recursive: true});
            writeFileSync(file, contents);
        };
        git('init');
        git('config', 'user.email', 'sprite-tests@example.invalid');
        git('config', 'user.name', 'Sprite fixture');
        git('config', 'commit.gpgsign', 'false');
        put('sprites/pokemon/other/home/25.png', 'original');
        put('sprites/pokemon/other/home/994.png', 'original');
        git('add', '.');
        git('commit', '-m', 'base');
        const revision = git('rev-parse', 'HEAD');
        const manifest = path.join(temporary, 'manifest.json');
        writeFileSync(manifest, JSON.stringify({revision}));
        const output = path.join(temporary, 'report');
        const compare = () => spawnSync(process.execPath, [path.join(root, 'tools/sprites/check-upstream.mjs'),
            '--source', temporary, '--manifest', manifest, '--output', output, '--fail-on-change'], {encoding: 'utf8'});
        const readReport = () => JSON.parse(readFileSync(path.join(output, 'upstream-changes.json'), 'utf8'));

        for (const file of laterGen5Paths) put(gen5 + file, 'retro-style addition');
        git('add', 'sprites');
        git('commit', '-m', 'add retro-style sprites');
        const ignored = compare();
        assert.equal(ignored.status, 0, ignored.stderr);
        assert.deepEqual(readReport().added, []);
        assert.match(ignored.stdout, /No changes to sprite files used by the app/);

        rmSync(path.join(temporary, 'sprites/pokemon/other/home/25.png'));
        put('sprites/pokemon/other/home/994.png', 'patched');
        put('sprites/pokemon/other/home/10034.png', 'added');
        put('sprites/pokemon/versions/generation-ix/scarlet-violet/back/25.webp', 'ignored');
        put(gen5 + 'shiny/10019.png', 'authentic Gen V sequel sprite');
        git('add', 'sprites');
        git('commit', '-m', 'update');
        const run = compare();
        assert.equal(run.status, 1, run.stderr);
        const report = readReport();
        assert.deepEqual(report.added, ['sprites/pokemon/other/home/10034.png', gen5 + 'shiny/10019.png']);
        assert.deepEqual(report.changed, ['sprites/pokemon/other/home/994.png']);
        assert.deepEqual(report.removed, ['sprites/pokemon/other/home/25.png']);
        assert.equal(report.publishedRevision, revision);
        assert.equal(report.upstreamRevision, git('rev-parse', 'HEAD'));

        const nextManifest = path.join(temporary, 'next-manifest.json');
        const publish = spawnSync(process.execPath, [path.join(root, 'tools/sprites/publish.mjs'),
            'manifest', '--source', temporary, '--manifest', nextManifest], {encoding: 'utf8'});
        assert.equal(publish.status, 0, publish.stderr);
        const next = JSON.parse(readFileSync(nextManifest, 'utf8'));
        assert.deepEqual(next.objects.map(item => item.key.slice(next.prefix.length)), [
            'pokemon/other/home/10034.png', 'pokemon/other/home/994.png',
            'pokemon/versions/generation-v/black-white/shiny/10019.png'
        ]);
    } finally {
        rmSync(temporary, {recursive: true, force: true});
    }
});
