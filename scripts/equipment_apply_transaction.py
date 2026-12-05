"""Journalled Equipment Apply execution and recovery. Author: AAmistAI.

SQLite and filesystem writes cannot share one atomic commit. A durable operation
journal covers both DBs and every affected path, including a mixed WAL commit.
Recovery never restores an entire live database over later unrelated edits.
"""
import base64
from contextlib import closing
import copy
import json
import os
from pathlib import Path
import shutil
import sqlite3

from equipment_apply_io import migration_lock, seal, sha, snapshot, write_json
from equipment_apply_paths import inside
from equipment_apply_state import quote, read_table, sort_rows
from equipment_apply_progress import report


def root_for(plan, area):
    if area == 'game':
        return Path(plan['root'])
    if area == 'app':
        return Path(plan['appDatabase']).parent
    raise ValueError('Unknown file area')


def path_for(plan, area, relative):
    if area == 'app' and not relative.startswith('reviews/equipment-textures/'):
        raise ValueError('App file is outside texture review data')
    return inside(root_for(plan, area), relative)


def read_plan(path):
    plan = json.loads(Path(path).read_text(encoding='utf-8-sig'))
    if plan.get('version') != 2 or plan.get('seal') != seal(plan):
        raise ValueError('Reviewed plan is invalid or was changed. Generate a fresh review.')
    if Path(plan['root']).resolve() == Path(plan['appDatabase']).resolve().parent:
        raise ValueError('Game and app data roots must be separate')
    if Path(plan['compact']).resolve() == Path(plan['appDatabase']).resolve():
        raise ValueError('Compact and app databases must be separate files')
    expected = Path(plan['root']).resolve() / '.mist-equipment-migrations' / ('apply-' + plan['planId'])
    if Path(plan['backupDirectory']).resolve() != expected:
        raise ValueError('Invalid backup directory')
    for entry in plan['files']:
        path_for(plan, entry['area'], entry['source'])
        path_for(plan, entry['area'], entry['target'])
        if entry['content'] is not None and sha(base64.b64decode(entry['content'], validate=True)) != entry['after']:
            raise ValueError('Invalid reviewed output content')
    return plan


def db_connect(plan, readonly=False):
    path = Path(plan['compact']).resolve()
    if not path.is_file() or not Path(plan['appDatabase']).is_file():
        raise ValueError('Database is missing')
    db = sqlite3.connect(path.as_uri() + ('?mode=ro' if readonly else '?mode=rw'), uri=True, timeout=15)
    try:
        db.execute('PRAGMA foreign_keys=ON')
        app_uri = Path(plan['appDatabase']).resolve().as_uri() + ('?mode=ro' if readonly else '?mode=rw')
        db.execute('ATTACH DATABASE ? AS appdb', (app_uri,))
        return db
    except BaseException:
        db.close()
        raise


def table_current(db, state):
    schema = 'main' if state['area'] == 'game' else 'appdb'
    rows = db.execute('SELECT ' + ','.join(map(quote, state['columns'])) + ' FROM ' + schema + '.' + quote(state['table'])).fetchall()
    return sort_rows([dict(zip(state['columns'], row)) for row in rows])


def schema_current(db, state):
    schema = 'main' if state['area'] == 'game' else 'appdb'
    return [list(r) for r in db.execute('SELECT type,name,sql FROM ' + schema + '.sqlite_master WHERE tbl_name=? ORDER BY type,name', (state['table'],))]


def unfinished(plan):
    folder = Path(plan['root']) / '.mist-equipment-migrations'
    for path in folder.glob('*/journal.json'):
        state = json.loads(path.read_text(encoding='utf-8'))
        if state['status'] not in ('complete', 'prepared', 'rolled-back'):
            return str(path.parent)
    return None


