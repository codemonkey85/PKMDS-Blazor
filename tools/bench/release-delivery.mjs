import assert from 'node:assert/strict';
import {createHash} from 'node:crypto';
import {readFile} from 'node:fs/promises';
import {get} from 'node:https';
import {brotliDecompressSync, gunzipSync} from 'node:zlib';
import {setTimeout as delay} from 'node:timers/promises';

const hash = bytes => 'sha256-' + createHash('sha256').update(bytes).digest('base64');

export async function releaseAt(root) {
    const script = await readFile(root + '/service-worker-assets.js', 'utf8');
    const manifest = JSON.parse(script.slice(script.indexOf('{'), script.lastIndexOf('}') + 1));
    const worker = await readFile(root + '/service-worker.js', 'utf8');
    const version = worker.match(/const CACHE_VERSION = '([\w.-]+)'/)?.[1];
    assert.ok(version, 'Missing service worker stamp');
    const html = hash(await readFile(root + '/index.html'));
    // The worker installs /index.html, which can age independently of /.
    // These unversioned scripts also have to match the manifest at install.
    const shell = new Map([
        ['/service-worker.js', hash(worker)],
        ['/service-worker-assets.js', hash(script)],
        ['/', html],
        ['/index.html', html],
        ['/js/app.js', hash(await readFile(root + '/js/app.js'))],
        ['/js/bank.js', hash(await readFile(root + '/js/bank.js'))]
    ]);
    const wasm = manifest.assets.filter(x => /^_framework\/(PKHeX\.Core|MudBlazor|Pkmds\.Rcl|dotnet\.native)\.[\w-]+\.wasm$/.test(x.url));
    assert.equal(wasm.length, 4);
    return {cache: 'offline-cache-' + manifest.version + version, version, shell, wasm};
}

// Keep wire bytes separate from the decoded entity. Fetch would transparently
// decompress, and Content-Length may be missing on a streamed response.
export function request(origin, path, accept = 'identity', navigation = false) {
    return new Promise((resolve, reject) => {
        const req = get(origin + path, {
            headers: {'Accept-Encoding': accept, ...(navigation && {
                Accept: 'text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8',
                'Sec-Fetch-Dest': 'document', 'Sec-Fetch-Mode': 'navigate'
            })},
            signal: AbortSignal.timeout(45000)
        }, res => {
            const chunks = [];
            res.on('data', chunk => chunks.push(chunk));
            res.on('error', reject);
            res.on('end', () => resolve({status: res.statusCode, headers: res.headers, bytes: Buffer.concat(chunks)}));
        });
        req.on('error', reject);
    });
}

export function checkResponse(response, expectedHash, encoding, wasm) {
    const {status, headers, bytes} = response;
    assert.equal(status, 200);
    const actual = headers['content-encoding'] ?? 'identity';
    assert.equal(actual, encoding);
    const cache = headers['cache-control'] ?? '';
    const directives = cache.toLowerCase().split(',').map(value => value.trim());
    function seconds(key) {
        const values = directives.filter(token => token.split('=', 1)[0].trim() === key);
        if (!values.length) return undefined;
        assert.equal(values.length, 1, 'Duplicate ' + key);
        const match = values[0].match(/^[\w-]+\s*=\s*(\d+)$/);
        assert.ok(match, 'Invalid ' + key);
        return Number(match[1]);
    }
    const age = seconds('max-age');
    const shared = seconds('s-maxage');
    if (wasm) {
        assert.equal(headers['content-type']?.split(';', 1)[0].trim().toLowerCase(), 'application/wasm');
        assert.ok(headers.vary?.split(',').some(token => token.trim().toLowerCase() === 'accept-encoding'));
        assert.ok(age > 0 && !directives.includes('no-store'), 'Expected cacheable assembly');
    } else {
        const revalidate = directives.includes('no-cache') || directives.includes('no-store');
        assert.ok(!directives.includes('immutable') && (revalidate || (age <= 600 && (shared ?? age) <= 600)),
            'Stale shell policy: ' + cache);
    }
    const decoded = actual === 'br' ? brotliDecompressSync(bytes) : actual === 'gzip' ? gunzipSync(bytes) : bytes;
    assert.equal(hash(decoded), expectedHash);
    return {encoding: actual, bytes: bytes.length, cache};
}

export async function verifyShell(origin, shell, read = request) {
    for (const [path, expected] of shell) {
        console.log('Checking release file', origin, path);
        const response = await read(origin, path);
        console.log(origin, path, checkResponse(response, expected, 'identity', false));
        if (path === '/') {
            // Some CDN features inject scripts only on HTML navigations.
            const html = await read(origin, path, 'identity', true);
            console.log(origin, 'navigation', checkResponse(html, expected, 'identity', false));
        }
    }
}

export async function verifyDelivery(origin, release, encoding) {
    assert.ok(['gzip', 'br'].includes(encoding));
    // During propagation, retry just the small shell first. Avoid repeatedly
    // fetching the full installation while Pages is still publishing it.
    for (let attempt = 0; ; attempt++) {
        try {
            await verifyShell(origin, release.shell);
            break;
        } catch (error) {
            if (attempt >= 40) throw error;
            console.warn('Waiting for release', release.version, error.message);
            await delay(15000);
        }
    }
    const observations = [];
    for (const asset of release.wasm) {
        for (const [accept, expected] of [['br, gzip', encoding], ['gzip', 'gzip'], ['identity', 'identity']]) {
            const response = await request(origin, '/' + asset.url, accept);
            const info = checkResponse(response, asset.hash, expected, true);
            console.log(origin, asset.url, accept, info);
            observations.push({url: asset.url, accept, ...info});
        }
    }
    return observations;
}
