"""SQLite snapshot helpers retained for recovery of older Apply operations."""
# Author: AAmistAI
import json
from pathlib import Path
import sqlite3

RETIRED = 'The saved equipment sorter is retired. Use Armour Asset Manager for current armour files.'

def quote(name):
    return '"' + name.replace('"', '""') + '"'


def read_table(db, name, columns=None):
    if not db.execute('SELECT 1 FROM sqlite_master WHERE type=? AND name=?', ('table', name)).fetchone():
        return None
    columns = columns or [r[1] for r in db.execute('PRAGMA table_info(' + quote(name) + ')')]
    rows = [dict(zip(columns, r)) for r in db.execute('SELECT ' + ','.join(map(quote, columns)) + ' FROM ' + quote(name))]
    schema = [list(r) for r in db.execute('SELECT type,name,sql FROM sqlite_master WHERE tbl_name=? ORDER BY type,name', (name,))]
    return dict(columns=columns, rows=sort_rows(rows), schema=schema)


def sort_rows(rows):
    return sorted(rows, key=lambda r: json.dumps(r, sort_keys=True))


def connection(path):
    return sqlite3.connect(Path(path).resolve().as_uri() + '?mode=ro', uri=True)


def add_state(planner, plan):
    plan['blockers'].append(RETIRED)
