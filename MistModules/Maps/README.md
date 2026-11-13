# Map window foundation

Author: AAmistAI

Open **Map window** from the main module bar or **Windows > Map window**.
Click **Maps** to create a workspace. Repeated clicks create independent instances.
**Browse** views individual UI map DDS files. Choose a map, scroll to zoom around the cursor, drag with the left or middle mouse
button to pan, and use **Fit** to restore the complete texture. **Open DDS** opens
an individual texture. **Game folder** scans another extracted game root.

The shell order matches the data window: module bar, instance tabs, mode bar,
then content. It hosts module-owned views and disposes them when a tab closes.
Modes preserve their views while switching. Window closure preserves module
close guards. Map workspaces are not yet saved in the data-window session file.

## Adding another map module

1. Set `IModule.UsesMap` to `true` and provide a `MapWindowDescriptor`. The descriptor
   defines the module label, instance policy, modes, group and sort order.
2. Keep that module's map controls and map logic in its own `Layout` and `Services`
   files, as `MapsMapView` and `MapTextureCatalog` do here.
3. Register its mode factories in `MapWindowContentRegistry` at application startup.
   Each factory must create a fresh view for each instance.
4. Reuse `MistUi.MapViewport.DdsMapViewport` inside the view when needed. Shared UI
   references only core and contracts. Feature modules never reference one another
   or the application shell. Core and contracts remain WPF-free.
5. Implement `IDisposable` for view-owned resources. Existing
   `IDataWindowSessionContent.CanClose` is respected for modules with drafts.

## DDS rendering

Original DDS files are decoded with the existing Pfim-backed `DdsLoader`.
The viewport keeps stored mip levels and selects the smallest level whose
dimensions cover the displayed image in physical pixels, including monitor DPI.
Full texture dimensions determine mip choice even when only part of the map is
visible. Each mip renders into the same full-resolution texture rectangle, so
changing mip does not move or shrink the map.

Frozen WPF bitmap surfaces are created lazily and cached with a three-surface,
128 MiB limit (one oversized current surface may exceed the limit). The decoded
DDS pixel chain is kept for the current texture in each instance. Loading is off
the UI thread. This is CPU decode followed by WPF rendering, without disk PNG
conversion or WebView2/Pixi texture loading. It is not compressed GPU streaming.

Texture discovery prefers `ui/map/map_resources/{folder}/en_us/world.dds`, then
the non-localized `world.dds`, and also supports the older `ui/map/world` layout.
The default game root comes from `BootPaths.GameAssetsDir`. No artwork is copied
or modified. Errors appear in the module status area; a failed load preserves
the previous successful texture.

## Main world mode

**Main world** is limited to `worlds/main_world/world.xml`. It builds the cell grid
from the XML dimensions (currently 35 x 38, with 1,024 world units per cell).
The right panel has World map, Continent maps and Zone maps with independent
visibility and opacity controls. Zone maps draw above continents, then the world
map. Cell grid visibility is separate. Each module instance and mode retains its
own camera and layer settings while switching tabs/modes.

XML cells are absolute, so zone origins are not added twice. Owned 64-unit sectors
are grouped using `zones.zone_key -> zones.group_id`, and continent ownership uses
`zone_groups.target_id`. Both zones and continents are clipped by the resulting
sector geometries. Map rectangles come from `world_groups` and `zone_groups`;
artwork folders come from `map_resources.folder_name`. Y-up game coordinates are
converted to north-up screen coordinates without flipping DDS pixels.

The original client's zone rectangles in the old tool fit the supplied XML better
than the newer database's relocated map rectangles. A 45 KiB map-only snapshot,
`Resources/main_world_map_metadata.sqlite3`, contains the four necessary metadata
tables plus provenance. Its source is the old tool's
`MistBin/Mist_game_data/db/compact.sqlite3`. It ships as
`Mist_game_data/maps/main_world_map_metadata.sqlite3` next to the executable and is
opened read-only. Gameplay data stays in the current app's game database. **Map
database** selects another metadata/game database for this workspace, and **Game
folder** selects different extracted artwork/XML. Hover the bottom status for the
exact XML and database paths. **Reload maps** refreshes placements and retains layer
visibility/opacity; **Fit world** resets the camera to the XML grid bounds.

The UI `.g` files provide crop rectangles and offsets for overlay atlases. These
three base layers use complete `world.dds` images, with database world rectangles
and XML sector masks, as the old base-map implementation did. Overlay atlas crops
are not needed for this first layer set.

`WorldMapViewport` lazily decodes visible DDS images with two concurrent background
loads. It selects each image's stored mip using its displayed extent and monitor
DPI. The shared camera transforms cached clip geometry, avoiding per-frame mask
copies. Decoded textures and their current WPF mip surface use a 256 MiB eviction
budget (one oversized current texture may exceed it). DDS files are never converted
to disk PNGs. Warnings identify missing DB links/artwork and severe rectangle/mask
mismatches. The current source has 24 XML zones with no DB mapping, plus a few
partial underground-area rectangles. Missing links are skipped rather than guessed.

Surface textures, shadow/contour maps, materials, city maps, roads and entity
editing are not implemented in this mode yet.

DDS support in PixiJS v8 is opt-in via `pixi.js/dds`; compressed GPU formats also
depend on the WebGL context. See the official
[Pixi compressed texture guide](https://pixijs.com/8.x/guides/components/assets/compressed-textures),
[Pfim project](https://github.com/nickbabcock/Pfim), and
[Microsoft DDS mip-chain layout](https://learn.microsoft.com/en-us/windows/win32/direct3ddds/dds-file-layout-for-textures).
