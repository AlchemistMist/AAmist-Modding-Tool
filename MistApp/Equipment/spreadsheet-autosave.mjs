// Author: AAmistAI
// Only capture a full snapshot after editing settles. Never overlap saves.
const t=(key,fallback,...values)=>globalThis.mistWebText?.format(key,fallback,...values)
 ?? fallback.replace(/\{(\d+)\}/g,(token,index)=>index<values.length?String(values[index]):token);
export function createAutosave({ capture, send, notify, onDirty, delay = 1200,
    now = () => performance.now(), later = setTimeout, cancel = clearTimeout,
    idle = callback => setTimeout(callback, 0), cancelIdle = clearTimeout }) {
    let version = 0, flight = null, dirty = false, paused = false, editing = false;
    let timer = null, idleTask = null, lastEdit = 0, manualQueued = false;
    function clear() {
        if (timer !== null) cancel(timer);
        if (idleTask !== null) cancelIdle(idleTask);
        timer = idleTask = null;
    }
    function schedule() {
        clear();
        if (!dirty || paused || flight !== null || editing) return;
        timer = later(() => {
            timer = null;
            idleTask = idle(() => { idleTask = null; flush(); });
        }, manualQueued ? 0 : Math.max(0, lastEdit + delay - now()));
    }
    function flush() {
        clear();
        if (flight !== null || editing) { manualQueued = true; return; }
        manualQueued = false;
        if (!dirty) return;
        try {
            const payload = capture();
            if (!payload) { notify(t("SpreadsheetWeb.NameRequiredToSave","Enter a workbook name to save"), false); return; }
            paused = false; flight = version;
            notify(t("SpreadsheetWeb.SavingLocally","Saving locally..."), true);
            send(payload);
        } catch (error) { failed(error.message); }
    }
    function changed() {
        const notifyHost = !dirty || (flight !== null && version === flight);
        version++; dirty = true; lastEdit = now();
        if (notifyHost) onDirty();
        if (!paused) notify(t("SpreadsheetWeb.AutosavePending","Unsaved changes - auto-save pending"), flight !== null);
        schedule();
    }
    function saved(hostDirty = false) {
        if (flight === null) return;
        dirty = version !== flight || hostDirty; flight = null; paused = false;
        notify(dirty ? t("SpreadsheetWeb.AutosavePending","Unsaved changes - auto-save pending") : t("SpreadsheetWeb.SavedLocally","Saved locally"), false);
        if (manualQueued) { manualQueued = false; flush(); } else schedule();
    }
    function failed(message) {
        clear(); flight = null; manualQueued = false; dirty = true; paused = true;
        notify(t("SpreadsheetWeb.AutosavePaused","Auto-save paused: {0} Use Save to retry." ,message), false);
    }
    function setEditing(value) {
        editing = value;
        if (!value) lastEdit = now();
        schedule();
    }
    return { changed, flush, saved, failed, setEditing };
}
