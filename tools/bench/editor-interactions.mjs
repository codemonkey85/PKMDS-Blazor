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
        const data = window.observation = {started, gap: 0, cancel: null, ack: null};
        let last = started;
        function frame() {
            const now = performance.now();
            data.gap = Math.max(data.gap, now - last);
            last = now;
            if (data.done) return;
            const stop = document.querySelector('[title="Cancel legalization"]');
            if (cancel && stop && data.cancel === null && now - started >= 60) {
                data.cancel = now;
                stop.click();
            }
            if (data.cancel !== null && data.ack === null &&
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
        await page.getByText(/(Legalization cancelled|Processed \d+ Pokémon)/).first().waitFor();
    } else {
        await page.getByText('Import Target', {exact: true}).first().waitFor();
    }
    const result = await page.evaluate(async () => {
        const data = window.observation;
        const end = performance.now();
        await new Promise(resolve => requestAnimationFrame(resolve));
        data.done = true;
        return {total: end - data.started, maxFrameGap: data.gap,
            cancelAck: data.ack === null ? null : data.ack - data.cancel,
            cancelStop: data.cancel === null ? null : end - data.cancel};
    });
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
        });
    }
}
