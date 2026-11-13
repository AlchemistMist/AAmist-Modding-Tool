# Dependencies carried from v1

Author: AAmistAI. Snapshot taken 2026-09-15 from E:\Mist-Modding-Tool\Mist-Modding-Tool.
These are the versions v1 shipped with. Restore per-project as each project is created, not all up front.

## NuGet (C#)

| Package | Version | Used by (v1) | Purpose |
| --- | --- | --- | --- |
| AAPacker | 1.1.2 | Core | ArcheAge .pak reading |
| Microsoft.Data.Sqlite | 10.0.11 | Core | game DB / app DB |
| Microsoft.Web.WebView2 | 1.0.4191.47 | App | hosts the TS/Pixi map editor |
| Dirkster.AvalonDock | 5.0.0 | App | dockable panes |
| Dirkster.AvalonDock.Themes.VS2013 | 5.0.0 | App | dock theming |
| Pfim | 0.11.3 | Core | DDS decoding |
| StbImageSharp | 2.30.16 | Core | image loading |
| StbImageWriteSharp | 1.16.7 | Core | image writing |
| xunit | 2.9.3 | Tests | test framework |
| xunit.runner.visualstudio | 3.1.4 | Tests | runner |
| Xunit.SkippableFact | 1.5.85 | Tests | skip tests when game data absent |
| Microsoft.NET.Test.Sdk | 17.14.1 | Tests | runner |
| coverlet.collector | 6.0.4 | Tests | coverage |

## Native editor additions (v2)

| Package | Version | License | Purpose |
| --- | --- | --- | --- |
| [Nodify](https://github.com/miroiu/nodify) | 7.3.0 | MIT | WPF quest workspace and component canvases; hosted in data and map windows |

## npm (MapEditor / viewport)

| Package | Version | Purpose |
| --- | --- | --- |
| pixi.js | ^8.20.1 | 2D rendering |
| typescript | ^7.0.2 | language |
| vite | ^8.2.2 | build/dev server |
| vitest | ^5.0.0 | tests |

## Local game data (not in git, ~72 GB total in v1)

- `game/` - 7.8 GB extracted client data
- `game_pak/` - 64 GB pak files

Do not copy these. Junction to the v1 copies or point config at them. Decision pending with Alchemist.
