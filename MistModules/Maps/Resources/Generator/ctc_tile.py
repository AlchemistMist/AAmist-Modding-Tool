#!/usr/bin/env python3
"""
ctc_tile.py -- Resize and colour-correct CTC cell PNGs for tiled output.

Reads ctc_cells/ PNGs (2048px), downsizes to 512px, applies Paint.NET-matched
brightness/contrast, composites overlays, writes to tiled_ready/.

Output: high_res/<world>/tiled_ready/<world>_<NNN_NNN>.png

Usage:
    python ctc_tile.py --world <name> [options]

Options:
    --ctc-root D     ctc_cells parent dir (default: high_res/ beside script)
    --out-root D     output parent dir (default: same as ctc-root)
    --brightness N   Paint.NET brightness value [-100, 100] (default 70)
    --contrast N     Paint.NET contrast value [-100, 100] (default 52)
    --size N         output px per cell side (default 512)
    --resample F     downscale filter: lanczos, box, bilinear, nearest (default nearest)
    --overlay O      shadow | contour | both | none (default shadow)
    --contour-reflect  use reflect blend for contour (default: normal alpha)
"""

# ---------------------------------------------------------------------------
# Paint.NET Reflect blend mode
#
# Source: rivy/OpenPDN UserBlendOps.Generated.H.cs / UserBlendOps.cs
#
# Per-channel formula (A = background, B = foreground, both 0-255):
#   F(A, B) = 255                    if B == 255
#           = min(255, A² / (255-B)) otherwise
#
# Since our shadow layer is always black (B = 0), this simplifies to:
#   F(A, 0) = A² / 255
#
# Composited over opaque background via top layer alpha (b = alpha/255):
#   result = A*(1-b) + b*F(A,B)
#
# Flat terrain (b=0) is untouched. Steep slopes (b=255) are pushed toward
# A²/255 -- a darkening curve that preserves hue rather than painting black.
#
# Note: Paint.NET uses fixed-point integer rounding internally; this float
# implementation matches visually but may differ by ±1 per channel.
# ---------------------------------------------------------------------------

# ---------------------------------------------------------------------------
# Paint.NET brightness/contrast algorithm
#
# Source: rivy/OpenPDN (Paint.NET v3.36.7, MIT-era open source)
#   BrightnessAndContrastAdjustment.cs
#   ColorBgra.cs (GetIntensityByte)
#
# NOT a simple linear scale. Contrast is driven by per-pixel luma, and the
# resulting shift is applied equally to R, G, B -- colours don't go grey.
#
# Step 1 -- derive multiply/divide from contrast c:
#   c < 0:  multiply = c + 100,  divide = 100
#   c > 0:  multiply = 100,      divide = 100 - c
#   c == 0: multiply = 1,        divide = 1
#   c == 100: divide = 0 -- special case, hard black/white threshold
#
# Step 2 -- per-pixel luma (Rec.601, fixed-point):
#   intensity = (19595*R + 38470*G + 7471*B) >> 16   (range 0..255)
#
# Step 3 -- shift indexed by luma, applied to R, G, B identically:
#   shift = trunc((intensity - 127 + brightness) * multiply / divide) + 127 - intensity
#   out   = clamp(channel + shift, 0, 255)
#
# Key trap: C# int division truncates toward zero; numpy // floors.
# They differ on negative numerators, so we replicate C# behaviour explicitly.
#
# For brightness=70, contrast=52: multiply=100, divide=48
#   shift = trunc((intensity - 57) * 100 / 48) + 127 - intensity
# ---------------------------------------------------------------------------

import argparse
import os
import re
import struct
import sys
import time
import zlib

import numpy as np
from PIL import Image

ROOT    = os.path.dirname(os.path.abspath(__file__))
CELL_RE = re.compile(r'^(\d+)_(\d+)\.png$')


