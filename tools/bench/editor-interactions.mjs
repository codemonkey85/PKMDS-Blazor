import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
import {chromium, webkit} from 'playwright';
import {session} from './release-browser.mjs';

const typical = 'Pikachu\nAbility: Static\n- Thunderbolt';
const difficult = 'Latios @ Life Orb\nAbility: Levitate\nTimid Nature\n- Draco Meteor\n- Psychic';

// Measure the real dialog and box, including rendering and JS interop. Send
// a keyboard event from outside the page so a blocked main thread delays it.
async function observe(page, start, label, cancel = false) {
    await start.evaluate((button, cancel) => {
        const started = performance.now();
        const data = window.observation = {started, gap: 0, cancel: null, ack: null, items: []};
        // Measure rendered item boundaries, including UI overhead. A mutation
        // callback can cancel at the transition before the next timer resumes.
        let previous = null;
        const observer = new MutationObserver(() => {
            const current = document.querySelector('[data-completed]')?.dataset.completed;
            if (current == null && data.cancel !== null && data.stopped == null) {
                data.stopped = performance.now();
            }
            if (current == null || current === previous) return;
            previous = current;
            const now = performance.now();
            data.items.push(now - started);
            if (cancel === 'between' && current === '1' && data.cancel === null) {
                data.cancel = now;
                document.querySelector('[title="Cancel legalization"]').click();
            }
        });
        observer.observe(document.body, {subtree: true, childList: true, attributes: true,
            attributeFilter: ['data-completed']});
        data.disconnect = () => observer.disconnect();
        let last = started;
        function frame() {
            const now = performance.now();
            data.gap = Math.max(data.gap, now - last);
            last = now;
            if (data.done) return;
            const stop = document.querySelector('[title="Cancel legalization"]');
            if (cancel === true && stop && data.cancel === null && now - started >= 60) {
                data.cancel = now;
                stop.click();
            } else if (data.cancel !== null && data.ack === null &&
                (!stop || stop.disabled || document.querySelector('[data-cancelling="true"]'))) data.ack = now;
            requestAnimationFrame(frame);
        }
        requestAnimationFrame(frame);
        button.click();
    }, cancel);
    // Send during the operation after its initial yield.
    await new Promise(resolve => setTimeout(resolve, 16));
    const sent = performance.now();
    await page.keyboard.press('Shift');
    const inputRoundTrip = performance.now() - sent;
    if (label.startsWith('box')) {
        // Wait for completion even if a fast job finished before the first frame.
        const message = cancel === 'between' ? /Legalization cancelled \(1\// :
            cancel ? /Legalization cancelled/ : /Processed \d+ Pokémon/;
        await page.getByText(message).first().waitFor();
        await page.locator('[title="Cancel legalization"]').waitFor({state: 'detached'});
        if (cancel) await start.waitFor();
    } else {
        await page.getByText('Import Target', {exact: true}).first().waitFor();
    }
    const result = await page.evaluate(async () => {
        const data = window.observation;
        const end = performance.now();
        await new Promise(resolve => requestAnimationFrame(resolve));
        data.done = true;
        data.disconnect();
        return {total: end - data.started, maxFrameGap: data.gap,
            itemMs: data.items.map((time, i) => (data.items[i + 1] ?? end - data.started) - time),
            cancelAck: data.ack === null ? null : data.ack - data.cancel,
            cancelStop: data.stopped == null ? null : data.stopped - data.cancel};
    });
    if (cancel) assert.ok(result.cancelStop !== null && result.cancelAck !== null);
    if (label === 'box-complete') {
        assert.equal(result.itemMs.length, 3);
        result.maxObservedOverrunMs = Math.max(0, ...result.itemMs.map(ms => ms - 3000));
    }
    console.log('Editor observation', JSON.stringify({label, inputRoundTrip, ...result}));
    return {label, inputRoundTrip, ...result};
}

export async function interactions(origin) {
    assert.match(origin, /^http:\/\/127\.0\.0\.1:\d+$/);
    const fixture = JSON.parse(await readFile('measurements/smoke-fixture.json', 'utf8'));
    for (const engine of [chromium, webkit]) {
        await session(engine, origin, 'editor', async (page, report) => {
            report.samples = [];
            report.viewport = {width: engine === webkit ? 390 : 1280, height: 844};
            await page.setViewportSize(report.viewport);
            await page.context().setOffline(true);
            async function load() {
                await page.reload({waitUntil: 'domcontentloaded'});
                await page.locator('.welcome-empty-state input[type=file]').first().setInputFiles({
                    name: 'main', mimeType: 'application/octet-stream', buffer: Buffer.from(fixture.editor, 'base64')
                });
                await page.locator('.storage-box .square-slot[title="Latios"]').first().waitFor();
            }
            await load();
            for (const [label, text] of [['typical', typical], ['latios', difficult],
                ['multi', [typical, difficult, typical].join('\n\n')]]) {
                await page.getByRole('button', {name: 'Import from Showdown', exact: true}).first().click();
                const input = page.getByRole('textbox', {name: 'Showdown text or PokePaste URL'}).first();
                await input.fill(text);
                await input.press('Tab');
                const parse = page.getByRole('button', {name: 'Parse', exact: true});
                await page.waitForFunction(() => [...document.querySelectorAll('button')].some(
                    button => button.textContent.trim() === 'Parse' && !button.disabled));
                report.samples.push(await observe(page, parse, label));
                await page.getByRole('button', {name: 'Cancel', exact: true}).last().click();
                await input.waitFor({state: 'detached'});
            }
            const legalize = page.locator('button[title^="Legalize "]:enabled').first();
            report.samples.push(await observe(page, legalize, 'box-cancel', true));
            await load();
            report.samples.push(await observe(page, legalize, 'box-complete'));
            await load();
            report.samples.push(await observe(page, legalize, 'box-between', 'between'));
        });
    }
}
