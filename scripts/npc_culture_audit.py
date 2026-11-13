"""Build an evidence index for manual NPC culture card research.

Counts are distinct NPC definitions, not population or proof of cultural origin.
Cinema placements are deliberately excluded. Event candidates are flagged, not removed.
"""
import collections
import json
import re
import sqlite3
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DB = ROOT / 'MistBin/Mist_game_data/db/mist_compact.sqlite3'
OUT = ROOT / 'MistBin/Mist_game_data/npc_cards/evidence.json'

def main():
    # Match the source used by the app's NPC Outfit/Spawners modes when available.
    manifest = ROOT / 'MistBin/Mist_game_data/world_map_layers/main_world/generation_manifest.json'
    editor = Path('E:/_Mist_Editor/game')
    game = editor if (editor / 'worlds/main_world').is_dir() else ROOT / 'game'
    if manifest.exists():
        saved = json.loads(manifest.read_text(encoding='utf-8'))
        source = Path(saved.get('source_root', ''))
        if saved.get('completed') and saved.get('test_cells') is None and source.is_absolute():
            game = source
    world = game / 'worlds/main_world/level_design/zone'
    if not world.is_dir():
        raise FileNotFoundError(f'Zone placements not found: {world}')
    db = sqlite3.connect(f'{DB.as_uri()}?mode=ro', uri=True)
    zones = {str(k): name or internal for k, name, internal in db.execute(
        'SELECT zone_key,display_text,name FROM zones ORDER BY id DESC')}
    members = collections.defaultdict(list)
    for spawner, member, kind in db.execute('SELECT npc_spawner_id,member_id,member_type FROM npc_spawner_npcs WHERE member_id IS NOT NULL'):
        members[spawner].append((member, kind or ''))
    groups = collections.defaultdict(list)
    for group, npc in db.execute('SELECT npc_group_id,npc_id FROM npc_group_members WHERE npc_id>0'):
        groups[group].append(npc)
    def resolve(spawner, seen):
        if spawner in seen:
            return set()
        seen = seen | {spawner}
        found = set()
        for member, kind in members[spawner]:
            if kind == 'Npc': found.add(member)
            elif kind == 'NpcGroup': found.update(groups[member])
            elif 'spawner' in kind.lower(): found.update(resolve(member, seen))
        return found
    npcs = {r[0]: r[1:] for r in db.execute('''SELECT n.id,n.name,n.equip_cloths_id,n.aggression,n.merchant,n.faction_id,
        COALESCE(f.name,''),COALESCE(a.model_file,''),COALESCE(m.name,'')
        FROM npcs n LEFT JOIN system_factions f ON f.id=n.faction_id
        LEFT JOIN models m ON m.id=n.model_id
        LEFT JOIN actor_models a ON a.id=m.sub_id AND m.sub_type='ActorModel'
        WHERE n.equip_cloths_id>0''')}
    packs = dict(db.execute('SELECT id,name FROM equip_pack_cloths'))
    seen, usage = set(), collections.defaultdict(lambda: collections.defaultdict(set))
    files = sorted(world.glob('*/**/npc_spawners.g'), key=lambda p: ('zone_server' not in str(p).lower(), str(p)))
    for path in files:
        key = path.relative_to(world).parts[0]
        zone = zones.get(key, 'Zone key ' + key).strip()
        if not zone.startswith('Zone key '):
            zone = re.sub(r'[\s_-]+\d+$', '', zone).strip()
        for block in re.split(r'(?m)^spawner\s*\r?$', path.read_text(encoding='utf-8', errors='replace'))[1:]:
            ident = re.search(r'\bspawnerId\s+(\d+)', block)
            typ = re.search(r'\bspawnerType\s+(\d+)', block)
            if not ident or not typ: continue
            for npc in resolve(int(typ.group(1)), set()):
                placement = (key, ident.group(1), npc)
                if placement in seen: continue
                seen.add(placement)
                if npc in npcs and npcs[npc][1] in packs:
                    usage[zone][npcs[npc][1]].add(npc)
    pack_zones = collections.defaultdict(list)
    for zone, rows in usage.items():
        for pack, ids in rows.items(): pack_zones[pack].append((zone, len(ids)))
    result = {}
    for zone, rows in sorted(usage.items()):
        result[zone] = []
        for pack, ids in sorted(rows.items(), key=lambda item: (-len(item[1]), item[0])):
            event = bool(re.search(r'event|festival|halloween|christmas|snowball|birthday|anniversary|sn h48|snh48|valentine', packs[pack], re.I))
            result[zone].append({'pack_id': pack, 'pack_name': packs[pack], 'event_candidate': event,
                'zone_npc_definitions': len(ids), 'other_zones': sorted((x for x in pack_zones[pack] if x[0] != zone), key=lambda x: (-x[1], x[0])),
                'npcs': [{'id': n, 'name': npcs[n][0], 'aggression': npcs[n][2], 'merchant': npcs[n][3],
                          'faction_id': npcs[n][4], 'faction': npcs[n][5], 'model_file': npcs[n][6], 'model': npcs[n][7],
                          'playable_model': bool(re.search(r'/characters/(nuian|hariharan|elf|dwarf|ferre|warborn|fairy|people)/', npcs[n][6], re.I))}
                         for n in sorted(ids)]})
    OUT.parent.mkdir(parents=True, exist_ok=True)
    OUT.write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding='utf-8')
    print(f'{len(result)} zones, {sum(map(len, result.values()))} zone-pack associations from {world}: {OUT}')

if __name__ == '__main__': main()
