# Permanent release staging

Azure Static Web Apps continues to serve per-PR previews. The release workflow
uses [staging](https://staging.pkmds.app) for the last check on a stable origin.
Treat this as a public test site. Use synthetic fixtures only.

## Deploy

- For an experiment, run **Deploy to GitHub Pages** on `main` with
  `staging_only` checked (the manual default). This skips Functions,
  production Pages and tagging. It replaces staging for all testers.
- A qualifying push to main builds the frontend once. The workflow records
  the commit, artifact ID, cache stamp and expected cache name. Both sites
  use the same Pages archive. The staging repository adds only the hosting
  metadata `CNAME` and `.nojekyll`. Never edit generated application files.
- Releases and staging experiments share a queue with up to 100 pending
  runs. Check for cancellations after a burst of merges. Staging, Pages
  and Functions each compare the release with main before deployment.
  Only a descendant differing exclusively in ignored paths can pass in
  place of an exact match. A divergent or possibly truncated comparison
  blocks deployment. Dispatch from current main if necessary.
- Avoid rerunning historical production workflows. GitHub reruns the original
  workflow revision, which can predate the Functions guard.
- For a release, the backward-compatible Functions deployment runs in
  parallel. Both its health probe and staging must succeed before production
  deployment. Production delivery and fresh browser checks run before tagging.
  A post-deployment failure needs intervention because the site is already live.

## Provisioning and costs

The public [generated repository](https://github.com/codemonkey85/PKMDS-Staging)
publishes `main:/` via GitHub Pages, while production uses the Pages deployment
action. Allow for different propagation times. Keep the staging repository
dedicated to generated files. Its write deploy key is the only cross-repository
credential. Store the private half in the source repository's `staging-pages`
environment as `STAGING_DEPLOY_KEY`, restricted to the main branch. To rotate,
add a new repository-scoped key, replace the environment secret, verify a
staging-only deployment, then retire the old key.

The baseline is a DNS-only CNAME from `staging.pkmds.app` to
`codemonkey85.github.io` with HTTPS enforced. Keep production DNS untouched
during experiments. The staging environment variable `STAGING_ENCODING` and
repository variable `PRODUCTION_ENCODING` independently select `br` for
proxied Brotli delivery or `gzip` for direct Pages delivery (the default).
Keep rules and routes scoped to each exact hostname. See the
[Brotli rollout and rollback](STAGING_BROTLI.md#deployment-and-rollback).
The workflow has no Cloudflare write credential.

Expected additional monthly cost is $0 with public repositories, standard
GitHub-hosted runners and Cloudflare Free. Watch staging history size, bandwidth
and build frequency. [Pages limits](https://docs.github.com/en/pages/getting-started-with-github-pages/github-pages-limits)
include a 1 GB site limit, a recommended 1 GB source repository limit,
100 GB/month soft bandwidth and a soft 10 builds/hour for branch deployment.
Check usage before expanding tests or changing plans.

## Repeating a measurement

Run **Measure current staging delivery** on main before and after an isolated
CDN change. Select the expected response for clients accepting Brotli and
gzip. This workflow uses the public staging tree with no deployment key or
publish step. Compare runs only when the recorded staging commit and cache
match. Delivery JSON counts actual wire body bytes for four assemblies.
Document Resource Timing in the browser reports includes headers in transfer
sizes and can miss worker-only requests. Compare response events separately
and do not infer duplicate transfers from cache hits. Welcome timings include
automation overhead and serve as a proxy for startup.

When both hosts have the same release, select `verify_production` for a
read-only production check using the published staging tree as the reference.
This uses `PRODUCTION_ENCODING` and ignores the staging encoding input.
Select `compare_installs` for a paired traffic comparison. Selecting both
runs both checks. Neither option writes to the hosted sites.

## Offline storage checks

The Actions summary and each browser report's `storage` array show the
cache names, entry counts, readable body bytes and unknown sizes in the
disposable profile. Compare the previous build, waiting update, explicit
reload with the second tab still open, and offline reload after closing it.
Fresh installs are also measured separately. Browser origin estimates can
include IndexedDB and browser overhead. Neither figure is a download size.

Two release caches are expected while the old tab is still open. The next
controlled load after that tab closes must leave one current app cache,
one live document lease and no `pokeapi-sprites-v1`. Unknown clients or
pending updates deliberately defer cleanup in real profiles. A retained
cache in a probe needs investigation. Check the worker state and leases
before changing cleanup rules. The current sprite cache is independent.

## Verification and recovery

1. Inspect the Actions summary and the staging and production probe artifacts.
   Compare cache identity, shell policy, WASM hashes, response encodings, cold
   and warm welcome times and any screenshots. During propagation, the probe
   retries the shell and HTML navigation checks for a limited time. It checks
   both `/` and `/index.html`, plus the unversioned app and Bank scripts.
   Check `updateResult` in the upgrade report if no waiting worker appears.
   Chromium and WebKit use disposable profiles. On staging
   they hold an unsaved Trainer edit across the push, check the normal update
   and compare synthetic Bank and backup records after an offline reload.
   A new repository containing only the hostname and optional `.nojekyll`
   can bootstrap once. A broken previous build fails the upgrade check.
2. On iPhone and iPad, add staging to the Home Screen from Safari. Use a
   synthetic save, Bank entry and backup. Edit Money and leave it unsaved.
   Deploy staging only, check the update prompt and verify the edit remains
   until explicit reload. Save anything worth keeping before reloading.
   Check both stored records, then quit and relaunch in airplane mode.
   Record the OS, device, cache version and outcome. Desktop WebKit does
   not cover installed iOS PWAs.
3. For a staging-only failure, production stays put. If the staged build is
   broken, restore the generated tree from the last successful staging commit
   in a new commit on the staging repository, preserving its CNAME. Verify
   HTTPS and the previous worker stamp. Rerun **all jobs** from current main
   to create a new stamp and exercise a real upgrade.
4. To undo a CDN experiment, revert the exact hostname's rules and routes,
   restore its previous proxy state and encoding expectation, and verify
   delivery again. Keep the origin hostname and browser storage intact.
5. To restore production, identify the last verified tag and its Pages
   artifact in Actions (retained seven days). Revert the offending source
   changes through a reviewed PR on main and let the full gate publish a
   fresh stamp. If staging is broken, restore it first. Confirm the Functions
   health check, production cache version, offline reload and existing
   storage. Never delete site storage to troubleshoot a stale release.
