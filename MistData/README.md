# Asset relations

`asset-relations.csv` is the portable CDF-to-CHR index bundled with the application and copied to `Mist_game_data` during build. It contains only meshes referenced by CDF Model elements, with game-relative paths, race, gender, and the render asset name.

Rebuild through **Assets > Update asset relations...**, choosing an extracted game root or characters folder. The source directory is not stored in the application. Rebuilds replace the runtime CSV atomically and refresh open relationship windows. An empty or failed scan preserves the previous CSV. To distribute a refreshed index in future builds, copy the runtime CSV back here.

The initial index contains 27,713 links from 27,714 CDFs; one malformed CDF was skipped. Equipment renders live under `Mist_game_data/icons-3d/equipment` and are resolved recursively as `<asset>_m.png`, `<asset>_m_b.png`, `<asset>_f.png`, and `<asset>_f_b.png`.

## AH bot CSVs

`ahbot/*.csv` are the ten initial server CSVs from `E:\_Mist_Builds\Test_Build\Server\AhBot\Data`. Builds copy them to `MistBin\Mist_game_data\ahbot`, alongside the working database folder. The editor writes the runtime copies only; it does not deploy to the server.

Open **Items > AH bot**, select a CSV, then **Edit**. Select an `ItemTemplateId` cell and an item in the left search, then choose **Add item to selected cell**. This fills the ID and Name and refreshes the icon. Use **Add row** for new entries, **New CSV** for another file, and **Apply** to validate and save. Prices use gold and invariant decimal notation. Draft rows and the selected CSV are included in workspace state.

Items owns `AhBotService`, exposed to Crafts through `IAhBotPrices`. `CraftService.GetAhBotPrices(itemId, gradeId)` reads saved prices, excludes disabled entries, and returns all matching CSV entries with their filenames. It does not silently choose between conflicting files or include unsaved editor drafts.

The editor is a native WPF grid, not Univer. It preserves the server CSV columns, including quoted comments and `unlimited` values. Icons are display-only and are never exported.

## Equipment crafting

The recipe navigator searches item names, item IDs and recipe IDs. It includes every Character Equipment recipe output plus equipment from other or unlisted categories. B/C/D and equipment-slot filters narrow the search. Results show icons, Item ID, Name and Recipe in batches of 500. Recipes, Armour sets and Items remain available when search content is hidden. Resizing search moves the workspace tabs; hiding search expands content without shifting the headers.

### Sets are item lists

`data/app.sqlite3` contains `equipment_craft_sets` (set names) and `equipment_craft_set_items` (only `set_id` and `item_id`). There is no fixed-slot or recipe-link field in set membership. The app backs up and migrates previous slot-based membership automatically, preserving every distinct item ID. Slots are resolved from current game item data and displayed only as section headers. Several items can share a resolved slot.

Select a set to preview its icons, item names and item levels. Double-click it or use Open set to create a workspace tab. Each item has one outer card, with its selection highlight around the entire card. The set-level + Item action adds membership. The item-level + Craft action creates another blank recipe draft for that item.

### Recipes are children of items

All crafts producing an item are discovered through `craft_products`, not stored as set membership. The item card shows these as recipe tabs. An item with no recipe starts with an empty new-craft draft. Select the item card and its recipe tab, then double-click a result in Items or use Add material. Only the selected recipe receives the material. Apply saves that recipe to the game DB; Revert clears a new draft or reloads that existing recipe. Membership changes do not create, remove or select game recipes.

Open sets, recipe drafts, active recipe tabs, material targets, price basis, search filters and search width are stored with workspace state. Legacy workspace drafts are retained during the item-list transition. Existing shared recipes use the normal snapshot conflict check when applied from different set workspaces.

### Costs and budgets

Material cards show icons, quantities, unit and total gold costs from Items-owned AH bot prices. Floor, Midpoint and Ceiling can be toggled. Missing or conflicting prices make the total incomplete; they are never treated as free. Craft fees are included, but labor is not priced. Equipment budgets use `((10 * 2.11^((level+25)/5) * 5 * (slotCost/10)) + 1) * 2` for Basic, then multiply the whole result by `2.11^grade`. The result is copper, divided by 10,000 for comparison with gold prices. New recipes use standard craft defaults; further craft properties can be edited in Crafts Browse.
