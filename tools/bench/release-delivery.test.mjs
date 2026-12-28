import assert from 'node:assert/strict';
import {createHash} from 'node:crypto';
import {request} from 'node:http';
import {once} from 'node:events';
import {releaseProxy} from './release-proxy.mjs';
import {test} from 'node:test';
import {brotliCompressSync, gzipSync} from 'node:zlib';
import {checkResponse, releaseAt, verifyShell} from './release-delivery.mjs';

const bytes = Buffer.from('synthetic release probe');
const hash = 'sha256-' + createHash('sha256').update(bytes).digest('base64');
const headers = {'cache-control': 'max-age=600', 'content-type': 'application/wasm', vary: 'Accept-Encoding'};

test('measures compressed bytes and verifies the decoded assembly', () => {
    for (const [encoding, body] of [['br', brotliCompressSync(bytes)], ['gzip', gzipSync(bytes)], ['identity', bytes]]) {
        const response = {status: 200, headers: {...headers, 'content-encoding': encoding}, bytes: body};
        assert.equal(checkResponse(response, hash, encoding, true).bytes, body.length);
        assert.throws(() => checkResponse(response, 'wrong', encoding, true));
    }
});

test('fails closed on a stale shell, wrong encoding, MIME, or missing cache variation', () => {
    const check = (extra, wasm = true) =>
        checkResponse({status: 200, headers: {...headers, ...extra}, bytes}, hash, 'identity', wasm);
    assert.throws(() => check({'cache-control': 'public, max-age=86400'}, false));
    assert.throws(() => check({'cache-control': 'immutable, max-age=0'}, false));
    assert.throws(() => check({'content-encoding': 'br'}));
    assert.throws(() => check({'content-type': 'text/html'}));
    assert.throws(() => check({vary: 'Cookie'}));
    assert.throws(() => check({'cache-control': 'no-store'}));
    assert.throws(() => check({'content-type': 'application/wasm-bogus'}));
    assert.throws(() => check({vary: 'X-Accept-Encoding'}));
    check({'content-type': 'Application/WASM; charset=binary', vary: 'Origin, ACCEPT-Encoding'});
    for (const policy of ['max-age=0, s-maxage=31536000', 'max-age=0, max-age=86400', 'max-age=0oops']) {
        assert.throws(() => check({'cache-control': policy}, false));
    }
    check({'cache-control': 'max-age=0, s-maxage=600'}, false);
    check({}, false);
});

test('the browser proxy refuses off-site worker tunnels', async t => {
    const boundary = await releaseProxy('https://staging.pkmds.app');
    t.after(boundary.close);
    const req = request(boundary.proxy.server, {method: 'CONNECT', path: 'sprites.pkmds.app:443'});
    req.end();
    const [response, socket] = await once(req, 'connect');
    socket.destroy();
    assert.equal(response.statusCode, 403);
});

test('checks navigation HTML even when the generic response matches the artifact', async () => {
    const shell = new Map([['/', hash]]);
    const generic = {status: 200, headers, bytes};
    const read = async (_origin, _path, _encoding, navigation) => navigation
        ? {...generic, bytes: Buffer.concat([bytes, Buffer.from('<script></script>')])}
        : generic;
    await assert.rejects(verifyShell('https://example.test', shell, read), assert.AssertionError);
    await verifyShell('https://example.test', shell, async () => generic);
});

test('a fresh root does not mask a stale offline entry point or script', async () => {
    const assets = ['PKHeX.Core', 'MudBlazor', 'Pkmds.Rcl', 'dotnet.native']
        .map(name => ({url: '_framework/' + name + '.abc.wasm'}));
    const files = new Map([
        ['/service-worker.js', "const CACHE_VERSION = 'candidate'"],
        ['/service-worker-assets.js', JSON.stringify({version: 'v1', assets})],
        ['/index.html', 'page'], ['/js/app.js', 'app'], ['/js/bank.js', 'bank']
    ]);
    const {shell} = await releaseAt('', async path => files.get(path));
    const body = path => Buffer.from(files.get(path === '/' ? '/index.html' : path));
    await verifyShell('https://example.test', shell, async (_, path) => ({status: 200, headers, bytes: body(path)}));
    for (const stale of ['/index.html', '/js/app.js', '/js/bank.js']) {
        const read = async (_origin, path) => ({status: 200, headers, bytes: path === stale ? Buffer.from('old') : body(path)});
        await assert.rejects(verifyShell('https://example.test', shell, read), assert.AssertionError);
    }
});
