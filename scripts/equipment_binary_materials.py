"""Validated, fixed-field CryTek material path edits. Author: AAmistAI."""
import struct


def material_fields(raw):
    if len(raw) < 24 or raw[:8] != b'CryTek\0\0':
        raise ValueError('Not a CryTek model')
    version, table = struct.unpack_from('<II', raw, 12)
    if version not in (0x744, 0x745) or not 20 <= table <= len(raw) - 4:
        raise ValueError('Unsupported CryTek header')
    count, = struct.unpack_from('<I', raw, table)
    stride = 20 if version == 0x745 else 16
    end = table + 4 + count * stride
    if count > 100000 or end > len(raw):
        raise ValueError('Invalid chunk directory')
    entries = [struct.unpack_from('<' + 'I' * (stride // 4), raw, table + 4 + i * stride) for i in range(count)]
    boundaries = sorted({e[2] for e in entries} | {table, len(raw)})
    following = dict(zip(boundaries, boundaries[1:]))
    extents, identities, result = [], set(), []
    for entry in entries:
        kind, revision, offset, identity = entry[:4]
        size = entry[4] if stride == 20 else following.get(offset, offset) - offset
        if identity in identities or offset < 20 or size < 16 or offset + size > len(raw):
            raise ValueError('Invalid chunk extent or duplicate ID')
        identities.add(identity)
        if not (offset + size <= table or offset >= end):
            raise ValueError('Chunk overlaps its directory')
        extents.append((offset, offset + size))
        if kind != 0xCCCC0014:
            continue
        # Not every chunk repeats the directory header. For example the
        # ExportFlags/source-metadata chunk 0xCCCC0013 contains raw strings.
        # Unknown payloads remain opaque and byte-identical. Only the material
        # chunks we interpret must have their documented embedded header.
        if struct.unpack_from('<IIII', raw, offset) != (kind, revision, offset, identity):
            raise ValueError('Material chunk header does not match directory')
        if revision != 0x800 or size < 424:
            raise ValueError('Unsupported material-name chunk')
        field = raw[offset + 24:offset + 152]
        if b'\0' not in field:
            raise ValueError('Unterminated material-name field')
        result.append((offset + 24, field.split(b'\0', 1)[0].decode('utf-8')))
    ordered = sorted(extents)
    if any(a[1] > b[0] for a, b in zip(ordered, ordered[1:])):
        raise ValueError('Overlapping chunks')
    return result


def rewrite_materials(raw, replacements):
    """replacements maps exact old field values to new extensionless paths."""
    result = bytearray(raw)
    changed = []
    for offset, old in material_fields(raw):
        if old not in replacements or replacements[old] == old:
            continue
        new = replacements[old]
        encoded = new.encode('utf-8')
        if len(encoded) > 127 or b'\0' in encoded:
            raise ValueError('New CHR material path exceeds its 127-byte field: ' + new)
        result[offset:offset + 128] = encoded + b'\0' * (128 - len(encoded))
        changed.append((old, new, offset))
    # Parse the result again. Chunk headers, offsets, geometry and file size
    # remain byte-identical; only explicitly identified 128-byte fields change.
    material_fields(result)
    if len(result) != len(raw):
        raise ValueError('Binary rewrite changed model length')
    return bytes(result), changed
