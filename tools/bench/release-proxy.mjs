import {createServer} from 'node:http';
import {once} from 'node:events';

// Browser routing misses service-worker fetches. Only the release host
// bypasses this proxy. Never resolve or forward a rejected destination.
export async function releaseProxy(origin) {
    const server = createServer((_, response) => response.writeHead(403).end());
    server.on('connect', (_, socket) => {
        socket.end('HTTP/1.1 403 Forbidden\r\nConnection: close\r\nContent-Length: 0\r\n\r\n');
    });
    server.listen(0, '127.0.0.1');
    await once(server, 'listening');
    return {
        proxy: {server: 'http://127.0.0.1:' + server.address().port, bypass: new URL(origin).hostname},
        close: () => server.close()
    };
}
