"""Regression checks for partial outfit imports without a Blender installation."""
import ast
from pathlib import Path
from types import SimpleNamespace
import tempfile
import unittest
from unittest.mock import Mock

SCRIPT = Path(__file__).resolve().parents[1] / 'MistCore/Blender/Scripts/native_asset_session.py'


class PartialOutfitTests(unittest.TestCase):
    def setUp(self):
        tree = ast.parse(SCRIPT.read_text())
        functions = [node for node in tree.body if isinstance(node, ast.FunctionDef)
                     and node.name in ('process', 'signature')]
        self.collections = []
        self.addon = SimpleNamespace(prepare_asset=Mock(side_effect=self.prepare),
                                     build_asset=Mock(side_effect=self.build))
        data = SimpleNamespace(collections=self.collections, images=[], meshes=[],
                               armatures=[], materials=[], texts=[])
        self.env = dict(Path=Path, addon=self.addon, loaded={}, generation=0,
                        framed=False, bpy=SimpleNamespace(data=data, context=SimpleNamespace(
                            view_layer=SimpleNamespace(update=lambda: None),
                            scene=SimpleNamespace(objects=[]))),
                        remove=self.collections.remove,
                        view_state=lambda: dict(ok=True, warnings=[], image=''))
        exec(compile(ast.Module(body=functions, type_ignores=[]), str(SCRIPT), 'exec'), self.env)
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        (self.root / 'good.chr').touch()

    def prepare(self, path, root, **kwargs):
        if not Path(path).is_file():
            raise FileNotFoundError(2, 'Missing model', path)
        return dict(requested=path, path=path)

    def build(self, data):
        collection = Mock(all_objects=[])
        self.collections.append(collection)
        return collection

    def run_parts(self, *names):
        return self.env['process'](dict(gameRoot=str(self.root),
            parts=[dict(cdf=name) for name in names], snapshot=False))

    def test_missing_piece_keeps_good_piece_and_warns(self):
        result = self.run_parts('missing.chr', 'good.chr')
        self.assertTrue(result['ok'])
        self.assertEqual(1, result['imported'])
        self.assertEqual(1, len(self.env['loaded']))
        self.assertIn('missing.chr', result['warnings'][0])

    def test_missing_dependency_cleans_only_partial_piece(self):
        (self.root / 'broken.cdf').touch()
        def build(data):
            result = self.build(data)
            if data['path'].endswith('broken.cdf'):
                raise FileNotFoundError(2, 'Missing linked model', 'linked.chr')
            return result
        self.addon.build_asset.side_effect = build
        result = self.run_parts('good.chr', 'broken.cdf')
        self.assertEqual(1, result['loaded'])
        self.assertEqual(1, len(self.collections))
        self.assertIn('linked.chr', result['warnings'][0])

    def test_all_missing_returns_warning_and_clears_old_piece(self):
        self.run_parts('good.chr', 'missing.chr')
        result = self.run_parts('missing.chr')
        self.assertTrue(result['ok'])
        self.assertEqual(0, result['loaded'])
        self.assertEqual([], self.collections)
        self.assertFalse(result['hasGeometry'])
        self.assertEqual(2, result['generation'])

    def test_clear_reports_no_geometry_and_new_generation(self):
        self.run_parts('missing.chr')
        result = self.run_parts()
        self.assertFalse(result['hasGeometry'])
        self.assertEqual(2, result['generation'])
        self.assertEqual(0, result['loaded'])

    def test_missing_piece_can_be_retried(self):
        self.run_parts('missing.chr', 'good.chr')
        (self.root / 'missing.chr').touch()
        # A further missing piece keeps this geometry-free fixture on the warning path.
        result = self.run_parts('missing.chr', 'good.chr', 'other.chr')
        self.assertEqual(2, result['loaded'])
        self.assertEqual(1, result['imported'])

    def test_other_import_errors_are_not_suppressed(self):
        self.addon.prepare_asset.side_effect = ValueError('Invalid asset')
        with self.assertRaisesRegex(ValueError, 'Invalid asset'):
            self.run_parts('good.chr')


if __name__ == '__main__':
    unittest.main()

