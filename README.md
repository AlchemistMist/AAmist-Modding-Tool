# Repository guide

The Git repository is this directory (`Mist-Modding-Tool`), not its parent workspace.
The parent workspace's planning notes, agent settings and handoffs are not included.

## Build and check

Use Windows with the .NET 10 SDK.

```powershell
dotnet restore MistModdingTool.slnx
dotnet build MistModdingTool.slnx
dotnet test MistTests/MistTests.csproj
```

The map frontend sources are in `MistApp/MapEditor` (`npm ci`, `npm run build`).
The equipment frontend sources are in `MistApp/Equipment` (`npm ci`, `npm run build`).
The offline Equipment web content and third-party notices are intentionally tracked.
Run the Equipment browser scenarios there with `npm run test:equipment`.
Install Playwright Chromium, or set `EQUIPMENT_CHROMIUM` to an existing Chromium-based browser executable.
Game-dependent tests need local game data and can fail or skip without the expected dataset.

## What belongs in Git

Track source, tests, package lockfiles, project files, tool branding, and required
third-party tool dependencies. Schema/dispatch JSON files are application mappings,
not records from the modded game database.

Do not commit SQL patches, databases, game assets, economy CSVs, generated asset
indexes, extracted game files, game archives, runtime settings, credentials,
node_modules, builds, caches, logs, or test output. Keep private project data in
separate private version control and backups. See `MistData/README.md` for the
optional local data layout. A fresh tool checkout builds without those files;
data-dependent features require you to supply your local data.

Ignore rules prevent future additions, but cannot remove existing history.
Previously committed CSVs and the map metadata database were removed from every
reachable commit, with local copies retained. Recovery bundles and reflogs still
contain the original data and must stay private.

## Commit groups

Use `type(scope): short description`, for example:

- `feat(items): add item search and editing`
- `fix(crafts): preserve recipe drafts`
- `chore(repo): update ignore rules`

Keep module source and its tests together. Shared contracts/core go first, then
modules, then app wiring and solution integration. Cross-module changes can use
`app`, `core`, or `integration` as their scope.

The catch-up commits snapshot existing work by module, not its original chronology.
Intermediate commits may depend on later integration commits; use the final catch-up
commit for a full build. Module groupings are retained; commit IDs changed during privacy cleanup.

Search examples:

```powershell
git log --oneline --grep='(crafts)'
git log -- MistModules/Crafts MistTests/Crafts
git log -- MistApp/Equipment
```

## Before publishing

Review the destination and visibility before adding a GitHub remote or pushing.
A pattern-based secret scan reduces risk but does not prove that a repository is
free of sensitive information. Review new data and binaries before publication.
