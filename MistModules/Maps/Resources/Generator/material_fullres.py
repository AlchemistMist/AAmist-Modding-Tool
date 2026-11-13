#!/usr/bin/env python3
"""
material_fullres.py -- Per-cell terrain surface material images.

Two outputs per cell:
  <NNN_NNN>_mat.png         16-bit grayscale, pixel = world surface ID
  <NNN_NNN>_mat_colour.png   8-bit RGB, palette-coloured for visual review

World-level key (one per run):
  material_key.txt   world_id | name | rgb | px_count (full-world run only)

Source: cells/<cell>/client/terrain/heightmap.dat + world-root surface.xml.
Surface IDs resolve via the cell's 32-slot table at heightmap.dat offset 32.
surface.xml absent: data layer still written; names show '???' in the key.

No rotation. Raw cell-grid orientation.

Output:
    high_res/<world>/material_cells/<NNN_NNN>_mat.png
    high_res/<world>/material_cells/<NNN_NNN>_mat_colour.png
    high_res/<world>/material_cells/material_key.txt

Usage:
    python material_fullres.py --world <path/to/world> [options]

Options:
    --max-cells N  Process at most N cells, 0 = all (default 0)
    --out-root D   Root output dir (default: high_res/ beside this script)
    --no-visual    Write data layer only, skip colour PNGs
"""

import argparse
import colorsys
import os
import re
import struct
import sys
import time
import xml.etree.ElementTree as ET

import numpy as np
from PIL import Image

ROOT           = os.path.dirname(os.path.abspath(__file__))
CHUNK_HDR_FMT  = '<IffffffBffII'
CHUNK_HDR_SIZE = 45
BASE_TRAILER   = 56
SECTOR_GAME    = 64.0
NATIVE_RES     = 33
CANVAS_SIDE    = 513
CELL_RE        = re.compile(r'^(\d+)_(\d+)$')


def load_names(world_dir):
    """surface.xml -> {world_id: name}. Empty dict if file absent."""
    sx = os.path.join(world_dir, 'surface.xml')
    names = {}
    if not os.path.isfile(sx):
        return names
    try:
        for st in ET.parse(sx).getroot().findall('.//SurfaceType'):
            sid  = st.get('Id')
            name = st.get('Name')
            if sid and name:
                iid = int(sid)
                if iid not in names:
                    names[iid] = name
    except Exception as e:
        print(f'WARNING: surface.xml parse error: {e}')
    return names


