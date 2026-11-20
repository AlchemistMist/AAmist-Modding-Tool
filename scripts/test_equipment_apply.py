# Author: AAmistAI
import base64
from contextlib import closing
import copy
import json
from pathlib import Path
import sqlite3
import struct
import subprocess
import sys
import tempfile
import unittest

from equipment_apply_plan import Planner, seal, sha, save_plan, has_moved_reference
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

    def test_texture_review_notes_flags_marks_and_exports_follow_path(self):
        subject = sha(('equipment-textures|' + self.texture).encode())
        new_subject = sha(('equipment-textures|' + self.new_texture).encode())
        with closing(sqlite3.connect(self.app)) as db, db:
            db.execute('CREATE TABLE review_subjects(id TEXT PRIMARY KEY,module TEXT,path TEXT,family TEXT,slot TEXT,map TEXT,comment TEXT,updated_utc TEXT)')
            db.execute('INSERT INTO review_subjects VALUES(?,?,?,?,?,?,?,?)', (subject, 'equipment-textures', self.texture, 'b01', 'ar', 'Diffuse', 'owner note', 'today'))
            db.execute('CREATE TABLE review_flags(subject_id TEXT,issue_id TEXT,PRIMARY KEY(subject_id,issue_id))')
            db.execute('INSERT INTO review_flags VALUES(?,?)', (subject, 'issue-1'))
            db.execute('CREATE TABLE review_workflow(subject_id TEXT PRIMARY KEY,state TEXT,revision TEXT)')
            db.execute('INSERT INTO review_workflow VALUES(?,?,?)', (subject, 'pending_review', 'content-revision'))
            db.execute('CREATE TABLE review_history(sequence INTEGER PRIMARY KEY,subject_id TEXT,kind TEXT,text TEXT,utc TEXT)')
            db.execute('INSERT INTO review_history VALUES(1,?,?,?,?)', (subject, 'comment', 'never change user text', 'today'))
        folder = self.app.parent / 'reviews/equipment-textures/annotations'
        folder.mkdir(parents=True)
        marks = [{'Kind': 'circle', 'X': 12.5, 'Text': 'keep me'}]
        (folder / (subject + '.json')).write_text(json.dumps(dict(SubjectId=subject, TexturePath=self.texture, Marks=marks)))
        (folder / (subject + '.svg')).write_text('<svg><title>' + self.texture + '</title><image href="data:image/png;base64,AAAA"/></svg>')
        execute_plan(self.plan())
        self.assertEqual((new_subject, 'issue-1'), self.db_rows(self.app, 'review_flags')[0])
        self.assertEqual('owner note', self.db_rows(self.app, 'review_subjects')[0][6])
        self.assertEqual('never change user text', self.db_rows(self.app, 'review_history')[0][3])
        self.assertFalse((folder / (subject + '.json')).exists())
        document = json.loads((folder / (new_subject + '.json')).read_text())
        self.assertEqual(marks, document['Marks'])
        self.assertEqual(self.new_texture, document['TexturePath'])
        self.assertIn('base64,AAAA', (folder / (new_subject + '.svg')).read_text())

    def test_applied_saved_state_reopens_as_a_noop_plan(self):
        from equipment_apply_saved_request import export
        execute_plan(self.plan())
        request = export(self.root, self.compact, self.app)
        plan = Planner(request).build()
        self.assertEqual([], plan['blockers'])
        self.assertEqual([], plan['files'])
        self.assertEqual([], plan['changes'])
        self.assertTrue(all(t['before'] == t['after'] for t in plan['tables']))

    def test_file_and_unique_db_path_swaps_preserve_both_contents(self):
        cdf_b = self.new_cdf
        mtl_b = self.new_mtl
        chr_b = 'objects/characters/wearables/sets/b/ar/chr/nu_m_ar_b01.chr'
        self.write(cdf_b, ('<CharacterDefinition><Model File="' + chr_b + '" Material="' + mtl_b + '"/></CharacterDefinition>').encode())
        self.write(mtl_b, ('<Material><Texture File="' + self.new_texture + '"/></Material>').encode())
        self.write(chr_b, model_bytes(mtl_b[:-4]))
        self.write(self.new_texture, b'B texture data')
        row = copy.deepcopy(self.row)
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

    def test_compact_only_destination_collision_blocks_before_apply(self):
        with closing(sqlite3.connect(self.compact)) as db, db:
            db.execute('INSERT INTO item_assets VALUES(8,?,?)', (self.new_cdf, 'pre-existing missing asset'))
        self.assertTrue(any('different source assets' in b for b in self.plan()['blockers']))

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

    def test_unrelated_new_family_is_not_marked_as_previously_seeded(self):
        extra = 'objects/characters/wearables/sets/unseen/ar/nu_m_ar_unseen01.cdf'
        material = extra[:-4] + '.mtl'
        self.write(extra, ('<CharacterDefinition><Model File="' + self.chr + '" Material="' + material + '"/></CharacterDefinition>').encode())
        self.write(material, b'<Material/>')
        plan = self.plan()
        baseline = next(t for t in plan['tables'] if t['table'] == 'equipment_baseline')
        self.assertNotIn('unseen01', {r['family'] for r in baseline['after']})
        self.assertTrue((self.root / extra).exists())


if __name__ == '__main__':
    unittest.main()
