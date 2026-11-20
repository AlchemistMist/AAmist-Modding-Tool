# Spreadsheet library

Open **Spreadsheets > Library** in the data window. Create a workbook or import an XLSX file downloaded from Google Sheets. Double-click a library result to edit it.

Auto-save waits until a cell edit is committed, then saves after 1.2 seconds without further changes. Enter, Tab, or clicking out of the cell commits the edit. Auto-save is suspended while a cell editor is active, including any pending save from earlier changes. Fast changes are batched and the workbook snapshot is captured during browser idle time. Disk writes and search-index updates run in the background; only one save runs at a time. Edits during a save trigger a later save. **Save now** bypasses the delay. The status shows pending, saving, saved, or an error. A failed save pauses automatic retries; use **Save now** to retry after resolving it. If you close with unsaved changes, the existing discard prompt remains.

Search covers saved workbook names, worksheet names, cell values, rich text, and formulas. Results load in batches of 500 in one scrolling list. Search uses saved content, not unsaved editor changes. Google Drive is not connected or searched.

The results table shows workbook name, local last-modified date/time, native JSON file size, sheet count, and sheet names in workbook-tab order. The result count covers all matching workbooks, including results not loaded yet. Click **Name** or **Last modified** to sort the complete result set; click again to reverse the direction. Columns can be resized, and hovering over sheet names shows the full list. Metadata is cached separately so listing it never needs to open workbook files. Existing cache entries receive a one-time metadata upgrade in the background.

Opening the module shows the saved search index first. File-change checks and indexing run in the background, and file timestamps/sizes are cached in SQLite across module opens and app restarts. Only new or changed workbooks need content checks. The empty search uses a name-only index instead of scanning all cell text. Typed searches are delayed by 250 ms, run off the UI thread, and ignore results from older queries.

**Save now** and auto-save write one complete `.univer.json` workbook file in `MistBin/data/spreadsheets`, including cell formatting and every worksheet tab. One workbook is like one document, with its tabs as pages. Files use stable internal IDs so duplicate titles and workbook renames cannot overwrite another workbook. Use **Open spreadsheet folder** to open this location.

SQLite keeps a search cache and editor revisions in `data/app.sqlite3`. The files are the source of truth: the app can rebuild the search cache from them. Existing database-only workbooks are copied to files on first use. Changed or added files are indexed when the library opens or refreshes; invalid files are reported without changing them. Back up the entire spreadsheets folder. Native export/import is also available for copies outside the library. Do not overwrite a library file through Export; use Save now or auto-save for normal saves.

XLSX import is a basic-cell converter using ClosedXML. It imports text, numbers, booleans, formulas, font names/sizes, bold/italic/underline, explicit RGB font/fill colours, custom number formats, and merged cells across all tabs. Dates are imported as displayed text. Charts, images, conditional formatting, Excel tables, validations, row/column sizing, theme colours, and other advanced Excel features are not converted. The source XLSX is never modified. Native export is not an XLSX export.

Concurrent editors use revision checks to prevent silent overwrites. If another editor saves first, export the blocked editor's changes to a native file before reopening.

Build the browser bundle from `MistApp/Equipment` with `npm ci` then `npm run build:spreadsheets`. It shares the pinned Univer 1.4.0 dependency with Equipment, but uses a separate editor and bundle.

Run `npm run test:spreadsheets` there for scheduler tests and the headless Edge integration check, including typing into a real cell, waiting without committing, and committing with Enter.
