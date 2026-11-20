"""Shared storage helpers for Equipment Apply and migration tools."""
import contextlib
import hashlib
import json
import os
from pathlib import Path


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


def sha(data):
    return hashlib.sha256(data).hexdigest()


def snapshot(root):
    result = {}
    for directory, folders, names in os.walk(root):
        folders[:] = [n for n in folders if n not in ('.mist-equipment-migrations', 'db')]
        prefix = Path(directory).relative_to(root).as_posix()
        prefix = '' if prefix == '.' else prefix + '/'
        # On Windows DirEntry.stat uses the directory listing's cached file
        # information. Path.stat would reopen every one of the game files.
        with os.scandir(directory) as entries:
            for entry in entries:
                if not entry.is_file():
                    continue
                stat = entry.stat()
                result[prefix + entry.name] = [stat.st_size, stat.st_mtime_ns]
    return result


def seal(plan):
    return sha(json.dumps({k: v for k, v in plan.items() if k != 'seal'}, sort_keys=True, separators=(',', ':')).encode())
