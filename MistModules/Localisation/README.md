# Localisation

**Settings > Localisation** has three independent choices: app interface language, Compact display language, and Compact base language. Restart Mist to apply them. English is the default base language and should stay the base for ArcheAge Mist. The base picker starts locked whenever Settings opens. Select **Unlock** and confirm the warning to enable it; unlocking alone does not save a change. Changing the base sets the rule for future saves. It does not rewrite existing rows.

## Editing

- When the Compact display language matches the base language, source tables are editable. A base-language edit to a mapped field updates its source text and its localisation in one transaction. An edit in any other language changes the translation only.
- When those languages differ, existing source fields and base translations stay locked. Use a module's create flow to add a new game record. For mapped fields, the writer sets the source to a marker such as FR: Grande lame, stores Grande lame in French, and leaves the base translation empty.
- A draft field has one owner language. Only an edit to that translation can update the marked source text. Spelling the prefix on an ordinary record does not grant ownership. Saving base text for one field removes its marker and ownership; any other pending fields on the record stay editable by their own draft language.
- In the Localisation editor, load by table and record ID. **Add field** creates a translation row for an existing text field. To create a game record, use the owning module; for example, **Items > Browse > New item**.
- When the base translation changes or a draft field is handed over, other language cells for that field are flagged **Needs review**. Their text stays unchanged. Save a revised translation or use **Mark as reviewed** to clear that language's flag only.

## Implementation

Native app labels, tooltips and messages use English, German and French .resx resources. Embedded web panels use their own three-language catalogue. See the [app UI text rules](../../AGENTS.md#app-ui-text) for where to add or change UI copy. Game translations stay in `localized_texts`. Supported readers prefer the display language, then the base language, then English, then the raw source value where available. Older readers still need to adopt that policy.

Review flags live in the app database, scoped to the Compact file path. On open, Mist copies any legacy flags into the app database before it drops the old table. The app removes flags when it deletes the associated translation rows or rebuilds the active Compact. All writable GameDatabase connections enforce the localisation write check. The protected pairs come from Compact's own localisation metadata, plus fields the app supports before they have translations. New pairs added through the writer are protected immediately. Direct SQL cannot update mapped fields or their source keys, write translation rows, or replace/delete mapped source records. Unrelated columns remain editable.

Use GameDatabase.Text.BeginBatch to pass source or language-cell changes to the shared writer. Use OpenCreationConnection with InsertRecord or InsertRecords for new rows in any language. The writer seeds matching translation rows in the same transaction: it uses the source value in base mode, or creates an owned draft in non-base mode. Use DeleteRecord for source deletion in base mode. A creation transaction cannot change or delete existing source data in non-base mode. The normal editor collects changes and calls the writer in the same transaction as the rest of the save. Do not bypass the check with a separate SQLite connection. External SQL tools and whole-database imports do not use the app's connection guard.


### Calling the writer from a module

For one edit with no open editor draft, pass the intended language explicitly:

```csharp
gameDb.Text.SaveTranslation("items", itemId, "name", languageCode, newName);
```

For an editor that already has a transaction and checks its draft snapshot, queue the text edit in GameDatabase.Text.BeginBatch. Call SetDisplayText for a text box that follows the Compact display language, SetTranslation for an explicit language cell, and SetSource only for a deliberate base-language source change. Call Apply before committing. See ItemService.Apply for a complete example.

Build error **MISTLOC001** points to these APIs if it sees hard-coded SQL that writes to localized_texts or a built-in protected field. It cannot resolve every dynamic SQL string or predict the full list of mapped fields in every Compact database. The runtime guard covers those writes when SQLite prepares the statement.
