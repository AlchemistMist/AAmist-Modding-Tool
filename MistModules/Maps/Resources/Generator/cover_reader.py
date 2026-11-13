# scripts/cover_reader.py
# Unchanged from source. Reads a .ctc file and extracts raw DXT1 tile data.

"""
Reads a proprietary .ctc file, parses its quadtree structure, and extracts
all raw DXT1 tile data into an in-memory dictionary sorted by zoom level
and tile coordinate.
"""

import os
import struct
from io import BytesIO

class QuadTreeNode:
    """Represents a node in the quadtree."""
    def __init__(self, tile_index, level):
        self.tile_index = tile_index
        self.level = level
        self.children = []

    def __repr__(self):
        return f"Node(idx={self.tile_index}, L{self.level})"

def _build_tree_recursively(table_stream, level=0):
    entry_bytes = table_stream.read(2)
    if not entry_bytes: return None
    index = struct.unpack('<H', entry_bytes)[0]
    if index == 0xFFFF: return None
    node = QuadTreeNode(tile_index=index, level=level)
    for _ in range(4):
        child_node = _build_tree_recursively(table_stream, level + 1)
        node.children.append(child_node)
    return node

def _get_max_depth(node):
    if not any(node.children):
        return node.level
    return max(_get_max_depth(child) for child in node.children if child)

def _collect_tiles_recursively(node, file_handle, config, results_dict, x=0, y=0):
    if not node: return
    offset = config['data_start_offset'] + (node.tile_index * config['bytes_per_tile'])
    file_handle.seek(offset)
    tile_dxt1_bytes = file_handle.read(config['bytes_per_tile'])
    tile_size_at_max_lod     = config['tile_resolution'][0]
    tile_size_at_current_lod = tile_size_at_max_lod * (2 ** (config['max_lod'] - node.level))
    tile_x = x // tile_size_at_current_lod
    tile_y = y // tile_size_at_current_lod
    if node.level not in results_dict:
        results_dict[node.level] = {}
    results_dict[node.level][(tile_x, tile_y)] = tile_dxt1_bytes
    if any(node.children):
        child_size = tile_size_at_max_lod * (2 ** (config['max_lod'] - (node.level + 1)))
        positions  = [(x, y), (x + child_size, y), (x, y + child_size), (x + child_size, y + child_size)]
        for i, child in enumerate(node.children):
            if child:
                _collect_tiles_recursively(child, file_handle, config, results_dict, *positions[i])

def extract_dxt1_data(ctc_path):
    """
    Opens and processes a .ctc file.
    Returns a nested dict: {zoom_level: {(tile_x, tile_y): dxt1_bytes}}
    """
    if not os.path.exists(ctc_path):
        print(f"    - ERROR in cover_reader: File not found at '{ctc_path}'")
        return None
    try:
        with open(ctc_path, 'rb') as f:
            f.seek(16); res_val       = struct.unpack('<I', f.read(4))[0]
            f.seek(24); bytes_val     = struct.unpack('<I', f.read(4))[0]
            f.seek(28); table_info_val = struct.unpack('<H', f.read(2))[0]
            config = {
                'tile_resolution':    (res_val, res_val),
                'bytes_per_tile':     bytes_val,
                'table_size':         table_info_val * 2,
                'table_start_offset': 30,
            }
            config['data_start_offset'] = config['table_start_offset'] + config['table_size']
            f.seek(config['table_start_offset'])
            table_stream = BytesIO(f.read(config['table_size']))
            root_node    = _build_tree_recursively(table_stream)
            if not root_node:
                print(f"    - WARNING in cover_reader: Could not build quadtree for '{ctc_path}'.")
                return {}
            config['max_lod'] = _get_max_depth(root_node)
            dxt1_data_by_lod  = {}
            _collect_tiles_recursively(root_node, f, config, dxt1_data_by_lod)
            return dxt1_data_by_lod
    except Exception as e:
        print(f"    - ERROR in cover_reader: Failed to process '{ctc_path}'. Reason: {e}")
        return None
