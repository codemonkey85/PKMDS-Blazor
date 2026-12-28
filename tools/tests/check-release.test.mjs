import test from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {checkRelease} from '../check-release.mjs';

const sha = 'a'.repeat(40);
const head = 'b'.repeat(40);
const workflow = name => readFileSync(new URL('../../.github/workflows/' + name + '.yml', import.meta.url), 'utf8');
const main = workflow('main');

function compare(files, overrides = {}) {
    return checkRelease(sha, path => {
        if (path === 'commits/main') return {sha: head};
        assert.equal(path, 'compare/' + sha + '...' + head + '?per_page=1');
        return {status: 'ahead', merge_base_commit: {sha}, files, ...overrides};
    });
}

test('accepts current main and later changes excluded from the deployment trigger', () => {
    checkRelease(sha, path => {
        assert.equal(path, 'commits/main');
        return {sha};
    });
    const ignored = [...main.matchAll(/^      - ["'](.+)["']$/gm)].map(match => match[1]);
    assert.deepEqual(ignored, ['**.md', '**.ps1', '.editorconfig', 'TestFiles/*',
        'tools/staging-brotli.mjs', 'tools/tests/staging-brotli.test.mjs',
        '**/*.gitignore', '**/*.gitattributes', '**/*.yml']);
    compare(['README.md', 'docs/start.md', '.github/workflows/main.yml', 'TestFiles/sample',
        'tools/tests/staging-brotli.test.mjs', 'tools/staging-brotli.mjs', 'build.ps1',
        '.editorconfig', 'dir/.gitignore', '.gitattributes', 'templates/dotnet.gitignore', 'a.gitattributes'].map(filename => ({filename})));
});

test('rejects stale runs, renames out of the app, divergence and incomplete comparisons', () => {
    for (const filename of ['Pkmds.Functions/app.cs', 'app.js', 'TestFiles/nested/data', 'foo/.editorconfig']) {
        assert.throws(() => compare([{filename: 'README.md'}, {filename}]), /superseded/);
    }
    assert.throws(() => compare([{filename: 'gone.md', status: 'renamed', previous_filename: 'app.js'}]));
    assert.throws(() => compare([], {status: 'diverged'}));
    assert.throws(() => compare([], {merge_base_commit: {sha: head}}));
    assert.throws(() => compare(undefined));
    assert.throws(() => compare(Array(300).fill({filename: 'notes.md'})));
    assert.throws(() => checkRelease(sha, () => { throw new Error('offline'); }), /offline/);
});

test('serialize staging and production without replacing pending releases and guard every deployment', () => {
    for (const source of [main, workflow('measure-staging')]) {
        assert.match(source, /concurrency:\n  group: pkmds-pages-release\n  cancel-in-progress: false\n  queue: max/);
    }
    for (const step of ['Exercise the previous build', 'Deploy to GitHub Pages', 'Configure private report-data retention', 'Deploy to Azure Functions']) {
        assert.ok(main.includes('run: node tools/check-release.mjs\n\n      - name: ' + step), step);
    }
});
