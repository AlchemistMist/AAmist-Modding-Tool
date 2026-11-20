const { spawnSync } = require('node:child_process');
const { join } = require('node:path');

const scenarios = [
    'smoke', 'armour-manager-smoke', 'cross-window-smoke', 'image-dialog-smoke',
    'organizing-smoke', 'responsive-sorter-smoke', 'scroll-smoke', 'session-smoke',
    'set-preview-smoke', 'sorter-smoke', 'viewport-smoke',
];

for (const name of scenarios) {
    console.log('Running ' + name);
    const result = spawnSync(process.execPath, [join(__dirname, name + '.cjs')], { stdio: 'inherit' });
    if (result.error) throw result.error;
    if (result.status !== 0) process.exitCode = 1;
}
