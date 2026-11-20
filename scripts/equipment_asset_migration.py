"""Equipment migration runner. Author: AAmistAI.

The same path-based manifest runs against the source tree and an unpacked client.
No source-tree content hashes are used as client identity checks.
"""
import argparse
import contextlib
import hashlib
import html
import json
import os
import posixpath
from pathlib import Path, PurePosixPath
import re
import shutil
import sqlite3
import sys
import uuid
import xml.etree.ElementTree as ET


def key(value):
    return value.replace('\\', '/').lower()


def inside(root, relative):
    relative = relative.replace('\\', '/')
    parts = PurePosixPath(relative)
    reserved = re.compile(r'^(con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|$)', re.I)
    if (parts.is_absolute() or '..' in parts.parts or not relative or
            re.search(r'[<>:"|?*\x00-\x1f]', relative) or
            any(p.endswith((' ', '.')) or reserved.match(p) for p in parts.parts)):
        raise ValueError('Unsafe game-relative path: ' + relative)
    result = root.joinpath(*parts.parts)
    if not result.resolve().is_relative_to(root.resolve()):
        raise ValueError('Path escapes game root: ' + relative)
    return result


def write_json(path, value):
    temp = path.with_suffix('.tmp')
    with temp.open('w', encoding='utf-8') as stream:
        json.dump(value, stream, indent=2)
        stream.flush()
        os.fsync(stream.fileno())
    os.replace(temp, path)


@contextlib.contextmanager
def migration_lock(root):
    folder = root / '.mist-equipment-migrations'
    folder.mkdir(exist_ok=True)
    with (folder / 'lock').open('a+b') as stream:
        stream.seek(0)
        stream.write(b'0')
        stream.flush()
        stream.seek(0)
        if os.name == 'nt':
            import msvcrt
            msvcrt.locking(stream.fileno(), msvcrt.LK_NBLCK, 1)
        else:
            import fcntl
            fcntl.flock(stream, fcntl.LOCK_EX | fcntl.LOCK_NB)
        try:
            yield folder
        finally:
            if os.name == 'nt':
                stream.seek(0)
                msvcrt.locking(stream.fileno(), msvcrt.LK_UNLCK, 1)


@contextlib.contextmanager
def open_db(path):
    if not Path(path).is_file():
        raise ValueError('Database does not exist: ' + str(path))
    db = sqlite3.connect(Path(path).resolve().as_uri() + '?mode=rw', uri=True, timeout=10)
    db.execute('PRAGMA foreign_keys=ON')
    try:
        yield db
    finally:
        db.close()


