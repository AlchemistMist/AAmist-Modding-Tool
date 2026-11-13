"""Render reviewed culture selections as PNGs, using real in-game item icons."""
import collections
import hashlib
import json
import re
import sqlite3
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont
from npc_card_curation import PROFILES

ROOT = Path(__file__).resolve().parents[1]
DATA = ROOT / 'MistBin/Mist_game_data'
OUT = DATA / 'npc_cards/01 Zones'
GAME_ICONS = ROOT / 'game/ui/icon'
DB = DATA / 'db/mist_compact.sqlite3'
FONT = Path('C:/Windows/Fonts/segoeui.ttf')
BOLD = Path('C:/Windows/Fonts/segoeuib.ttf')
REGULAR = ImageFont.truetype(str(FONT), 27)
SMALL = ImageFont.truetype(str(FONT), 22)
HEADING = ImageFont.truetype(str(BOLD), 32)
TITLE = ImageFont.truetype(str(BOLD), 70)
COLOURS = {'bg': '#18252a', 'card': '#203137', 'edge': '#b29763', 'light': '#f2ead9', 'muted': '#c8c7b6', 'accent': '#d8bd7f'}

class ChestImages:
    """Use matching, intact equipment previews; fall back to the game's item icon."""
    def __init__(self, db):
        self.db = db
        self.assets = collections.defaultdict(list)
        self.checked = {}
        for folder in (ROOT / 'MistBin/data/npc-outfits/images/pieces', ROOT / 'MistBin/data/equipment/images/pieces'):
            manifest = folder / 'thumbnail-manifest.json'
            if not manifest.exists(): continue
            for record in json.loads(manifest.read_text(encoding='utf-8')).values():
                if record.get('status') != 'rendered' or record.get('warnings') or record.get('width') != 512 or record.get('height') != 512: continue
                try:
                    identity = json.loads(record['identity'])
                    if len(identity[2]) != 1: continue
                    path = identity[2][0]['cdf'].lower()
                    self.assets[path].append((identity[1], folder, record))
                except (KeyError, IndexError, ValueError, TypeError): continue

    def valid(self, folder, record):
        image = folder / record.get('image', '')
        key = str(image)
        if key in self.checked: return self.checked[key]
        try:
            valid = image.is_file() and hashlib.sha256(image.read_bytes()).hexdigest() == record.get('imageHash')
            for path, expected in record.get('dependencies', {}).items():
                f = Path(path)
                actual = hashlib.sha256(f.read_bytes()).hexdigest() if f.is_file() else 'missing'
                if actual != expected: valid = False; break
        except OSError: valid = False
        self.checked[key] = valid
        return valid

    def get(self, pack, npcs):
        row = self.db.execute('SELECT shirt_id FROM equip_pack_cloths WHERE id=?', (pack,)).fetchone()
        item = row[0] if row else 0
        contexts = set()
        for npc in npcs:
            filename = npc['model_file'].replace('\\','/').rsplit('/',1)[-1].lower()
            match = re.match(r'^(nu|ha|el|dw|fa|fe|wa|wb|da)_([mf])(?:_|\.)',filename)
            if match: contexts.add(match.group(1).replace('wb','wa') + '_' + match.group(2))
        if contexts and item:
            query = '''WITH RECURSIVE roots(id) AS (
                SELECT x.asset_id FROM item_armors ar JOIN item_armor_assets x ON x.armor_asset_id=ar.asset_id WHERE ar.item_id=?
                UNION SELECT aa.default_asset_id FROM item_armors ar JOIN armor_assets aa ON aa.id=ar.asset_id WHERE ar.item_id=?),
                chain(id) AS (SELECT id FROM roots UNION SELECT a.more_asset_id FROM item_assets a JOIN chain c ON c.id=a.id WHERE a.more_asset_id>0)
                SELECT DISTINCT a.path FROM chain JOIN item_assets a ON a.id=chain.id WHERE a.path<>'' ORDER BY a.path'''
            for (path,) in self.db.execute(query,(item,item)):
                for context, folder, record in self.assets.get(path.lower(), []):
                    if context not in contexts or not self.valid(folder,record): continue
                    try: return Image.open(folder / record['image']).convert('RGBA'), 'preview'
                    except (OSError, ValueError): pass
        icon = self.db.execute('SELECT ic.filename FROM items i LEFT JOIN icons ic ON ic.id=i.icon_id WHERE i.id=?',(item,)).fetchone()
        if icon and icon[0] and (GAME_ICONS / icon[0]).is_file():
            try: return Image.open(GAME_ICONS / icon[0]).convert('RGBA'), 'icon'
            except (OSError, ValueError): pass
        return None, ''

def wrap(draw, text, font, width):
    words = str(text).split()
    lines, line = [], ''
    for word in words:
        candidate = (line + ' ' + word).strip()
        if line and draw.textlength(candidate, font=font) > width:
            lines.append(line)
            line = word
        else: line = candidate
    if line: lines.append(line)
    return lines

def example_line(draw, prefix, names, width):
    """Fit complete names rather than clipping an example mid-name."""
    result = prefix
    for name in list(dict.fromkeys(names))[:3]:
        candidate = result + (', ' if result != prefix else '') + name
        if draw.textlength(candidate, font=SMALL) > width: break
        result = candidate
    return result if result != prefix else prefix + 'see NPC Outfit mode'

