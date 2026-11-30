import assert from 'node:assert/strict';
import test from 'node:test';
import action from '../../.github/actions/wait-for-pages-artifact/wait.cjs';

const {waitForArtifact} = action;
const artifact = {name: 'github-pages-2', databaseId: '15423902786'};
const token = `header.${Buffer.from(JSON.stringify({scp: 'Other.Scope Actions.Results:run:job'})).toString('base64url')}.signature`;
const env = {
    INPUT_NAME: artifact.name,
    'INPUT_ARTIFACT-ID': artifact.databaseId,
    ACTIONS_RUNTIME_TOKEN: token,
    ACTIONS_RESULTS_URL: 'https://results.example/',
};

test('checks the same artifact listing as deploy-pages and does not wait when ready', async () => {
    await waitForArtifact(env, {
        request: async (url, options) => {
            assert.equal(url.href, 'https://results.example/twirp/github.actions.results.api.v1.ArtifactService/ListArtifacts');
            assert.equal(options.method, 'POST');
            assert.equal(options.headers.Authorization, `Bearer ${token}`);
            assert.equal(options.redirect, 'error');
            assert.deepEqual(JSON.parse(options.body), {workflow_run_backend_id: 'run', workflow_job_run_backend_id: 'job'});
            return Response.json({artifacts: [artifact]});
        },
        sleep: () => assert.fail('Ready artifact should not wait.'),
        log: () => {},
    });
});

test('retries an empty listing and ignores artifacts from another attempt', async () => {
    const results = [{}, {artifacts: [{name: 'github-pages-1', databaseId: '123'}]}, {
        artifacts: [{name: artifact.name, database_id: artifact.databaseId}],
    }];
    const waits = [];
    await waitForArtifact(env, {
        request: async () => Response.json(results.shift()),
        sleep: async ms => waits.push(ms),
        log: () => {},
    });
    assert.deepEqual(waits, [1_000, 2_000]);
    assert.equal(results.length, 0);
});

test('fails after a bounded wait if the artifact never becomes visible', async () => {
    let requests = 0;
    const waits = [];
    await assert.rejects(waitForArtifact(env, {
        request: async () => {
            requests++;
            return Response.json({artifacts: []});
        },
        sleep: async ms => waits.push(ms),
        log: () => {},
    }), /still missing from Actions Results after 8 checks/);
    assert.equal(requests, 8);
    assert.equal(waits.reduce((sum, ms) => sum + ms, 0), 60_000);
});

test('fails on duplicate names, a wrong artifact ID, or a rejected listing request', async () => {
    for (const [response, message] of [
        [Response.json({artifacts: [artifact, artifact]}), /ambiguous or unexpected artifact/],
        [Response.json({artifacts: [{...artifact, databaseId: '123'}]}), /ambiguous or unexpected artifact/],
        [new Response(null, {status: 401}), /HTTP 401/],
    ]) {
        await assert.rejects(waitForArtifact(env, {
            request: async () => response,
            sleep: () => assert.fail('A non-visibility error should not wait.'),
        }), message);
    }
});
