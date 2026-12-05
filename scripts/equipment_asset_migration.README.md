# Equipment Apply to game assets

Author: AAmistAI.

**Historical workflow:** Saved-sorter export and new legacy Apply plans are disabled. Recovery of previously interrupted operations is still available. Live family draft previews remain read-only.

Implementation is connected to Equipment Manager and Set Preview. The app
build passes with no warnings or errors. Targeted equipment tests, isolated
WPF popup checks and the packaged C#-to-Python fixture bridge pass. Migration
checks use temporary fixtures; no real Apply was performed. Test-client
deployment remains undecided and is not implemented by this flow.

## Operator flow

1. Save sorting changes. Close texture reviews and finish pending preview work.
2. Click **Apply to game assets** in Set Preview or Equipment Manager.
3. The tool closes asset views and stops their Blender sessions. It captures
   the saved plan and generates a read-only dependency and database review.
4. Review the complete scrolling list: file moves/renames, new directories,
   XML and binary references, every changed DB value, and review artifacts.
   Existing dependency issues are shown separately as warning entries.
5. Blockers disable **Confirm Apply**. Cancel makes no migration changes.
6. Confirmation revalidates the exact reviewed identity and content seal.
   The executor validates again under its file/DB locks. Stale inputs require
   a fresh review, never an automatically regenerated unreviewed plan.
7. Backups and a durable journal are created before mutations. The UI is
   disabled during execution. Reopen the preview after verified completion.

The popup uses full before/after values, not samples or paginated results.
Its pixel-scrolling virtualized list supports long paths and source-part data.
It never performs writes itself.

## Migration rules

- Apply changes saved piece assignments, not every unrelated unsorted asset.
  A token whose planned name is unchanged stays in place unless it is an
  explicitly selected or inferred CHR owner relocation.
- Changed CDFs use race/gender plus the planned piece name. Their private MTLs
  move beside them and receive the same new basename.
- Sets use `wearables/sets/<family>/<slot>/`; the named family folder omits
  its trailing numeric index. Existing cosplay/capes/loose categories remain
  in their flat family layout. Unsorted changed core pieces move into sets.
  New empty families can create a new set folder. Parent folders are created
  as needed. Source folders are not recursively deleted.
- Matching textures accept the full CDF stem, a race-less stem, or a
  race-and-gender-less stem. Map suffixes are preserved. All local supported
  consumers follow the new path, including consumers outside sorter results.
  Generic environment/body/detail textures with different names stay put.
- One shared texture cannot acquire several different destination paths.
  Conflicting destinations block Apply rather than split or pick an owner.
- A saved **Make owner** choice controls its CHR. Otherwise a unique same-name
  consuming CDF, or an exclusive consuming CDF, can supply the owner. Unknown ownership blocks
  migration of affected pieces. All CDF consumers follow a moved CHR.
- CHR/CGF material-name chunks are parsed and validated. File versions 0x744
  and 0x745 with material chunk 0xCCCC0014/0x800 are supported. Only the known
  128-byte name field changes; geometry, chunk offsets and file size do not.
  Extensionless paths are handled. Output paths longer than 127 UTF-8 bytes
  block Apply. Embedded references in unsupported fields/formats also block.
- Missing affected sources, shared MTLs, occupied destinations, ambiguous
  source data and unsupported direct-model piece edits are explicit blockers.
  A changed direct CHR/CGF piece needs a CDF before this version can apply it.
  Pre-existing missing textures in moved materials are reported as warnings.
- Asset identity is path-based. Hashes only check local review/execution
  consistency, output integrity, and recovery conflicts. They do not require
  future clients or edited texture/CHR versions to match older content.

## Database and review data

`item_assets` rows retain their IDs and other columns. Only reviewed paths
change. Swaps are supported even with a unique path index. Other inspected
compact path/file columns that refer to moved assets block execution until
that reference type has explicit support.

The same operation rebases saved baseline paths, edited piece tokens and source
parts, asset-note identities, and CHR owner paths/IDs. Edited row IDs, family
metadata, comments and actions are retained. The refreshed baseline permits
reopening without replaying an already applied rename.

Moved texture review subjects are rekeyed with their path-derived IDs. Notes,
flags, workflow state and history remain attached. JSON/SVG annotation files
move with the ID; marks and embedded images remain intact. Derived review CSV
and workflow JSON metadata are updated without rewriting user comment text.
Occupied review-artifact destinations are blockers, not overwrites.

## Recovery

Filesystem updates and two SQLite databases cannot share one atomic commit.
The engine uses an explicit durable journal to reconcile them:

- SQLite backups include committed WAL data. Original affected files and the
  exact reviewed plan are retained under
  `game/.mist-equipment-migrations/apply-<planId>/`.
- Outputs are staged from frozen originals, so cycles and swaps do not consume
  already renamed/replaced content. Both databases update in one attached
  transaction; file and table values are verified before commit.
- Ordinary errors attempt a verified rollback. A process interruption or mixed
  two-database WAL commit leaves an unfinished journal and blocks further
  equipment access until recovery.
