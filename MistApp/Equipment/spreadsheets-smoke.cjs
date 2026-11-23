// Author: AAmistAI
const { chromium } = require('playwright');
const fs = require('fs');
const path = require('path');
const assert = require('node:assert/strict');
const { installPromptBridge } = require('./prompt-menu-smoke.cjs');
(async () => {
    const browser = await chromium.launch({ headless: true, channel: 'msedge' });
    try {
        const page = await browser.newPage();
        await installPromptBridge(page);
        const errors = []; page.on('pageerror', e => errors.push(e.message));
        await page.route('https://mist-spreadsheets.local/**', route => {
            const relative = new URL(route.request().url()).pathname.slice(1);
            const file = path.resolve(__dirname, '../WebContent', relative);
            const contentType = file.endsWith('.js') ? 'text/javascript' : file.endsWith('.css') ? 'text/css' : 'text/html';
            return route.fulfill({ body: fs.readFileSync(file), contentType });
        });
        await page.addInitScript(() => {
            window.messages = []; window.bridgeListeners = [];
            window.chrome = { webview: {
                addEventListener: (_, fn) => window.bridgeListeners.push(fn),
                postMessage: data => {
                    window.messages.push(data);
                    if (data.kind === 'ready') setTimeout(() => window.bridgeListeners.forEach(fn => fn({ data: {
                        kind: 'load', theme: {}, snapshot: {
                            id: 'test', name: 'Gear budget', sheetOrder: ['tab'],
                            styles: { heading: { ff: 'Arial', fs: 18, bl: 1 } },
                            sheets: { tab: { id: 'tab', name: 'Armour', rowCount: 1000, columnCount: 26,
                                cellData: { 0: { 0: { v: 'Moonstone', t: 1, s: 'heading' } } } } }
                        }
                    } })), 0);
                }
            } };
        });
        await page.goto('https://mist-spreadsheets.local/Spreadsheets/index.html');
        await page.waitForFunction(() => !document.getElementById('save').disabled);
        const canvas = page.locator('canvas[id^="univer-sheet-main-canvas_"]');
        await canvas.click({ button: 'right', position: { x: 88, y: 30 } });
        await page.getByText('Copy for Prompt', { exact: true }).click();
        const prompt = await page.evaluate(() => window.messages.find(m => m.kind === 'mist.copyForPrompt'));
        assert.deepEqual(Object.fromEntries(prompt.fields), {
            Control: 'Spreadsheet grid', Sheet: 'Armour', Selection: 'A1', A1: 'Moonstone'
        });
        await page.locator('#name').fill('Changed title');
        await page.locator('#save').click();
        const saved = await page.evaluate(() => window.messages.find(m => m.kind === 'save'));
        assert.equal(saved.name, 'Changed title');
        assert.equal(saved.snapshot.sheets.tab.cellData[0][0].v, 'Moonstone');
        assert.equal(saved.snapshot.styles.heading.ff, 'Arial');
        await page.evaluate(() => window.bridgeListeners.forEach(fn => fn({ data: { kind: 'saved', dirty: false } })));
        await page.locator('#export').click();
        const exported = await page.evaluate(() => window.messages.find(m => m.kind === 'export'));
        assert.equal(exported.snapshot.name, 'Changed title');
        assert.equal(exported.snapshot.styles.heading.bl, 1);
        const before = await page.evaluate(() => window.messages.filter(m => m.kind === 'save').length);
        await canvas.click({ position: { x: 100, y: 40 } });
        await page.keyboard.press('F2');
        await page.keyboard.type(' autosave cell', { delay: 60 });
        await page.waitForTimeout(1700);
        assert.equal(await page.evaluate(() => window.messages.filter(m => m.kind === 'save').length), before, 'Must not save while the cell editor is active');
        await page.keyboard.press('Enter');
        await page.waitForFunction(count => window.messages.filter(m => m.kind === 'save').length > count, before);
        const automatic = await page.evaluate(() => window.messages.filter(m => m.kind === 'save').at(-1));
        assert.ok(JSON.stringify(automatic.snapshot.sheets.tab.cellData).includes('autosave cell'), 'Auto-save must include the committed cell text');
        assert.deepEqual(errors, []);
        console.log('PASS: Univer startup, native save/export, formatting, rename, no save during cell editing, auto-save after Enter');
    } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
