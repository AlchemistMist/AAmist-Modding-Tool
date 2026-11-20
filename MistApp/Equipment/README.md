# Equipment Manager

Open **Equipment Manager** on the module bar. Its **Manage** context contains:

- **Asset viewer** and **Equipment sheet**: independent pop-out windows.
- **Refresh compact baseline**: rescan compact paths and local wearable files.
- **Generate thumbnails now**: scan saved draft parts and render changed inputs with Blender.
- **Cancel generation**: stop the Blender process without changing source game assets.
- **Apply to game assets**: review saved sorting changes before applying file and compact DB updates.
- **Recover interrupted Apply**: recover an unfinished migration without overwriting later conflicting edits.

## Apply to game assets

The Apply button is available in Set Preview and the manager. Save the sorting
plan first, finish pending work, and close texture reviews. Apply closes asset
views and stops their Blender sessions before generating a read-only review.

The popup lists every planned file move/rename, folder, reference rewrite, DB
value, and review-data change with full before/after values. Blockers disable
Confirm Apply. Cancel makes no migration changes. Confirmation approves only
the exact reviewed plan; changed files or saved data require a fresh review.

The engine updates `item_assets.path` in mist_compact without replacing IDs or
other item fields. Private MTLs follow CDFs. Matching textures move with their
owners and every supported local consumer follows their paths. Validated CHR
material-name fields are patched without altering geometry or chunk offsets.
Saved sorter paths, stable notes and texture-review annotations are rebased.

Backups and a recovery journal cover affected files and both databases.
Interrupted operations block further equipment access until recovered. The
recovery action refuses conflicting later edits, notifies the user, and does
not replace whole live databases with old copies.

The app builds cleanly. Targeted equipment regressions, isolated WPF review
checks (600 rows, scrolling, Cancel, blockers and stale confirmation), and the
packaged C#-to-Python fixture bridge pass. No real Apply was performed during
these checks. Python 3.11 or later is required. Test-client deployment remains
undecided.
See [migration rules and checks](../../scripts/equipment_asset_migration.README.md).

## Persistence

`MistBin/data/app.sqlite3` contains two equipment tables with explicit sheet columns:
`equipment_baseline` (generated) and `equipment_edited` (editable).
The sheet's **Save to app DB** writes only the edited table in a transaction.
Existing edits, renamed families, and deleted rows survive baseline refresh.
Only previously unseen baseline rows are seeded into the edited table.
An internal stable row ID follows each row through renames and spreadsheet sorting.
Concurrent changes to the edited table block a stale save.

The app does not load or write equipment CSVs. Ordinary sorting and Save changes
do not modify compact or game files. Levels, slot assignments, new families,
comments, and actions remain plans until the separate Apply review is confirmed.
The viewer assembles previews from saved edited slot assignments.
Tokens in slot cells accept semicolon-separated slot asset names, contextual asset
names, or exact game-relative CDF/CHR/CGF paths. Wrong slots and unresolved tokens
are reported. Non-sheet slots such as capes retain their original source links.

Baseline inventory comes from compact item_assets paths plus local wearable files.
Set names and levels use linked items, excluding categories 83 and 86. A single
item keeps its full name. Multiple items use the most common slot-stripped name.
Different levels show `mixed`. Unmatched entries have an agent note.

## Thumbnails

Sources are read from `game` beside MistBin. Only files actually present there
are used. Missing files, textures, and unsupported CDF settings are reported.
The installed `io_scene_archeage` Blender add-on imports CDF, CHR, and CGF inputs.
Blender 4.3 is detected in Program Files; another executable can be selected.

Cache, request, report, and log files live in `MistBin/data/equipment`.
Thumbnail names are content hashes covering family/context, selected parts,
resolved mesh/material/texture contents, renderer, Blender version, and add-on
code. A matching image and matching dependencies are reused. Changes to a family,
part, or dependency create a new thumbnail name. The scan does not remove old cache
images. Save edits before generation. First full generation can take substantial
time; no automatic full rendering is started on module open.

## Frontend maintenance

Run `npm ci` then `npm run build` in this folder. Univer is bundled locally.
`node smoke.cjs` checks the offline sheet and viewer using synthetic data.
Set `EQUIPMENT_CHROMIUM` to an existing Chromium executable or run
`npx playwright install chromium`. Tests intercept requests; no web server is started.

Author: AAmistAI

## Viewer loading

Show all is enabled by default. Result batches contain 500 entries and are added
in short UI steps. Open preview grids are built one per frame near the visible
area; distant entries keep placeholders until approached. Category Show/Hide
buttons are inside each collapsible family-button group.