def validate(plan, db=None, check_inventory=True):
    report('Rechecking the reviewed files and saved data...')
    problems = list(plan['blockers'])
    interrupted = unfinished(plan)
    if interrupted:
        problems.append('An interrupted operation must be recovered first: ' + interrupted)
    if check_inventory and snapshot(Path(plan['root'])) != plan['inventory']:
        problems.append('Game files changed since review. Generate a fresh plan.')
    review_root = Path(plan['appDatabase']).parent / 'reviews' / 'equipment-textures'
    if snapshot(review_root) != plan.get('reviewInventory', {}):
        problems.append('Texture review files changed since review. Generate a fresh plan.')
    for relative, expected in plan['inputs'].items():
        path = inside(Path(plan['root']), relative)
        if not path.is_file() or sha(path.read_bytes()) != expected:
            problems.append('Reviewed input changed: ' + relative)
            break
    inputs = {(e['area'], e['source']) for e in plan['files']}
    outputs = set()
    for entry in plan['files']:
        identity = (entry['area'], entry['target'].lower())
        if identity in outputs:
            problems.append('Duplicate output: ' + entry['target'])
        outputs.add(identity)
        source = path_for(plan, entry['area'], entry['source'])
        if not source.is_file() or sha(source.read_bytes()) != entry['before']:
            problems.append('Reviewed source changed: ' + entry['source'])
        destination = path_for(plan, entry['area'], entry['target'])
        if destination.exists() and (entry['area'], entry['target']) not in inputs:
            problems.append('Reviewed destination is occupied: ' + entry['target'])
    for directory in plan['directories']:
        path = inside(Path(plan['root']), directory)
        if path.exists() and not path.is_dir():
            problems.append('Folder destination is a file: ' + directory)
    owned = db is None
    if owned:
        db = db_connect(plan, readonly=True)
    try:
        for state in plan['tables']:
            if schema_current(db, state) != state['schema']:
                problems.append('DB schema changed since review: ' + state['area'] + '.' + state['table'])
            elif table_current(db, state) != state['before']:
                problems.append('Saved data changed since review: ' + state['area'] + '.' + state['table'])
    finally:
        if owned:
            db.close()
    return list(dict.fromkeys(problems))


def write_tables(db, plan, direction='after'):
    db.execute('PRAGMA defer_foreign_keys=ON')
    for state in plan['tables']:
        if state['before'] == state['after']:
            continue
        target = state[direction]
        schema = 'main' if state['area'] == 'game' else 'appdb'
        table = schema + '.' + quote(state['table'])
        if state['area'] == 'game' and state['table'] == 'item_assets':
            other = state['before' if direction == 'after' else 'after']
            old = {r['id']: r['path'] for r in other}
            changed = [r for r in target if r['path'] != old[r['id']]]
            # Temporary names permit swaps under a unique path index. IDs and
            # every other item_assets column remain untouched.
            for row in changed:
                db.execute('UPDATE ' + table + ' SET path=? WHERE id=?', ('__mist_apply__/' + plan['planId'] + '/' + str(row['id']), row['id']))
            for row in changed:
                db.execute('UPDATE ' + table + ' SET path=? WHERE id=?', (row['path'], row['id']))
        else:
            db.execute('DELETE FROM ' + table)
            columns = state['columns']
            sql = 'INSERT INTO ' + table + '(' + ','.join(map(quote, columns)) + ') VALUES(' + ','.join('?' for _ in columns) + ')'
            db.executemany(sql, ([r[c] for c in columns] for r in target))


def durable_bytes(path, content, exclusive=False):
    with path.open('xb' if exclusive else 'wb') as stream:
        stream.write(content)
        stream.flush()
        os.fsync(stream.fileno())


def file_states(plan, run):
    """Freeze before/after bytes for the union of paths, handling rename cycles."""
    result = {}
    for entry in plan['files']:
        for relative in (entry['source'], entry['target']):
            ident = entry['area'] + ':' + relative
            if ident in result:
                continue
            path = path_for(plan, entry['area'], relative)
            before = sha(path.read_bytes()) if path.exists() else None
            backup = 'backup/' + str(len(result)) if before else None
            if backup:
                durable_bytes(run / backup, path.read_bytes(), exclusive=True)
            result[ident] = dict(area=entry['area'], path=relative, before=before, after=None, backup=backup)
    for index, entry in enumerate(plan['files']):
        ident = entry['area'] + ':' + entry['target']
        source = result[entry['area'] + ':' + entry['source']]
        if source['before'] != entry['before']:
            raise ValueError('Source changed while staging: ' + entry['source'])
        content = base64.b64decode(entry['content']) if entry['content'] is not None else (run / source['backup']).read_bytes()
        durable_bytes(run / 'stage' / str(index), content, exclusive=True)
        result[ident].update(after=entry['after'], stage='stage/' + str(index))
    return list(result.values())


