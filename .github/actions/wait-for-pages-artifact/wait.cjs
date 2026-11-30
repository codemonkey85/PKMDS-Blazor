const {setTimeout: delay} = require('node:timers/promises');

const retryDelays = [1_000, 2_000, 4_000, 8_000, 15_000, 15_000, 15_000];

function backendIds(token) {
    const parts = token?.split('.');
    if (parts?.length !== 3) throw new Error('Missing or invalid Actions runtime token.');

    let scope;
    try {
        ({scp: scope} = JSON.parse(Buffer.from(parts[1], 'base64url').toString('utf8')));
    } catch {
        throw new Error('Invalid Actions runtime token payload.');
    }

    const resultsScope = typeof scope === 'string' && scope.split(' ').find(value => value.startsWith('Actions.Results:'));
    const [, workflowRunBackendId, workflowJobRunBackendId] = resultsScope ? resultsScope.split(':') : [];
    if (!workflowRunBackendId || !workflowJobRunBackendId) throw new Error('Missing Actions Results scope.');
    return {workflow_run_backend_id: workflowRunBackendId, workflow_job_run_backend_id: workflowJobRunBackendId};
}

async function waitForArtifact(env, {request = fetch, sleep = delay, log = console.log} = {}) {
    const name = env.INPUT_NAME;
    const artifactId = env['INPUT_ARTIFACT-ID'];
    if (!name || !/^[1-9]\d*$/.test(artifactId ?? '')) throw new Error('Expected an uploaded Pages artifact name and ID.');

    // Check the same unfiltered Actions Results list as deploy-pages, not the REST artifacts list.
    // Drop this step once deploy-pages retries discovery or accepts an artifact ID.
    // https://github.com/actions/deploy-pages/issues/451
    const token = env.ACTIONS_RUNTIME_TOKEN;
    const body = JSON.stringify(backendIds(token));
    const endpoint = new URL('/twirp/github.actions.results.api.v1.ArtifactService/ListArtifacts', env.ACTIONS_RESULTS_URL);
    if (endpoint.protocol !== 'https:') throw new Error('Expected an HTTPS Actions Results URL.');

    for (let attempt = 0; attempt <= retryDelays.length; attempt++) {
        const response = await request(endpoint, {
            method: 'POST',
            headers: {'Authorization': `Bearer ${token}`, 'Content-Type': 'application/json'},
            body,
            redirect: 'error',
            signal: AbortSignal.timeout(5_000),
        });
        if (!response.ok) throw new Error(`Actions Results artifact listing failed with HTTP ${response.status}.`);

        const {artifacts = []} = await response.json();
        const matches = artifacts.filter(artifact => artifact.name === name);
        if (matches.length > 0) {
            if (matches.length !== 1 || String(matches[0].databaseId ?? matches[0].database_id) !== artifactId) {
                throw new Error(`Actions Results listed an ambiguous or unexpected artifact for ${name} (expected ID ${artifactId}).`);
            }
            log(`Pages artifact ${name} (${artifactId}) is visible.`);
            return;
        }

        const backoff = retryDelays[attempt];
        if (backoff === undefined) break;
        log(`Pages artifact ${name} (${artifactId}) is not visible yet. Checking again in ${backoff / 1000}s.`);
        await sleep(backoff);
    }

    throw new Error(`Pages artifact ${name} (${artifactId}) was uploaded but is still missing from Actions Results after ${retryDelays.length + 1} checks.`);
}

module.exports = {waitForArtifact};

if (require.main === module) {
    waitForArtifact(process.env).catch(error => {
        console.error(error.message);
        process.exitCode = 1;
    });
}
