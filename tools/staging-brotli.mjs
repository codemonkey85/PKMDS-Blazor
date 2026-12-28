// Staging only. Cloudflare normalizes Accept-Encoding before invoking the
// Worker. Use the original client offer, including quality values.
const assembly = /^\/_framework\/(?:PKHeX\.Core|dotnet\.native|MudBlazor|Pkmds\.Rcl)\.[\w-]+\.wasm$/;

function prefersBrotli(offer) {
    let brotli = 0;
    let other = 0;
    for (const token of offer.split(',')) {
        const match = token.trim().match(/^([\w*-]+)(?:\s*;\s*q\s*=\s*(0(?:\.\d{0,3})?|1(?:\.0{0,3})?))?$/i);
        if (!match) return false;
        const quality = Number(match[2] ?? 1);
        if (match[1].toLowerCase() === 'br') brotli = quality;
        else other = Math.max(other, quality);
    }
    return brotli > 0 && brotli >= other;
}

export async function deliver(request, origin) {
    const url = new URL(request.url);
    const offer = request.cf ? request.cf.clientAcceptEncoding ?? '' : request.headers.get('Accept-Encoding') ?? '';
    if (url.origin !== 'https://staging.pkmds.app' || !assembly.test(url.pathname) ||
        request.method !== 'GET' || request.headers.has('Range') || !prefersBrotli(offer)) {
        return origin(request);
    }

    url.pathname += '.br';
    try {
        // Never forward cookies, validators for another representation or a
        // user-provided origin. A missing sibling can return the SPA shell.
        const response = await origin(new Request(url, {
            headers: {'Accept-Encoding': 'identity'}, redirect: 'manual'
        }));
        const type = response.headers.get('content-type')?.split(';', 1)[0].trim().toLowerCase();
        if (response.status === 200 && type === 'application/octet-stream' &&
            !response.headers.has('content-encoding') && response.body) {
            const headers = new Headers(response.headers);
            headers.set('Content-Type', 'application/wasm');
            headers.set('Content-Encoding', 'br');
            headers.set('Vary', 'Accept-Encoding');
            headers.set('X-PKMDS-Delivery', 'precompressed');
            headers.delete('Accept-Ranges');
            return new Response(response.body, {headers, encodeBody: 'manual'});
        }
        await response.body?.cancel();
    } catch {
        // The ordinary Pages response remains the fallback.
    }
    return origin(request);
}

export default {
    fetch(request, env, context) {
        context.passThroughOnException();
        return deliver(request, fetch);
    }
};
