# Staging Brotli experiment (#1475)

The test uses the [same Pages build](https://github.com/codemonkey85/PKMDS-Staging/commit/b912d62f9dbfe49137d6a4d777f3ed684a87f723)
at `staging.pkmds.app` throughout. Production remains on GitHub Pages without
the proxy. Do not reuse staging routes for production.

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

The rule saved 11.8% and the Worker saved 33.0% across these files.
A new app build may change fingerprints and sizes.

## Constraints

- The default proxy sent `max-age=14400` for the service worker. The exact-host
  cache rule `pkmds_staging_origin_ttl` restored the Pages value of 600 seconds.
  The `pkmds_staging_wasm_brotli` rule prefers Brotli then gzip only for WASM
  under `/_framework/` on staging.
- Cloudflare inserted a Web Analytics beacon on HTML navigation. A request
  with `Accept: */*` missed that change. Keep the shell hash check and
  verify the HTML navigation response before considering promotion.
- The [Worker module](../tools/staging-brotli.mjs) has no bindings, preview
  hostname or workers.dev endpoint. The four HTTPS routes use
  `staging.pkmds.app/_framework/` plus each assembly name above and `.*`.
  Check that every route is **Fail open** in the dashboard after creation.
  In this experiment new routes defaulted to blocking on quota exhaustion.
  The script also passes through on exceptions. A missing, redirected or
  already encoded sibling falls back to the original request.
- [Workers Free](https://developers.cloudflare.com/workers/platform/limits/)
  allows 100,000 requests per day across the account. Four initial requests
  per document imply at most 25,000 such loads if nothing else invokes the
  Worker. Budget for service worker installation, retries, updates and bots.
  Do not assume one document equals one install. Quota exhaustion was not
  forced. No paid plan is needed for the prototype.
- The snapshot has 3,666 files including staging metadata and a largest
  asset of 17,243,421 bytes. It fits the [Workers Static Assets limits](https://developers.cloudflare.com/workers/static-assets/billing-and-limitations/)
  of 20,000 files on Free and 25 MiB per file. Switching hosts would require
  a second deployment path, hostname migration, and fresh evidence of
  precompressed delivery, update and rollback behavior. Retain GitHub Pages
  unless an alternative proves a measurable advantage.

## Deployment and rollback

Keep the staging environment's `STAGING_ENCODING` set to `br` only while
testing the proxy and rules. Repeat **Measure current staging delivery** from
[the release runbook](RELEASE_STAGING.md) before and after each change.
Require valid TLS, unchanged HTML, both browser engines, the prior-version
upgrade and real installed Safari checks. Do not switch production DNS
without a separate decision. Any future rollout must keep the production
origin, disclose the quota risk and update the production encoding check.

To back out the Worker, remove only the four staging routes. The Brotli
rule remains the fallback. To return to the production baseline, restore
DNS-only mode on the staging CNAME, reset `STAGING_ENCODING` to `gzip`
and check the unchanged build after DNS propagation. Do not touch other
zone records or browser storage.
