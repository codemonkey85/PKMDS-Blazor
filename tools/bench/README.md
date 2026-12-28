# Publish and browser measurements

Used by #883 and #1387. Run on an otherwise idle machine, with no concurrent
builds or browser benchmarks. Keep the application inputs, dependencies,
publish settings, hardware, and browser version matched. Retain every run;
report ranges and outliers rather than selecting the fastest result.

The [AOT/SIMD evaluation](../../docs/WASM_AOT_SIMD_EVALUATION.md) records the
Windows and Mac results, compatibility findings, rollout decisions, failed
instrumentation, and remaining validation gaps. See also the
[browser support policy](../../docs/BROWSER_SUPPORT.md).

## Setup

Use the SDK/workloads selected by the source checkout's `global.json`. Restore
both source checkouts and provision the Tailwind CLI before timing, so network
downloads are not included in only one side of a comparison.

```powershell
cd tools/bench
npm ci
npx playwright install chromium
cd ../..
```

## Clean publish measurements

```powershell
./measure-publish.ps1 -Label net11-clean-1

# Use the same measurement script against an unchanged reference worktree.
# An explicit executable allows an isolated SDK installation when required.
./measure-publish.ps1 -Label net10-clean-1 `
    -ProjectRoot C:\Code\PKMDS-net10-baseline `
    -DotNetPath C:\Code\.dotnet-10\dotnet.exe
```

Run sequentially in alternating framework order, at least three times each,
with a new label for every publish. The script rejects existing publish labels.
It changes to `ProjectRoot` for SDK selection and publishing. Reports always
go in the measurement script checkout's gitignored `measurements/` directory.

The script removes the chosen publish directory and each Web/RCL/Core project's
Release `bin` and `obj`. `OutputDir` must be `release` (the default), a directory
under `release`, or a subdirectory of `measurements`, within `ProjectRoot`.
It rejects cleanup through junctions/symlinks. SDK/NuGet packages, Tailwind's CLI,
build servers, and OS/filesystem caches remain warm. The stopwatch includes
implicit restore, compile, trimming, native linking, and publish compression;
this is a **clean project-output publish**, not a machine-cache-cold build.

Each label produces Markdown and `.publish.json` with exact byte counts,
elapsed seconds, source commit/status, executable/SDK/workload information,
resolved publish properties, and resolved Web package versions. Framework size
includes subdirectories. Total `wwwroot` counts raw files and compressed siblings;
it is disk usage, not download size. Brotli totals cover every framework asset,
including culture-specific assemblies, rather than just startup requests.

## Repeated browser measurements

```powershell
node tools/bench/run-bench.mjs --label net11 --site release/wwwroot `
    --runs 3 --compression br --output measurements/net11-browser.md

# Or publish and then benchmark (three repetitions by default):
./measure-publish.ps1 -Label net11-clean-2 -RunBenchmark -BenchmarkRuns 3
```

Use the same harness installation for both published builds. Alternate reference
and migration invocations with `--runs 1` to reduce order effects. The default
compression mode is `identity`, preserving the older harness's uncompressed
server behavior. `--compression br` serves precompressed `.br` siblings when the
browser accepts them and falls back to raw files where siblings are absent.
This loopback server does not simulate a production CDN, latency, or bandwidth.

Each repetition loads `/` and `/bench` in **separate fresh, nonpersistent browser
contexts**, with service workers blocked, a 1280×720 viewport, and no-store HTTP
responses. Real user profiles, backups, and Bank records are never used. The
browser process is reused; engine, OS, and server filesystem caches are not reset.
This is not a PWA-update test or a machine-cache-cold startup measurement.
The app may log a failed service-worker registration because Playwright blocks
registration in these contexts; that expected diagnostic is printed. Uncaught
page exceptions and failed local asset requests fail the measurement. Validate
real service-worker activation separately with workers enabled.

- **Navigation → welcome DOM** is the navigation-relative timestamp when a
  MutationObserver first sees `.welcome-empty-state` on `/`. The harness also
  waits for that element to become visible. The timestamp measures DOM arrival,
  not paint or time to interactive. It does not include benchmark workloads.
- **Navigation → benchmark complete** includes fixture construction, warm-up,
  workloads, serialization, rendering, and harness polling. It is not startup.
- Workload statistics come from the existing C# runner: legality, encryption,
  search, encounter generation, and batch lookup. Preserve identical workloads
  and iteration counts between comparisons. Encounter data can contain randomly
  generated Pokémon properties, so these are synthetic representative inputs,
  not byte-identical fixtures. Very short operations may hit timer resolution.

Markdown includes each repetition. A sibling `.runtime.jsonl` appends a complete
JSON record for each invocation, including every raw C# result, per-resource
startup transfer/encoded/decoded sizes, browser/Node versions, machine details,
and cache/compression policy. These resource lists are captured at welcome
visibility; requests still in flight are not included. Do not treat them as the
entire site's eventual traffic. Failed invocations retain completed repetitions
and an error in JSON; failures do not append successful-looking Markdown.

The default hot-path timings do not establish managed allocations, GC cost,
peak memory, or UI responsiveness. The opt-in application suite below adds
separate diagnostics; the focused Bank suites below add actual component
interactions with explicit limits.

Run `node tools/verify-service-worker-assets.mjs <site>` after publishing as a
separate integrity check. Browser harness validation is not a substitute for CI
tests or platform/data-preservation smoke checks.

## Opt-in application suite (#1387)

```powershell
node tools/bench/run-bench.mjs --label application-net11 --site release/wwwroot `
    --suite application --runs 3 --compression br `
    --output measurements/application-net11.md
