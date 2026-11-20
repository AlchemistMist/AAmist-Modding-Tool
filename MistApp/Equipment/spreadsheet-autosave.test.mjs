// Author: AAmistAI
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createAutosave } from './spreadsheet-autosave.mjs';

function harness() {
    let time = 0, id = 0, captures = 0, notifications = 0;
    const tasks = new Map(), messages = [], statuses = [];
    const later = (callback, delay) => { tasks.set(++id, { callback, at: time + delay }); return id; };
    const cancel = handle => tasks.delete(handle);
    const saver = createAutosave({
        capture: () => { captures++; return { snapshot: captures }; },
        send: value => messages.push(value), notify: (text, busy) => statuses.push({ text, busy }),
        onDirty: () => notifications++, now: () => time, later, cancel,
        idle: callback => later(callback, 0), cancelIdle: cancel
    });
    function advance(ms) {
        const target = time + ms;
        while (true) {
            const next = [...tasks.entries()].sort((a, b) => a[1].at - b[1].at)[0];
            if (!next || next[1].at > target) break;
            tasks.delete(next[0]); time = next[1].at; next[1].callback();
        }
        time = target;
    }
    return { saver, advance, messages, statuses, captures: () => captures, notifications: () => notifications };
}

test('rapid committed edits capture and save once after quiet, not per edit', () => {
    const h = harness();
    for (let i = 0; i < 100; i++) { h.saver.changed(); h.advance(100); }
    assert.equal(h.captures(), 0); assert.equal(h.notifications(), 1);
    h.advance(1100); assert.equal(h.messages.length, 1); assert.equal(h.captures(), 1);
    h.saver.saved(); h.advance(10000); assert.equal(h.messages.length, 1);
    assert.equal(h.statuses.at(-1).text, 'Saved locally');
});
test('active cell editing blocks even an earlier pending save until edit ends', () => {
    const h = harness(); h.saver.changed(); h.advance(1000); h.saver.setEditing(true);
    for (let i = 0; i < 20; i++) { h.saver.changed(); h.advance(500); }
    h.advance(10000); assert.equal(h.captures(), 0);
    h.saver.setEditing(false); h.advance(1199); assert.equal(h.captures(), 0);
    h.advance(1); assert.equal(h.messages.length, 1);
});
test('edits during a save are queued without overlapping writes or a false saved status', () => {
    const h = harness(); h.saver.changed(); h.advance(1200);
    h.saver.changed(); h.saver.changed(); h.advance(5000);
    assert.equal(h.messages.length, 1); assert.equal(h.notifications(), 2);
    h.saver.saved(true); assert.match(h.statuses.at(-1).text, /Unsaved/);
    h.advance(0); assert.equal(h.messages.length, 2);
    h.saver.saved(); assert.equal(h.statuses.at(-1).text, 'Saved locally');
});
test('save failure pauses automatic retries, keeps edits dirty, and supports manual retry', () => {
    const h = harness(); h.saver.changed(); h.advance(1200);
    h.saver.failed('Disk full'); h.saver.changed(); h.advance(10000);
    assert.equal(h.messages.length, 1); assert.match(h.statuses.at(-1).text, /Disk full/);
    h.saver.flush(); assert.equal(h.messages.length, 2);
    h.saver.saved(); assert.equal(h.statuses.at(-1).text, 'Saved locally');
});
test('manual save cancels the pending timer without causing a duplicate save', () => {
    const h = harness(); h.saver.changed(); h.saver.flush(); h.saver.saved(); h.advance(10000);
    assert.equal(h.messages.length, 1);
});