- **Recover interrupted Apply** restores only this operation's affected paths
  and table values. It does not copy a whole old DB over later unrelated edits.
  Later conflicting file/table edits block recovery instead of being erased.
- Completed operations keep backups. This button is not an undo command for
  completed operations after later game editing.

Command-line recovery uses the same engine:

```powershell
python scripts/equipment_apply.py --recover "<apply-backup-directory>"
```

## Developer checks without building the app

Python 3.11 or later is required. The app discovers `py -3` or `python`; scripts
are copied beside the executable on the next normal app build. They can also
be loaded from the checkout's scripts directory.

```powershell
python -m unittest discover -s scripts -p test_equipment_apply.py -v
python scripts/equipment_apply_saved_request.py --root game --compact MistBin/Mist_game_data/db/mist_compact.sqlite3 --app MistBin/data/app.sqlite3 --output artifacts/equipment-apply/preflight-request.json
python scripts/equipment_apply.py --prepare artifacts/equipment-apply/preflight-request.json --plan artifacts/equipment-apply/preflight-plan.json
```

The offline exporter reads saved DB data only; it does not capture unsaved UI
edits. `--prepare` writes its report/plan outside the game tree, not assets or
DB data. Tests cover full apply, path swaps, stale reviews, exact-plan identity,
notes and annotations, unsupported references, DB-only collisions, rollback,
forced process termination, mixed DB commit recovery, and subsequent edits.

`equipment_asset_migration.py` is the earlier v1 prototype and common path/lock
helper. Its v1 manifest runner is not used by the connected Apply UI; do not use
it instead of the v2 planner/state/transaction engine.

## Local dependency investigation before dedicated-material setup (2026-11-18)

These findings describe the pre-setup source tree. The later
`setup_cdf_materials.py` operation gives each CDF a dedicated MTL without
renaming CDFs, textures, or CHRs. See `setup_cdf_materials.README.md` and the
applied report for the resulting state. The general Apply flow described above is separate from that completed setup.

The read-only audit is reproducible with:

```powershell
python scripts/audit_equipment_dependencies.py --root game --compact MistBin/Mist_game_data/db/mist_compact.sqlite3 --app MistBin/data/app.sqlite3 --output artifacts/equipment-migration-audit/dependencies.json
```

It inventories local `objects` and `textures`, reads CDF and MTL references,
looks for wearable references in local scripts/worlds/UI text, inspects the
material-name chunks in CHRs, and queries the compact and app DBs read-only.
It is not evidence about files absent from this checkout or another client.
The CHR inspection covers material-name chunks, not every possible binary field.

Confirmed requirements:

- Family changes include destination folders, creating new folders as needed.
- Materials follow their CDFs. A separate manual MTL ownership system is not
  the requested design.
- Matching textures move and rename; all consumers must follow the new path.
- Test-client deployment remains undecided. Do not implement copy/replace or
  client-side renaming as an accepted policy yet.

Evidence and implementation consequences:

- Actual source files do share materials. For example,
  `cosplay/cosplay_streets/dw_f_gv_cosplay_streets01.cdf` uses
  `sets/common_profession/gv/dw_f_gv_common_profession20.mtl`. The cosplay CDF
  has no sibling MTL. There are also cross-race shared MTL references.
  The owner approved dedicated MTLs and setup was completed;
  moving one shared source MTL cannot satisfy several different destinations.
- Texture filenames may use the full CDF stem, the stem without race, or the
  stem without race and gender. Map suffixes such as `_df`, `_ddn`, and `_sp`
  must be retained. Shared environment/body/detail maps with unrelated names
  must not be renamed just because a material references them. Conflicting
  destinations for one matching texture must be explicit blockers.
- CHR material-name chunks contain extensionless material paths. The audited
  references are in chunk type `0xCCCC0014`, version `0x800`. The v2 engine validates and patches only supported fixed-size material-name
  fields. Unsupported layouts or overlong paths block Apply. Never use a
  global byte-string replace on a CHR.
- Some MTLs contain interior UTF-8 BOMs. The viewer strips these for parsing.
  The audit records these files and parses the same normalized text; it does
  not repair them. The production preflight must distinguish source defects
  from missing dependencies and unsupported formats.
- The local compact has 353 wearable rows whose CDF path is absent locally,
  with no same-basename CDF elsewhere in the inventory. Do not infer their
  identity from similar names or file contents. Missing affected sources are
  blockers; unrelated pre-existing defects must be reported separately.
- Some referenced textures are absent locally. Preflight must explicitly
  report missing dependency paths, not silently omit those dependencies.
- Saved sorter source paths, source-token-based asset IDs, annotations, CHR
  ownership, texture-review subject IDs/flags and annotation artifacts all
  need migration or retained aliases. Texture-review IDs are derived from
  paths, not content. Merely rescanning the baseline is not a safe rebase.
- The audit found no wearable path references in the other inspected compact
  path/file columns or the inspected local scripts/worlds/UI text. This does
  not establish that another client has no additional consumers.

That investigation did not modify game assets or compact data. The connected
Apply flow has passed build and isolated WPF/bridge checks; its migration tests
use temporary fixtures and the real-tree preflight is read-only.
