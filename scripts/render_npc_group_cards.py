"""Render manually selected cross-zone comparison sheets."""
import collections
import json
import re
import sqlite3
from PIL import Image, ImageDraw
from npc_group_curation import GROUPS
from render_npc_cards import DATA, DB, REGULAR, SMALL, HEADING, TITLE, COLOURS, ChestImages, example_line, wrap

OUT = DATA / 'npc_cards/02 Groups and roles'

def main():
    evidence = json.loads((DATA / 'npc_cards/evidence.json').read_text(encoding='utf-8'))
    db = sqlite3.connect(f'{DB.as_uri()}?mode=ro', uri=True)
    chest_images = ChestImages(db)
    usage = collections.defaultdict(lambda: {'zones': {}, 'npcs': {}, 'name': ''})
    for zone, rows in evidence.items():
        for row in rows:
            humans = [n for n in row['npcs'] if n['playable_model']]
            if not humans: continue
            pack = usage[row['pack_id']]
            pack['name'] = row['pack_name']
            pack['zones'][zone] = len(humans)
            for npc in humans: pack['npcs'][npc['id']] = npc
    OUT.mkdir(parents=True, exist_ok=True)
    for title, profile in GROUPS.items():
        missing = [i for i in profile['packs'] if i not in usage]
        if missing: raise ValueError(f'{title}: no humanoid evidence for {missing}')
        image = Image.new('RGB', (1800, 1000 + len(profile['packs'])*210), COLOURS['bg'])
        d = ImageDraw.Draw(image)
        d.line((60,174,1740,174),fill=COLOURS['edge'],width=2)
        d.text((64,48),'NPC CULTURE ATLAS  /  '+profile['category'],font=SMALL,fill=COLOURS['accent'])
        d.text((64,84),title,font=TITLE,fill=COLOURS['light'])
        y=207
        for line in wrap(d,profile['reading'],REGULAR,1640):
            d.text((70,y),line,font=REGULAR,fill=COLOURS['light']);y+=39
        y+=12
        for line in wrap(d,'READ WITH CARE  '+profile['caution'],SMALL,1640):
            d.text((70,y),line,font=SMALL,fill=COLOURS['accent']);y+=32
        y+=22
        d.text((70,y),'SELECTED CLOTHING PACKS',font=HEADING,fill=COLOURS['accent']);y+=52
        for number in profile['packs']:
            pack=usage[number]
            d.rounded_rectangle((65,y,1735,y+190),radius=8,fill=COLOURS['card'])
            icon,kind=chest_images.get(number,pack['npcs'].values())
            if icon:
                icon=icon.resize((170,170),Image.Resampling.LANCZOS if kind=='preview' else Image.Resampling.NEAREST)
                image.paste(icon,(82,y+10),icon)
            else:
                d.text((83,y+39),'No chest',font=SMALL,fill=COLOURS['muted'])
                d.text((83,y+66),'icon',font=SMALL,fill=COLOURS['muted'])
            d.text((275,y+20),f"#{number}  {pack['name']}",font=REGULAR,fill=COLOURS['light'])
            places=sorted(pack['zones'].items(),key=lambda x:(-x[1],x[0]))
            place_text=', '.join(f'{name} ({count})' for name,count in places[:4])
            info=f"{len(pack['npcs'])} distinct humanoid NPC definitions  |  {len(places)} indexed zones  |  Examples: {place_text}"
            for i,line in enumerate(wrap(d,info,SMALL,1400)[:2]):
                d.text((275,y+65+i*27),line,font=SMALL,fill=COLOURS['muted'])
            line=example_line(d,'NPC examples: ',(n['name'] for n in pack['npcs'].values()),1400)
            d.text((275,y+150),line,font=SMALL,fill=COLOURS['accent'])
            y+=210
        height=y+150
        image=image.crop((0,0,1800,height));d=ImageDraw.Draw(image)
        d.rectangle((24,24,1775,height-25),outline=COLOURS['edge'],width=3)
        d.line((65,height-115,1735,height-115),fill=COLOURS['edge'],width=2)
        d.text((70,height-100),'Chest previews or item icons only, not complete outfits. Counts are distinct NPC definitions, not spawn population.',font=SMALL,fill=COLOURS['muted'])
        d.text((70,height-68),'World placements only; cinema excluded. Parenthesised values count definitions in that zone.',font=SMALL,fill=COLOURS['muted'])
        safe=re.sub(r'[<>:"/\\|?*]','',title)
        image.save(OUT / (safe+'.png'),optimize=True)
        print(title,image.size)
    db.close()

if __name__=='__main__': main()
