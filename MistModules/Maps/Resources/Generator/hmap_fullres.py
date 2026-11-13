#!/usr/bin/env python3
"""
hmap_fullres.py -- Per-cell heightmap images at full resolution.

Reads each cell's heightmap.dat and writes one 16-bit grayscale PNG per cell.
512 x 512 px -- native 2m sample spacing (res=33 per sector, 16 sectors/side,
513x513 canvas drop-last-row/col = 512x512). Sectors with res != 33 are
bilinear-upsampled to match.

Encoding:
    uint16_pixel = round(clip(game_height / 4096.0 * 65535, 0, 65535))
    game_height  = pixel / 65535.0 * 4096.0

No rotation. Raw cell-grid orientation.

Output:
    high_res/<world>/hmap_cells/<NNN_NNN>_hmap.png   (one per cell)
    high_res/<world>/hmap_cells/hmap_scale.txt        (one per world run)

Usage:
    python hmap_fullres.py --world <path/to/world> [options]

Options:
    --max-cells N  Process at most N cells, 0 = all (default 0)
    --out-root D   Root output dir (default: high_res/ beside this script)
"""

import argparse
import os
import re
import struct
import sys
import time

import numpy as np
from PIL import Image

ROOT           = os.path.dirname(os.path.abspath(__file__))
CHUNK_HDR_FMT  = '<IffffffBffII'
CHUNK_HDR_SIZE = 45
BASE_TRAILER   = 56
SECTOR_GAME    = 64.0
NATIVE_RES     = 33      # 2m-spaced samples per sector side
CANVAS_SIDE    = 513     # 16 sectors * 32 shared-edge pixels + 1
MAX_HEIGHT     = 4096.0
CELL_RE        = re.compile(r'^(\d+)_(\d+)$')


def decode_hmap(dat_path):
    """
    Parse one heightmap.dat -> uint16 numpy array (512 x 512).
    Returns None if no leaf sectors found.

    Height encoding: full uint16 word used (surface bits cause slight jitter,
    accepted -- matches convert tool XMA behaviour).
    Grid slot: col = int((min_y % 1024) / 64), row = int((min_x % 1024) / 64).
    """
    canvas = np.zeros((CANVAS_SIDE, CANVAS_SIDE), dtype=np.float64)
    filled = False

    with open(dat_path, 'rb') as f:
        data = f.read()

    off = 160
    n   = len(data)
    while off + CHUNK_HDR_SIZE <= n:
        try:
            u = struct.unpack_from(CHUNK_HDR_FMT, data, off)
        except struct.error:
            break
        min_x, min_y, max_x = u[1], u[2], u[4]
        min_h, scale         = u[8], u[9]
        res, extra           = u[10], u[11]
        off += CHUNK_HDR_SIZE

        raw_bytes = res * res * 2 if res else 0
        if off + raw_bytes > n:
            break
        raw  = data[off:off + raw_bytes]
        off += raw_bytes + BASE_TRAILER + extra

        if abs((max_x - min_x) - SECTOR_GAME) > 0.1:
            continue   # non-leaf sector
        if not raw or res < 2:
            continue

        arr     = np.frombuffer(raw, dtype=np.uint16)
        heights = arr.reshape((res, res), order='F').astype(np.float64) * scale + min_h

        if res != NATIVE_RES:
            # bilinear upsample to native 33x33 -- matches convert tool
            tile    = Image.fromarray(heights.astype(np.float32))  # mode F
            tile    = tile.resize((NATIVE_RES, NATIVE_RES), Image.Resampling.BILINEAR)
            heights = np.array(tile, dtype=np.float64)

        col = int((min_y % 1024) / SECTOR_GAME)
        row = int((min_x % 1024) / SECTOR_GAME)
        r0  = row * 32
        c0  = col * 32
        # reshape(order='F') gives [y, x] axes; .T aligns to canvas [x_row, y_col]
        canvas[r0:r0 + NATIVE_RES, c0:c0 + NATIVE_RES] = heights.T
        filled = True

    if not filled:
        return None

    # drop shared edge, quantise to uint16
    cropped = canvas[:512, :512]
    quant   = np.round(np.clip(cropped / MAX_HEIGHT * 65535.0, 0, 65535)).astype(np.uint16)
    return quant


def main():
    p = argparse.ArgumentParser(description=__doc__,
                                formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument('--world',     required=True)
    p.add_argument('--max-cells', type=int, default=0)
    p.add_argument('--out-root',  default=None)
    args = p.parse_args()

    if not os.path.isdir(args.world):
        sys.exit(f'ERROR: world path not found: {args.world}')

    world_name = os.path.basename(os.path.normpath(args.world))
    out_root   = args.out_root or os.path.join(ROOT, 'high_res')
    out_dir    = os.path.join(out_root, world_name, 'hmap_cells')
    os.makedirs(out_dir, exist_ok=True)

    cells_dir = os.path.join(args.world, 'cells')
    if not os.path.isdir(cells_dir):
        sys.exit(f'ERROR: no cells/ under {args.world}')

    cells = []
    for name in sorted(os.listdir(cells_dir)):
        if not CELL_RE.match(name):
            continue
        dat = os.path.join(cells_dir, name, 'client', 'terrain', 'heightmap.dat')
        if os.path.isfile(dat):
            cells.append((name, dat))

    # warn on cell folders missing heightmap.dat
    missing = []
    for name in sorted(os.listdir(cells_dir)):
        if not CELL_RE.match(name):
            continue
        if not os.path.isdir(os.path.join(cells_dir, name)):
            continue
        dat = os.path.join(cells_dir, name, 'client', 'terrain', 'heightmap.dat')
        if not os.path.isfile(dat):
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

    print(f'{len(cells)} cells -> {out_dir}')

    done, skipped, t0 = 0, [], time.time()
    for name, dat in cells:
        try:
            arr = decode_hmap(dat)
            if arr is None:
                skipped.append((name, 'no leaf sectors'))
                continue
            # uint16 array -- PIL saves as 16-bit grayscale PNG (Pillow >= 9)
            Image.fromarray(arr).save(os.path.join(out_dir, f'{name}_hmap.png'))
            done += 1
        except Exception as e:
            skipped.append((name, repr(e)))

        if done and done % 100 == 0:
            rate = done / (time.time() - t0)
            rem  = (len(cells) - done) / rate
            print(f'  {done}/{len(cells)} ({rate:.1f}/s, ~{rem:.0f}s left)')

    scale_path = os.path.join(out_dir, 'hmap_scale.txt')
    with open(scale_path, 'w') as f:
        f.write(f'max_height_game_units: {MAX_HEIGHT}\n')
        f.write(f'encoding: uint16 = round(game_height / {MAX_HEIGHT} * 65535)\n')
        f.write(f'decoding: game_height = pixel / 65535.0 * {MAX_HEIGHT}\n')

    print(f'\nDone. {done} written, {len(skipped)} skipped.')
    for name, why in skipped[:20]:
        print(f'  skip {name}: {why}')
    if len(skipped) > 20:
        print(f'  ... +{len(skipped)-20} more')
    print(f'Wrote {scale_path}')


if __name__ == '__main__':
    main()
