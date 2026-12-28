import {execFileSync} from 'node:child_process';
import {pathToFileURL} from 'node:url';

// Mirror main.yml's push exclusions. A docs-only push has no successor
// deployment, so it must not invalidate an otherwise current artifact.
function ignored(path) {
    return typeof path === 'string' && (
        /\.(md|ps1|yml)$/.test(path) ||
        /(^|\/)\.(gitignore|gitattributes)$/.test(path) ||
        /^TestFiles\/[^/]+$/.test(path) ||
        ['.editorconfig', 'tools/staging-brotli.mjs', 'tools/tests/staging-brotli.test.mjs'].includes(path)
    );
}

export function checkRelease(sha, api) {
    const head = api('commits/main').sha;
    if (!/^[a-f0-9]{40}$/.test(sha) || !/^[a-f0-9]{40}$/.test(head)) throw new Error('Missing release identity');
    if (head === sha) return;

    // Pin the comparison to the observed tip. GitHub only returns the first
    // 300 files. Fail closed when the list may be truncated or main diverged.
    const diff = api('compare/' + sha + '...' + head + '?per_page=1');
    if (diff.status !== 'ahead' || diff.merge_base_commit?.sha !== sha ||
        !Array.isArray(diff.files) || diff.files.length >= 300 ||
        !diff.files.every(file => ignored(file.filename) &&
            (file.status !== 'renamed' || ignored(file.previous_filename)))) {
        throw new Error('Release superseded or comparison incomplete. Check the latest main deployment.');
    }
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    checkRelease(process.env.GITHUB_SHA, path => JSON.parse(execFileSync('gh',
        ['api', 'repos/' + process.env.GITHUB_REPOSITORY + '/' + path],
        {encoding: 'utf8', maxBuffer: 16 * 1024 * 1024})));
}
