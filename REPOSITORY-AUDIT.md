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
its notices, curated MistData CSVs, and the Maps reference database explicitly
included by the project. No local files were deleted.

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
