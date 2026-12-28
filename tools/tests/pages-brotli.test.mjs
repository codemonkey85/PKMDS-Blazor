import assert from 'node:assert/strict';
import {test} from 'node:test';
import {brotliCompressSync, brotliDecompressSync} from 'node:zlib';
import {deliver} from '../pages-brotli.mjs';

const host = 'https://staging.pkmds.app';
const url = host + '/_framework/PKHeX.Core.x4l9exv05d.wasm';
const fallback = new Response('origin');
const bytes = Buffer.from('test assembly');

test('staging streams the published sibling once with original integrity and a negotiated MIME type', async () => {
    for (const name of ['PKHeX.Core', 'MudBlazor', 'dotnet.native', 'Pkmds.Rcl']) {
        const request = new Request(url.replace('PKHeX.Core', name) + '?retry=1', {
            headers: {'Accept-Encoding': 'gzip, br, zstd', Cookie: 'synthetic', 'If-None-Match': '"old"'}
        });
        const response = await deliver(request, async sibling => {
            assert.equal(sibling.url, request.url.replace('.wasm?', '.wasm.br?'));
            assert.equal(sibling.headers.get('Accept-Encoding'), 'identity');
            assert.equal(sibling.headers.has('Cookie'), false);
            assert.equal(sibling.headers.has('If-None-Match'), false);
            return new Response(brotliCompressSync(bytes), {
                headers: {'Content-Type': 'application/octet-stream', 'Cache-Control': 'max-age=600'}
            });
        });
        assert.equal(response.headers.get('Content-Encoding'), 'br');
        assert.equal(response.headers.get('Content-Type'), 'application/wasm');
        assert.equal(response.headers.get('Cache-Control'), 'max-age=600');
        assert.equal(response.headers.get('Vary'), 'Accept-Encoding');
        assert.deepEqual(brotliDecompressSync(Buffer.from(await response.arrayBuffer())), bytes);
    }
});

test('only a matching Brotli validator skips the second assembly transfer', async () => {
    for (const [condition, expected] of [
        ['W/"current"', 304], ['"current"', 304], ['"other,tag", W/"current"', 304],
        ['"old", , W/"current"', 304], [',, "current", ,', 304], [',,', 200],
        ['*', 304], ['"stale"', 200], ['"other,current"', 200], ['invalid "current"', 200]
    ]) {
        const request = new Request(url, {headers: {'Accept-Encoding': 'br', 'If-None-Match': condition}});
        const sibling = new Response('body', {headers: {
            'Content-Type': 'application/octet-stream', 'Content-Length': '4',
            ETag: '"current"', 'Cache-Control': 'max-age=600'
        }});
        const response = await deliver(request, async input => input === request ? fallback : sibling);
        assert.equal(response.status, expected, condition);
        assert.equal(response.headers.get('ETag'), '"current"');
        assert.equal(response.headers.get('Vary'), 'Accept-Encoding');
        assert.equal(response.headers.get('Cache-Control'), 'max-age=600');
        if (expected === 304) {
            assert.equal(response.body, null);
            assert.equal(response.headers.has('Content-Length'), false);
            assert.equal(sibling.bodyUsed, true);
        } else {
            assert.equal(await response.text(), 'body');
        }
    }
});

test('only exact staging GETs accepting Brotli can fetch siblings', async () => {
    const options = {headers: {'Accept-Encoding': 'br'}};
    const original = new Request(url, options);
    original.cf = {clientAcceptEncoding: 'gzip'};
    const omitted = new Request(url, options);
    omitted.cf = {};
    for (const request of [
        omitted, original, new Request(url), new Request(url, {...options, method: 'HEAD'}),
        new Request(url, {headers: {Range: 'bytes=1-2', 'Accept-Encoding': 'br'}}),
        new Request(url, {headers: {'If-Match': '"old"', 'Accept-Encoding': 'br'}}),
        new Request(url.replace('staging.', ''), options),
        new Request(url.replace('PKHeX.Core', 'Other'), options),
        new Request(url + '.br', options),
        ...['identity', '*', 'br;q=0, gzip', 'gzip, br;q=0.3', 'br;q=1.2', 'x-br']
            .map(offer => new Request(url, {headers: {'Accept-Encoding': offer}}))
    ]) {
        const seen = [];
        await deliver(request, async input => { seen.push(input); return fallback; });
        assert.deepEqual(seen, [request]);
    }
});

test('missing, transformed or failed siblings retry the original request', async () => {
    for (const result of [
        () => new Response('missing', {status: 404}),
        () => new Response('shell', {headers: {'Content-Type': 'text/html'}}),
        () => new Response('wrapped', {headers: {'Content-Type': 'application/octet-stream', 'Content-Encoding': 'gzip'}}),
        () => { throw new Error('origin unavailable'); }
    ]) {
        const request = new Request(url, {headers: {'Accept-Encoding': 'br'}});
        const seen = [];
        const response = await deliver(request, async input => {
            seen.push(input.url);
            return input === request ? fallback : result();
        });
        assert.deepEqual(seen, [url + '.br', url]);
        assert.equal(response, fallback);
    }
});

test('Brotli date validation honors the selected response and defers to ETags', async () => {
    const modified = 'Mon, 28 Dec 2026 04:04:18 GMT';
    const older = 'Sun, 27 Dec 2026 04:04:18 GMT';
    const newer = 'Tue, 29 Dec 2026 04:04:18 GMT';
    for (const [since, tag, status] of [
        ['Monday, 28-Dec-26 04:04:18 GMT', null, 304], ['Mon Dec 28 04:04:18 2026', null, 304],
        ['Fri Jan  1 00:00:00 2027', null, 304], ['Thu Jan  1 00:00:00 2027', null, 200],
        [modified, null, 304], [newer, null, 304], [older, null, 200],
        ['invalid', null, 200], ['2027', null, 200], [newer, '"old"', 200],
        [older, 'W/"current"', 304], [modified, 'invalid', 200]
    ]) {
        const request = new Request(url, {headers: {
            'Accept-Encoding': 'br', 'If-Modified-Since': since, ...(tag && {'If-None-Match': tag})
        }});
        const response = await deliver(request, async input => input === request ? fallback :
            new Response('body', {headers: {
                'Content-Type': 'application/octet-stream', 'Last-Modified': modified, ETag: '"current"'
            }}));
        assert.equal(response.status, status);
        assert.equal(response.headers.get('Last-Modified'), modified);
        assert.equal(await response.text(), status === 304 ? '' : 'body');
    }
});

test('the production binding only serves the four scoped HTTPS assemblies on the apex', async () => {
    const production = url.replace('staging.', '');
    for (const [address, binding, served] of [
        [production, 'pkmds.app', true],
        [production, undefined, false],
        [url, 'pkmds.app', false],
        [production.replace('https:', 'http:'), 'pkmds.app', false],
        [production.replace('PKHeX.Core', 'Other'), 'pkmds.app', false],
        [production.replace('pkmds.app', 'other.example'), 'other.example', false]
    ]) {
        const req = new Request(address, {headers: {'Accept-Encoding': 'br'}});
        const result = await deliver(req, async input => {
            if (input === req) return fallback;
            return new Response(bytes, {headers: {'Content-Type': 'application/octet-stream'}});
        }, binding);
        assert.equal(result.headers.get('X-PKMDS-Delivery') === 'precompressed', served);
    }
});