def save_png_16bit(path, arr):
    """Write uint16 RGB (H,W,3) numpy array as 16-bit RGB PNG. stdlib only."""
    h, w = arr.shape[:2]

    def chunk(tag, data):
        body = tag + data
        return struct.pack('>I', len(data)) + body + struct.pack('>I', zlib.crc32(body) & 0xFFFFFFFF)

    ihdr = struct.pack('>IIBBBBB', w, h, 16, 2, 0, 0, 0)
    rows = bytearray()
    for row in arr:
        rows.append(0)                                    # filter byte: None
        rows.extend(row.astype(np.dtype('>u2')).tobytes())  # big-endian uint16

    with open(path, 'wb') as f:
        f.write(b'\x89PNG\r\n\x1a\n')
        f.write(chunk(b'IHDR', ihdr))
        f.write(chunk(b'IDAT', zlib.compress(bytes(rows), 6)))
        f.write(chunk(b'IEND', b''))


def alpha_blend(background, overlay_rgba):
    """Normal blend: composite black overlay over background using alpha."""
    b = background.astype(np.float64)
    a = overlay_rgba[..., 3:4].astype(np.float64) / 255.0
    return np.clip(b * (1.0 - a), 0, 255).astype(np.uint8)


def reflect_blend(bottom_rgb, top_rgba, max_val=255.0):
    """
    Composite top_rgba (RGBA uint8) over bottom_rgb (RGB, opaque)
    using Paint.NET's Reflect blend mode. See algorithm notes at top of file.
    max_val: channel ceiling -- 255.0 for uint8 output, 65535.0 for uint16.
    """
    A = bottom_rgb.astype(np.float64)
    B = top_rgba[..., :3].astype(np.float64)
    b = top_rgba[..., 3:4].astype(np.float64) / 255.0

    # scale B (always 0-255 from shadow) to match max_val range
    B = B * (max_val / 255.0)

    denom = max_val - B
    with np.errstate(divide='ignore', invalid='ignore'):
        F = np.where(denom > 0, (A * A) / np.where(denom == 0, 1, denom), max_val)
    F = np.where(B >= max_val, max_val, F)
    F = np.clip(F, 0, max_val)

    result = A * (1.0 - b) + b * F
    dtype  = np.uint16 if max_val > 255 else np.uint8
    return np.clip(result, 0, max_val).astype(dtype)


