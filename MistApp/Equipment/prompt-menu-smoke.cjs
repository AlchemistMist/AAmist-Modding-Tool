// Author: AAmistAI
const { join } = require('node:path');

async function installPromptBridge(page) {
    await page.addInitScript({ path: join(__dirname, '../WebContent/prompt-context.js') });
}

async function openPromptMenu(target, label) {
    // The WebView2 host renders the native menu. Drive its page protocol in Chromium.
    await target.click({ button: 'right' });
    return target.page().evaluate(label => {
        const context = window.mistPromptContext.take();
        if (!context) throw Error('No context for native menu');
        if (label) {
            const index = context.actions.findIndex(a => a.label === label && a.enabled);
            if (index < 0) throw Error('Missing or disabled menu action: ' + label);
            window.mistPromptContext.run(context.token, index);
        }
        return context;
    }, label);
}

module.exports = { installPromptBridge, openPromptMenu };
