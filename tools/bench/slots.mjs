import assert from 'node:assert/strict';

// Both variants mount the real storage component and use Web's refresh service.
// Keep this workload fixed for comparisons with subsequent rendering changes.
export async function profileSlots(page, baseUrl, timeout) {
    const start = performance.now();
    const results = [];
    const observations = [];
    for (const [width, height] of [[1280, 720], [390, 844]]) {
        await page.setViewportSize({width, height});
        for (const cached of [false, true]) {
            await page.goto(baseUrl + '/bench/slots?Uncached=' + !cached, {waitUntil: 'load', timeout});
            await page.locator('#open, #bench-error').waitFor({timeout});
            if (await page.locator('#bench-error').count()) throw new Error(await page.textContent('#bench-error'));
            let previous = await page.textContent('#metrics');
            for (const [name, selector, expected] of [
                ['open', '#open', 32],
                ['select', '.storage-box .square-slot[title="Pikachu"]', 0],
                ['sprites', '#style', 0],
                ['edit', '#edit', 1],
                ['swap', '#swap', 2],
                ['party', '#party', 2],
                ['next', '[title="Next Box"]', 30],
                ['revisit', '[title="Previous Box"]', 0]
            ]) {
                await page.locator(selector).first().waitFor({timeout});
                const {elapsed, sample} = await page.evaluate(async selector => {
                    const frame = () => new Promise(resolve => requestAnimationFrame(resolve));
                    await frame();
                    const begin = performance.now();
                    document.querySelector(selector).click();
                    await frame();
                    await frame();
                    const elapsed = performance.now() - begin;
                    document.querySelector('#sample').click();
                    return {elapsed, sample: document.querySelector('#metrics').textContent};
                }, selector);
                const [analyses, entries, snapshots, allocated, box] = sample.split(',').map(Number);
                const delta = analyses - Number(previous.split(',')[0]);
                const bytes = allocated - Number(previous.split(',')[3]);
                const [renders, appEvents, boxEvents, partyEvents, selections, sprites] = sample.split(',').slice(6)
                    .map((value, i) => Number(value) - Number(previous.split(',')[i + 6]));
                previous = sample;
                if (cached) assert.equal(delta, expected, name + ' fresh slot analyses');
                assert.equal(appEvents, 0, name + ' triggered an app-wide refresh');
                if (name === 'select') {
                    assert.equal(sample.split(',')[5], '0');
                    assert.equal(selections, 1);
                    assert.ok(renders > 0 && renders < 30, 'Selection should not rebuild the box');
                }
                if (name === 'sprites') assert.equal(sprites, 1);
                if (name === 'party') assert.equal(boxEvents, 0);
                if (name === 'swap' || name === 'edit') assert.equal(partyEvents, 0);
                assert.equal(box, name === 'next' ? 1 : 0);
                const label = [width, cached ? 'cached' : 'fresh', name].join('-');
                const observation = {label, elapsed, renders, appEvents, boxEvents, partyEvents, selections, sprites, analyses: delta, entries, snapshots, allocated: bytes};
                console.log('Slot observation', JSON.stringify(observation));
                observations.push(observation);
                results.push({Name: label, Iterations: 1, OpsPerIteration: 1, TotalMs: elapsed, MeanMs: elapsed,
                    MinMs: elapsed, MaxMs: elapsed, StdDevMs: 0, ManagedAllocatedBytes: bytes});
            }
            if (cached) {
                await page.locator('#memory').click();
                const [copyBytes, hitBytes] = (await page.textContent('#footprint')).split(',').map(Number);
                assert.ok(copyBytes > 0 && hitBytes >= 0);
                console.log('Slot memory', {width, copyBytes, hitBytes});
                observations.push({width, copyBytes, bytesPerHundredHits: hitBytes});
            }
        }
    }
    return {Suite: 'slots', Results: results, UiObservations: observations, Date: new Date().toISOString(),
        UserAgent: await page.evaluate(() => navigator.userAgent), NavToBenchmarkDoneMs: performance.now() - start,
        Notes: 'Programmatic click through two animation frames in Chromium. Allocations include the whole managed UI and sampling. Snapshot bytes exclude dictionary overhead.'};
}
