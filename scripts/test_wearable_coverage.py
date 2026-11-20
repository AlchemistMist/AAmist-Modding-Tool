"""Tests for read-only CHR matching evidence. Author: AAmistAI."""
from pathlib import Path
import struct
import tempfile
import unittest
from audit_wearable_coverage import fingerprint


def model(material='old/path', uv=0.0, position=0.0, export='female_original.max'):
    chunks=[]
    m=bytearray(424);m[24:24+len(material)]=material.encode();chunks.append((0xCCCC0014,0x800,m,True))
    for kind,stride,data in [(0,12,struct.pack('<3f',position,0,0)),(2,8,struct.pack('<2f',uv,0)),(5,2,struct.pack('<3H',0,0,0))]:
        chunk=bytearray(40+len(data));struct.pack_into('<3I',chunk,20,kind,len(data)//stride,stride);chunk[40:]=data
        chunks.append((0xCCCC0016,0x800,chunk,True))
    chunks.append((0xCCCC0013,0x800,bytearray(export.encode().ljust(128,b'\0')),False))
    raw=bytearray(20);raw[:8]=b'CryTek\0\0';entries=[]
    for identity,(kind,revision,chunk,embedded) in enumerate(chunks):
        offset=len(raw)
        if embedded:struct.pack_into('<4I',chunk,0,kind,revision,offset,identity)
        raw.extend(chunk);entries.append((kind,revision,offset,identity,len(chunk)))
    struct.pack_into('<II',raw,12,0x745,len(raw));raw.extend(struct.pack('<I',len(entries)))
    for entry in entries:raw.extend(struct.pack('<5I',*entry))
    return raw


class FingerprintTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory();self.addCleanup(self.temp.cleanup)
        self.path=Path(self.temp.name)/'piece.chr'
    def read(self,**kwargs):
        self.path.write_bytes(model(**kwargs));return fingerprint(self.path)
    def test_material_paths_do_not_change_strict_neutral_fingerprint(self):
        a=self.read();b=self.read(material='new/material/path')
        self.assertNotEqual(a['sha256'],b['sha256'])
        self.assertEqual(a['material_neutral_sha256'],b['material_neutral_sha256'])
        self.assertEqual(a['non_material_payload_sha256'],b['non_material_payload_sha256'])
    def test_uv_change_is_only_a_shape_candidate_not_exact_match(self):
        a=self.read();b=self.read(uv=.75)
        self.assertNotEqual(a['material_neutral_sha256'],b['material_neutral_sha256'])
        self.assertNotEqual(a['non_material_payload_sha256'],b['non_material_payload_sha256'])
        self.assertEqual(a['shape_candidate_sha256'],b['shape_candidate_sha256'])
    def test_geometry_change_is_not_hidden(self):
        a=self.read();b=self.read(position=3)
        self.assertNotEqual(a['shape_candidate_sha256'],b['shape_candidate_sha256'])
    def test_import_name_is_a_hint_not_identity(self):
        a=self.read();b=self.read(export='other_race.max')
        self.assertNotEqual(a['material_neutral_sha256'],b['material_neutral_sha256'])
        self.assertEqual(a['non_material_payload_sha256'],b['non_material_payload_sha256'])
        self.assertEqual(['other_race.max'],b['import_hints'])
    def test_bad_model_is_reported_not_matched(self):
        self.path.write_bytes(b'bad model')
        r=fingerprint(self.path);self.assertIn('error',r);self.assertNotIn('material_neutral_sha256',r)

if __name__=='__main__':unittest.main()
