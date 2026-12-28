import assert from 'node:assert/strict';
import {test} from 'node:test';
import {brotliCompressSync, brotliDecompressSync} from 'node:zlib';
import {deliver} from '../staging-brotli.mjs';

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

test('only exact staging GETs accepting Brotli can fetch siblings', async () => {
    const options = {headers: {'Accept-Encoding': 'br'}};
    const original = new Request(url, options);
    original.cf = {clientAcceptEncoding: 'gzip'};
    const omitted = new Request(url, options);
    omitted.cf = {};
    for (const request of [
        omitted, original, new Request(url), new Request(url, {...options, method: 'HEAD'}),
        new Request(url, {headers: {Range: 'bytes=1-2', 'Accept-Encoding': 'br'}}),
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