def current_hash(path):
    return sha(path.read_bytes()) if path.is_file() else None


def verify_recovery(plan, run, journal, db):
    roots = [Path(plan['root']).resolve(), Path(plan['appDatabase']).resolve().parent]
    for directory in journal.get('createdDirectories', []):
        path = Path(directory).resolve()
        if not any(path != root and path.is_relative_to(root) for root in roots):
            raise ValueError('Recovery directory is outside its data roots: ' + directory)
    for state in plan['tables']:
        if schema_current(db, state) != state['schema']:
            raise ValueError('DB schema changed after interruption; manual recovery required: ' + state['table'])
        if state['before'] != state['after'] and table_current(db, state) not in (state['before'], state['after']):
            raise ValueError('DB changed after interruption; manual recovery required: ' + state['area'] + '.' + state['table'])
    for state in journal['files']:
        path = path_for(plan, state['area'], state['path'])
        if path.exists() and not path.is_file():
            raise ValueError('Recovery path is not a file: ' + str(path))
        if current_hash(path) not in (state['before'], state['after']):
            raise ValueError('File changed after interruption; refusing to overwrite: ' + str(path))
        if state['backup'] and sha((run / state['backup']).read_bytes()) != state['before']:
            raise ValueError('Recovery backup is corrupt: ' + state['path'])


def restore_files(plan, run, journal):
    for index, state in enumerate(journal['files']):
        path = path_for(plan, state['area'], state['path'])
        if current_hash(path) == state['before']:
            continue
        if state['before'] is None:
            if path.exists():
                path.unlink()
        else:
            path.parent.mkdir(parents=True, exist_ok=True)
            temp = run / ('restore-' + str(index))
            durable_bytes(temp, (run / state['backup']).read_bytes())
            os.replace(temp, path)
    for directory in sorted(journal.get('createdDirectories', []), key=len, reverse=True):
        path = Path(directory)
        if path.is_dir() and not any(path.iterdir()):
            path.rmdir()


def recover_run(run, already_locked=False):
    run = Path(run).resolve()
    plan = read_plan(run / 'plan.json')
    if Path(plan['backupDirectory']).resolve() != run:
        raise ValueError('Journal location does not match the reviewed plan')
    journal = json.loads((run / 'journal.json').read_text(encoding='utf-8'))
    if journal.get('kind') != 'equipment-apply-v2' or journal['status'] not in ('writing-files', 'committing', 'recovering'):
        raise ValueError('Recovery is only for interrupted Equipment Apply operations')
    if not already_locked:
        with migration_lock(Path(plan['root'])):
            return recover_run(run, already_locked=True)
    with closing(db_connect(plan)) as db:
        report('Checking interrupted-operation backups and later edits...')
        db.execute('BEGIN IMMEDIATE')
        verify_recovery(plan, run, journal, db)
        journal['status'] = 'recovering'
        write_json(run / 'journal.json', journal)
        write_tables(db, plan, 'before')
        report('Restoring the interrupted operation...')
        restore_files(plan, run, journal)
        db.commit()
        for state in plan['tables']:
            if state['before'] != state['after'] and table_current(db, state) != state['before']:
                raise ValueError('Recovery DB verification failed')
        journal['status'] = 'rolled-back'
        write_json(run / 'journal.json', journal)
    return dict(status='rolled-back', backupDirectory=str(run))


