# scripts/dxt1_decoder.py  (FIXED)

"""
DXT1/BC1 decode with terrain color-space correction.

Pipeline per block:
  1. Expand two RGB565 endpoints to RGB8  (GPU BC1 step -- done via LUT)
  2. Interpolate the 4-color palette in RGB8 space  (GPU BC1 step)
  3. Apply tex2DTerrain shader math to each palette entry  (shader step)
  4. Assign final pixel colors via the 2-bit lookup codes

The shader formula is from common.cfi, tex2DTerrain():
  fScale = B
  R += 0.001012          -- 5-bit precision bias
  R *= 31/30             -- 5-bit channel correction
  B  = 1 - R - G        -- reconstruct third chromaticity (barycentric sum = 1)
  RGB *= 3 * fScale      -- restore luminance
  saturate(RGB)
"""

import struct
import math
from io import BytesIO
import ycbrg_to_rgb


def _apply_terrain_decode(rgb8):
    """
    Applies tex2DTerrain to a standard RGB8 tuple.
    Returns a corrected RGB8 tuple.
    """
    r = rgb8[0] / 255.0
    g = rgb8[1] / 255.0
    b = rgb8[2] / 255.0

    f_scale = b
    r += 0.001012
    r *= 31.0 / 30.0
    b = 1.0 - r - g         # barycentric constraint: r+g+b = 1

    r *= 3.0 * f_scale
    g *= 3.0 * f_scale
    b *= 3.0 * f_scale

    r = max(0.0, min(1.0, r))
    g = max(0.0, min(1.0, g))
    b = max(0.0, min(1.0, b))

    return (int(r * 255 + 0.5), int(g * 255 + 0.5), int(b * 255 + 0.5))


def decode_to_rgb(dxt1_bytes, color_lut):
    """
    Decodes a DXT1 stream into raw RGB24 pixel data.

    Args:
        dxt1_bytes (bytes): DXT1 compressed data for a single image.
        color_lut (list):   Pre-built RGB565->RGB8 LUT from ycbrg_to_rgb.

    Returns:
        tuple: (bytes rgb24, int width, int height)
    """
    if not dxt1_bytes:
        return b'', 0, 0

    total_pixels = len(dxt1_bytes) * 2
    dimension    = int(math.sqrt(total_pixels))
    width = height = dimension

    blocks_wide = width  // 4
    blocks_high = height // 4

    output_pixels = bytearray(width * height * 3)
    dxt1_stream   = BytesIO(dxt1_bytes)

    for y_block in range(blocks_high):
        for x_block in range(blocks_wide):
            block_data = dxt1_stream.read(8)
            if len(block_data) < 8:
                continue

            c0_raw, c1_raw, lookup = struct.unpack('<HHI', block_data)

            # Step 1 -- RGB565 expand (GPU BC1)
            rgb0 = ycbrg_to_rgb.get_RGB(c0_raw, color_lut)
            rgb1 = ycbrg_to_rgb.get_RGB(c1_raw, color_lut)

            # Step 2 -- BC1 palette interpolation
            palette = [None, None, None, None]
            if c0_raw > c1_raw:  # 4-color mode
                palette[0] = rgb0
                palette[1] = rgb1
                palette[2] = (
                    (2 * rgb0[0] + rgb1[0] + 1) // 3,
                    (2 * rgb0[1] + rgb1[1] + 1) // 3,
                    (2 * rgb0[2] + rgb1[2] + 1) // 3,
                )
                palette[3] = (
                    (rgb0[0] + 2 * rgb1[0] + 1) // 3,
                    (rgb0[1] + 2 * rgb1[1] + 1) // 3,
                    (rgb0[2] + 2 * rgb1[2] + 1) // 3,
                )
            else:  # 3-color + transparent
                palette[0] = rgb0
                palette[1] = rgb1
                palette[2] = (
                    (rgb0[0] + rgb1[0]) // 2,
                    (rgb0[1] + rgb1[1]) // 2,
                    (rgb0[2] + rgb1[2]) // 2,
                )
                palette[3] = (0, 0, 0)

            # Step 3 -- apply terrain shader decode to all 4 palette entries
            decoded = [_apply_terrain_decode(c) for c in palette]

            # Step 4 -- assign pixels
            for i in range(16):
                code  = (lookup >> (i * 2)) & 0x03
                color = decoded[code]
                px    = x_block * 4 + (i % 4)
                py    = y_block * 4 + (i // 4)
                idx   = (py * width + px) * 3
                output_pixels[idx:idx + 3] = color

    return bytes(output_pixels), width, height
