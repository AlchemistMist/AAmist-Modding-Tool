# Author: AAmistAI
"""Generate north-up DDS cells from the selected Mist world into a staging folder.

Decoders and colour adjustment follow the supplied workbench-minimap-tool scripts.
This process never replaces live layers; the host validates and publishes them.
Requires Python, NumPy, Pillow, and the bundled DirectXTex texconv.
"""
import argparse
from collections import Counter
from functools import lru_cache
import hashlib
import json
import math
import os
from pathlib import Path
import shutil
import struct
import subprocess
import sys
import xml.etree.ElementTree as ET

import numpy as np
from PIL import Image
import ctc_fullres
import hmap_fullres
import material_fullres
from ctc_tile import paintnet_brightness_contrast, reflect_blend, alpha_blend

LAYERS = {
    "ctc_cells": ("BC7_UNORM", "BOX"),
    "heightmap": ("R16_UNORM", "BOX"),
    "material_cells": ("B8G8R8A8_UNORM", "POINT"),
    "contour_cells": ("B8G8R8A8_UNORM", "BOX"),
    "tiled_ready": ("BC7_UNORM", "BOX"),
}


# The WPF host supplies the selected UI language. Standalone CLI usage stays English.
try:
    UI_TEXT = json.loads(os.environ.get("MIST_MAP_GENERATOR_UI_TEXT", "{}"))
except (TypeError, ValueError):
    UI_TEXT = {}


def ui_text(key, english, *args):
    return UI_TEXT.get(key, english).format(*args)


def progress(message):
    print(message, flush=True)