def make_palette(world_ids_by_rank):
    """
    Assign one RGB per world_id, golden-angle hue walk.
    world_ids_by_rank: list ordered most-covered first.
    Returns {world_id: (r, g, b)}.
    """
    pal = {}
    for i, wid in enumerate(world_ids_by_rank):
        h = (i * 0.6180339887) % 1.0
        s = (0.95, 0.7, 0.5)[i % 3]
        v = (0.95, 0.75)[(i // 3) % 2]
        pal[wid] = tuple(int(c * 255) for c in colorsys.hsv_to_rgb(h, s, v))
    return pal


def decode_material(dat_path):
    """
    Parse one heightmap.dat.
    Returns (world_id_array uint16 512x512, slot_idx_array uint8 512x512, slot_table list[32]).
    Returns (None, None, None) if no leaf sectors found.

    Slot table: offset 32, 32 x uint32, each = world surface ID for that slot.
    Per sample: slot_idx = raw_uint16 & 0x1F -> world_id = slot_table[slot_idx].
    Grid slot: col = int((min_y % 1024) / 64), row = int((min_x % 1024) / 64).

    Both canvases returned so callers can choose world_ids (normal) or raw
    slot_idx (fallback when surface.xml is absent -- PRD Section C).
    """
    with open(dat_path, 'rb') as f:
        data = f.read()

    slot_table   = list(struct.unpack_from('<32I', data, 32))
    slot_arr     = np.array(slot_table, dtype=np.uint32)

    world_canvas = np.zeros((CANVAS_SIDE, CANVAS_SIDE), dtype=np.uint32)
    slots_canvas = np.zeros((CANVAS_SIDE, CANVAS_SIDE), dtype=np.uint8)
    filled = False

    off = 160
    n   = len(data)
    while off + CHUNK_HDR_SIZE <= n:
        try:
            u = struct.unpack_from(CHUNK_HDR_FMT, data, off)
        except struct.error:
            break
        min_x, min_y, max_x = u[1], u[2], u[4]
        res, extra           = u[10], u[11]
        off += CHUNK_HDR_SIZE

        raw_bytes = res * res * 2 if res else 0
        if off + raw_bytes > n:
            break
        raw  = data[off:off + raw_bytes]
        off += raw_bytes + BASE_TRAILER + extra

        if abs((max_x - min_x) - SECTOR_GAME) > 0.1:
            continue   # non-leaf
        if not raw or res < 2:
            continue

        arr      = np.frombuffer(raw, dtype=np.uint16)
        slot_idx = (arr & 0x1F).reshape((res, res), order='F').astype(np.uint8)

        if res != NATIVE_RES:
            # nearest-neighbour -- slots are categorical, no blending
            tile     = Image.fromarray(slot_idx)
            tile     = tile.resize((NATIVE_RES, NATIVE_RES), Image.Resampling.NEAREST)
            slot_idx = np.array(tile, dtype=np.uint8)

        col = int((min_y % 1024) / SECTOR_GAME)
        row = int((min_x % 1024) / SECTOR_GAME)
        r0  = row * 32
        c0  = col * 32
        # reshape(order='F') gives [y, x] axes; .T aligns to canvas [x_row, y_col]
        world_canvas[r0:r0 + NATIVE_RES, c0:c0 + NATIVE_RES] = slot_arr[slot_idx.T]
        slots_canvas[r0:r0 + NATIVE_RES, c0:c0 + NATIVE_RES] = slot_idx.T
        filled = True

    if not filled:
        return None, None, None

    return (world_canvas[:512, :512].astype(np.uint16),
            slots_canvas[:512, :512],
            slot_table)


def main():
    p = argparse.ArgumentParser(description=__doc__,
                                formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument('--world',     required=True)
    p.add_argument('--max-cells', type=int, default=0)
    p.add_argument('--out-root',  default=None)
    p.add_argument('--no-visual', action='store_true')
    args = p.parse_args()

    world_dir = os.path.normpath(args.world)
    if not os.path.isdir(world_dir):
        sys.exit(f'ERROR: world path not found: {world_dir}')

    world_name = os.path.basename(world_dir)
    out_root   = args.out_root or os.path.join(ROOT, 'high_res')
    out_dir    = os.path.join(out_root, world_name, 'material_cells')
    os.makedirs(out_dir, exist_ok=True)

    cells_dir = os.path.join(world_dir, 'cells')
    if not os.path.isdir(cells_dir):
        sys.exit(f'ERROR: no cells/ under {world_dir}')

    cells   = []
    missing = []
    for name in sorted(os.listdir(cells_dir)):
        if not CELL_RE.match(name):
            continue
        if not os.path.isdir(os.path.join(cells_dir, name)):
            continue
        dat = os.path.join(cells_dir, name, 'client', 'terrain', 'heightmap.dat')
        if os.path.isfile(dat):
            cells.append((name, dat))
        else:
            missing.append(name)

    if missing:
        print(f'WARNING: {len(missing)} cell(s) have no heightmap.dat (skipping):')
        for name in missing[:10]:
            print(f'  {name}')
        if len(missing) > 10:
            print(f'  ... +{len(missing)-10} more')

    if not cells:
        sys.exit('ERROR: no cells with heightmap.dat found')
    if args.max_cells > 0:
        cells = cells[:args.max_cells]

    names           = load_names(world_dir)
    surface_xml_ok  = bool(os.path.isfile(os.path.join(world_dir, 'surface.xml')))
    if not surface_xml_ok:
        print('WARNING: surface.xml not found -- data layer will use raw slot indices '
              '(0-31), not world surface IDs')

    print(f'{len(cells)} cells -> {out_dir}')

    # pass 1: collect coverage (no writes)
    print('Pass 1: collecting coverage...')
    coverage = {}
    t0 = time.time()
    for i, (name, dat) in enumerate(cells):
        try:
            world_ids, slot_idxs, _ = decode_material(dat)
            if world_ids is None:
                continue
            arr = world_ids if surface_xml_ok else slot_idxs.astype(np.uint16)
            ids, counts = np.unique(arr, return_counts=True)
            for wid, cnt in zip(ids.tolist(), counts.tolist()):
                coverage[wid] = coverage.get(wid, 0) + cnt
        except Exception:
            pass
        if (i + 1) % 200 == 0:
            print(f'  {i + 1}/{len(cells)}')

    if not coverage:
        sys.exit('ERROR: no surface data found in any cell')

    # palette by coverage rank
    sorted_ids = [wid for wid, _ in sorted(coverage.items(), key=lambda t: -t[1])]
    pal        = make_palette(sorted_ids)
    max_id     = max(sorted_ids)

    # LUT: world_id -> RGB (uint8)
    lut = np.zeros((max_id + 1, 3), dtype=np.uint8)
    for wid, rgb in pal.items():
        if wid <= max_id:
            lut[wid] = rgb

    # material_key.txt  (column order per PRD: world_id, name, rgb, px_count)
    key_path = os.path.join(out_dir, 'material_key.txt')
    with open(key_path, 'w') as f:
        if not surface_xml_ok:
            f.write('WARNING: surface.xml absent -- pixel values are raw slot indices '
                    '(0-31), not world surface IDs\n')
        f.write(f'{"world_id":>10}  {"name":<30}  {"rgb":>17}  {"px_count":>12}\n')
        for wid in sorted_ids:
            f.write(f'{wid:>10}  {names.get(wid, "???"):<30}  {str(pal[wid]):>17}  '
                    f'{coverage[wid]:>12,}\n')
    print(f'  {len(sorted_ids)} distinct surface IDs -- wrote {key_path}')

    # pass 2: write PNGs
    print('Pass 2: writing PNGs...')
    done, skipped = 0, []
    t0 = time.time()

    for name, dat in cells:
        try:
            world_ids, slot_idxs, _ = decode_material(dat)
            if world_ids is None:
                skipped.append((name, 'no leaf sectors'))
                continue

            arr = world_ids if surface_xml_ok else slot_idxs.astype(np.uint16)

            # data layer: 16-bit grayscale, pixel = world surface ID (or slot idx)
            Image.fromarray(arr).save(os.path.join(out_dir, f'{name}_mat.png'))

            if not args.no_visual:
                # visual layer: 8-bit RGB palette
                clamped = np.clip(arr, 0, max_id)
                vis     = lut[clamped]
                Image.fromarray(vis, 'RGB').save(
                    os.path.join(out_dir, f'{name}_mat_colour.png'))

            done += 1
        except Exception as e:
            skipped.append((name, repr(e)))

        if done and done % 100 == 0:
            rate = done / (time.time() - t0)
            rem  = (len(cells) - done) / rate
            print(f'  {done}/{len(cells)} ({rate:.1f}/s, ~{rem:.0f}s left)')

    print(f'\nDone. {done} cells written, {len(skipped)} skipped.')
    for name, why in skipped[:20]:
        print(f'  skip {name}: {why}')
    if len(skipped) > 20:
        print(f'  ... +{len(skipped)-20} more')


if __name__ == '__main__':
    main()