def fingerprint(path):
    # Used only between preflight and this run's writes, never across clients.
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def prepare(root, database, manifest):
    if manifest.get('version') != 1:
        raise ValueError('Unsupported migration manifest version')
    moves = {}
    targets = set()
    inventory = {}
    for base in ('objects', 'textures'):
        for path in (root / base).rglob('*'):
            if path.is_file():
                relative = path.relative_to(root).as_posix()
                if key(relative) in inventory:
                    raise ValueError('Case-ambiguous asset paths: ' + relative)
                inventory[key(relative)] = relative
    for move in manifest['moves']:
        source, target = move['source'], move['target']
        inside(root, source)
        inside(root, target)
        if key(source) == key(target):
            continue
        if key(source) in moves or key(target) in targets:
            raise ValueError('Duplicate source or destination: ' + source)
        if key(source) not in inventory:
            raise ValueError('Missing source asset: ' + source)
        moves[key(source)] = {'source': inventory[key(source)], 'target': target}
        targets.add(key(target))
    for move in moves.values():
        if key(move['target']) in inventory and key(move['target']) not in moves:
            raise ValueError('Destination is occupied: ' + move['target'])
        dest = inside(root, move['target'])
        if dest.exists() and key(move['target']) not in moves:
            raise ValueError('Destination is occupied: ' + move['target'])
    def resolve(reference, consumer):
        ref = html.unescape(reference).replace('\\', '/').strip()
        if ref.lower().startswith('game/'):
            ref = ref[5:]
        ref = ref.lstrip('/')
        candidates = [ref] if ref.lower().startswith(('objects/', 'textures/')) else [str(PurePosixPath(consumer).parent / ref), ref]
        if not PurePosixPath(ref).suffix:
            candidates += [c + '.mtl' for c in candidates[:]]
        for candidate in candidates:
            candidate = posixpath.normpath(candidate)
            if key(candidate) in inventory:
                return key(candidate)
        return None
    # Only rewrite XML attribute values. Never perform global substring renames.
    attr = re.compile(r'''(?P<prefix>\b[\w:.-]+\s*=\s*)(?P<quote>["'])(?P<value>.*?)(?P=quote)''', re.DOTALL)
    edits = {}
    for relative in inventory.values():
        path = inside(root, relative)
        ext = path.suffix.lower()
        if ext not in ('.cdf', '.mtl', '.xml', '.chr', '.cgf', '.skin', '.cal', '.chrparams'):
            continue
        raw = path.read_bytes()
        if ext in ('.chr', '.cgf', '.skin'):
            # Binary embedded paths cannot be resized safely. Block, do not guess.
            lower = raw.lower().replace(b'\\', b'/')
            # CHR material chunks commonly omit the .mtl extension.
            # Until a verified chunk writer exists, those are blockers too.
            binary_tokens = {s for s in moves} | {s[:-4] for s in moves if s.endswith('.mtl')}
            if any(s.encode('utf-8') in lower for s in binary_tokens):
                raise ValueError('Unsupported binary path reference in ' + relative)
            continue
        try:
            text = raw.decode('utf-8-sig')
            ET.fromstring(text)
        except (UnicodeError, ET.ParseError):
            raise ValueError('Unreadable XML consumer: ' + relative)
        changed = False
        def replace(match):
            nonlocal changed
            value = match['value']
            resolved = resolve(value, relative)
            if resolved in moves:
                changed = True
                target = moves[resolved]['target']
                if not PurePosixPath(value).suffix and target.lower().endswith('.mtl'):
                    target = target[:-4]
                return match['prefix'] + match['quote'] + target + match['quote']
            # Moving a consumer across folders would break relative references.
            if key(relative) in moves and resolved and not value.replace('\\', '/').lower().startswith(('objects/', 'textures/', 'game/', '/')):
                changed = True
                return match['prefix'] + match['quote'] + inventory[resolved] + match['quote']
            return match[0]
        updated = attr.sub(replace, text)
        if changed:
            ET.fromstring(updated)
            edits[relative] = (b'\xef\xbb\xbf' if raw.startswith(b'\xef\xbb\xbf') else b'') + updated.encode('utf-8')
    for owner in manifest.get('owners', []):
        cdf = inventory.get(key(owner['cdf']))
        if not cdf:
            raise ValueError('Missing CHR owner CDF: ' + owner['cdf'])
        model = ET.fromstring(inside(root, cdf).read_bytes()).find('Model')
        if model is None or resolve(model.get('File', ''), cdf) != key(owner['chr']):
            raise ValueError('CHR owner no longer consumes its planned CHR: ' + cdf)
    with open_db(database) as db:
        updates = []
        counts = {m['source']: 0 for m in moves.values()}
        for identity, old in db.execute('SELECT id,path FROM item_assets WHERE path IS NOT NULL'):
            if key(old) in moves:
                move = moves[key(old)]
                updates.append([identity, old, move['target']])
                counts[move['source']] += 1
    touched = set(edits) | {m['source'] for m in moves.values()}
    return {'moves': list(moves.values()), 'updates': updates, 'counts': counts,
            'edits': edits, 'fingerprints': {p: fingerprint(inside(root, p)) for p in touched}}


def restore_files(root, run, journal):
    # All destinations were vacant or part of this run's original source set.
    # Remove outputs first, then restore originals. This handles cycles and swaps.
    for i, move in enumerate(journal['moves']):
        path = inside(root, move['target'])
        # A remaining staged file means this output was never installed. Do not
        # delete an unrelated destination that appeared while the run was active.
        installed = i in journal.get('installing', []) and not (run / 'stage' / str(i)).exists()
        if installed and path.exists():
            path.unlink()
    for relative, backup in journal['backups'].items():
        path = inside(root, relative)
        path.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(run / backup, path)


