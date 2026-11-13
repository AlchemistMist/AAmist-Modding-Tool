# Shared agent-review store

`ReviewStore` is module-neutral. It stores subjects, reusable issues, and flags in
`review_subjects`, `review_issues`, and `review_flags` in the app database.

Texture review exports on every save to:
`MistBin/data/reviews/equipment-textures/texture-review.csv` and `issues.json`.
CSV rows contain module, stable subject ID, original game-relative texture path,
family, slot, map type, per-map comment, issue number and stable ID, colour index,
shared issue comment, and UTC modification time. A map with several issues has
one CSV row per issue. Unflagged comments remain present with empty issue fields.

Agents can read UTF-8 CSV with standard CSV parsers. Fields may contain commas,
quotes and line breaks. IDs, not row numbers or display names, identify records.
`issues.json` includes issue definitions even when their count is zero. Colours
are UI palette indexes, not severity levels. Counts are flagged textures, not
CSV rows. These files are exports, not import files. App saves replace them.

Other modules can create their own ReviewStore with a separate module key and
export directory, using the same database tables. Game files are never changed.

## Texture annotations

Texture popups save circles and labels to `annotations/<subject_id>.json` and
`annotations/<subject_id>.svg` beside the CSV. The SVG embeds the displayed
texture PNG, so it is self-contained; the JSON preserves editable marks in
image-pixel coordinates and records image dimensions and the original texture
path. Agent CSV columns `annotation_svg` and `annotation_json` link these files
relative to the export directory. UV guides in the popup are view-only and are
not baked into exported annotations. Original texture files are unchanged.
