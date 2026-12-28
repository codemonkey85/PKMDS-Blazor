import assert from 'node:assert/strict';
import {createHash} from 'node:crypto';
import {test} from 'node:test';
import {brotliCompressSync, gzipSync} from 'node:zlib';
import {checkResponse} from './release-delivery.mjs';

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
    check({}, false);
});
