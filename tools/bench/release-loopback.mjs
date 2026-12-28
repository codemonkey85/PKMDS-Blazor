// Exercise release checks with two distinct workers on the same disposable origin.
// No production credentials, profiles or external service requests are needed.
import {createServer} from 'node:http';
import {readFile} from 'node:fs/promises';
import {extname, resolve, sep} from 'node:path';
import {once} from 'node:events';
import {fresh, upgrade} from './release-browser.mjs';
import {releaseAt} from './release-delivery.mjs';

const root = resolve('release/wwwroot');
const release = await releaseAt(root);
let previous = true;
const types = {'.html': 'text/html', '.css': 'text/css', '.js': 'text/javascript',
    '.wasm': 'application/wasm', '.json': 'application/json', '.svg': 'image/svg+xml', '.png': 'image/png'};
const server = createServer(async (req, res) => {
    try {
        const path = decodeURIComponent(new URL(req.url, 'http://127.0.0.1').pathname);
        const file = resolve(root, path === '/' ? 'index.html' : '.' + path);
        if (!file.startsWith(root + sep)) throw new Error('Invalid path');
        let body = await readFile(file);
        if (previous && path === '/service-worker.js') {
            body = body.toString().replace("const CACHE_VERSION = '" + release.version + "'", "const CACHE_VERSION = 'previous'");
        }
        res.writeHead(200, {'Content-Type': types[extname(file)] ?? 'application/octet-stream', 'Cache-Control': 'no-cache'});
        res.end(body);
    } catch {
        res.writeHead(404).end();
    }
});
server.listen(0, '127.0.0.1');
await once(server, 'listening');
try {
    const origin = 'http://127.0.0.1:' + server.address().port;
    if (process.argv.includes('--interactions')) {
        previous = false;
        const {interactions} = await import('./editor-interactions.mjs');
        await interactions(origin);
    } else {
        const previousCache = release.cache.slice(0, -release.version.length) + 'previous';
        await upgrade(origin, release, async () => { previous = false; }, previousCache);
        await fresh(origin, release);
    }
} finally {
    server.close();
    server.closeAllConnections();
}
