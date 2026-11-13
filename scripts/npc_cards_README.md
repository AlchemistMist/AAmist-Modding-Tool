# NPC culture atlas

The PNGs are curated references, not a claim of canonical cultural ownership. The zone sheets show selected local or regional packs, cross-zone groups and services, and selected humanoid enemy examples. The group sheets compare factions, gangs, vendors, story characters and event costumes.

## Reading the counts

- Evidence comes from the configured main-world `level_design/zone` placement files, the active `mist_compact.sqlite3`, NPC spawner membership, and `equip_pack_cloths` assignments. Nested spawners and NPC groups are resolved. Editor/server duplicate placements are deduplicated per NPC, zone key and placement ID.
- Counts are distinct NPC definitions in a named zone, not the number of individuals placed, a census, or a probability that a style originated there. The same NPC definition may occur in several zones. A pack's listed other zones are examples, not a complete itinerary.
- The humanoid filter uses playable-race/people actor-model paths as a conservative proxy. It can miss unusual humanoid models. Clothing packs assigned to animals or other models are excluded from card counts.
- Enemy rows are hand-selected examples with an aggressive NPC definition in the Horror, Hostile, Bloodhands or Pirate faction. The aggression field alone is not proof of hostility to a particular player. These examples are not a complete enemy list, and faction context or story state may change the encounter.
- Cinema placements are excluded from the counts. World placement trees can still contain seasonal events, story variants, cross-server characters, travelling factions and common services. The editorial notes call out observed examples, but event detection is not exhaustive.
- Illustrations use an intact cached 3D chest-piece preview matched to a wearer model and item asset when available, otherwise the game's chest item icon. These are not complete assembled outfits; a different race or gender can have a different asset. Entries without a usable preview or icon say so.

## Rebuilding

From the project directory, with Python and Pillow installed:

```
python scripts/npc_culture_audit.py
python scripts/render_npc_cards.py
python scripts/render_npc_group_cards.py
```

The audit chooses the same completed map-generation source configured for NPC Outfit mode when one is available. Curation is held in `scripts/npc_card_curation.py` and `scripts/npc_group_curation.py`; inspect changed evidence before updating the selections. Regeneration uses local assets and optional validated equipment-preview caches. It does not alter the game database.
