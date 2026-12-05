// Author: AAmistAI
const test = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');

const web = path.resolve(__dirname, '../WebContent');
const script = fs.readFileSync(path.join(web, 'web-language.js'), 'utf8');

function i18n(language, document) {
    const sandbox = { mistAppLanguage: language, document };
    vm.runInNewContext(script, sandbox);
    return sandbox.mistWebText;
}

test('the app locale selects translated web messages without changing their arguments', () => {
    const key = 'ArmourWeb.DraftNameTooltip';
    assert.equal(i18n('en').format(key, '', 'plate_01'), 'Draft: plate_01');
    assert.equal(i18n('fr').format(key, '', 'plate_01'), 'Brouillon : plate_01');
    assert.equal(i18n('de').format(key, '', 'plate_01'), 'Entwurf: plate_01');
    assert.equal(i18n('es').locale, 'en');
    assert.equal(i18n('de').format('not-in-catalogue', 'English {0}', 'fallback'), 'English fallback');
});

test('static labels translate without translating user data or replacing later status text', () => {
    const node = (textContent, attributes) => ({
        textContent, getAttribute: key => attributes[key],
        setAttribute: (key, value) => { attributes[key] = value; }
    });
    const status = node('Loading...', { 'data-mist-ui': 'SpreadsheetWeb.Loading' });
    const input = node('', { 'aria-label': 'Workbook name', 'data-mist-aria-label': 'SpreadsheetWeb.WorkbookName' });
    input.value = 'Craft list';
    const document = {
        addEventListener: () => {},
        documentElement: {},
        querySelectorAll: query => query === '[data-mist-ui]' ? [status]
            : query === '[data-mist-aria-label]' ? [input] : []
    };
    const language = i18n('fr', document);
    language.apply();
    assert.equal(document.documentElement.lang, 'fr');
    assert.equal(status.textContent, 'Chargement…');
    assert.equal(input.getAttribute('aria-label'), 'Nom du classeur');
    assert.equal(input.value, 'Craft list');
    status.textContent = 'A later status';
    language.apply();
    assert.equal(status.textContent, 'A later status');
});

test('all shipped web panel resource keys and format placeholders are present in every language', () => {
    const catalogue = JSON.parse(script.match(/const messages = (\{[\s\S]+?\});\r?\n    const locale/)[1]);
    const en = Object.keys(catalogue.en).sort();
    const placeholders = text => [...text.matchAll(/\{\d+\}/g)].map(match => match[0]).sort();
    for (const [language, messages] of Object.entries(catalogue)) {
        assert.deepEqual(Object.keys(messages).sort(), en, language);
        for (const key of en) {
            assert.ok(messages[key].trim(), language + ': ' + key);
            assert.deepEqual(placeholders(messages[key]), placeholders(catalogue.en[key]), language + ': ' + key);
        }
    }
    const panelScripts = [
        'Equipment/set-preview.html', 'Equipment/viewer.html', 'Equipment/sheet.html', 'Spreadsheets/index.html',
        'Equipment/set-preview.js', 'Equipment/viewer.js', 'Equipment/asset-image-dialog.js', 'prompt-context.js'
    ].map(file => path.join(web, file));
    const sourceScripts = ['sheet.js', 'spreadsheets.js', 'sheet-prompt-context.mjs', 'spreadsheet-autosave.mjs']
        .map(file => path.join(__dirname, file));
    for (const file of [...panelScripts, ...sourceScripts]) {
        const text = fs.readFileSync(file, 'utf8');
        for (const [, key] of text.matchAll(/(?:data-mist-(?:ui|title|aria-label|placeholder)=|\bt\()"([A-Z][\w.]+)"/g))
            assert.ok(Object.hasOwn(catalogue.en, key), file + ': ' + key);
    }
});
