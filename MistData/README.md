# Private local data (not tracked)

The tool repository does not distribute game data, modded economy tables, SQL
patches, databases, or game artwork. This directory is ignored except this guide.
Use a separate private data repository and backups to record those changes.
Existing local files were not deleted by the repository cleanup.

## Optional local build inputs

- `asset-relations.csv`: private generated CDF-to-mesh index. When present, the
  Items project copies it to `MistBin/Mist_game_data/asset-relations.csv`.
  You can also regenerate the runtime index with Assets > Update asset relations.
- `ahbot/*.csv`: private server economy CSVs. When present, the Items project
  copies them to `MistBin/Mist_game_data/ahbot`. Editors modify runtime copies.
- `../MistModules/Maps/Resources/main_world_map_metadata.sqlite3`: optional
  private map reference database, copied to `MistBin/Mist_game_data/maps` if present.

These inputs are optional for compilation. Missing game data can leave related
views empty or require local source data. The tool does not fetch or create a
private data repository for you. Never force-add local data to the tool repository.
