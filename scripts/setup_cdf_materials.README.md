# Dedicated CDF materials

Author: AAmistAI.

`setup_cdf_materials.py` gives every local wearable CDF its own material. It
copies the MTL currently selected by the CDF, not a guessed same-name material.
The CDF's Model Material attribute then points to its dedicated copy.

- Destination: same directory and basename as the CDF, with `.mtl` extension.
- If that destination already has different material content, it is never
  overwritten. Use `_cdf.mtl`, then `_cdf_1.mtl`, etc., avoiding other CDFs'
  reserved filenames. The report lists these exceptions.
- Existing identical files can be reused if the resulting CDF ownership is
  unique. A post-apply scan rejects shared or cross-race CDF material pointers.
- Original MTLs remain in place, including those embedded in CHR fallback
  references. CHR binaries are not modified by this operation.
- Texture paths and appearance remain unchanged. For a copy across directories,
  relative file references are resolved to their original game-relative paths.
- The CDF patch changes only the Material attribute bytes. Existing formatting,
  line endings, and BOMs are retained. The viewer's BOM-tolerant XML parsing is
  used for validation, without rewriting source MTLs.
- Neither compact nor app.sqlite3 needs modification: CDF paths and texture paths
  do not change. Existing review annotations and source-token identities remain
  valid. Reopen the preview to reload its material dependencies.

## Run from the repository root

Preflight does not change game asset files:

```powershell
python scripts/setup_cdf_materials.py --root game --report artifacts/equipment-material-setup/preflight.json
```

Apply uses the current source files, verifies preflight snapshots, writes all
dedicated materials before changing CDFs, then validates the complete result:

```powershell
python scripts/setup_cdf_materials.py --root game --apply --report artifacts/equipment-material-setup/applied.json
```

The report includes the backup directory. Original changed CDFs, the operation
journal, and the complete mapping report are kept under
`game/.mist-equipment-migrations/materials-<run>/`. Existing source MTLs are
never overwritten. Ordinary errors attempt rollback; interrupted operations
block subsequent migration runs until recovered.

Recover an interrupted operation:

```powershell
python scripts/setup_cdf_materials.py --recover "<backup-directory>"
```

Undo a completed operation:

```powershell
python scripts/setup_cdf_materials.py --restore "<backup-directory>"
```

Recovery/restore refuses to overwrite CDF edits or delete copied materials
changed after setup. Such conflicts require manual review. This is a local
setup tool, not the unfinished general Apply-to-game-assets feature or a
test-client deployment mechanism.

Tests use temporary fixtures only:

```powershell
python -m unittest discover -s scripts -p test_setup_cdf_materials.py -v
```