```

The normal `/bench` route and the default CLI suite still run the five existing
hot paths. `--suite application` requests `/bench?suite=application` and installs
an explicit harness marker in each fresh context. Before any Bank API is called,
the application bridge requires that marker, WebDriver automation, a loopback
hostname, and **no existing IndexedDB database**. It refuses existing Bank data
even in an automated local context. This is an accidental-use guard, not an
authentication mechanism. Never run this suite with a real user profile.

The suite uses the production service/interop/IndexedDB paths and appends
synthetic rows. The runner issues no explicit clear/delete operation. Production
Bank reads retain their normal malformed-record cleanup behavior; the fresh
context guard is required before any Bank read too. Each context is discarded
after the run. Appending is deliberate: repeated measured imports
must preserve existing rows, just as the real import contract does.

| Workload | Input and timing boundary |
| --- | --- |
| `description-first-load` | Fresh `DescriptionService`, three HTTP/JSON loads and first Tackle/Overgrow/Master Ball queries. Service caches start empty; HTTP/server cache and compression follow harness policy. |
| `bank-add-range` | 1,000 fixed PK9 records; stored-data extraction, Base64, source-generated JSON, Blazor interop, and one committed IndexedDB transaction. |
| `bank-json-import` | Fixed synthetic 1,000-record JSON export; byte-array interop, JS decoding/parsing, and one committed transaction. |
| `bank-read` | All 8,000 synthetic rows, including JSON/Base64/PKM rehydration through `BankService`. |
| `generic-zip-load` / `manic-load` | Production save loader, wrapper detection, and parsing of a loadable synthetic Gen 7 save. |
| `generic-zip-export` / `manic-export` | Production archive writer replacing edited save bytes while retaining metadata, paths, and timestamps. |

There is one warm-up per workload, then three measured iterations (five for each
archive workload). Bank starts empty: warm-up plus measured add-range calls
produce 4,000 rows; warm-up plus measured JSON imports produce another 4,000.
The initial database/module open is outside timing. Verification reads happen
between iterations and can influence subsequent GC/cache state; no forced GC is
used. These are representative boundary workloads, not isolated engine timings.

Every Bank step verifies row count, distinct IDs, all Pokémon bytes, tag/source,
and imported timestamps. The real export path is checked outside the timed
operations. Archive export checks edited bytes, reload/edited money, wrapper
kind, every entry/path, ZIP clock timestamps, metadata, and unchanged input
buffers. ZIP timestamps have no timezone offset. The synthetic save initializes
the footer marker omitted by PKHeX.Core 26.10.18's blank constructor; production
loading/export code is unchanged. Fixtures are loadable test data, not playable
game progress. Fixture SHA-256 values and Bank JSON length are retained in raw
reports to validate matched comparisons.

Application diagnostics are separate fields in each workload result:

- `ManagedAllocatedBytes`: sum of process-wide allocation-counter deltas around
  timed operations, after probing that a known allocation advances the counter.
  Null means unavailable/failed calibration. The precise reads occur outside the
  stopwatch. They include managed harness/other managed activity and exclude
  JavaScript/native allocations; dividing by iterations gives a per-call estimate.
- `CollectionsByGeneration`: runtime-reported process-wide collection-count
  deltas around timed operations. These counts are not GC pause durations.
- `ManagedHeapBeforeBytes` / `ManagedHeapAfterBytes`: `GC.GetTotalMemory(false)`
  snapshots before/after the measured batch, including validation activity. They
  exclude fragmentation and do not force a collection. They are not peak or
  retained-memory measurements and need not match allocation deltas.
- `MaxEventLoopDelayMs` / `EventLoopSamples`: maximum lateness of a 16 ms JS timer
  during the whole measured batch, including validation and counter overhead.
  A batch that blocks the event loop can produce a large delay with few samples.
  This is an instrumentation-dependent scheduling diagnostic, not scrolling,
  interaction latency, or a per-operation responsiveness guarantee.

Total browser/WASM/JS/native peak memory is **not measured** by these APIs.
Use separate profiling passes for that question; do not infer a memory improvement
from one heap snapshot, a zero collection count, or managed-only import costs.
References: [process allocation counter](https://learn.microsoft.com/dotnet/api/system.gc.gettotalallocatedbytes),
[managed heap snapshots](https://learn.microsoft.com/en-us/dotnet/api/system.gc.gettotalmemory).

## Focused Bank suites

```powershell
node tools/bench/run-bench.mjs --label bank --site release/wwwroot --suite bank --runs 3 --compression br
node tools/bench/run-bench.mjs --label bank-ui --site release/wwwroot --suite bank-ui --runs 3 --compression br
```

`bank` runs the application's add-range, JSON import and 8,000-row read workloads,
with the same warm-up, fixtures, counters and data verification. It skips
description/archive work to isolate Bank comparisons. The full application and
default hot-path suites retain their existing workload definitions.

`bank-ui` uses the production Bank component with 8,000 synthetic imported rows.
It checks 20/100-card pagination, exact nickname filtering, selection across
pages, 60-frame programmatic scrolling, and unchanged complete export hashes.
It records attached Bank element counts, CDP DOM/JS-heap snapshots, every frame
interval, and interaction timings including Playwright wait/observation overhead.
Snapshots are not total or peak memory; scrolling is headless/programmatic,
with no loaded save, touch/drag, Safari or mobile coverage. The fixture uses the
diagnostic layout at 1280×720, not the full save/editor layout. Navigation to
cards includes fixture seeding and bootstrap, not isolated Bank-opening time.

Both suites require the same initially empty marked automated loopback context
as `application`. They refuse existing IndexedDB databases before seeding or
mounting Bank. Never use an existing user profile. Each fresh context is discarded
after observations; there is no clear-site-data operation.

[Bank UTF-8 read observations and decision](../../docs/BANK_READ_PERFORMANCE.md)
record the .NET 11 control/refactor comparison and remaining profiling gaps.

## Slot display cost (#1476)

Use `--suite slots` for matched Chromium runs with display reuse disabled
and enabled. A fresh page with the isolation guard loads two populated boxes
in a synthetic Scarlet save. The production storage component handles clicks
and box navigation. The harness also applies a sprite change and an in-place
slot edit, a box swap and a party reorder through the same refresh service. Each measurement runs from a
programmatic click through two animation frames. The viewports simulate
desktop and mobile layout. They do not simulate mobile processors.

The benchmark records actual fresh display analyses, managed allocations,
snapshot sizes, slot renders and refresh events. It measures the allocation for an equivalent copy of
the current cache with the same capacity to estimate retained bookkeeping
and array overhead. It shares the trainer string and save reference and
excludes unused growth buffers. A separate measurement records allocations
during 100 repeated hits on an already materialized Pokémon. Only the slot
display and box button use this cache. Full reports and edits bypass it.

In [the initial two-box run](https://github.com/codemonkey85/PKMDS-Blazor/actions/runs/52208396412)
before adding party slots, selection, sprite changes and revisiting the first
box each went from 90 analyses to zero. A one-slot edit went from 90 to one.
At 1280 pixels, selection took 100 ms without reuse and about 53 ms with
reuse. These are single samples and frame scheduling adds noise. The 60
snapshots held 20,640 bytes. A cache copy allocated 24,888 bytes including
bookkeeping. A hundred hits allocated 44,800 transient bytes.

### Scoped refresh measurements (#1477)

These [before](https://github.com/codemonkey85/PKMDS-Blazor/actions/runs/52209781675)
and [after](https://github.com/codemonkey85/PKMDS-Blazor/actions/runs/52210783306)
Chromium samples held the cache enabled, populated two boxes and two party
slots, and counted actual slot Razor executions including image callbacks.
Both runs completed the browser workload before a later test assertion failed.
Durations include two animation frames. They are single observations on
different CI runners and should not be used as latency thresholds.

| Action | 1280 renders | 1280 ms | 390 renders | 390 ms |
| --- | ---: | ---: | ---: | ---: |
| select | 42 → 1 | 47.9 → 31.5 | 42 → 1 | 45.8 → 33.2 |
| sprites | 64 → 64 | 62.6 → 50.0 | 74 → 64 | 63.6 → 47.2 |
| edit | 52 → 0 | 47.9 → 38.9 | 42 → 0 | 54.6 → 42.1 |
| swap | 44 → 2 | 45.9 → 33.2 | 44 → 2 | 49.8 → 33.3 |
| party | 44 → 2 | 47.1 → 33.3 | 44 → 2 | 36.4 → 33.4 |
| next | 44 → 2 | 53.7 → 38.4 | 44 → 2 | 55.8 → 34.2 |
| revisit | 44 → 2 | 49.8 → 33.3 | 44 → 2 | 50.1 → 33.3 |

The edit changed experience without changing the displayed indicators. It
still required one fresh analysis. The two boxes use similar sprites so only
two visible slots changed on navigation. Swapping or reordering went from
two app-wide events to zero. Selection and sprites each have a separate
notification. The suite checks scope and analysis counts on every run.

## Description and browser-memory profiling

```powershell
node tools/bench/run-bench.mjs --label descriptions --site release/wwwroot --suite descriptions --runs 3 --compression br
node tools/bench/calibrate-memory.mjs measurements/new-calibration.trace.json > measurements/new-calibration.json
node tools/bench/run-bench.mjs --label memory --site release/wwwroot --suite bank-ui --runs 3 --compression br --memory-sampling-ms 250
```

`descriptions` uses fresh production service instances for moves, abilities,
items, normalized item lookup and combined loading, retaining input/output
fingerprints. It uses the fresh-context guard and no Bank API. Completed results
from invocations rejected for browser asset failures are retained separately as
`FailedObservation`; they are never reclassified as successful runs.

Memory tracing is opt-in (100–5000 ms requested interval), Chromium-only and a
separate diagnostic pass. It records filtered background memory-infra dumps,
every reported process counter and a uniquely named raw trace. Incomplete/lost
captures fail. It never forces GC or adds allocator sizes to process totals.
Summed private process footprint is not exact resident/total browser peak memory;
missing counters remain unavailable. Traced timings include profiler overhead.
Calibration detects a touched 32 MiB renderer allocation without claiming exact
attribution. Use a new trace path; prior files cannot be overwritten.

[Description and memory findings](../../docs/DESCRIPTION_MEMORY_PROFILING.md)
record buffer/completion-turn tuning, the historical request-abort signal, failed
experiments, sampled memory observations and remaining #1387 gaps.
# Crypto bridge verification and worker prototype

The `crypto` suite runs known answers through the published app's configured
.NET providers and normal Blazor interop, using a fresh guarded loopback context:

```sh
node tools/bench/run-bench.mjs --label crypto --site release/wwwroot --suite crypto --runs 1 --compression br
```

It checks NIST AES-128 ECB/CBC encryption and decryption and RFC 1321 MD5
empty/short/multi-block inputs. Its `Fixtures` contain the verified results;
`Results` is empty because these are correctness checks, not speed measurements.
It does not touch Bank, backups or user saves. CI runs this after publishing.

The separate [legalization worker prototype](../legalization-worker/README.md)
uses its own host, runner and output files. It is not part of the production
site. See the [worker investigation](../../docs/LEGALIZATION_WORKER_PROTOTYPE.md)
for cost, cancellation and integration limits.

### Release probes (#1481)

The Build and Test workflow runs `release-loopback.mjs` in disposable Chromium
and WebKit contexts. Two different worker stamps use the same published files
on one loopback origin. A generated Gen 7 save stays open with an edited money
value while the candidate installs. The check applies the update via Reload,
checks offline boot and the controller cache lease, and compares synthetic
Bank and backup records. A separate fresh install runs for each browser.
The second tab keeps the old lease across explicit reload. A request from it
must leave the old cache intact. After closing that tab, the offline reload
must retain just the current release and one document lease and retire the
synthetic legacy sprite cache. See the `release-probes` artifact for storage
snapshots, response metadata and failure screenshots.

This exercises the client contract. It cannot validate live CDN propagation,
a change between different binaries or iOS home-screen installation. For the
device pass, install staging on iPhone and iPad in Safari, open only a synthetic
fixture and edit Money. Confirm that an available update leaves the input
intact until you explicitly reload. Save any changes you want to keep before
reloading. Check Bank and backup records and relaunch in airplane mode.