def main():
    evidence = json.loads((DATA / 'npc_cards/evidence.json').read_text(encoding='utf-8'))
    db = sqlite3.connect(f'{DB.as_uri()}?mode=ro', uri=True)
    chest_images = ChestImages(db)
    OUT.mkdir(parents=True, exist_ok=True)
    all_uses = collections.defaultdict(dict)
    for zone, rows in evidence.items():
        for row in rows:
            humans = [n for n in row['npcs'] if n['playable_model']]
            if humans: all_uses[row['pack_id']][zone] = len(humans)
    for zone, profile in PROFILES.items():
        records = {r['pack_id']: r for r in evidence[zone]}
        missing = [p for group in ('local','shared','enemies') for p in profile[group] if p not in records]
        if missing:
            print(f'{zone}: absent packs skipped: {missing}')
        sections = [(label, [records[i] for i in profile[key] if i in records]) for label, key in
                    [('LOCAL AND REGIONAL STYLES','local'), ('SHARED SERVICES AND GROUPS','shared'), ('ENEMIES - SELECTED HUMANOID PACKS','enemies')]]
        # Large canvas with enough space for all explicitly selected packs.
        height = 850 + sum(85 + max(1, len(rows)) * 210 for _, rows in sections)
        image = Image.new('RGB', (1800, height), COLOURS['bg'])
        d = ImageDraw.Draw(image)
        d.line((60, 174, 1740, 174), fill=COLOURS['edge'], width=2)
        d.text((64, 48), 'NPC CULTURE ATLAS  /  ZONE', font=SMALL, fill=COLOURS['accent'])
        d.text((64, 84), zone, font=TITLE, fill=COLOURS['light'])
        y = 207
        for line in wrap(d, profile['reading'], REGULAR, 1640):
            d.text((70,y),line,font=REGULAR,fill=COLOURS['light']); y += 39
        y += 12
        for line in wrap(d, 'READ WITH CARE  ' + profile['caution'], SMALL, 1640):
            d.text((70,y),line,font=SMALL,fill=COLOURS['accent']); y += 32
        y += 20
        for section, rows in sections:
            d.text((70,y),section,font=HEADING,fill=COLOURS['accent']); y += 52
            if not rows:
                message = ('No confidently selected humanoid enemy pack in this sample.' if section.startswith('ENEMIES')
                           else 'No distinct local style established from these placements.' if section.startswith('LOCAL')
                           else 'No shared outfit selected in this sample.')
                d.text((78,y), message, font=REGULAR, fill=COLOURS['muted']); y += 165
            for row in rows:
                d.rounded_rectangle((65,y,1735,y+190), radius=8, fill=COLOURS['card'])
                pack = row['pack_id']
                icon, kind = chest_images.get(pack, [n for n in row['npcs'] if n['playable_model']])
                if icon:
                    icon = icon.resize((170,170), Image.Resampling.LANCZOS if kind == 'preview' else Image.Resampling.NEAREST)
                    image.paste(icon, (82,y+10), icon)
                else:
                    d.text((83,y+39), 'No chest', font=SMALL, fill=COLOURS['muted'])
                    d.text((83,y+66), 'icon', font=SMALL, fill=COLOURS['muted'])
                d.text((275,y+20), f"#{pack}  {row['pack_name']}", font=REGULAR, fill=COLOURS['light'])
                uses = all_uses[pack]
                others = sorted(((z,n) for z,n in uses.items() if z != zone),key=lambda x:(-x[1],x[0]))
                places = ', '.join(f'{z} ({n})' for z,n in others[:3]) or 'none indexed'
                line = f"{uses.get(zone, 0)} humanoid NPC definitions here  |  {len(uses)} indexed zones  |  Other: {places}"
                for i, part in enumerate(wrap(d,line,SMALL,1400)[:2]):
                    d.text((275,y+65+i*27),part,font=SMALL,fill=COLOURS['muted'])
                candidates = [n for n in row['npcs'] if n['playable_model']]
                if section.startswith('ENEMIES'):
                    candidates = [n for n in candidates if n['faction_id'] in (3,115,137,161) and n['aggression']=='t']
                else:
                    non_hostile = [n for n in candidates if n['faction_id'] not in (3,115,137,161)]
                    if non_hostile: candidates = non_hostile
                prefix = 'Hostile candidates: ' if section.startswith('ENEMIES') else 'Examples: '
                line = example_line(d, prefix, (n['name'] for n in candidates), 1400)
                d.text((275,y+150),line,font=SMALL,fill=COLOURS['accent'])
                y += 210
            y += 18
        # Crop the spare layout space after measuring all sections, then add a footer.
        height = y + 135
        image = image.crop((0, 0, 1800, height))
        d = ImageDraw.Draw(image)
        d.rectangle((24, 24, 1775, height-25), outline=COLOURS['edge'], width=3)
        footer = 'Chest previews or item icons only, not full outfits. Counts are distinct NPC definitions, not spawn population.'
        d.line((65,height-115,1735,height-115),fill=COLOURS['edge'],width=2)
        d.text((70,height-100),footer,font=SMALL,fill=COLOURS['muted'])
        d.text((70,height-68),'World placements only; cinema excluded. Pack and faction context require human review.',font=SMALL,fill=COLOURS['muted'])
        safe = re.sub(r'[<>:"/\\|?*]','',zone)
        image.save(OUT / f'{safe}.png', optimize=True)
        print(zone, image.size)
    db.close()

if __name__ == '__main__': main()
