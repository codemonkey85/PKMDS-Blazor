// Cloudflare normalizes Accept-Encoding before invoking the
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

// Compare against the selected sibling, never the gzip or identity URL.
// Browsers can return a weak tag even when Pages supplied a strong one.
function matchesTag(condition, tag) {
    if (!condition) return false;
    if (condition.trim() === '*') return true;
    if (!tag || !/^(?:W\/)?"[^"]*"$/.test(tag)) return false;
    const opaque = tag.replace(/^W\//, '');
    // Commas inside quoted tags are part of the tag.
    const item = /\s*(?:(?:W\/)?("[^"]*")\s*)?(?:,|$)/y;
    let matched = false;
    while (item.lastIndex < condition.length) {
        const next = item.exec(condition);
        if (!next) return false;
        if (next[1] === opaque) matched = true;
    }
    return matched;
}

// RFC 9110 section 5.6.7. Normalize the two historical wire formats,
// then round-trip IMF-fixdate to reject loose or invalid dates.
function httpTime(value) {
    if (!value) return NaN;
    const rfc850 = /^(Monday|Tuesday|Wednesday|Thursday|Friday|Saturday|Sunday), (\d\d)-([A-Z][a-z]{2})-(\d\d) (\d\d:\d\d:\d\d) GMT$/.exec(value);
    const asctime = /^([A-Z][a-z]{2}) ([A-Z][a-z]{2}) ( \d|\d\d) (\d\d:\d\d:\d\d) (\d{4})$/.exec(value);
    if (rfc850) {
        const [, day, date, month, shortYear, time] = rfc850;
        const cutoff = new Date();
        cutoff.setUTCFullYear(cutoff.getUTCFullYear() + 50);
        let year = Math.floor(cutoff.getUTCFullYear() / 100) * 100 + Number(shortYear);
        const stamp = () => day.slice(0, 3) + ', ' + date + ' ' + month + ' ' + year + ' ' + time + ' GMT';
        if (Date.parse(stamp()) > cutoff.getTime()) year -= 100;
        value = stamp();
    } else if (asctime) {
        const [, day, month, date, time, year] = asctime;
        value = day + ', ' + date.replace(' ', '0') + ' ' + month + ' ' + year + ' ' + time + ' GMT';
    }
    const parsed = new Date(value);
    return parsed.toUTCString() === value ? parsed.getTime() : NaN;
}

function unchanged(request, headers) {
    // If-None-Match takes precedence even if the tag is stale or malformed.
    if (request.headers.has('If-None-Match')) {
        return matchesTag(request.headers.get('If-None-Match'), headers.get('ETag'));
    }
    return httpTime(headers.get('Last-Modified')) <= httpTime(request.headers.get('If-Modified-Since'));
}

export async function deliver(request, origin, host = 'staging.pkmds.app') {
    const url = new URL(request.url);
    const offer = request.cf ? request.cf.clientAcceptEncoding ?? '' : request.headers.get('Accept-Encoding') ?? '';
    // Each deployment serves only its own exact host, even if a route is too broad.
    if ((host !== 'staging.pkmds.app' && host !== 'pkmds.app') ||
        url.origin !== 'https://' + host || !assembly.test(url.pathname) ||
        request.method !== 'GET' || request.headers.has('Range') || request.headers.has('If-Match') ||
        request.headers.has('If-Unmodified-Since') || !prefersBrotli(offer)) {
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
            if (unchanged(request, headers)) {
                await response.body.cancel();
                headers.delete('Content-Length');
                headers.delete('Content-Encoding');
                headers.delete('Content-Type');
                return new Response(null, {status: 304, headers});
            }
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
        return deliver(request, fetch, env.PKMDS_HOST);
    }
};