## Costume set previews and progress

Select the **Armour Asset Manager** mode in Equipment Manager. Use its new-window
button for additional independent, non-topmost windows. Select a race/gender and use the piece grid;
each family has one row with its available slots across the row. Search and slot
filters retain the other slots in each matching family. Results load 500 families
at a time as the piece grid scrolls.

Click a grid piece to select it. The slot columns display cached piece images,
without repeated slot labels or a separate single-piece panel.
Selected parts stay above search in a fixed strip. Small x buttons remove them.
Orange means a selected piece is not in the last rendered assembled image. Green
means that exact slot/path is in the image. **Refresh set preview** renders a
snapshot of the current selection. Later changes stay orange until refreshed.
The assembled preview uses the full right-hand panel. Male/Female are separate
toggle buttons and race is a dropdown. **Refresh on asset change** enables a
debounced refresh after selecting or removing pieces. While Blender is busy, only
the latest pending selection is queued. The default remains manual refresh.

**Generate pieces** in the module context pre-renders unique race/gender/part
images at 512 by 512 into the shared `data/equipment/images/pieces` cache. The grid
uses these thumbnails and single-piece previews reuse them after checking input
hashes. Missing piece thumbnails can be prepared with Generate pieces. Assembled images
render at 800 by 1200 in a private system-temp directory. The PNG is sent to the
window as an in-memory data URI, then its request, log, manifest and image files
are deleted. Closing a window releases its displayed image and stops its job.
Stale owned scratch directories and legacy per-window assembled-preview caches
are cleaned on the next Equipment Manager use when no other Mist instance is
running. Shared piece/catalogue thumbnails are retained. Selections do not change
either equipment table or source game files.

The main status bar displays live processed/total, rendered, reused, failed, and
warning-image counts. Missing textures/materials still produce a preview, with
warnings, and do not increase the failed count. Missing models or unreadable
geometry remain failures. Cached failures are retried on the next generation run.
Cancel generation stops bulk work. Each preview window has its own Cancel render
button; closing that window also stops its render.

Run `node set-preview-smoke.cjs` for selection, queue, layout and warning-preview
checks. EquipmentRenderTests and EquipmentPieceCacheTests cover request validation,
structured counts, deduplicated generation plans, and shared cache invalidation.

## Parallel Blender workers

The module context has a **Blender workers** control (1, 2, 4, 6, or 8). It applies
to both Generate thumbnails now and Generate pieces. The default is 4 on machines
with at least 16 logical CPU cores, 2 on machines with at least 8, otherwise 1.
The selected value is stored with the module workspace. Set-preview renders stay
single-worker so an individual preview does not launch a bulk pool.

Bulk requests are partitioned by race/gender image cell. Each Blender process has
an independent request, checkpoint manifest, summary, and log in a unique workers
run directory. Image filenames remain content-addressed and valid prior images
are reused. Only the coordinator publishes the shared manifest after all workers
stop. Completed checkpoints are merged even after cancellation or a worker crash.
The status bar sums counts across workers; Cancel generation stops the entire pool.

CPU thread limits per process leave headroom for the app. More processes also use
more memory and share GPU/disk resources, so the highest count is not necessarily
the fastest. The renderer's image signature is unchanged by worker scheduling;
adding workers alone does not invalidate existing valid thumbnails.

## Scrolling performance

The set-preview grid loads data in 500-family batches but mounts only visible rows
plus an overscan buffer. Spacer rows preserve the scroll range. Selections are
stored outside the row DOM and survive scrolling, search and thumbnail refreshes.
The asset viewer releases offscreen image grids while preserving their measured
heights, and skips layout/paint work for offscreen entry shells.

Both viewers share a viewport-aware thumbnail loader. Only two fetch/decode jobs
run per window at once; images decode asynchronously, and obsolete queued work is
retired when rows leave the DOM. Content-addressed PNGs use browser caching while
catalogue/manifest responses stay uncached. Blender processes start BelowNormal
CPU priority, and aggregate worker progress updates are coalesced. These settings
apply to future jobs; the current running job is not altered by source edits.

Run `node scroll-smoke.cjs` to check bounded row/grid DOM, preserved selections,
500-result continuation and the thumbnail request budget against a large catalogue.

## Enlarged asset popup

Click an asset image (or focus it and press Enter) to open the large preview.
Mouse wheel and +/- zoom around the pointer/centre, dragging pans the image, and
Fit resets the view. Escape, Close, or a pointer click outside the dialog closes
it. A drag ending outside the dialog is not treated as an outside click.