def execute_plan(plan, fail_at=None):
    if plan.get('draftOnly'):
        raise ValueError('This is a live family draft review. It cannot be applied.')
    if plan.get('seal') != seal(plan):
        raise ValueError('Plan changed after review')
    root = Path(plan['root'])
    with migration_lock(root):
        with closing(db_connect(plan)) as db:
            db.execute('BEGIN IMMEDIATE')
            problems = validate(plan, db=db)
            if problems:
                raise ValueError('Apply blocked:\n' + '\n'.join(problems))
            if not plan['files'] and not plan['directories'] and all(t['before'] == t['after'] for t in plan['tables']):
                raise ValueError('No changes to apply')
            run = Path(plan['backupDirectory'])
            run.mkdir(exist_ok=False)
            (run / 'backup').mkdir()
            (run / 'stage').mkdir()
            report('Backing up both databases and staging ' + str(len(plan['files'])) + ' file changes...')
            # Consistent SQLite snapshots include committed WAL contents. They
            # are retained for manual recovery, not copied over live DB files.
            for area, filename in (('game', plan['compact']), ('app', plan['appDatabase'])):
                with closing(sqlite3.connect(Path(filename).resolve().as_uri() + '?mode=ro', uri=True)) as source:
                    with closing(sqlite3.connect(run / (area + '-backup.sqlite3'))) as destination:
                        source.backup(destination)
            write_json(run / 'plan.json', plan)
            journal = dict(kind='equipment-apply-v2', status='prepared', files=file_states(plan, run), createdDirectories=[])
            write_json(run / 'journal.json', journal)
            try:
                # Check touched paths one last time after staging and before the
                # first mutation. Review is never silently regenerated here.
                for state in journal['files']:
                    if current_hash(path_for(plan, state['area'], state['path'])) != state['before']:
                        raise ValueError('A file changed while backups were created: ' + state['path'])
                journal['status'] = 'writing-files'
                write_json(run / 'journal.json', journal)
                report('Updating the reviewed database values...')
                write_tables(db, plan)
                if fail_at == 'database':
                    raise RuntimeError('Injected failure after uncommitted DB updates')
                parents = {inside(root, d) for d in plan['directories']}
                parents.update(path_for(plan, s['area'], s['path']).parent for s in journal['files'] if s['after'] is not None)
                created = set()
                for parent in parents:
                    while not parent.exists():
                        created.add(str(parent))
                        parent = parent.parent
                journal['createdDirectories'] = sorted(created)
                write_json(run / 'journal.json', journal)
                for directory in sorted(created, key=len):
                    Path(directory).mkdir(exist_ok=True)
                installed = 0
                report('Installing the reviewed files...')
                for state in journal['files']:
                    if state['after'] is None:
                        continue
                    path = path_for(plan, state['area'], state['path'])
                    if current_hash(path) != state['before']:
                        raise ValueError('A destination changed during Apply: ' + state['path'])
                    os.replace(run / state['stage'], path)
                    installed += 1
                    if installed % 500 == 0:
                        report('Installed ' + str(installed) + ' reviewed file outputs...')
                    if fail_at == 'partial-files' and installed == 1:
                        raise RuntimeError('Injected failure after first output')
                    if fail_at == 'crash-partial-files' and installed == 1:
                        os._exit(91)
                report('Verifying all file outputs and database values...')
                for state in journal['files']:
                    if state['after'] is None:
                        path = path_for(plan, state['area'], state['path'])
                        if current_hash(path) != state['before']:
                            raise ValueError('A source changed during Apply: ' + state['path'])
                        path.unlink()
                for state in journal['files']:
                    if current_hash(path_for(plan, state['area'], state['path'])) != state['after']:
                        raise ValueError('Output verification failed: ' + state['path'])
                for state in plan['tables']:
                    if table_current(db, state) != state['after']:
                        raise ValueError('DB verification failed: ' + state['table'])
                if fail_at == 'before-commit':
                    raise RuntimeError('Injected failure before DB commit')
                journal['status'] = 'committing'
                write_json(run / 'journal.json', journal)
                report('Committing the verified changes...')
                db.commit()
                if fail_at == 'crash-after-commit':
                    os._exit(92)
                if fail_at == 'after-commit':
                    raise RuntimeError('Injected failure after DB commit')
                journal['status'] = 'complete'
                write_json(run / 'journal.json', journal)
                return dict(status='complete', backupDirectory=str(run), planId=plan['planId'])
            except BaseException as error:
                db.rollback()
                # Release this connection's locks before recovery opens both DBs.
                db.close()
                if journal['status'] == 'prepared':
                    journal['status'] = 'rolled-back'
                    write_json(run / 'journal.json', journal)
                else:
                    try:
                        recover_run(run, already_locked=True)
                    except BaseException as recovery_error:
                        raise RuntimeError(str(error) + '\nAutomatic rollback could not finish: ' + str(recovery_error) + '\nRecovery directory: ' + str(run)) from error
                raise RuntimeError(str(error) + '\nRolled back. Backups: ' + str(run)) from error
