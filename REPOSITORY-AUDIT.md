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