The detail panel reads the selected cell's CDFs from the local game tree, follows
their Model File and Material links, then lists Texture File references from the
MTLs. Only filenames are displayed. Compiled DDS fallbacks are resolved where the
MTL names TIF/TGA/etc.; missing models/materials/textures are marked. A CDF with no
explicit material link is identified rather than guessing a material from its name.
The read-only endpoint accepts catalogue entry/context IDs, not arbitrary file paths.
XML external entity loading is disabled, and references must stay in the game root.

`node image-dialog-smoke.cjs` checks zoom, drag, close gestures and metadata display.
EquipmentAssetDetailsTests cover CDF/MTL resolution and safe XML parsing.

## Asset viewer full-range scrolling

The asset viewer reserves vertical space for all matching entries immediately.
Lightweight frames and summary text are then prepared automatically in 500-entry
batches, yielding between short chunks. The scrollbar no longer ends at the first
loaded batch. Dragging far down the list can reach distant entries while their
images are still unloaded. Nearby grids and thumbnails are loaded on arrival;
previous offscreen grids are released as before. The temporary reserved space is
replaced by real frames without adding another page or a Next button.

## Persistent native Blender preview

Refresh / open 3D preview starts one owned Blender process for each set-preview
window. Native CGF/CHR/CDF files are imported by the installed io_scene_archeage
add-on. No GLB conversion is used. The process stays open between updates;
unchanged pieces remain loaded and only changed pieces are imported. Blender's
normal viewport controls provide orbit, zoom and pan. Fit 3D view recentres the
preview. Updating a set preserves the current view unless Fit is requested.

The app and Blender exchange per-request JSON files through a private temporary
session directory. Blender applies commands on its main-thread timer and captures
the active viewport. PNG results are loaded into app memory and removed from disk.
Closing the set-preview window closes only its owned Blender process and removes
its session files. An app heartbeat lets an orphaned process exit. Failed imports
do not require throwing away a healthy existing scene. This is a read-only viewer,
not a game-file export workflow.

## Visual asset organization and stable change tracking

Enable **Organize assets** in Costume set preview. Select a piece or click a
family label, then use **Rename / reindex set**, **Rename / move piece**, or
**New family**. Family name and index are separate inputs. Whole-set operations
plan names for every part in that row. Per-piece operations move the piece to the
matching family/index row, creating it when necessary. To use an occupied target,
explicitly enable Swap occupied names / slots. Drag-and-drop between matching
slot columns moves to an empty cell or swaps occupied pieces across all contexts.
Different equipment slots cannot be mixed by a drop.

These are app-database plans only. Source tokens and native file paths remain
unchanged, so thumbnails and native previews still use the existing game files.
A SHA-256 identity derived from each original logical source token follows that
piece independently of row positions, names or spreadsheet sorting. Set row IDs
also remain unchanged during set renames. The equipment_changes table appends
transactional before/after records for rows and logical pieces, including source
filenames, original family and planned name. Swap records share a batch ID.
**Change record** displays current original-to-planned names plus history, loaded
500 records at a time while scrolling. These editing commands save plans only;
the separate Apply review controls compact updates and game-file renames.

Sheet saves carry a workspace revision. A sheet left open before a visual edit
cannot silently overwrite newer plans; reopen it first. Successful visual edits
refresh the other set-preview windows without resetting their selected source
pieces. Tests cover stable IDs, row sorting, rename/index swaps, per-piece moves,
capes across gender contexts, history, reload, and stale revisions.

Loaded thumbnail row nodes are kept in a bounded recent-row cache. Known loaded
thumbnail URLs bypass the first-load queue, so returning to loaded rows does not
blank them just to wait for the queue again. New image requests remain limited.

Run `node organizing-smoke.cjs` for visual planning commands, drag/drop and history
checks. EquipmentOrganizingTests cover persistence and untouched compact paths.

## Shared Blender infrastructure

Opening Armour Asset Manager warms one native Blender session asynchronously, before
an asset is selected. Manage mode does not warm Blender. The first preview leases that process. Simultaneous
previews use separate sessions, so their models and cameras stay independent.
Closing a preview returns one detached session to the pool; extra idle sessions
are stopped. Closing the manager stops all sessions owned by that manager.

- `MistCore/Blender`: native-asset DTO, session transport/pool, scratch cleanup,
  batch rendering, worker planning, executable discovery and bundled Python scripts.
