# Author: AAmistAI
"""Build a render request for stale piece previews without changing game assets."""
import hashlib
import json
from pathlib import Path

repo = Path(__file__).resolve().parents[1]
root = repo / 'game'
cache_hashes = {}
def digest(path):
    if path not in cache_hashes:
        p = Path(path)
        cache_hashes[path] = hashlib.sha256(p.read_bytes()).hexdigest() if p.is_file() else 'missing'
    return cache_hashes[path]

for folder in ['equipment', 'npc-outfits']:
    output = repo / 'MistBin/data' / folder / 'images/pieces'
    manifest = output / 'thumbnail-manifest.json'
    if not manifest.is_file():
        continue
    entries = []
    for key, record in json.loads(manifest.read_text()).items():
        if record.get('status') not in ('rendered', 'partial'):
            continue
        if all(digest(p) == h for p, h in record.get('dependencies', {}).items()):
            continue
        identity = json.loads(record['identity'])
        entries.append(dict(id=identity[0], cells={identity[1]:dict(jobKey=key, parts=identity[2])}))
    request = dict(gameRoot=str(root), output=str(output), width=512, height=512,
                   catalogue=dict(families=[dict(entries=entries)]))
    target = repo.parent / 'findings' / (folder + '-stale-piece-request.json')
    target.write_text(json.dumps(request, indent=2), encoding='utf-8')
    print(folder, 'stale pieces:', len(entries), 'request:', target, flush=True)
