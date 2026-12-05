// Author: AAmistAI
const t=(key,fallback,...values)=>globalThis.mistWebText?.format(key,fallback,...values)
 ?? fallback.replace(/\{(\d+)\}/g,(token,index)=>index<values.length?String(values[index]):token);
export function installSheetPromptContext(api, workbook) {
    const copy = window.mistPromptContext?.copy;
    if (!copy) return;
    api.createMenu({
        id: 'mist.sheet.copyForPrompt',
        title: t("CommonWeb.CopyForPrompt","Copy for Prompt"),
        action: () => {
            const sheet = workbook.getActiveSheet();
            const selection = sheet?.getActiveRange();
            if (!selection) return;
            const row = selection.getRow(), column = selection.getColumn();
            const fields = [
                ['Control', 'Spreadsheet grid'],
                ['Sheet', sheet.getSheetName()],
                ['Selection', selection.getA1Notation()]
            ];
            // Whole rows/columns can be selected. Sample only a small corner of the range.
            for (let y = 0; y < Math.min(selection.getHeight(), 4); y++) {
                for (let x = 0; x < Math.min(selection.getWidth(), 5); x++) {
                    const cell = sheet.getRange(row + y, column + x, 1, 1);
                    const value = cell.getValue();
                    fields.push([cell.getA1Notation(), value === '' || value == null ? '(empty)' : value]);
                }
            }
            if (selection.getHeight() > 4 || selection.getWidth() > 5)
                fields.push(['Values', 'Showing up to four rows and five columns']);
            copy(fields);
        }
    }).appendTo(['contextMenu.mainArea', 'contextMenu.others']);
}
