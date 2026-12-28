import assert from 'node:assert/strict';
import {execFileSync} from 'node:child_process';
import {mkdir, readFile, writeFile} from 'node:fs/promises';
import {fresh, upgrade} from './release-browser.mjs';
import {releaseAt, verifyDelivery} from './release-delivery.mjs';

const target = process.argv[2];
assert.ok(['staging', 'production', 'measure-staging'].includes(target));
const staging = target !== 'production';
const origin = staging ? 'https://staging.pkmds.app' : 'https://pkmds.app';
const encoding = staging ? process.env.STAGING_ENCODING : process.env.PRODUCTION_ENCODING;
assert.ok(['gzip', 'br'].includes(encoding));
const release = await releaseAt('release/wwwroot');
const directory = 'measurements/release';
await mkdir(directory, {recursive: true});
const report = {origin, encoding, commit: process.env.GITHUB_SHA, cache: release.cache};
console.log('Checking', report);
await writeFile(process.env.GITHUB_STEP_SUMMARY, `\n${origin} expected cache \`${release.cache}\`\n`, {flag: 'a'});

function git(...args) {
    return execFileSync('git', ['-C', 'staging-repo', ...args], {encoding: 'utf8'}).trim();
}

async function deploy() {
    // Preserve the repository metadata and the staging-only hostname. Never
    // copy the source checkout, browser profile or fixtures into Pages.
    assert.equal((await readFile('staging-repo/CNAME', 'utf8')).trim(), 'staging.pkmds.app');
    execFileSync('rsync', ['-a', '--delete', '--exclude=/.git', '--exclude=/CNAME',
        'release/wwwroot/', 'staging-repo/']);
    await writeFile('staging-repo/.nojekyll', '');
    git('add', '-f', '--all');
    git('-c', 'user.name=github-actions[bot]', '-c', 'user.email=github-actions[bot]@users.noreply.github.com',
        'commit', '-m', `Stage ${report.commit} (${release.version})`);
    report.stagingCommit = git('rev-parse', 'HEAD');
    git('push', 'origin', 'HEAD:main');
    report.delivery = await verifyDelivery(origin, release, encoding);
}

try {
    if (target !== 'staging') {
        report.delivery = await verifyDelivery(origin, release, encoding);
    } else if (git('ls-tree', '--name-only', 'HEAD', 'service-worker.js')) {
        const previous = await releaseAt('staging-repo');
        report.previousCache = previous.cache;
        assert.notEqual(previous.cache, release.cache);
        const previousWorker = await readFile('staging-repo/service-worker.js', 'utf8');
        await upgrade(origin, release, deploy, previous.cache, !previousWorker.includes('PKMDS_DOCUMENT_LOADED'));
    } else {
        // Only a new repository with the hostname and no build may skip upgrade.
        assert.deepEqual(git('ls-tree', '--name-only', 'HEAD').split('\n')
            .filter(name => name !== '.nojekyll'), ['CNAME']);
        console.log('Initial staging deployment, no previous build');
        await deploy();
    }
    await fresh(origin, release);
} catch (error) {
    report.failure = String(error);
    throw error;
} finally {
    await writeFile(directory + '/delivery.json', JSON.stringify(report, null, 2));
}