def paintnet_brightness_contrast(img, brightness, contrast):
    """
    Replicate Paint.NET Brightness/Contrast on a uint8 RGB or RGBA array.
    See algorithm notes at top of file.
    """
    img32 = img.astype(np.int32)
    rgb   = img32[..., :3]
    R, G, B = rgb[..., 0], rgb[..., 1], rgb[..., 2]

    # Rec.601 luma, fixed-point weights matching GetIntensityByte()
    intensity = (19595 * R + 38470 * G + 7471 * B) >> 16

    if contrast == 100:
        # divide == 0: hard black/white threshold
        thresh   = np.where(intensity + brightness < 128, 0, 255).astype(np.uint8)
        out_rgb  = np.repeat(thresh[..., None], 3, axis=-1)
    else:
        if contrast < 0:
            multiply, divide = contrast + 100, 100
        elif contrast > 0:
            multiply, divide = 100, 100 - contrast
        else:
            multiply, divide = 1, 1

        num = (intensity - 127 + brightness) * multiply
        # C# truncation toward zero (not numpy floor)
        shift = np.where(num >= 0, num // divide, -((-num) // divide))
        shift = shift + 127 - intensity

        out_rgb = np.clip(rgb + shift[..., None], 0, 255).astype(np.uint8)

    out = img.copy()
    out[..., :3] = out_rgb
    return out


def main():
    p = argparse.ArgumentParser(description=__doc__,
                                formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument('--world',      required=True)
    p.add_argument('--ctc-root',   default=None)
    p.add_argument('--out-root',   default=None)
    p.add_argument('--brightness', type=int, default=70)
    p.add_argument('--contrast',   type=int, default=52)
    p.add_argument('--size',       type=int, default=512)
    p.add_argument('--resample',   default='nearest',
                   choices=('lanczos', 'box', 'bilinear', 'nearest'))
    p.add_argument('--hd',         action='store_true',
                   help='scale to 16-bit after brightness/contrast for smoother shadow blend')
    p.add_argument('--overlay',         default='shadow',
                   choices=('shadow', 'contour', 'both', 'none'),
                   help='which overlays to composite (default shadow)')
    p.add_argument('--contour-reflect', action='store_true',
                   help='use reflect blend for contour overlay instead of normal alpha')
    args = p.parse_args()

    resample_map = {
        'lanczos':  Image.Resampling.LANCZOS,
        'box':      Image.Resampling.BOX,
        'bilinear': Image.Resampling.BILINEAR,
        'nearest':  Image.Resampling.NEAREST,
    }
    resample = resample_map[args.resample]

    ctc_root     = args.ctc_root or os.path.join(ROOT, 'high_res')
    out_root     = args.out_root or ctc_root
    ctc_dir      = os.path.join(ctc_root, args.world, 'ctc_cells')
    shadow_dir   = os.path.join(ctc_root, args.world, 'height_shadow')
    contour_dir  = os.path.join(ctc_root, args.world, 'contour_cells')
    out_dir      = os.path.join(out_root, args.world, 'tiled_ready')

    if not os.path.isdir(ctc_dir):
        sys.exit(f'ERROR: ctc_cells not found: {ctc_dir}')

    has_shadow = args.overlay in ('shadow', 'both') and os.path.isdir(shadow_dir)
    has_contour = args.overlay in ('contour', 'both') and os.path.isdir(contour_dir)
    if args.overlay in ('shadow', 'both') and not has_shadow:
        print('WARNING: height_shadow/ not found -- skipping shadow blend')
    if args.overlay in ('contour', 'both') and not has_contour:
        print('WARNING: contour_cells/ not found -- skipping contour overlay')
    os.makedirs(out_dir, exist_ok=True)

    cells = []
    for fname in sorted(os.listdir(ctc_dir)):
        m = CELL_RE.match(fname)
        if m:
            cells.append((m.group(1), m.group(2), fname))

    if not cells:
        sys.exit(f'ERROR: no cell PNGs found in {ctc_dir}')

    print(f'{len(cells)} cells -> {out_dir}')
    print(f'brightness={args.brightness}, contrast={args.contrast}, size={args.size}px, resample={args.resample}, hd={args.hd}')
    print(f'shadow blend: {"on" if has_shadow else "off"} | contour overlay: {"on" if has_contour else "off"}')

    done, skipped, t0 = 0, [], time.time()
    for rs, cs, fname in cells:
        try:
            img = np.array(Image.open(os.path.join(ctc_dir, fname)).convert('RGB')
                           .transpose(Image.Transpose.ROTATE_90)
                           .resize((args.size, args.size), resample))
            img = paintnet_brightness_contrast(img, args.brightness, args.contrast)

            # scale to uint16 before reflect blend for smoother shadow gradients
            if args.hd:
                img     = img.astype(np.uint16) * 257   # 0-255 -> 0-65535
                max_val = 65535.0
            else:
                max_val = 255.0

            if has_shadow:
                shadow_path = os.path.join(shadow_dir, f'{rs}_{cs}_hslope.png')
                if os.path.isfile(shadow_path):
                    shadow = np.array(Image.open(shadow_path).convert('RGBA')
                                      .transpose(Image.Transpose.ROTATE_90))
                    if shadow.shape[:2] != img.shape[:2]:
                        shadow = np.array(Image.fromarray(shadow).resize(
                                     (args.size, args.size), Image.Resampling.LANCZOS))
                    img = reflect_blend(img, shadow, max_val=max_val)

            if has_contour:
                contour_path = os.path.join(contour_dir, f'{rs}_{cs}_contour.png')
                if os.path.isfile(contour_path):
                    contour = np.array(Image.open(contour_path).convert('RGBA')
                                       .transpose(Image.Transpose.ROTATE_90))
                    if contour.shape[:2] != img.shape[:2]:
                        contour = np.array(Image.fromarray(contour).resize(
                                      (args.size, args.size), Image.Resampling.NEAREST))
                    img = (reflect_blend(img, contour, max_val=max_val)
                           if args.contour_reflect else alpha_blend(img, contour))

            out_name = f'{args.world}_{rs}_{cs}.png'
            out_path = os.path.join(out_dir, out_name)
            if args.hd:
                save_png_16bit(out_path, img)
            else:
                Image.fromarray(img).save(out_path)
            done += 1
        except Exception as e:
            skipped.append((fname, repr(e)))

    print(f'\nDone. {done} written, {len(skipped)} skipped. ({time.time() - t0:.1f}s)')
    for fname, why in skipped:
        print(f'  skip {fname}: {why}')


if __name__ == '__main__':
    main()
