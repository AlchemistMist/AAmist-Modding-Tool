# Author: AAmistAI
from pathlib import Path
import tempfile
import unittest

import setup_cdf_materials as setup


class DedicatedMaterialTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.folder = self.root / 'objects/characters/wearables/sets/a/ar'
        self.folder.mkdir(parents=True)
        self.source = self.folder / 'dw_f_ar_a01.mtl'
        self.source.write_bytes(b'<Material Shader="Illum"><Textures><Texture File="textures/test.dds" /></Textures></Material>')
        self.a = self.folder / 'dw_f_ar_a01.cdf'
        self.b = self.folder / 'el_f_ar_a01.cdf'
        self.write_cdf(self.a, self.source)
        self.write_cdf(self.b, self.source)

    def write_cdf(self, path, material):
        path.write_bytes(b'\xef\xbb\xbf<CharacterDefinition>\r\n<Model File="objects/shared.chr" Material="' + material.relative_to(self.root).as_posix().encode() + b'"/>\r\n</CharacterDefinition>')

    def test_preflight_is_read_only_and_detects_cross_race(self):
        original = self.b.read_bytes()
        report = setup.execute(self.root)
        self.assertEqual(1, report['crossRacePointersBefore'])
        self.assertEqual(original, self.b.read_bytes())
        self.assertFalse(self.b.with_suffix('.mtl').exists())

    def test_each_cdf_gets_own_mtl_and_original_bytes_are_kept(self):
        original = self.source.read_bytes()
        cdf = self.b.read_bytes()
        result = setup.execute(self.root, apply=True)
        self.assertEqual(original, self.source.read_bytes())
        self.assertEqual(original, self.b.with_suffix('.mtl').read_bytes())
        expected = cdf.replace(b'dw_f_ar_a01.mtl', b'el_f_ar_a01.mtl')
        self.assertEqual(expected, self.b.read_bytes())
        self.assertFalse(result['validation']['sharedMaterials'])
        self.assertFalse(result['validation']['crossRaceCdfMaterialPointers'])
        self.assertEqual(0, setup.execute(self.root)['cdfsToUpdate'])

    def test_different_existing_destination_is_never_overwritten(self):
        destination = self.b.with_suffix('.mtl')
        destination.write_bytes(b'<Material Shader="Different"/>')
        existing = destination.read_bytes()
        result = setup.execute(self.root, apply=True)
        self.assertEqual(existing, destination.read_bytes())
        self.assertEqual(self.source.read_bytes(), self.b.with_name('el_f_ar_a01_cdf.mtl').read_bytes())
        self.assertIn(b'el_f_ar_a01_cdf.mtl', self.b.read_bytes())
        self.assertEqual(1, len(result['fallbackDestinations']))
        self.assertEqual(0, setup.execute(self.root)['cdfsToUpdate'])

    def test_source_snapshots_preserve_chain_of_shared_materials(self):
        # A uses B's material; B uses A's. Neither original is overwritten.
        other = self.b.with_suffix('.mtl')
        other.write_bytes(b'<Material Shader="B"/>')
        self.write_cdf(self.a, other)
        source = self.source.read_bytes()
        target = other.read_bytes()
        setup.execute(self.root, apply=True)
        self.assertEqual(source, self.source.read_bytes())
        self.assertEqual(target, other.read_bytes())
        self.assertEqual(target, self.a.with_name('dw_f_ar_a01_cdf.mtl').read_bytes())
        self.assertEqual(source, self.b.with_name('el_f_ar_a01_cdf.mtl').read_bytes())

    def test_failure_rolls_back_all_cdfs_and_created_materials(self):
        before = self.b.read_bytes()
        for phase in ('materials', 'cdfs'):
            with self.assertRaisesRegex(RuntimeError, 'Injected'):
                setup.execute(self.root, apply=True, fail_at=phase)
            self.assertEqual(before, self.b.read_bytes())
            self.assertFalse(self.b.with_suffix('.mtl').exists())

    def test_relative_texture_reference_survives_cross_folder_copy(self):
        texture = self.source.with_name('f_ar_a01_df.dds')
        texture.write_bytes(b'dds bytes')
        self.source.write_bytes(b'<Material><Texture File="f_ar_a01_df.dds" /></Material>')
        new_folder = self.root / 'objects/characters/wearables/cosplay/b'
        new_folder.mkdir(parents=True)
        cdf = new_folder / 'nu_f_ar_b01.cdf'
        self.write_cdf(cdf, self.source)
        original = self.source.read_bytes()
        setup.execute(self.root, apply=True)
        self.assertIn(texture.relative_to(self.root).as_posix().encode(), cdf.with_suffix('.mtl').read_bytes())
        self.assertEqual(original, self.source.read_bytes())
        self.assertEqual(b'dds bytes', texture.read_bytes())

    def test_missing_material_blocks_before_any_asset_writes(self):
        self.source.unlink()
        before = self.b.read_bytes()
        with self.assertRaisesRegex(ValueError, 'Missing material'):
            setup.execute(self.root, apply=True)
        self.assertEqual(before, self.b.read_bytes())
        self.assertFalse(self.b.with_suffix('.mtl').exists())

    def test_completed_run_can_be_restored(self):
        before = self.b.read_bytes()
        result = setup.execute(self.root, apply=True)
        setup.recover(result['backupDirectory'], completed=True)
        self.assertEqual(before, self.b.read_bytes())
        self.assertFalse(self.b.with_suffix('.mtl').exists())

    def test_restore_refuses_to_erase_subsequent_material_edits(self):
        result = setup.execute(self.root, apply=True)
        self.b.with_suffix('.mtl').write_bytes(b'<Material Shader="LaterEdit"/>')
        before = self.b.read_bytes()
        with self.assertRaisesRegex(ValueError, 'refusing to delete'):
            setup.recover(result['backupDirectory'], completed=True)
        self.assertEqual(before, self.b.read_bytes())


if __name__ == '__main__':
    unittest.main()
