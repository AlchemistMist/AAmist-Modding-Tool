// Author: AAmistAI
import { createUniver, LocaleType, mergeLocales } from '@univerjs/presets';
import { UniverSheetsCorePreset } from '@univerjs/preset-sheets-core';
import enUS from '@univerjs/preset-sheets-core/locales/en-US';
import '@univerjs/preset-sheets-core/lib/index.css';
import { createAutosave } from './spreadsheet-autosave.mjs';
import { installSheetPromptContext } from './sheet-prompt-context.mjs';

const status = document.getElementById('status');
const name = document.getElementById('name');
const send = data => window.chrome.webview.postMessage(data);
let workbook, api, loading = true;
const save = document.getElementById('save');
const autosave = createAutosave({
    capture: () => workbook && name.value.trim() ? { kind: 'save', name: name.value, snapshot: workbook.save() } : null,
    send,
    notify: (text, busy) => { status.textContent = text; save.disabled = busy; },
    onDirty: () => send({ kind: 'dirty' }),
    idle: callback => window.requestIdleCallback(callback, { timeout: 1000 }),
    cancelIdle: handle => window.cancelIdleCallback(handle)
});
window.chrome.webview.addEventListener('message', event => {
    const data = event.data;
    try {
        if (data.kind === 'load') {
            for (const [key, value] of Object.entries(data.theme)) document.documentElement.style.setProperty('--' + key, value);
            ({ univerAPI: api } = createUniver({ locale: LocaleType.EN_US, locales: { [LocaleType.EN_US]: mergeLocales(enUS) }, darkMode: true, presets: [UniverSheetsCorePreset({ container: 'sheet' })] }));
            workbook = api.createWorkbook(data.snapshot || {});
            installSheetPromptContext(api, workbook);
            name.value = data.snapshot?.name || 'Untitled workbook';
            // Ignore document-editor keystrokes and view-only commands. Cell values are
            // committed through sheet mutations; formatting and tab edits count too.
            api.addEvent(api.Event.CommandExecuted, command => {
                if (!loading && command.type === api.Enum.CommandType.MUTATION && command.id.startsWith('sheet.')) markDirty();
            });
            api.addEvent(api.Event.SheetEditStarted, () => autosave.setEditing(true));
            api.addEvent(api.Event.SheetEditEnded, event => {
                if (event.isConfirm) markDirty();
                autosave.setEditing(false);
            });
            loading = false;
            if (!data.snapshot) markDirty(); else status.textContent = 'Saved locally';
            save.disabled = false;
        } else if (data.kind === 'saved') {
            autosave.saved(data.dirty);
        } else if (data.kind === 'error') {
            autosave.failed(data.error);
        }
    } catch (error) { status.textContent = 'Spreadsheet failed: ' + error.message; }
});
function markDirty() { autosave.changed(); }
name.addEventListener('input', markDirty);
save.onclick = () => autosave.flush();
document.getElementById('export').onclick = () => {
    if (!workbook) return;
    const snapshot = workbook.save(); snapshot.name = name.value;
    send({ kind: 'export', snapshot });
};
send({ kind: 'ready' });
