# Copy for Prompt

Right-click an app control, row, or field and select **Copy for Prompt**. Paste the text into an agent chat and add your request. Copy does not send a message, query the game database, or change the game data.

## Add or limit context in one view

- **WPF:** Call `MistUi.PromptContext.PromptContext.SetProvider(control, Describe)` once on the relevant view, grid, or sub-panel. Use `target.Data` for the clicked record and `target.FindData<T>()` for an enclosing record. Read already-loaded fields and add a few stable IDs, names and values to `PromptFields`. Do not load related rows or serialize a model.
- The nearest WPF provider replaces the generic data fallback. A provider that adds no fields gives UI-only context. `SetExclude(control, true)` hides just this command for a sensitive subtree, and password controls are excluded by default.
- **Embedded HTML:** Use `window.mistPromptContext?.provide(element, (add, action) => { ... })`. Register on the element that owns the data, or a parent that should cover its children. The optional `action(label, run, enabled)` adds an existing feature command to the native menu. For a component with its own menu API, register the copy command there and use `mistPromptContext.copy(fields)`, as the Univer sheet does. Use `data-prompt-exclude` for sensitive HTML controls.
- Map viewports include loaded scene or texture settings. Pointer menus include the clicked coordinate; keyboard menus do not report a stale cursor position.
- Realized ListView rows include their visible text and zero-based row position, without reflecting over the underlying record.
- The generic WPF fallback identifies the control and reads a bounded set of realized cells. It does not inspect the whole model. Providers run only when a context menu opens, so a row cannot change between showing the menu and selecting Copy.
- For future AI dispatch, reuse the context payload at the command boundary. Keep transport and sessions out of the view providers.

Examples: Items and Crafts have local `*.Prompt.cs` files. The shared entity editor adds its own table/field identity. Armour family and piece fields live in `set-preview.js`.