- `MistUi/Blender`: shared WPF raw-frame viewport surface and executable selection.
- Equipment code retains catalogue validation, thumbnail requests and draft edits.

Other modules can reference MistCore and MistUi directly, without referencing
MistApp or the Equipment Manager. Call `BlenderSessionPool.WarmAsync`, acquire a
lease, then pass game-relative `BlenderAsset` paths to its session. Dispose the frame surface before releasing the lease. Dispose the pool when its owner
closes. Runtime scripts are copied transitively to the output `Blender` folder.

## Texture review

**Texture review** opens an independent review window. Filter by family, equipment
slot, map type (Diffuse, Specular, Normal), or text. **Hide duplicate textures**
(default on) shows each game-relative texture path once after filtering, regardless
of how many materials use it. Disable it to see every usage. UV source choices
retain the models that share the selected map. Missing local maps report an
error without changing game data. DDS maps decode directly, using a stored mip
up to 2048 pixels for display. UV overlay reads native CDF/CHR/CGF geometry via
the shared Blender add-on; choose the source variant when a map is shared. UV V
coordinates are flipped for image display. The overlay is clipped to the map.

Enable **Edit mode** to save map comments or create numbered reusable issues.
Click an issue number to flag/unflag the selected map. Coloured boxes at the
bottom count flagged textures across this review module, not only the filter.
Issue buttons keep keyboard focus in the texture list. In Edit mode, press 1-9
(top row or numpad) while the texture list has focus to toggle that numbered issue.
Held keys and modified shortcuts do not toggle repeatedly; typing in text fields
is unaffected.

Comments save explicitly with Save, and also when changing maps, leaving edit
mode, or closing the window. Issue flags save immediately. CSV exports update
on each save. See `MistCore/Review/README.md` for agent data contracts.

Texture review excludes Skin/Humanskin and Cut/proxy materials by default. Both
filters can be disabled. UV edges are selected per polygon using its native
material ID and the exact resolved texture map, not every material in a CHR.
Cut proxy cross/box faces are excluded, while native UV coordinates and the
image-orientation V flip are preserved.

Click a displayed texture for an in-window popup. Wheel zooms, Pan drags,
Circle drags an ellipse, and Text places the toolbar text at the clicked point.
Undo removes the last mark. Edit mode enables marking; Save SVG or closing the
popup saves self-contained SVG plus editable JSON. Escape and outside click
close the popup. Agent CSV links the annotation files using stable texture IDs.

**Show set** compares the selected texture family's maps across all gear slots in
the centre display, ignoring the slot and text-search filters for the comparison.
It retains the map type and skin/cut exclusions. With All maps selected, it uses
the selected map's type (Diffuse if no map is selected). Unique map files are
shown under Head, Chest, Gloves, Legs, Feet and Cape headings, with other slots
following. Click a map card to review or annotate it. Show single returns to the
single-map display. Set previews load progressively and stop when filters change.

Blender preview workers start minimized, with explicit 800x600 bordered geometry
and `--no-window-focus`, then are hidden when their script is ready. No external
window is parented or owned by Mist. Blender imports and GPU drawing remain in
an independent process, so its GUI input queue is not joined to Mist's queue.
These options affect only Mist-owned workers, not normal Blender preferences.

`BlenderFrameChannel` owns a bounded, page-file-backed named shared-memory map.
Blender GPUOffScreen publishes top-down BGRA frames using an odd/even sequence;
`BlenderFrameView` presents only complete frames in an ordinary WPF image.
Camera deltas use cumulative shared-memory controls, not per-frame JSON, PNG,
or cross-process window messages. Small JSON commands still request scene edits.
The previous completed frame stays visible while an asset imports. Movement uses
a bounded 640-pixel longest edge, then refines to 1024 pixels after input stops.
The first frame must reach the requested scene generation before reporting ready.

Closing a preview disposes its frame surface before returning the session lease.
A cancelled or stalled update stops only its private worker. Shared maps are
released on session disposal; live pixels create no temporary image files.

## Gender-aware set sorter

Custom Set Preview shows Male then Female for the selected race. A wide piece
area pairs them side by side; a narrow area stacks Male above Female. The gender
buttons select the assembled preview context, not which rows are visible.

Enable **Edit mode** to organize:

- Right-click the family name and choose **Insert row above/below**.
  This creates a blank indexed row and increments later indices within the same
  named family. Other named families are unchanged.
- Drag the family name onto another index to move both genders together.
  Drag the small **M** or **F** handle to move only that gender. Assignments
  rotate through the intervening indices within the same named family. All
  races move together; a gender-only move leaves the opposite gender in place.
