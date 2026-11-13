#!/usr/bin/env python3
"""
ctc_fullres.py -- Per-cell cover.ctc images at full resolution.

Decodes each cell's cover.ctc and writes one 8-bit RGB PNG per cell.
Nearest-neighbour scaling only -- mip levels are always power-of-2 steps
so every source pixel tiles exactly into a clean block.

No rotation. Raw cell-grid orientation (folder NNN_NNN: first number = row,
second = column).

Output: high_res/<world>/ctc_cells/<NNN_NNN>.png

Usage:
    python ctc_fullres.py --world <path/to/world> [options]

Options:
    --n N          Pixels per cell side (default 2048)
    --max-cells N  Process at most N cells, 0 = all (default 0)
    --out-root D   Root output dir (default: high_res/ beside this script)
"""

import argparse
import os
import re
import sys
import time

from PIL import Image

ROOT = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, ROOT)
try:
    import cover_reader
    import dxt1_decoder
    import ycbrg_to_rgb
except ImportError as e:
    sys.exit(f'ERROR: CTC decode modules not found.\n{e}')

CELL_RE = re.compile(r'^(\d+)_(\d+)$')
OCEAN   = (23, 53, 105)


def composite_cell(by_lod, n, lut):
    """Render one cell's CTC LOD pyramid into an n x n RGB image."""
    cell = None
    for z in sorted(by_lod):
        per_side = 2 ** z
        tile_px  = n // per_side
        if tile_px < 1:
            break
        for key, data in by_lod[z].items():
            rgb_bytes, w, h = dxt1_decoder.decode_to_rgb(data, lut)
            if not rgb_bytes:
                continue
            tile = Image.frombytes('RGB', (w, h), bytes(rgb_bytes))
            if (w, h) != (tile_px, tile_px):
                tile = tile.resize((tile_px, tile_px), Image.Resampling.NEAREST)
            if cell is None:
                cell = Image.new('RGB', (n, n), OCEAN)
            row, col = key[0], key[1]
            cell.paste(tile, (col * tile_px, row * tile_px))
    return cell


def decode_cell(ctc_path, n, lut):
    """Decode one cover.ctc -> PIL RGB Image, or None on failure."""
    by_lod = cover_reader.extract_dxt1_data(ctc_path)
    if not by_lod:
        return None
    return composite_cell(by_lod, n, lut)


def main():
    p = argparse.ArgumentParser(description=__doc__,
                                formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument('--world',     required=True)
    p.add_argument('--n',         type=int, default=2048)
    p.add_argument('--max-cells', type=int, default=0)
    p.add_argument('--out-root',  default=None)
    args = p.parse_args()

    if not os.path.isdir(args.world):
        sys.exit(f'ERROR: world path not found: {args.world}')

    world_name = os.path.basename(os.path.normpath(args.world))
    out_root   = args.out_root or os.path.join(ROOT, 'high_res')
    out_dir    = os.path.join(out_root, world_name, 'ctc_cells')
    os.makedirs(out_dir, exist_ok=True)

    cells_dir = os.path.join(args.world, 'cells')
    if not os.path.isdir(cells_dir):
        sys.exit(f'ERROR: no cells/ under {args.world}')

    cells = sorted(
        name for name in os.listdir(cells_dir)
        if CELL_RE.match(name) and os.path.isdir(os.path.join(cells_dir, name))
    )
    if not cells:
        sys.exit('ERROR: no cell folders found')
    if args.max_cells > 0:
        cells = cells[:args.max_cells]

    print(f'{len(cells)} cells, {args.n} px/cell -> {out_dir}')
    lut = ycbrg_to_rgb.generate_lut()

    done, skipped, t0 = 0, [], time.time()
    for name in cells:
        ctc = os.path.join(cells_dir, name, 'client', 'terrain', 'cover.ctc')
        if not os.path.isfile(ctc):
            skipped.append((name, 'no cover.ctc'))
            continue
        try:
            img = decode_cell(ctc, args.n, lut)
            if img is None:
                skipped.append((name, 'no lod data'))
                continue
            img.save(os.path.join(out_dir, f'{name}.png'))
            done += 1
        except Exception as e:
            skipped.append((name, repr(e)))

        if done and done % 50 == 0:
            rate = done / (time.time() - t0)
            rem  = (len(cells) - done) / rate
            print(f'  {done}/{len(cells)} ({rate:.1f}/s, ~{rem:.0f}s left)')

    print(f'\nDone. {done} written, {len(skipped)} skipped.')
    for name, why in skipped[:20]:
        print(f'  skip {name}: {why}')
    if len(skipped) > 20:
        print(f'  ... +{len(skipped)-20} more')


if __name__ == '__main__':
    main()