def execute(root, database, manifest, apply=False, fail_at=None):
    root = Path(root).resolve()
    database = str(Path(database).resolve())
    with migration_lock(root) as history:
        for journal_path in history.glob('*/journal.json'):
            state = json.loads(journal_path.read_text(encoding='utf-8'))
            if state['status'] not in ('complete', 'rolled-back', 'prepared'):
                raise ValueError('Unfinished migration. Recover first: ' + str(journal_path.parent))
        plan = prepare(root, database, manifest)
        report = {'filesToRename': len(plan['moves']), 'consumersToRewrite': len(plan['edits']),
                  'itemAssetsToUpdate': len(plan['updates']), 'itemAssetMatches': plan['counts']}
        if not apply or not plan['moves']:
            return report
        run = history / uuid.uuid4().hex
        run.mkdir()
        backups = {}
        for i, relative in enumerate(plan['fingerprints']):
            backup = 'backup/' + str(i)
            (run / 'backup').mkdir(exist_ok=True)
            shutil.copy2(inside(root, relative), run / backup)
            backups[relative] = backup
        with open_db(database) as db:
            with contextlib.closing(sqlite3.connect(run / 'compact-backup.sqlite3')) as snapshot:
                db.backup(snapshot)
            journal = {'status': 'prepared', 'root': str(root), 'database': database,
                       'moves': plan['moves'], 'updates': plan['updates'], 'backups': backups, 'installing': []}
            write_json(run / 'manifest.json', manifest)
            write_json(run / 'journal.json', journal)
            try:
                db.execute('BEGIN IMMEDIATE')
                for relative, expected in plan['fingerprints'].items():
                    if fingerprint(inside(root, relative)) != expected:
                        raise ValueError('Asset changed during preflight: ' + relative)
                for identity, old, new in plan['updates']:
                    if db.execute('UPDATE item_assets SET path=? WHERE id=? AND path=?', (new, identity, old)).rowcount != 1:
                        raise ValueError('item_assets changed during preflight: ' + str(identity))
                journal['status'] = 'writing-files'
                write_json(run / 'journal.json', journal)
                stage = run / 'stage'
                stage.mkdir()
                for i, move in enumerate(plan['moves']):
                    inside(root, move['source']).rename(stage / str(i))
                if fail_at == 'staged':
                    raise RuntimeError('Injected staging failure')
                for i, move in enumerate(plan['moves']):
                    target = inside(root, move['target'])
                    target.parent.mkdir(parents=True, exist_ok=True)
                    if target.exists():
                        raise ValueError('Destination appeared during apply: ' + move['target'])
                    journal['installing'].append(i)
                    write_json(run / 'journal.json', journal)
                    (stage / str(i)).rename(target)
                by_source = {key(m['source']): m['target'] for m in plan['moves']}
                for relative, content in plan['edits'].items():
                    path = inside(root, by_source.get(key(relative), relative))
                    with path.open('wb') as stream:
                        stream.write(content)
                        stream.flush()
                        os.fsync(stream.fileno())
                for move in plan['moves']:
                    if not inside(root, move['target']).is_file():
                        raise ValueError('Missing output: ' + move['target'])
                if fail_at == 'before-commit':
                    raise RuntimeError('Injected commit failure')
                db.commit()
                journal['status'] = 'complete'
                write_json(run / 'journal.json', journal)
            except BaseException:
                db.rollback()
                # If commit succeeded but writing the final marker failed, do not
                # guess. Recovery can inspect the durable old/new ID values.
                current = dict(db.execute('SELECT id,path FROM item_assets'))
                committed = bool(plan['updates']) and all(current.get(i) == n for i, o, n in plan['updates'])
                if not committed:
                    restore_files(root, run, journal)
                    journal['status'] = 'rolled-back'
                    write_json(run / 'journal.json', journal)
                raise
        report['recoveryDirectory'] = str(run)
        return report


def recover(run):
    run = Path(run).resolve()
    journal = json.loads((run / 'journal.json').read_text(encoding='utf-8'))
    root = Path(journal['root'])
    with migration_lock(root):
        if journal['status'] in ('complete', 'rolled-back', 'prepared'):
            raise ValueError('Recovery is only for interrupted runs, not completed migrations.')
        with open_db(journal['database']) as db:
            db.execute('BEGIN IMMEDIATE')
            current = dict(db.execute('SELECT id,path FROM item_assets'))
            for identity, old, new in journal['updates']:
                if current.get(identity) not in (old, new):
                    raise ValueError('DB changed since interruption; manual recovery required: ' + str(identity))
            for identity, old, new in journal['updates']:
                db.execute('UPDATE item_assets SET path=? WHERE id=?', (old, identity))
            restore_files(root, run, journal)
            db.commit()
            journal['status'] = 'rolled-back'
            write_json(run / 'journal.json', journal)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root')
    parser.add_argument('--database')
    parser.add_argument('--manifest')
    parser.add_argument('--apply', action='store_true', help='Without this flag, preflight only')
    parser.add_argument('--recover', help='Recovery directory from an interrupted run')
    args = parser.parse_args()
    try:
        if args.recover:
            recover(args.recover)
            print('Interrupted migration rolled back.')
        else:
            if not all((args.root, args.database, args.manifest)):
                parser.error('--root, --database and --manifest are required')
            result = execute(args.root, args.database, json.loads(Path(args.manifest).read_text(encoding='utf-8-sig')), args.apply)
            print(json.dumps(result, indent=2))
        return 0
    except Exception as error:
        print('MIGRATION FAILED: ' + str(error), file=sys.stderr)
        return 1


if __name__ == '__main__':
    sys.exit(main())
