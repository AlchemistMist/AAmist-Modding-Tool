# Author: AAmistAI
import json
from contextlib import closing
from pathlib import Path
import sqlite3
import tempfile
import unittest

import equipment_asset_migration as migration


class MigrationTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name) / 'game'
        self.folder = self.root / 'objects' / 'wearables'
        self.folder.mkdir(parents=True)
        self.db = Path(self.temp.name) / 'compact.sqlite3'
        with closing(sqlite3.connect(self.db)) as db, db:
            db.execute('CREATE TABLE item_assets(id INTEGER PRIMARY KEY,path TEXT)')
        self.a = 'objects/wearables/nu_m_ar_a.cdf'
        self.b = 'objects/wearables/nu_m_ar_b.cdf'
        self.model = 'objects/wearables/nu_m_ar_a.chr'
        migration.inside(self.root, self.a).write_text('<CharacterDefinition><Model File="' + self.model + '" /></CharacterDefinition>')
        migration.inside(self.root, self.model).write_bytes(b'client-specific CHR content')
        with closing(sqlite3.connect(self.db)) as db, db:
            db.execute('INSERT INTO item_assets VALUES(1,?)', (self.a,))

    def manifest(self, *moves):
        return {'version': 1, 'moves': [{'source': a, 'target': b} for a, b in moves]}

    def path(self):
        with closing(sqlite3.connect(self.db)) as db, db:
            return db.execute('SELECT path FROM item_assets WHERE id=1').fetchone()[0]

    def test_preflight_never_changes_assets_or_database(self):
        result = migration.execute(self.root, self.db, self.manifest((self.a, self.b)))
        self.assertEqual(1, result['itemAssetsToUpdate'])
        self.assertTrue(migration.inside(self.root, self.a).exists())
        self.assertFalse(migration.inside(self.root, self.b).exists())
        self.assertEqual(self.a, self.path())

    def test_client_content_preserved_and_all_consumers_rewritten(self):
        other = self.root / 'objects' / 'external.cdf'
        other.write_text('<CharacterDefinition><Model File="' + self.model + '" /></CharacterDefinition>')
        new_model = 'objects/wearables/nu_m_ar_b.chr'
        manifest = self.manifest((self.a, self.b), (self.model, new_model))
        manifest['owners'] = [{'cdf': self.a, 'chr': self.model}]
        migration.execute(self.root, self.db, manifest, apply=True)
        self.assertEqual(self.b, self.path())
        self.assertEqual(b'client-specific CHR content', migration.inside(self.root, new_model).read_bytes())
        self.assertIn(new_model, other.read_text())
        self.assertIn(new_model, migration.inside(self.root, self.b).read_text())

    def test_cycles_are_staged_not_overwritten(self):
        migration.inside(self.root, self.b).write_text('<B/>')
        migration.execute(self.root, self.db, self.manifest((self.a, self.b), (self.b, self.a)), apply=True)
        self.assertEqual('<B/>', migration.inside(self.root, self.a).read_text())
        self.assertIn('CharacterDefinition', migration.inside(self.root, self.b).read_text())

    def test_failure_rolls_back_files_references_and_database(self):
        original = migration.inside(self.root, self.a).read_bytes()
        for failure in ('staged', 'before-commit'):
            with self.assertRaisesRegex(RuntimeError, 'Injected'):
                migration.execute(self.root, self.db, self.manifest((self.a, self.b)), apply=True, fail_at=failure)
            self.assertEqual(original, migration.inside(self.root, self.a).read_bytes())
            self.assertFalse(migration.inside(self.root, self.b).exists())
            self.assertEqual(self.a, self.path())

    def test_collisions_missing_files_and_escape_block_before_writes(self):
        migration.inside(self.root, self.b).write_text('<B/>')
        for manifest in (self.manifest((self.a, self.b)), self.manifest(('objects/missing.cdf', 'objects/new.cdf')), self.manifest((self.a, '../escape.cdf'))):
            with self.assertRaises(ValueError):
                migration.execute(self.root, self.db, manifest, apply=True)
        self.assertEqual(self.a, self.path())
        self.assertEqual('<B/>', migration.inside(self.root, self.b).read_text())

    def test_stale_owner_blocks(self):
        manifest = self.manifest((self.a, self.b))
        manifest['owners'] = [{'cdf': self.a, 'chr': 'objects/wrong.chr'}]
        with self.assertRaisesRegex(ValueError, 'no longer consumes'):
            migration.execute(self.root, self.db, manifest, apply=True)

    def test_binary_reference_blocks_instead_of_corrupting_model(self):
        migration.inside(self.root, self.model).write_bytes(b'binary\0' + self.a.encode())
        with self.assertRaisesRegex(ValueError, 'binary path reference'):
            migration.execute(self.root, self.db, self.manifest((self.a, self.b)), apply=True)

    def test_extensionless_binary_material_reference_also_blocks(self):
        material = 'objects/wearables/nu_m_ar_a.mtl'
        migration.inside(self.root, material).write_text('<Material/>')
        migration.inside(self.root, self.model).write_bytes(b'binary\0' + material[:-4].encode() + b'\0')
        with self.assertRaisesRegex(ValueError, 'binary path reference'):
            migration.execute(self.root, self.db, self.manifest((material, 'objects/wearables/nu_m_ar_b.mtl')), apply=True)

    def test_reapply_is_not_guessed_from_destination_existence(self):
        manifest = self.manifest((self.a, self.b))
        migration.execute(self.root, self.db, manifest, apply=True)
        with self.assertRaisesRegex(ValueError, 'Missing source'):
            migration.execute(self.root, self.db, manifest, apply=True)

    def test_folder_move_creates_destination_and_preserves_relative_model_link(self):
        source = migration.inside(self.root, self.a)
        source.write_text('<CharacterDefinition><Model File="nu_m_ar_a.chr" /></CharacterDefinition>')
        target = 'objects/wearables/sets/new_family/ar/nu_m_ar_new_family01.cdf'
        migration.execute(self.root, self.db, self.manifest((self.a, target)), apply=True)
        self.assertIn(self.model, migration.inside(self.root, target).read_text())
        self.assertEqual(target, self.path())

    def test_parent_relative_model_reference_is_rewritten(self):
        target = 'objects/wearables/nu_m_ar_new.chr'
        other = self.root / 'objects' / 'other' / 'consumer.cdf'
        other.parent.mkdir()
        other.write_text('<CharacterDefinition><Model File="../wearables/nu_m_ar_a.chr" /></CharacterDefinition>')
        migration.execute(self.root, self.db, self.manifest((self.model, target)), apply=True)
        self.assertIn(target, other.read_text())

    def test_interrupted_run_blocks_next_apply_until_recovered(self):
        run = self.root / '.mist-equipment-migrations' / 'interrupted'
        run.mkdir(parents=True)
        (run / 'stage').mkdir()
        (run / 'backup').mkdir()
        original = migration.inside(self.root, self.a).read_bytes()
        (run / 'backup' / '0').write_bytes(original)
        migration.inside(self.root, self.a).rename(migration.inside(self.root, self.b))
        with closing(sqlite3.connect(self.db)) as db, db:
            db.execute('UPDATE item_assets SET path=? WHERE id=1', (self.b,))
        journal = {'status': 'writing-files', 'root': str(self.root), 'database': str(self.db),
                   'moves': [{'source': self.a, 'target': self.b}], 'updates': [[1, self.a, self.b]],
                   'backups': {self.a: 'backup/0'}, 'installing': [0]}
        migration.write_json(run / 'journal.json', journal)
        with self.assertRaisesRegex(ValueError, 'Unfinished migration'):
            migration.execute(self.root, self.db, self.manifest((self.a, self.b)), apply=True)
        migration.recover(run)
        self.assertEqual(original, migration.inside(self.root, self.a).read_bytes())
        self.assertFalse(migration.inside(self.root, self.b).exists())
        self.assertEqual(self.a, self.path())

    def test_windows_reserved_destination_is_rejected(self):
        with self.assertRaisesRegex(ValueError, 'Unsafe'):
            migration.execute(self.root, self.db, self.manifest((self.a, 'objects/CON.cdf')), apply=True)


if __name__ == '__main__':
    unittest.main()
