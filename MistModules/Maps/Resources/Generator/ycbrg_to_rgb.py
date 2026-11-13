# scripts/ycbrg_to_rgb.py  (FIXED)

"""
Standard RGB565 expand LUT.

The GPU decodes DXT1 blocks natively (RGB565 -> 8-bit RGB) before any shader
runs. This module replicates that expand step so the rest of the pipeline
receives the same values the GPU would hand the terrain shader.

The terrain color-space decode (tex2DTerrain from common.cfi) is applied
in dxt1_decoder.py after palette interpolation -- not here.
"""


def generate_lut():
    """Pre-builds a 65536-entry LUT: every 16-bit RGB565 value -> RGB8 tuple."""
    lut = [None] * 65536
    for c16 in range(65536):
        r = ((c16 >> 11) & 0x1F) * 255 // 31
        g = ((c16 >> 5)  & 0x3F) * 255 // 63
        b = (c16         & 0x1F) * 255 // 31
        lut[c16] = (r, g, b)
    return lut


def get_RGB(c16, lut):
    return lut[c16]
