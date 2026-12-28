import assert from 'node:assert/strict';
import {test} from 'node:test';
import {createHash} from 'node:crypto';
import {marker, summarize, verifyNavigation} from './install-transfers.mjs';

const host = 'staging.pkmds.app';
const path = '/_framework/PKHeX.Core.a.wasm';
const logEventTypes = {
    HTTP2_SESSION_SEND_HEADERS: 1, HTTP2_SESSION_RECV_HEADERS: 2, HTTP2_SESSION_RECV_DATA: 3,
    HTTP_TRANSACTION_SEND_REQUEST_HEADERS: 4
};
const event = (id, type, params) => ({source: {id}, type, params});
const send = (id, stream, url, authority = host) => event(id, 1, {
    stream_id: stream, headers: [':authority: ' + authority, ':path: ' + url]
});
const response = (id, stream, status, headers = []) => event(id, 2, {
    stream_id: stream, fin: status === 304, headers: [':status: ' + status, ...headers]
});
const data = (id, stream, size, fin = true) => event(id, 3, {stream_id: stream, size, fin});
const run = events => summarize({constants: {logEventTypes}, events}, host, [path]);

test('counts interleaved network bodies and bodyless revalidations by session and stream', () => {
    const {cold, warm} = run([
        send(1, 1, path), send(2, 1, path), send(3, 1, path, 'elsewhere.test'),
        response(2, 1, 304, ['content-length: 100']), response(3, 1, 200), data(3, 1, 999),
        response(1, 1, 200, ['content-length: 100', 'content-encoding: br', 'x-pkmds-delivery: precompressed']),
        data(1, 1, 60, false), data(1, 1, 40), send(1, 3, '/'), response(1, 3, 200), data(1, 3, 15),
        send(1, 5, marker), response(1, 5, 200), data(1, 5, 88),
        send(1, 7, path), response(1, 7, 304)
    ]);
    assert.equal(cold.requests, 3);
    assert.equal(cold.bytes, 115);
    assert.deepEqual(cold.assemblies.map(r => [r.bytes, r.status]), [[100, 200], [0, 304]]);
    assert.equal(cold.assemblies[0].worker, true);
    assert.equal(cold.assemblies[0].encoding, 'br');
    assert.equal(warm.requests, 1);
    assert.equal(warm.bytes, 0);
});

test('distinguishes duplicate transfers from a second request with no body', () => {
    const result = run([send(1, 1, path), response(1, 1, 200), data(1, 1, 10),
        send(1, 3, path), response(1, 3, 200), data(1, 3, 10), send(1, 5, marker)]);
    assert.equal(result.cold.bytes, 20);
    assert.equal(result.cold.assemblies.length, 2);
});

test('rejects missing boundaries, unmeasured assemblies and incomplete responses', () => {
    const end = send(1, 3, marker);
    assert.throws(() => run([]), /boundary/);
    assert.throws(() => run([send(1, 1, path), response(1, 1, 200), data(1, 1, 42, false), end]), /Unfinished/);
    assert.throws(() => run([event(1, 4, {headers: ['Host: ' + host]})]), /HTTP\/1/);
    assert.throws(() => run([end]), /Missing assembly/);
    assert.throws(() => run([send(1, 1, path), response(1, 1, 200, ['content-length: 50']),
        data(1, 1, 42), end]), /Incomplete response/);
});

test('rejects stale navigation HTML even when the installed cache matches', async () => {
    const origin = 'https://' + host;
    const hash = 'sha256-' + createHash('sha256').update('published').digest('base64');
    const navigation = html => ({status: () => 200, url: () => origin + '/', body: async () => Buffer.from(html)});
    await verifyNavigation(navigation('published'), origin, hash);
    await assert.rejects(verifyNavigation(navigation('previous'), origin, hash), /Navigation HTML/);
});
