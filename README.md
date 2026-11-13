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
Game-dependent tests need local game data and can fail or skip without the expected dataset.

## What belongs in Git

Track source, tests, package lockfiles, project files, app artwork, curated CSVs,
and the small Maps reference database required by the project file.
Do not commit extracted game files, game archives, runtime databases, settings,
credentials, node_modules, builds, caches, logs, or test output.
The `.gitignore` has one explicit exception for the bundled Maps database.
Ignore rules do not remove files already present in history.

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
commit for a full build. Existing history is retained without rewriting it.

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