- Drag a piece onto the same slot and gender to swap. Hold **Shift** while
  dropping to add another variant instead, such as pants and a skirt.
- Scroll position is retained when saved plans refresh.

Assignments retain original source paths. Asset plans carry `Gender`, a stable
per-gender `AssetId`, and `LegacyAssetId` to link earlier combined identities.
Core slot fields use `m:token` / `f:token` after an organization edit. Unscoped
legacy tokens still resolve to their available genders; existing plans are not
written merely by opening the sorter. Same-slot variants receive distinct
planned `_v01`, `_v02` names. Original game files are never renamed by this UI.
Moves and comments remain in the shared in-memory session until **Save changes**.
Draft operations run on a worker and do not write to the database. **Undo** and
**Redo** use session history; **Reset session** returns to the last save point.
Closing the app discards unsaved changes. Closing just one preview keeps the
shared session available in the other windows. Saves store the current mapping
and comments in one transaction, not a permanent audit entry for every move.

Right-click a piece or family for **Note / Action**. Note is for personal notes;
Action is for agent instructions. Green and blue dots identify them, and hover
text shows their contents. Asset comments use stable source/gender identities;
family comments follow the whole family when reordered or renamed. A gender-only
move leaves family comments on that family row. Conflicting open comment drafts
are retained and must be reopened against the latest saved session revision.

## Two-window sorting

Use **New Armour Asset Manager window** inside Armour Asset Manager.
Select the **Armour Asset Manager** mode, then press **Open Armour Asset Manager**
to open or focus its window. Selecting the mode alone does not start Blender. Each window leases its own Blender worker, frame surface,
camera and selection. Searches and scroll positions remain independent.

Enable **Edit mode** in both windows. Drag a piece from the source window onto
the matching slot and gender in the destination window. Drop swaps occupied
pieces; **Shift-drop** adds a variant. Both windows reload the shared session without
resetting their search or scroll position. Source and destination revisions are
checked at the drop, so edits in another window cannot silently overwrite them.
The drag includes a tagged text fallback for transfers between WebView2 controls.
Original game assets are unchanged.


## Planned CHR ownership

Right-click a sorter piece and choose **Make owner** to designate it as the owner of
its referenced CHR. This is a session edit: Undo, Redo, Reset session, and Save
changes apply. Saving stores ownership in `equipment_chr_owners` in app.sqlite3,
not in game files. Only one piece can own each source CHR; selecting another
consumer replaces the planned owner. Ownership follows the stable asset identity
when families are renamed or pieces are moved. The tooltip shows the planned
owner and CHR filename.

`EquipmentStore.ChrOwnershipPlans()` exposes the source CHR, stable owner asset ID,
owner CDF, current family, and planned CHR filename for the Apply planner.
The output filename uses the owner CDF race/gender and current planned piece name.
Apply puts the CHR in the migrated owner's `chr` subfolder, checks collisions,
revalidates ownership, and updates supported CHR consumers across the local
game tree, not just families visible in the sorter. A unique same-name or
exclusive consuming CDF can supply an owner when no explicit choice is saved.
Ambiguous ownership blocks Apply instead of selecting a consumer arbitrarily.
No CHR is moved, renamed, or rewritten by Make owner or Save changes.

## Armour Asset Manager

Neither Manage mode nor selecting Armour Asset Manager mode starts Blender.
Opening an Armour Asset Manager window starts the shared preview service on demand. Thumbnail and piece generation start their own
background Blender workers and do not require opening this mode first.

Families remain visible when the selected race has no pieces. Red slot outlines
identify slots where the selected race is missing a piece or other non-Daru
races are missing it. Hover lists available or missing races for that gender
and slot, alongside the normal asset details.
Daru remains separate. Icons resize with the window, up to the persisted Max icons setting (32 to 128 px).
Male and female always share one row; narrow windows scroll horizontally at the
minimum icon size.

Bottom-left dots report current referenced-file ownership by family entry, slot,
gender and race where encoded in the filename. Omitted prefixes are unrestricted: a
race-only diffuse can belong to both genders, and a prefix-free diffuse can belong
to all matching family/slot entries that reference it. Explicit prefixes must match. Green means CHR and diffuse,
blue diffuse only, red CHR only. Race-less gender-prefixed files can belong to
the matching entry in multiple races. A matching outfit diffuse counts even if
other material textures are external consumers. Folders do not establish ownership.
Saved Make owner choices remain planned migration overrides in the tooltip,
not current ownership dots. Comment dots remain in the top-right corner.
