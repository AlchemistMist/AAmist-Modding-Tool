"""Shared equipment asset path and reference lookup."""
import os
from pathlib import Path, PurePosixPath
import posixpath
import re
import xml.etree.ElementTree as ET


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


def family_folder(family):
    if not re.fullmatch(r'[A-Za-z0-9][A-Za-z0-9_]*', family):
        raise ValueError('Invalid family name: ' + family)
    return re.sub(r'[0-9]+[a-z]?$', '', family, flags=re.I) or family


def key(path):
    return posixpath.normpath(path.replace('\\', '/')).lower()


def parse(data):
    # Match the application's existing handling of interior UTF-8 BOMs.
    return ET.fromstring(data.decode('utf-8-sig').replace('\ufeff', ''))


def inventory(root):
    result = {}
    for base in ('objects', 'textures'):
        for directory, _, names in os.walk(root / base):
            prefix = Path(directory).relative_to(root).as_posix() + '/'
            for name in names:
                relative = prefix + name
                if key(relative) in result:
                    raise ValueError('Case-ambiguous source: ' + relative)
                result[key(relative)] = relative
    return result


def resolve(files, reference, consumer, model=None, material=False):
    ref = reference.strip().replace('\\', '/')
    if not ref or ref.startswith('$'):
        return None
    if material and not ref.lower().endswith('.mtl'):
        ref += '.mtl'
    virtual = ref.lstrip('/')
    if virtual.lower().startswith('game/'):
        virtual = virtual[5:]
    if virtual.lower().startswith(('objects/', 'object/', 'textures/')):
        candidates = [virtual]
        if virtual.lower().startswith('object/'):
            candidates.append('objects/' + virtual[7:])
    else:
        candidates = [str(PurePosixPath(consumer).parent / virtual)]
        if model:
            candidates.append(str(PurePosixPath(model).parent / virtual))
        candidates.append(virtual)
    return next((files[key(c)] for c in candidates if key(c) in files), None)


ATTRIBUTE = re.compile(rb'''(\b[\w:.-]+\s*=\s*)(["'])(.*?)\2''', re.DOTALL)