def fast_dxt1(data, lut):
    """Vectorized version of the workbench BC1 terrain shader decoder."""
    side = math.isqrt(len(data) * 2)
    if side * side != len(data) * 2 or side % 4:
        raise ValueError(ui_text("GeneratorInvalidCtcTile", "Invalid CTC BC1 tile size"))
    blocks = np.frombuffer(data, dtype=np.dtype([("a", "<u2"), ("b", "<u2"), ("codes", "<u4")]))
    endpoints = np.asarray(lut, dtype=np.int32)
    a, b = endpoints[blocks["a"]], endpoints[blocks["b"]]
    four = blocks["a"] > blocks["b"]
    palette = np.stack((a, b, np.where(four[:, None], (2*a+b+1)//3, (a+b)//2),
                        np.where(four[:, None], (a+2*b+1)//3, 0)), axis=1).astype(np.float64)/255.0
    scale = palette[..., 2].copy()
    palette[..., 0] = (palette[..., 0] + 0.001012) * (31.0/30.0)
    palette[..., 2] = 1.0 - palette[..., 0] - palette[..., 1]
    palette = (np.clip(palette * (3.0*scale[..., None]), 0, 1)*255.0+0.5).astype(np.uint8)
    indices = (blocks["codes"][:, None] >> (np.arange(16, dtype=np.uint32)*2)) & 3
    pixels = palette[np.arange(len(blocks))[:, None], indices]
    pixels = pixels.reshape(side//4, side//4, 4, 4, 3).transpose(0, 2, 1, 3, 4).reshape(side, side, 3)
    return pixels.tobytes(), side, side


def north_up(array):
    return np.rot90(array).copy()


def contour_alpha(halo, sea):
    """Original 4-connected threshold contours, calculated with neighbouring cell samples."""
    centre = halo[1:-1, 1:-1]
    alpha = np.zeros(centre.shape, dtype=np.uint8)
    # ceil-1 preserves the original strict height > contour-level comparison.
    for adjacent in (halo[:-2, 1:-1], halo[2:, 1:-1], halo[1:-1, :-2], halo[1:-1, 2:]):
        minor = np.ceil((centre-sea)/25.0) != np.ceil((adjacent-sea)/25.0)
        major = np.ceil((centre-sea)/100.0) != np.ceil((adjacent-sea)/100.0)
        coast = (centre > sea) != (adjacent > sea)
        alpha = np.maximum(alpha, np.where(coast, 255, np.where(major, 200, np.where(minor, 80, 0))).astype(np.uint8))
    return alpha


def shadow_alpha(halo):
    g0, g1 = np.gradient(halo, 2.0)
    g0, g1 = g0[1:-1, 1:-1], g1[1:-1, 1:-1]
    count = np.zeros(g0.shape, dtype=np.uint16)
    for angle in range(176):
        rad = np.deg2rad(angle)
        count += np.abs(g0*np.cos(rad)+g1*np.sin(rad)) > 0.07
    return (count.astype(np.float32)/176*255).astype(np.uint8)


def verify_dds(path, format_name, width):
    with path.open("rb") as stream:
        header = stream.read(148)
    if header[:4] != b"DDS " or len(header) < 128:
        raise ValueError(ui_text("GeneratorInvalidDdsFormat", "Invalid DDS: {0}", path))
    values = struct.unpack("<31I", header[4:128])
    height, actual_width, mips = values[2], values[3], values[6]
    if values[0] != 124 or values[18] != 32 or height != width or actual_width != width or mips != width.bit_length():
        raise ValueError(ui_text("GeneratorInvalidDdsDimensionsFormat", "Invalid DDS dimensions/mips: {0}", path))
    dx10 = header[84:88] == b"DX10"
    if format_name == "BC7_UNORM":
        if not dx10 or struct.unpack_from("<I", header, 128)[0] != 98:
            raise ValueError(ui_text("GeneratorInvalidBc7Format", "Invalid BC7 DDS: {0}", path))
        size = lambda w: max(1, (w+3)//4)**2*16
    elif format_name == "R16_UNORM":
        if dx10 or values[19] != 0x20000 or values[21:26] != (16, 65535, 0, 0, 0):
            raise ValueError(ui_text("GeneratorInvalidHeightDdsFormat", "Invalid height DDS: {0}", path))
        size = lambda w: w*w*2
    else:
        if dx10 or values[21:26] != (32, 16711680, 65280, 255, 4278190080):
            raise ValueError(ui_text("GeneratorInvalidColourDdsFormat", "Invalid colour DDS: {0}", path))
        size = lambda w: w*w*4
    expected = (148 if dx10 else 128) + sum(size(max(1, width >> level)) for level in range(mips))
    if path.stat().st_size != expected:
        raise ValueError(ui_text("GeneratorTruncatedDdsFormat", "Truncated DDS: {0}", path))


def generate(source, stage, selected, texconv, brightness=70, contrast=52, overlay="both", only_cells=None):
    source = Path(source).resolve(strict=True)
    stage = Path(stage).resolve()
    world = source / "worlds" / "main_world"
    xml_bytes = (world / "world.xml").read_bytes()
    definition = ET.fromstring(xml_bytes)
    if definition.tag != "World" or definition.get("name") != "main_world":
        raise ValueError(ui_text("GeneratorWorldXmlRequired", "The selected folder must contain main_world/world.xml"))
    nx, ny = int(definition.get("cellXCount")), int(definition.get("cellYCount"))
    if not (0 < nx <= 4096 and 0 < ny <= 4096):
        raise ValueError(ui_text("GeneratorWorldDimensionsInvalid", "Invalid world dimensions"))
    if not selected or any(layer not in LAYERS for layer in selected):
        raise ValueError(ui_text("GeneratorLayerRequired", "Select at least one supported layer"))
    if stage == source or source in stage.parents or stage in source.parents:
        raise ValueError(ui_text("GeneratorStagingSeparate", "Staging output must be separate from source game files"))
    if not stage.is_dir() or any(stage.iterdir()):
        raise ValueError(ui_text("GeneratorStagingEmptyRequired", "Staging output must be an existing empty directory"))
    cells = {}
    for path in sorted((world / "cells").iterdir()):
        if not path.is_dir() or not material_fullres.CELL_RE.fullmatch(path.name):
            continue
        x, y = map(int, path.name.split("_"))
        if 0 <= x < nx and 0 <= y < ny:
            if (x, y) in cells:
                raise ValueError(ui_text("GeneratorDuplicateCellFormat", "Duplicate cell coordinates: {0}", path.name))
            cells[x, y] = path / "client" / "terrain"
    if not cells:
        raise ValueError(ui_text("GeneratorNoCells", "No main_world cell data found"))
    def signature(path):
        if not path.is_file(): return None
        info = path.stat()
        return info.st_size, info.st_mtime_ns
    inputs = [world / "surface.xml"] + [terrain / name for terrain in cells.values()
              for name in ("heightmap.dat", "cover.ctc")]
    signatures = {path: signature(path) for path in inputs}
    targets = sorted(cells)
    if only_cells is not None:
        targets = [xy for xy in targets if f"{xy[0]:03}_{xy[1]:03}" in only_cells]
        if not targets:
            raise ValueError(ui_text("GeneratorNoTestCells", "No requested test cells found"))
    warnings = []

    @lru_cache(maxsize=24)
    def heights(x, y):
        terrain = cells.get((x, y))
        path = terrain / "heightmap.dat" if terrain else None
        if path is None or not path.is_file():
            return np.zeros((512, 512), dtype=np.uint16)
        data = hmap_fullres.decode_hmap(str(path))
        if data is None:
            raise ValueError(ui_text("GeneratorMissingHeightSectorsFormat", "No leaf height sectors in {0}", path))
        return data

    def halo(x, y):
        out = np.pad(heights(x, y), 1, mode="edge").astype(np.float32)
        if x > 0: out[0, 1:-1] = heights(x-1, y)[-1, :]
        if x+1 < nx: out[-1, 1:-1] = heights(x+1, y)[0, :]
        if y > 0: out[1:-1, 0] = heights(x, y-1)[:, -1]
        if y+1 < ny: out[1:-1, -1] = heights(x, y+1)[:, 0]
        return out/65535.0*4096.0

    palette = None
    if "material_cells" in selected:
        if not (world / "surface.xml").is_file():
            raise ValueError(ui_text("GeneratorMaterialSurfaceXmlRequired", "Materials require main_world/surface.xml"))
        progress(ui_text("GeneratorReadingMaterialCoverage", "Reading world material coverage..."))
        coverage = Counter()
        for i, (xy, terrain) in enumerate(cells.items()):
            path = terrain / "heightmap.dat"
            if not path.is_file(): continue
            data, _, _ = material_fullres.decode_material(str(path))
            if data is None: raise ValueError(ui_text("GeneratorMissingMaterialSectorsFormat", "No material sectors in {0}", path))
            ids, counts = np.unique(data, return_counts=True)
            coverage.update(dict(zip(ids.tolist(), counts.tolist())))
            if (i+1) % 100 == 0: progress(ui_text("GeneratorMaterialCoverageFormat", "Material coverage {0}/{1}", i+1, len(cells)))
        ranked = sorted(coverage, key=lambda wid: (-coverage[wid], wid))
        if not ranked: raise ValueError(ui_text("GeneratorNoMaterialData", "No material data found"))
        palette = material_fullres.make_palette(ranked)
        names = material_fullres.load_names(str(world))
        (stage / "material_cells").mkdir()
        (stage / "material_cells" / "material_key.txt").write_text(
            "world_id | name | rgb | pixels\n" + "\n".join(f"{wid} | {names.get(wid, '???')} | {palette[wid]} | {coverage[wid]}" for wid in ranked), encoding="utf-8")
    for layer in selected: (stage / layer).mkdir(exist_ok=True)
    work = stage / ".work"
    work.mkdir()
    queues = {layer: [] for layer in selected}
    counts = {layer: 0 for layer in selected}
    ctc_fullres.dxt1_decoder.decode_to_rgb = fast_dxt1
    lut = np.asarray(ctc_fullres.ycbrg_to_rgb.generate_lut(), dtype=np.int32)
    sea = float(definition.get("oceanLevel", "100"))

    def flush(layer):
        files = queues[layer]
        if not files: return
        listing = work / f"{layer}.txt"
        listing.write_text("\n".join(str(p) for p in files), encoding="utf-8")
        fmt, filtering = LAYERS[layer]
        command = [str(texconv), "-nologo", "-f", fmt, "-m", "0", "-if", filtering,
                   "-o", str(stage/layer), "-flist", str(listing)]
        result = subprocess.run(command, capture_output=True, text=True, errors="replace",
                                creationflags=subprocess.CREATE_NO_WINDOW if sys.platform == "win32" else 0)
        if result.returncode:
            raise RuntimeError(ui_text("GeneratorDdsConversionFailedFormat", "DDS conversion failed: {0} {1}", result.stdout[-1600:], result.stderr[-800:]))
        for png in files:
            with Image.open(png) as image: width = image.width
            verify_dds(stage / layer / (png.stem+".dds"), fmt, width)
            png.unlink()
            counts[layer] += 1
        files.clear()

    def emit(layer, filename, array):
        directory = work / layer
        directory.mkdir(exist_ok=True)
        path = directory / (filename+".png")
        Image.fromarray(array).save(path)
        queues[layer].append(path)
        if len(queues[layer]) >= 16: flush(layer)

    progress(ui_text("GeneratorCellsFromSourceFormat", "Generating {0} cells from {1}", len(targets), source))
    for i, (x, y) in enumerate(targets):
        stem = f"{x:03}_{y:03}"
        terrain = cells[x, y]
        has_height = (terrain / "heightmap.dat").is_file()
        if "heightmap" in selected and has_height:
            emit("heightmap", stem+"_hmap", north_up(heights(x, y)))
        if "material_cells" in selected and has_height:
            ids, _, _ = material_fullres.decode_material(str(terrain / "heightmap.dat"))
            lookup = np.zeros((65536, 3), dtype=np.uint8)
            for wid, colour in palette.items(): lookup[wid] = colour
            emit("material_cells", stem+"_mat_colour", north_up(lookup[ids]))
        contours = shadow = None
        needs_contours = "contour_cells" in selected or ("tiled_ready" in selected and overlay in ("contour", "both"))
        if has_height and needs_contours:
            contours = np.zeros((512, 512, 4), dtype=np.uint8)
            contours[..., 3] = north_up(contour_alpha(halo(x, y), sea))
            if "contour_cells" in selected: emit("contour_cells", stem+"_contour", contours)
        if "ctc_cells" in selected or "tiled_ready" in selected:
            cover = terrain / "cover.ctc"
            if cover.is_file():
                image = ctc_fullres.decode_cell(str(cover), 2048, lut)
                if image is None: raise ValueError(ui_text("GeneratorDecodeFailedFormat", "Cannot decode {0}", cover))
                image = image.transpose(Image.Transpose.ROTATE_90)
                if "ctc_cells" in selected:
                    emit("ctc_cells", stem, paintnet_brightness_contrast(np.array(image), brightness, contrast))
                if "tiled_ready" in selected:
                    tiled = paintnet_brightness_contrast(np.array(image.resize((512, 512), Image.Resampling.NEAREST)), brightness, contrast)
                    if has_height and overlay in ("shadow", "both"):
                        shadow = np.zeros((512, 512, 4), dtype=np.uint8)
                        shadow[..., 3] = north_up(shadow_alpha(halo(x, y)))
                        tiled = reflect_blend(tiled, shadow)
                    if contours is not None and overlay in ("contour", "both"):
                        tiled = alpha_blend(tiled, contours)
                    if overlay != "none" and not has_height:
                        raise ValueError(ui_text("GeneratorOverlayNeedsHeightmapFormat", "Tiled overlays need heightmap.dat for {0}", stem))
                    emit("tiled_ready", "main_world_"+stem, tiled)
            else:
                warnings.append(ui_text("GeneratorColourSkippedFormat", "{0}: cover.ctc missing, terrain colour skipped", stem))
        if not has_height and any(layer in selected for layer in ("heightmap", "material_cells", "contour_cells")):
            warnings.append(ui_text("GeneratorHeightLayersSkippedFormat", "{0}: heightmap.dat missing, height-based layers skipped", stem))
        if (i+1) % 10 == 0 or i+1 == len(targets): progress(ui_text("GeneratorCellsProgressFormat", "Cells {0}/{1}", i+1, len(targets)))
    for layer in selected:
        flush(layer)
        if counts[layer] == 0: raise ValueError(ui_text("GeneratorNoDdsForLayerFormat", "No DDS cells generated for {0}", layer))
    # If the world changed while generating, require a fresh run rather than mixing ownership.
    if (world / "world.xml").read_bytes() != xml_bytes:
        raise ValueError(ui_text("GeneratorWorldXmlChanged", "world.xml changed during generation; run again"))
    for path, before in signatures.items():
        if signature(path) != before:
            raise ValueError(ui_text("GeneratorSourceFileChangedFormat", "Source file changed during generation; run again: {0}", path))
    (stage / "world.xml").write_bytes(xml_bytes)
    manifest = {"author": "AAmistAI", "source_root": str(source), "world_xml_sha256": hashlib.sha256(xml_bytes).hexdigest(),
                "orientation": "north-up, raw cell pixels rotated 90 degrees anticlockwise", "counts": counts,
                "brightness": brightness, "contrast": contrast, "tiled_overlay": overlay, "warnings": warnings,
                "test_cells": only_cells, "completed": True}
    (stage / "generation_manifest.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    progress(ui_text("GeneratorValidationComplete", "DDS generation and validation complete"))
    return manifest


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--source", required=True)
    parser.add_argument("--stage", required=True)
    parser.add_argument("--layers", nargs="+", choices=LAYERS, required=True)
    parser.add_argument("--brightness", type=int, default=70, choices=range(-100, 101), metavar="[-100,100]")
    parser.add_argument("--contrast", type=int, default=52, choices=range(-100, 101), metavar="[-100,100]")
    parser.add_argument("--overlay", choices=("none", "shadow", "contour", "both"), default="both")
    parser.add_argument("--texconv", default=str(Path(__file__).with_name("texconv.exe")))
    parser.add_argument("--cells", nargs="+", help="Validation only; partial runs must never be published")
    args = parser.parse_args()
    generate(args.source, args.stage, args.layers, args.texconv, args.brightness, args.contrast, args.overlay, args.cells)


if __name__ == "__main__":
    try: main()
    except Exception as error:
        print(ui_text("GeneratorFailedFormat", "Generation failed: {0}", error), file=sys.stderr, flush=True)
        sys.exit(1)
