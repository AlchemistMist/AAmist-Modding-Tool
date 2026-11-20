# Repository audit - 2026-11-13

## Scope

Reviewed the nested `Mist-Modding-Tool` Git repository. The outer workspace is
not a Git repository and was not imported. No remote was configured, no push
was made. Historical commit email metadata was subsequently rewritten as requested.

## Ignore rules

Added recursive build artifacts, test results, coverage, Visual Studio state,
map frontend dist output, SQLite runtime files and sidecars, runtime settings,
WebView profiles, local credential files and local game runtime output.
Kept environment template exceptions. Preserved the offline Equipment UI,
its notices and tool branding. Private CSVs and the Maps reference database were
subsequently removed from tracking and reachable history. No local files were deleted.

## Sensitive information

A local pattern scan covered 414 current tracked/candidate files and 90 unique
historical file blobs across all refs, before the catch-up commits. It checked
private-key headers, common GitHub/AWS/OpenAI/Slack/Google token formats,
quoted credential assignments, and credential-bearing HTTP URLs. No matches.
This was a custom pattern scan, not a complete entropy or manual content audit.
It does not prove that data or binaries contain no sensitive material.

Historical personal email fields were replaced with the configured GitHub noreply
address. All 47 original commit trees, messages, dates and ordering were preserved.
Signatures were removed where rewriting made them invalid. Verified Git bundles
outside this repository preserve the original history. Those backups and local
recovery objects/reflogs still contain the old metadata; do not publish them.
No personal email remains in author or committer fields reachable from refs.
Source also contains
local absolute development paths, which are not credentials but reveal local
folder names. Parent workspace notes and agent configuration remain outside Git.

## Validation

`git diff --check` passed before the catch-up commits.
Ignore checks confirmed runtime/test output is excluded while source and required
bundled content remain eligible for tracking. No tracked build output was found.

`dotnet test MistTests/MistTests.csproj --no-restore --verbosity quiet`:
495 passed, 5 skipped, 3 failed (503 total).

Existing failures, not changed in this repository housekeeping task:

- QuestEditorViewTests.NativeCanvas_RendersConnectsCancelsDisconnectsAndKeepsPositions
- MainWorldTests.RealMainWorld_PlacementsIncludeOwnedZonesAndThreeContinents
- ItemServiceTests.RealDatabase_AssetLookupFindsCloth252Items

The catch-up commits preserve the current implementation and tests by module.
They are not a claim that each intermediate snapshot builds independently.

## Private data separation

Removed 12 data files from every one of the 48 commits present at cleanup:
10 AH bot economy CSVs, the generated asset-relations CSV, and the Maps metadata
database. Verified identical hashes for all 12 retained local copies and identical
Git object IDs for every retained file in every rewritten commit. No SQL patch
files or additional game assets were tracked in that history.

The tool retains app branding, frontend bundles, third-party tools and schema/
dispatch JSON mappings required by the implementation. It no longer distributes
modded data records. Build copy entries for private data are optional, so a clean
checkout does not require private files merely to compile.

Added ignore rules for SQL, CSV, database and game asset files, with explicit
exceptions only for the existing tool branding. Verified recovery bundles live
outside this repository. Backups and local reflogs/recovery objects contain old
data and must remain private. No remote was configured and nothing was pushed.

Validation after separation: built a fresh archive of tracked files with no private
CSV, SQL or database inputs. `dotnet build MistModdingTool.slnx --verbosity quiet`
succeeded with 0 warnings and 0 errors. The normal workspace build was blocked
by DLLs locked by the running MistApp; the app was left running. Final checks
confirmed no data-file paths in reachable history, all 12 local hashes unchanged,
all removed files ignored, and no personal email in reachable commit identities.

## App refactor audit - 2026-11-20

Four read-only audits covered App and shared UI, module code, Core and scripts,
and test coverage. Scores are out of 10: 6 or higher normally warrants work,
unless it requires a wider change to preserve behavior.

| Score | Finding | Decision |
| --- | --- | --- |
| 9 | The Spreadsheet Editor startup page was ignored by Git. | Keep the handwritten page in the snapshot. The generated JS and CSS still come from the existing npm build. |
| 9 | The control theme had 1,553 lines in one dictionary. | Split by control family. Keep the same entry point, palette, templates and keys. Keep ToolBar styles with the implicit styles they use. |
| 8 | Summons, Items and Crafts mixed distinct responsibilities in files over 500 lines. | Split search, preview, session or persistence paths where applicable. Keep queries, paging defaults and public entry points. |
| 8 | Equipment Apply imported shared helpers from legacy command-line tools and the planner. | Share the existing path and I/O helpers directly, leaving both command-line tools and their path normalization behavior intact. |
| 8 | Several WPF tests created or shut down a process-wide Application while other tests used it. | Use one shared application dispatcher and serialize application-dependent cases. Move the Items scenario out of the shell fixture without removing its assertions. |
| 7 | App startup, NPC Outfit, Texture Review and the equipment crafting editors were dense even below 500 lines. | Separate workspace wiring, gallery, preview, workflow and card layout. Count bytes and responsibility boundaries as well as lines. |
| 7 | Quest workspace state, equipment budget formulas and the generic entity editor hid unrelated service or game-specific code. | Move service code and edit rules to named files without moving transaction boundaries. |
| 7 | The database dump test file had 578 lines. Equipment had separate browser checks with no single command. | Separate test fixtures and add one browser suite command. Keep DB round-trip, rollback and recovery coverage. |
| 6 | The layout guard depended on source formatting and Equipment startup called a private event handler. | Parse XAML and exercise the mode button directly. Split out the Quest inspector and Spreadsheet editor. |

### Deliberate deferrals

- 7/10: Keep the duplicate DDS converter for now. A neutral shared imaging
  API would avoid making Items depend on the map viewport namespace.
- 7/10: Keep Blender startup and staged outfit rollback together until a
  native Blender smoke test is available for both GUI and background startup.
- 6/10: Do not extract Equipment Apply's consumer-rewrite phase or split its
  browser entry point in this pass. Keep them on the list for the next change
  that can exercise the full migration and cross-window/browser suite.
- 6/10: Leave more shell folder moves, near-limit Items/Crafts view session
  partials, and relocating the spreadsheet frontend inputs. These are less
  useful after the larger splits and add deployment or XAML path churn.
- Leave the relationship catalogue and generated vendor bundle intact. They
  are data and build output, not sources that need to be read end to end.

The pre-refactor branch captures tool source. Generated reports with game DB
records, local game data and build output remain outside tracked source.

### Refactor validation

- No tracked handwritten source file is 500 lines or longer. Generated
  bundles are not counted. All 54 control resource definitions match the
  snapshot. The shipped web files are unchanged.
- The .NET baseline was 566 passed, 8 skipped, and 4 failed before the cleanup.
  The shared WPF test host removes the Quest canvas Application collision and
  lets session restore complete in the same run. The Map placements, real
  Items asset lookup and Equipment Crafting editor failures predate this pass.
- All 57 Python tests passed. The spreadsheet scheduler and Edge smoke passed.
  Eight Equipment browser scenarios passed. The organization, responsive
  sorter and session failures also reproduce with the original snapshot scripts
  on the same Edge browser.
