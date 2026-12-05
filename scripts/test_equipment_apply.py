# Author: AAmistAI
from contextlib import closing
import json
from pathlib import Path
import sqlite3
import struct
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

from equipment_apply_plan import Planner, seal, sha, has_moved_reference
from equipment_apply_state import RETIRED, read_table, sort_rows
from equipment_apply_transaction import execute_plan, recover_run, read_plan, validate
from equipment_binary_materials import material_fields, rewrite_materials


def model_bytes(material):
    chunk = bytearray(424)
    struct.pack_into('<IIII', chunk, 0, 0xCCCC0014, 0x800, 20, 1)
    encoded = material.encode()
    chunk[24:24 + len(encoded)] = encoded
    header = b'CryTek\0\0' + struct.pack('<III', 0xFFFF0000, 0x745, 444)
    return header + chunk + struct.pack('<IIIIII', 1, 0xCCCC0014, 0x800, 20, 1, 424)


class ApplyTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.base = Path(self.temp.name)
        self.root = self.base / 'game'
        self.app = self.base / 'data/app.sqlite3'
        self.compact = self.base / 'db/mist_compact.sqlite3'
        self.app.parent.mkdir()
        self.compact.parent.mkdir()
        self.cdf = 'objects/characters/wearables/sets/a/ar/nu_m_ar_a01.cdf'
        self.mtl = self.cdf[:-4] + '.mtl'
        self.chr = 'objects/characters/wearables/sets/a/ar/chr/nu_m_ar_a01.chr'
        self.texture = 'objects/characters/wearables/sets/a/ar/m_ar_a01_df.dds'
        self.new_cdf = 'objects/characters/wearables/sets/b/ar/nu_m_ar_b01.cdf'
        self.new_mtl = self.new_cdf[:-4] + '.mtl'
        self.new_texture = 'objects/characters/wearables/sets/b/ar/m_ar_b01_df.dds'
        self.write(self.cdf, ('<CharacterDefinition><Model File="' + self.chr + '" Material="' + self.mtl + '"/></CharacterDefinition>').encode())
        self.write(self.mtl, ('<Material><Textures><Texture Map="Diffuse" File="' + self.texture + '"/></Textures></Material>').encode())
        self.write(self.chr, model_bytes(self.mtl[:-4]))
        self.write(self.texture, b'current edited texture data')
        with closing(sqlite3.connect(self.compact)) as db, db:
            db.execute('CREATE TABLE item_assets(id INTEGER PRIMARY KEY,path TEXT UNIQUE,extra TEXT)')
            db.execute('INSERT INTO item_assets VALUES(7,?,?)', (self.cdf, 'must survive'))
        parts = json.dumps({'nu_m': {'parts': [{'part': 'ar', 'cdf': self.cdf}]}})
        self.row = dict(row_id='stable-row', family='b01', set_name='A name', ilvl='10', head='', chest='ar_a01', gloves='', legs='', feet='', comment='keep', agent_comment='', action='', source_parts=parts)
        with closing(sqlite3.connect(self.app)) as db, db:
            for table in ('equipment_baseline', 'equipment_edited'):
                db.execute('CREATE TABLE ' + table + '(row_id TEXT PRIMARY KEY,family TEXT UNIQUE,set_name TEXT,ilvl TEXT,head TEXT,chest TEXT,gloves TEXT,legs TEXT,feet TEXT,comment TEXT,agent_comment TEXT,action TEXT,source_parts TEXT)')
                row = dict(self.row)
                if table == 'equipment_baseline':
                    row['family'] = 'a01'
                db.execute('INSERT INTO ' + table + ' VALUES(' + ','.join('?' for _ in row) + ')', list(row.values()))
            db.execute('CREATE TABLE equipment_annotations(subject_key TEXT PRIMARY KEY,note TEXT,action TEXT)')
            db.execute('INSERT INTO equipment_annotations VALUES(?,?,?)', ('asset:' + sha(b'ar_a01|m'), 'asset note', 'keep action'))
            db.execute('CREATE TABLE equipment_chr_owners(chr_path TEXT PRIMARY KEY,owner_json TEXT)')
        self.request = dict(root=str(self.root), compact=str(self.compact), appDatabase=str(self.app), revision='saved-revision',
                            assets=[dict(AssetId=sha(b'ar_a01|m'), SourceToken='ar_a01', PlannedName='ar_b01', OriginalFamily='a01', Family='b01', RowId='stable-row', Slot='ar', Gender='m', SourceFiles=[self.cdf])], owners=[])

    def write(self, relative, content):
        path = self.root / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(content)

    def plan(self):
        # Transaction/recovery tests model pre-retirement journals with explicit
        # before/after rows. Production preflight no longer builds this state.
        def fixture_state(planner, plan):
            def add(db, area, name, update):
                before = read_table(db, name)
                after = sort_rows([update(dict(row)) for row in before['rows']])
                plan['tables'].append(dict(area=area, table=name, columns=before['columns'],
                                           schema=before['schema'], before=before['rows'], after=after))
                plan['changes'].append(dict(Action='Saved data', Subject=f'{area}.{name}[7]'))
            def mapped(path):
                return planner.moves.get(path.lower(), {}).get('target', path)
            def edited(row):
                if row['row_id'] == 'stable-row':
                    row.update(chest='m:ar_b01', source_parts=row['source_parts'].replace(self.cdf, self.new_cdf))
                return row
            with closing(sqlite3.connect(self.compact)) as db:
                add(db, 'game', 'item_assets', lambda row: dict(row, path=mapped(row['path'])))
            with closing(sqlite3.connect(self.app)) as db:
                add(db, 'app', 'equipment_edited', edited)
                add(db, 'app', 'equipment_annotations',
                    lambda row: dict(row, subject_key='asset:' + sha(b'ar_b01|m')))

        with patch('equipment_apply_state.add_state', fixture_state):
            plan = Planner(self.request).build()
        plan['seal'] = seal(plan)
        return plan

    def db_rows(self, path, table):
        with closing(sqlite3.connect(path)) as db:
            return db.execute('SELECT * FROM ' + table).fetchall()

    def original_files(self):
        return {str(p.relative_to(self.root)): p.read_bytes() for p in self.root.rglob('*') if p.is_file() and '.mist-equipment-migrations' not in str(p)}

    def test_review_is_complete_and_preflight_does_not_mutate(self):
        before = self.original_files()
        plan = self.plan()
        self.assertEqual([], plan['blockers'])
        self.assertEqual(before, self.original_files())
        actions = {r['Action'] for r in plan['changes']}
        self.assertTrue({'Move / rename', 'Reference', 'Binary reference', 'Saved data', 'Create folder'} <= actions)
        self.assertTrue(any(r['Subject'].startswith('game.item_assets[7]') for r in plan['changes']))

    def test_live_preview_keeps_game_root_links_and_reports_moved_cdf_users(self):
        folder_only = self.cdf.replace('/sets/a/', '/sets/b/')
        other = self.cdf.replace('a01.cdf', 'a02.cdf')
        self.write(other, ('<CharacterDefinition><Model File="' + self.chr + '" Material="' + self.mtl +
                          '"/><AttachmentList><Attachment Binding="' + self.cdf + '"/></AttachmentList></CharacterDefinition>').encode())
        self.request.update(kind='live-family-preview',
                            draftMoves=[dict(source=self.cdf, target=folder_only, status='linked', assetIds=[7])])
        before = self.original_files()
        rows = self.db_rows(self.compact, 'item_assets')
        plan = self.plan()
        self.assertEqual([], plan['blockers'])
        cdf_move = next(f for f in plan['files'] if f['source'] == self.cdf)
        self.assertEqual(folder_only, cdf_move['target'])
        self.assertIsNone(cdf_move['content'])
        self.assertTrue(any(change['Subject'] == other and change['After'] == folder_only for change in plan['changes']))
        self.assertTrue(any(change['Action'] == 'Ownership review' and other in change['After'] for change in plan['changes']))
        self.assertTrue(any(change['Subject'] == 'item_assets #7' and change['After'] == folder_only for change in plan['changes']))
        with self.assertRaisesRegex(ValueError, 'cannot be applied'):
            execute_plan(plan)
        self.assertEqual(before, self.original_files())
        self.assertEqual(rows, self.db_rows(self.compact, 'item_assets'))

    def test_live_preview_reviews_a_swap_from_original_ids(self):
        second = self.cdf.replace('a01.cdf', 'a02.cdf')
        self.write(second, (self.root / self.cdf).read_bytes())
        with closing(sqlite3.connect(self.compact)) as db, db:
            db.execute('INSERT INTO item_assets VALUES(8,?,?)', (second, 'must survive'))
        self.request.update(kind='live-family-preview', draftMoves=[
            dict(source=self.cdf, target=second, status='linked', assetIds=[7]),
            dict(source=second, target=self.cdf, status='linked', assetIds=[8]),
        ])
        plan = self.plan()
        self.assertEqual([], plan['blockers'])
        changes = {change['Subject']: change['After'] for change in plan['changes'] if change['Action'] == 'Compact path'}
        self.assertEqual({'item_assets #7': second, 'item_assets #8': self.cdf}, changes)

    def test_full_apply_updates_assets_both_dbs_and_stable_notes(self):
        plan = self.plan()
        self.assertEqual([], validate(plan))
        result = execute_plan(plan)
        self.assertEqual('complete', result['status'])
        self.assertFalse((self.root / self.cdf).exists())
        self.assertTrue((self.root / self.new_cdf).exists())
        self.assertIn(self.new_mtl.encode(), (self.root / self.new_cdf).read_bytes())
        self.assertIn(self.new_texture.encode(), (self.root / self.new_mtl).read_bytes())
        self.assertEqual(b'current edited texture data', (self.root / self.new_texture).read_bytes())
        chr_path = self.root / 'objects/characters/wearables/sets/b/ar/chr/nu_m_ar_b01.chr'
        self.assertEqual(self.new_mtl[:-4], material_fields(chr_path.read_bytes())[0][1])
        self.assertEqual([(7, self.new_cdf, 'must survive')], self.db_rows(self.compact, 'item_assets'))
        edited = self.db_rows(self.app, 'equipment_edited')[0]
        self.assertEqual('stable-row', edited[0])
        self.assertEqual('m:ar_b01', edited[5])
        self.assertIn(self.new_cdf, edited[-1])
        self.assertEqual('keep', edited[9])
        self.assertEqual('asset:' + sha(b'ar_b01|m'), self.db_rows(self.app, 'equipment_annotations')[0][0])
        journal = json.loads((Path(result['backupDirectory']) / 'journal.json').read_text())
        self.assertEqual('complete', journal['status'])

    def test_every_consumer_of_matching_texture_follows_it(self):
        external = 'objects/characters/wearables/sets/other/ar/other.mtl'
        self.write(external, ('<Material><Texture File="' + self.texture + '"/></Material>').encode())
        plan = self.plan()
        self.assertEqual([], plan['blockers'])
        execute_plan(plan)
        self.assertIn(self.new_texture.encode(), (self.root / external).read_bytes())

    def test_stale_source_and_new_consumer_are_rejected(self):
        plan = self.plan()
        self.write(self.texture, b'changed while reviewing')
        self.assertTrue(validate(plan))
        with self.assertRaisesRegex(ValueError, 'blocked'):
            execute_plan(plan)
        self.assertTrue((self.root / self.cdf).exists())
        plan = self.plan()
        self.write('objects/new.mtl', b'<Material/>')
        self.assertTrue(validate(plan))

    def test_stale_db_is_rejected_without_moving_files(self):
        plan = self.plan()
        with closing(sqlite3.connect(self.app)) as db, db:
            db.execute("UPDATE equipment_edited SET comment='new owner note'")
        with self.assertRaisesRegex(ValueError, 'Saved data changed'):
            execute_plan(plan)
        self.assertEqual('new owner note', self.db_rows(self.app, 'equipment_edited')[0][9])
        self.assertTrue((self.root / self.cdf).exists())

    def test_destination_collision_is_a_preflight_blocker(self):
        self.write(self.new_cdf, b'<CharacterDefinition><Model/></CharacterDefinition>')
        self.assertTrue(any('occupied' in x for x in self.plan()['blockers']))

    def test_failures_restore_both_dbs_and_every_touched_file(self):
        original = self.original_files()
        assets = self.db_rows(self.compact, 'item_assets')
        rows = self.db_rows(self.app, 'equipment_edited')
        for phase in ('database', 'partial-files', 'before-commit', 'after-commit'):
            with self.subTest(phase=phase):
                plan = self.plan()
                with self.assertRaisesRegex(RuntimeError, 'Rolled back'):
                    execute_plan(plan, fail_at=phase)
                self.assertEqual(original, self.original_files())
                self.assertEqual(assets, self.db_rows(self.compact, 'item_assets'))
                self.assertEqual(rows, self.db_rows(self.app, 'equipment_edited'))

    def test_process_interruption_recovers_before_and_after_commit(self):
        original = self.original_files()
        for phase in ('crash-partial-files', 'crash-after-commit'):
            with self.subTest(phase=phase):
                path = self.base / 'plan.json'
                path.write_text(json.dumps(self.plan()))
                code = 'from equipment_apply_transaction import *;execute_plan(read_plan(' + repr(str(path)) + '),fail_at=' + repr(phase) + ')'
                result = subprocess.run([sys.executable, '-c', code], cwd=Path(__file__).parent, capture_output=True)
                self.assertIn(result.returncode, (91, 92), result.stderr.decode())
                plan = read_plan(path)
                self.assertTrue(any('interrupted' in x for x in validate(plan)))
                recover_run(plan['backupDirectory'])
                self.assertEqual(original, self.original_files())
                self.assertEqual(self.cdf, self.db_rows(self.compact, 'item_assets')[0][1])

    def test_plan_tampering_is_rejected(self):
        plan = self.plan()
        plan['changes'].clear()
        with self.assertRaisesRegex(ValueError, 'changed after review'):
            execute_plan(plan)

    def test_binary_writer_changes_only_known_field_and_rejects_overflow(self):
        raw = model_bytes(self.mtl[:-4])
        new, changes = rewrite_materials(raw, {self.mtl[:-4]: self.new_mtl[:-4]})
        offset = changes[0][2]
        self.assertEqual(raw[:offset], new[:offset])
        self.assertEqual(raw[offset + 128:], new[offset + 128:])
        with self.assertRaisesRegex(ValueError, '127-byte'):
            rewrite_materials(raw, {self.mtl[:-4]: 'x' * 128})

    def test_binary_reader_preserves_opaque_export_metadata_without_a_header(self):
        material = model_bytes(self.mtl[:-4])[20:444]
        metadata = b'D:\\work\\artwork\\original_source.max\0'
        offset = 20 + len(material)
        table = offset + len(metadata)
        raw = b'CryTek\0\0' + struct.pack('<III', 0xFFFF0000, 0x745, table) + material + metadata
        raw += struct.pack('<I', 2)
        raw += struct.pack('<IIIII', 0xCCCC0014, 0x800, 20, 1, 424)
        raw += struct.pack('<IIIII', 0xCCCC0013, 0, offset, 2, len(metadata))
        updated, changes = rewrite_materials(raw, {self.mtl[:-4]: self.new_mtl[:-4]})
        self.assertEqual(metadata, updated[offset:table])
        self.assertEqual(1, len(changes))


    def test_saved_sorter_requests_are_blocked_even_if_legacy_tables_exist(self):
        from equipment_apply_saved_request import export
        before = self.original_files()
        with self.assertRaisesRegex(ValueError, 'sorter is retired'):
            export(self.root, self.compact, self.app)
        plan = Planner(self.request).build()
        self.assertIn(RETIRED, plan['blockers'])
        self.assertEqual([], plan['tables'])
        plan['seal'] = seal(plan)
        with self.assertRaisesRegex(ValueError, 'blocked'):
            execute_plan(plan)
        self.assertEqual(before, self.original_files())

    def test_file_and_unique_db_path_swaps_preserve_both_contents(self):
        cdf_b = self.new_cdf
        mtl_b = self.new_mtl
        chr_b = 'objects/characters/wearables/sets/b/ar/chr/nu_m_ar_b01.chr'
        self.write(cdf_b, ('<CharacterDefinition><Model File="' + chr_b + '" Material="' + mtl_b + '"/></CharacterDefinition>').encode())
        self.write(mtl_b, ('<Material><Texture File="' + self.new_texture + '"/></Material>').encode())
        self.write(chr_b, model_bytes(mtl_b[:-4]))
        self.write(self.new_texture, b'B texture data')
        row = dict(self.row)
        row.update(row_id='second-row', family='a01', chest='ar_b01', source_parts=json.dumps({'nu_m': {'parts': [{'part': 'ar', 'cdf': cdf_b}]}}))
        with closing(sqlite3.connect(self.app)) as db, db:
            db.execute('INSERT INTO equipment_edited VALUES(' + ','.join('?' for _ in row) + ')', list(row.values()))
            base = dict(row)
            base['family'] = 'b01'
            db.execute('INSERT INTO equipment_baseline VALUES(' + ','.join('?' for _ in base) + ')', list(base.values()))
        with closing(sqlite3.connect(self.compact)) as db, db:
            db.execute('INSERT INTO item_assets VALUES(8,?,?)', (cdf_b, 'second field'))
        self.request['assets'].append(dict(AssetId=sha(b'ar_b01|m'), SourceToken='ar_b01', PlannedName='ar_a01', OriginalFamily='b01', Family='a01', RowId='second-row', Slot='ar', Gender='m', SourceFiles=[cdf_b]))
        plan = self.plan()
        self.assertEqual([], plan['blockers'])
        execute_plan(plan)
        self.assertEqual(b'B texture data', (self.root / self.texture).read_bytes())
        self.assertEqual(b'current edited texture data', (self.root / self.new_texture).read_bytes())
        self.assertEqual([(7, self.new_cdf, 'must survive'), (8, self.cdf, 'second field')], self.db_rows(self.compact, 'item_assets'))

    def test_genderless_texture_with_diverging_owners_blocks(self):
        texture = 'objects/characters/wearables/sets/a/ar/ar_a01_df.dds'
        self.write(texture, b'shared both genders')
        self.write(self.mtl, ('<Material><Texture File="' + texture + '"/></Material>').encode())
        female = 'objects/characters/wearables/sets/a/ar/nu_f_ar_a01.cdf'
        female_mtl = female[:-4] + '.mtl'
        self.write(female, ('<CharacterDefinition><Model File="' + self.chr + '" Material="' + female_mtl + '"/></CharacterDefinition>').encode())
        self.write(female_mtl, ('<Material><Texture File="' + texture + '"/></Material>').encode())
        self.assertTrue(any('conflicting owner destinations' in b for b in self.plan()['blockers']))

    def test_unknown_xml_attribute_is_not_silently_ignored(self):
        self.write('objects/extra.mtl', ('<Material OtherPath="' + self.texture + '"/>').encode())
        self.assertTrue(any('unsupported XML attribute' in b for b in self.plan()['blockers']))

    def test_static_reference_scan_handles_slashes_extensions_and_utf16(self):
        tokens = {self.mtl.lower(), self.mtl[:-4].lower()}
        for value in (self.mtl, self.mtl[:-4], self.mtl.replace('/', '\\')):
            self.assertTrue(has_moved_reference(value.encode(), tokens))
            self.assertTrue(has_moved_reference(value.encode('utf-16-le'), tokens))
            self.assertTrue(has_moved_reference(value.encode('utf-16-be'), tokens))
        self.assertFalse(has_moved_reference((self.mtl[:-4] + '_different.mtl').encode(), tokens))

    def test_cli_rejects_a_different_valid_plan_than_the_popup_reviewed(self):
        plan = self.plan()
        expected = plan['seal']
        plan['changes'].clear()
        plan['seal'] = seal(plan)
        path = self.base / 'replaced-plan.json'
        path.write_text(json.dumps(plan))
        result = subprocess.run([sys.executable, str(Path(__file__).with_name('equipment_apply.py')), '--apply', str(path), '--expected-seal', expected], capture_output=True)
        self.assertNotEqual(0, result.returncode)
        self.assertIn(b'no longer match the review window', result.stderr)
        self.assertTrue((self.root / self.cdf).exists())

    def test_recovery_handles_mixed_commit_across_two_wal_databases(self):
        plan = self.plan()
        original = self.original_files()
        result = execute_plan(plan)
        run = Path(result['backupDirectory'])
        # Model a power loss where compact committed and app rolled back. The
        # operation journal, not a whole-database overwrite, reconciles both.
        with closing(sqlite3.connect(self.app)) as db, db:
            for state in plan['tables']:
                if state['area'] != 'app' or state['before'] == state['after']:
                    continue
                db.execute('DELETE FROM ' + state['table'])
                db.executemany('INSERT INTO ' + state['table'] + ' VALUES(' + ','.join('?' for _ in state['columns']) + ')', ([row[c] for c in state['columns']] for row in state['before']))
        journal = json.loads((run / 'journal.json').read_text())
        journal['status'] = 'committing'
        (run / 'journal.json').write_text(json.dumps(journal))
        recover_run(run)
        self.assertEqual(original, self.original_files())
        self.assertEqual(self.cdf, self.db_rows(self.compact, 'item_assets')[0][1])


    def test_recovery_does_not_overwrite_a_later_external_edit(self):
        plan = self.plan()
        path = self.base / 'crash-plan.json'
        path.write_text(json.dumps(plan))
        code = 'from equipment_apply_transaction import *;execute_plan(read_plan(' + repr(str(path)) + '),fail_at="crash-after-commit")'
        result = subprocess.run([sys.executable, '-c', code], cwd=Path(__file__).parent, capture_output=True)
        self.assertEqual(92, result.returncode)
        self.write(self.new_texture, b'important later edit')
        with self.assertRaisesRegex(ValueError, 'refusing to overwrite'):
            recover_run(plan['backupDirectory'])
        self.assertEqual(b'important later edit', (self.root / self.new_texture).read_bytes())

    def test_schema_change_after_review_is_rejected_without_losing_new_columns(self):
        plan = self.plan()
        with closing(sqlite3.connect(self.app)) as db, db:
            db.execute('ALTER TABLE equipment_edited ADD COLUMN later_note TEXT')
            db.execute("UPDATE equipment_edited SET later_note='keep this new data'")
        self.assertTrue(any('schema changed' in x for x in validate(plan)))
        with self.assertRaisesRegex(ValueError, 'schema changed'):
            execute_plan(plan)
        self.assertEqual('keep this new data', self.db_rows(self.app, 'equipment_edited')[0][-1])

    def test_new_annotation_created_after_review_requires_a_fresh_plan(self):
        plan = self.plan()
        folder = self.app.parent / 'reviews/equipment-textures/annotations'
        folder.mkdir(parents=True)
        (folder / 'new-owner-note.json').write_text('{"Marks": ["do not lose"]}')
        self.assertTrue(any('Texture review files changed' in b for b in validate(plan)))


if __name__ == '__main__':
    unittest.main()
