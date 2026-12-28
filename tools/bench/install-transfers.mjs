import assert from 'node:assert/strict';
import {createHash} from 'node:crypto';

// The installed service worker can be newer than the document that booted.
export async function verifyNavigation(response, origin, expectedHash) {
    assert.equal(response?.status(), 200);
    assert.equal(response.url(), origin + '/');
    const bytes = await response.body();
    assert.equal('sha256-' + createHash('sha256').update(bytes).digest('base64'), expectedHash,
        'Navigation HTML differs from the published release');
}

// Count payload at the HTTP/2 stream, before browser caching, decompression
// or service worker delivery. A 304 can produce a browser response with a
// full cached body, but contributes no DATA bytes on the network.
export const marker = '/service-worker.js?pkmds-install-boundary';

function header(headers, name) {
    const prefix = name + ':';
    return headers.find(line => line.toLowerCase().startsWith(prefix))?.slice(prefix.length).trim();
}

export function summarize(log, host, paths) {
    const types = log.constants.logEventTypes;
    for (const type of ['HTTP2_SESSION_SEND_HEADERS', 'HTTP2_SESSION_RECV_HEADERS', 'HTTP2_SESSION_RECV_DATA']) {
        assert.ok(Number.isInteger(types[type]), 'Missing NetLog event ' + type);
    }
    const streams = new Map();
    const cold = {requests: 0, bytes: 0, assemblies: []};
    const warm = {requests: 0, bytes: 0, assemblies: []};
    let phase = cold;
    for (const {type, source, params} of log.events) {
        if (type === types.HTTP_TRANSACTION_SEND_REQUEST_HEADERS &&
            header(params.headers, 'host') === host) {
            throw new Error('Cannot measure an HTTP/1 request with HTTP/2 counters');
        }
        if (type !== types.HTTP2_SESSION_SEND_HEADERS && type !== types.HTTP2_SESSION_RECV_HEADERS &&
            type !== types.HTTP2_SESSION_RECV_DATA) continue;
        const id = params.stream_id ?? params.id;
        assert.ok(Number.isInteger(id), 'Missing HTTP/2 stream ID');
        const key = source.id + '/' + id;
        if (type === types.HTTP2_SESSION_SEND_HEADERS) {
            if (header(params.headers, ':authority') !== host) continue;
            const path = header(params.headers, ':path');
            assert.ok(path, 'Missing HTTP/2 path');
            if (path === marker) {
                assert.equal(phase, cold, 'Duplicate install boundary');
                phase = warm;
                continue;
            }
            // Include all requests to the app origin, regardless of initiator.
            // Do not copy arbitrary URLs or headers into the exported report.
            const record = {bytes: 0};
            streams.set(key, {phase, record});
            phase.requests++;
            if (paths.includes(path)) {
                record.path = path;
                phase.assemblies.push(record);
            }
            continue;
        }
        const stream = streams.get(key);
        if (!stream) continue;
        const {record} = stream;
        if (params.fin) stream.complete = true;
        if (type === types.HTTP2_SESSION_RECV_DATA) {
            assert.ok(Number.isSafeInteger(params.size) && params.size >= 0);
            stream.phase.bytes += params.size;
            record.bytes += params.size;
        } else {
            const status = Number(header(params.headers, ':status'));
            if (status >= 200) {
                record.status = status;
                record.encoding = header(params.headers, 'content-encoding') ?? 'identity';
                record.worker = header(params.headers, 'x-pkmds-delivery') === 'precompressed';
                record.length = Number(header(params.headers, 'content-length') ?? -1);
            }
        }
    }
    assert.equal(phase, warm, 'Missing HTTP/2 install boundary');
    for (const path of paths) {
        assert.ok(cold.assemblies.some(r => r.path === path && r.status === 200 && r.bytes > 0),
            'Missing assembly transfer ' + path);
    }
    for (const {record, complete} of streams.values()) {
        assert.ok(complete, 'Unfinished HTTP/2 stream');
        assert.ok([200, 304].includes(record.status), 'Incomplete or unsuccessful HTTP/2 stream: ' + record.status);
        if (record.status === 304) assert.equal(record.bytes, 0);
        else if (record.length >= 0) assert.equal(record.bytes, record.length, 'Incomplete response body');
    }
    return {cold, warm};
}
