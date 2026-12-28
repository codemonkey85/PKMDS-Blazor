# Staging Brotli experiment (#1475)

The test uses the [same Pages build](https://github.com/codemonkey85/PKMDS-Staging/commit/b912d62f9dbfe49137d6a4d777f3ed684a87f723)
at `staging.pkmds.app` throughout. Production used direct GitHub Pages during these measurements. Do not reuse staging routes for production.

## Response body sizes

GET requests offered `br, gzip` at the original fingerprinted URLs.
The direct and default proxy responses used gzip. An ordered compression
rule enabled dynamic Brotli. A staging Worker selected the already compressed
file. All four responses and their gzip and identity fallbacks decoded to
the original bytes, with WASM MIME type and `Vary: Accept-Encoding`.

| Assembly | Pages / default proxy | Brotli rule | Worker |
| --- | ---: | ---: | ---: |
| PKHeX.Core | 4,363,803 | 3,635,615 | 2,633,834 |
| dotnet.native | 1,196,774 | 1,168,182 | 963,536 |
| Pkmds.Rcl | 790,325 | 733,852 | 584,903 |
| MudBlazor | 749,842 | 722,335 | 577,910 |
| Total bytes | 7,100,744 | 6,259,984 | 4,760,183 |

Each probe compared the uncompressed body with the staged release and
checked the original service worker stamp. The Worker also returned gzip
for `br;q=0, gzip` and passed through an omitted encoding header.

The rule saved 11.8% and the Worker saved 33.0% across these files.
A new app build may change fingerprints and sizes.

## Browser observations

The same build ran in disposable Chromium 161 and WebKit 27.2 profiles on
Ubuntu Actions runners. Each row gives one observation per engine. Startup
measures navigation to the welcome screen, not the first accepted edit.
Transfer totals are document Resource Timing in decimal MB and can omit
worker-only fetches. Compare sizes first. The runs were not paired on the
same machine and single timings do not establish a speedup.

| Delivery | Chromium MB | Cold / warm ms | WebKit MB | Cold / warm ms |
| --- | ---: | ---: | ---: | ---: |
| [Pages](https://github.com/codemonkey85/PKMDS-Blazor/actions/runs/52215533090) | 9.85 | 2369 / 971 | 9.87 | 2354 / 1844 |
| [Default proxy](https://github.com/codemonkey85/PKMDS-Blazor/actions/runs/52216189899) | 9.85 | 2400 / 727 | 9.87 | 1764 / 1067 |
| [Explicit compression](https://github.com/codemonkey85/PKMDS-Blazor/actions/runs/52216625688) | 9.01 | 2420 / 781 | 9.02 | 1992 / 1169 |
| [Worker](https://github.com/codemonkey85/PKMDS-Blazor/actions/runs/52217356481) | 7.51 | 1487 / 810 | 7.52 | 1994 / 1249 |

Both engines completed offline reloads. The middle two experiments failed
the separate delivery check for the cache policy and HTML changes described
below. The final Worker run passed all delivery checks and a second fresh
install. Warm document transfers were 0 bytes in Chromium and 654–663 bytes
in WebKit. Chromium observed seven matching HTTP 200 responses on one Worker
install, including repeated PKHeX.Core, Pkmds.Rcl and MudBlazor responses.
WebKit observed four. Document timing counted one body per assembly. Browser
routing affects HTTP caching and response events cannot prove network bytes
for worker-only fetches. Measure unrestricted browser and Worker request
counts before assuming the full install saves 33%. A separate conditional GET with the
Worker's own PKHeX.Core ETag reproduced a second 2,633,834-byte response.
The Worker now compares If-None-Match against the selected Brotli sibling
and returns a bodyless 304 on a match. Repeat this check with a stale tag
as well, which must return 200 with the complete assembly. This saves bytes
when the browser sends a validator. Empty list members are ignored. Without
If-None-Match, a valid If-Modified-Since is checked against the selected
sibling's Last-Modified date. It does not remove a Worker invocation.

## Paired install measurements

Run **Measure current staging delivery** with `compare_installs` checked
when production and staging carry the same release. The comparison uses
four Chromium pairs in alternating order on a single runner. Each sample
starts a new browser with a fresh profile, loads a synthetic save and
changes Trainer Money. It opens a second tab in the installed profile
for the warm measurement. The clock starts at navigation and includes
Playwright interactions through the first edit and blur. The probe also
returns to Trainer to confirm the value persisted. Both navigation bodies
must match the published HTML, and both installed caches must match
the expected release. The ordinary delivery
checks and the synthetic upgrade remain separate.

The comparison uses Chromium's [HTTP/2 stream events](https://github.com/chromium/chromium/blob/main/net/spdy/spdy_session.cc)
with QUIC disabled and normal HTTP caching. Both hosts use the same
off-site proxy boundary as the release probes. No Playwright request
routing is installed. Count bytes in DATA frames for app-origin requests
including service worker fetches. Exclude the phase marker, external sites,
headers and transport overhead. Assign streams by request start. The cold
phase ends after the edit and offline installation. No raw network log
is uploaded. The `install-transfers` artifact includes timings, counts
and the four assemblies' response details. Count all requests routed to
the Worker, including 304s, when budgeting quota.

### Results for release `52232599532-1`

[Chromium 161 on one Linux runner](https://github.com/codemonkey85/PKMDS-Blazor/actions/runs/52316477993)
gave the following medians across four samples per host. Every edit
survived switching away from the Trainer tab and back. This run verified
the installed cache and preceded the in-probe navigation hash check. The
[release workflow](https://github.com/codemonkey85/PKMDS-Blazor/actions/runs/52232599532)
verified both hosts' HTML independently.

| Host | Cold body bytes | Cold first edit | Warm body bytes | Warm first edit |
| --- | ---: | ---: | ---: | ---: |
| Pages | 11,835,264 | 2,475 ms | 0 | 2,004 ms |
| Staging Worker | 9,486,113 | 2,541 ms | 0 | 2,097 ms |

Staging saved 2.35 MB (19.85%) per cold install. For each of the four
assemblies, both hosts sent one full 200 response and one bodyless 304.
The staging responses all carried the Worker's precompressed marker.
That makes eight Worker requests per cold install and none on the warm
edit in these samples. Other resources and encodings also differ between
hosts, so the full saving includes the effects of the proxy.

Cold first edits ranged from 2.34 to 2.98 seconds on Pages and 2.47 to
3.51 seconds on staging. An [earlier run](https://github.com/codemonkey85/PKMDS-Blazor/actions/runs/52316216047)
also saved about 2.35 MB but favored staging on median edit time.
The small sample supports a transfer reduction. It does not establish
a latency improvement or predict results on installed Safari.

## Constraints

- The default proxy sent `max-age=14400` for the service worker. The exact-host
  cache rule `pkmds_staging_origin_ttl` restored the Pages value of 600 seconds.
  A stale worker was still visible during a subsequent staging upgrade.
  `pkmds_staging_mutable_shell` bypasses the edge cache on staging only for
  `/`, `/index.html`, `/service-worker.js`, `/service-worker-assets.js`,
  `/js/app.js` and `/js/bank.js`. Disable just that rule to roll back the
  bypass. Fingerprinted assemblies remain cacheable.
  The `pkmds_staging_wasm_brotli` rule prefers Brotli then gzip only for WASM
  under `/_framework/` on staging.
- Cloudflare inserted a Web Analytics beacon on HTML navigation. A request
  with `Accept: */*` missed that change. The staging-only configuration
  rule `pkmds_staging_disable_rum` sets `disable_rum` to true. The navigation
  response and both generic request variants now match the published file.
  Keep the shell hash check.
- The [Worker module](../tools/pages-brotli.mjs) defaults to staging when
  the hostname binding is absent. Keep preview URLs and workers.dev disabled. The four HTTPS routes use
  `staging.pkmds.app/_framework/` plus each assembly name above and `.*`.
  Check that every route is **Fail open** in the dashboard after creation.
  In this experiment new routes defaulted to blocking on quota exhaustion.
  The dashboard confirmed **Fail open** after saving all four routes.
  The script also passes through on exceptions. A missing, redirected or
  already encoded sibling falls back to the original request.
- [Workers Free](https://developers.cloudflare.com/workers/platform/limits/)
  allows 100,000 requests per day across the account. At eight requests
  per cold install that gives a theoretical ceiling of 12,500 such installs
  per day. Allow headroom for other Workers, retries, updates and bots.
  Do not assume one document equals one install. Quota exhaustion was not
  forced. No paid plan is needed for the prototype.
- The snapshot has 3,666 files including staging metadata and a largest
  asset of 17,243,421 bytes. It fits the [Workers Static Assets limits](https://developers.cloudflare.com/workers/static-assets/billing-and-limitations/)
  of 20,000 files on Free and 25 MiB per file. Switching hosts would require
  a second deployment path, hostname migration, and fresh evidence of
  precompressed delivery, update and rollback behavior. Retain GitHub Pages
  unless an alternative proves a measurable advantage.

## Deployment and rollback

Use separate Cloudflare Free Workers for staging and production. Each uses
the same module with a different exact hostname. Keep GitHub Pages as the
origin, HTTPS enforced and the app origin unchanged. Do not switch nameservers
or modify the sprite host. Retain the staged device, upgrade and integrity
checks above before a production rollout.

1. Start from a successful release with matching production and staging
   stamps. Record the four DNS-only apex A records and their TTL. Check
   the origin certificate, Cloudflare edge certificate and HTTPS mode.
   Keep the production release expectation at `gzip` until cutover.
2. Upload the reviewed module as `pkmds-production-brotli` with the plain
   text binding `PKMDS_HOST=pkmds.app`. Add the four routes above on the
   exact apex hostname under HTTPS. Check **Fail open** on each route
   before sending traffic. Keep the staging Worker and routes separate.
3. Apply the exact-host equivalents of the staging origin TTL, mutable
   shell bypass, WASM compression and automatic beacon exclusion rules.
   Check the four original A targets again before toggling their proxy
   state. Avoid overlapping releases during the switch.
4. Set the repository variable `PRODUCTION_ENCODING` to `br`. Verify the
   new edge and public hostname, including the navigation HTML, original
   service worker stamp, four Worker markers, MIME types, decoded hashes,
   conditional responses and gzip and identity fallbacks. Run **Measure
   current staging delivery** on main with `verify_production` selected.
   Confirm fresh installs and offline reloads in both browsers. Check the
   route quota after rollout and investigate missing Worker markers even
   when dynamic Brotli still passes the encoding check.

For a bad Worker, remove only its four production routes. The compression
rule can still serve dynamic Brotli. For an edge or integrity failure,
restore the four original apex A records to DNS-only, retaining their
targets and TTL. Set `PRODUCTION_ENCODING` to `gzip` and verify the same
release again after propagation. Retire only production-specific rules
and the production Worker once requests have drained. Leave staging and
browser storage untouched.

To revert staging independently, remove only the staging routes, restore
DNS-only mode on its CNAME and set the staging environment variable
`STAGING_ENCODING` to `gzip`. Check the unchanged build after propagation.
