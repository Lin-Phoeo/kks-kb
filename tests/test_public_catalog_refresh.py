"""Reviewed catalogue growth preserves links without exposing local provenance."""
from copy import deepcopy
import json
from pathlib import Path
import sys
import tempfile
from types import SimpleNamespace
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'scripts'))
from export_public_catalog import ExportError, public_id, refresh, validate_public
from check_public_site import Page


def profile(identity, slug):
    return dict(id=public_id(identity), slug=slug, name='合成工具', author='测试作者',
                version='1.0', summary='用于演示目录更新的合成测试工具。', category='界面与效率',
                scope='studio', status='unverified', verification='仅合成数据，无运行结论。',
                dependencies=[], cautions=[], sources=[],
                sections=[dict(title='资料边界', body='本条无公开地址，尚未确认操作步骤。')])


class RefreshTests(unittest.TestCase):
    def run_refresh(self, modify=None):
        old = profile('old', 'original-tool')
        new = profile('new', 'new-tool')
        new.update(updated='2026-12-06', tags=['2026-12-06更新'])
        baseline = dict(schema='kks-public-catalog/v1', updated='2026-12-01', records=[old],
                        selected=dict(total=0, items=[], verification='历史记录'))
        raw = [dict(id='old', archive_paths=['C:/synthetic/private-only']), dict(id='new', sources=[])]
        editorial = dict(updated='2026-12-06', records=[deepcopy(old), new])
        if modify:
            modify(raw, editorial, baseline)
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            for name, data in [('raw', raw), ('editorial', editorial), ('baseline', baseline)]:
                (root / (name + '.json')).write_text(json.dumps(data, ensure_ascii=False), encoding='utf-8')
            args = SimpleNamespace(records=root/'raw.json', editorial=root/'editorial.json',
                                   baseline=root/'baseline.json', output=root/'output', check=False)
            result = refresh(args)
            output = json.loads((args.output/'catalog.json').read_text('utf-8'))
            return result, output

    def test_grows_catalogue_without_copying_private_input(self):
        audit, output = self.run_refresh()
        self.assertEqual(audit['new_records'], 1)
        self.assertNotIn('private-only', json.dumps(output))
        self.assertEqual(output['selected']['verification'], '历史记录')
        self.assertIn('original-tool', [r['slug'] for r in output['records']])

    def test_missing_editorial_identity_is_rejected(self):
        with self.assertRaises(ExportError):
            self.run_refresh(lambda raw, e, old: e['records'].pop())

    def test_published_link_cannot_be_renamed(self):
        with self.assertRaises(ExportError):
            self.run_refresh(lambda raw, e, old: e['records'][0].update(slug='renamed-tool'))

    def test_new_source_requires_explicit_provenance(self):
        with self.assertRaises(ExportError):
            self.run_refresh(lambda raw, e, old: e['records'][1]['sources'].append(
                dict(label='来源', url='https://github.com/example/project')))

    def test_private_editorial_text_fails_even_with_valid_input_ids(self):
        with self.assertRaises(ExportError):
            self.run_refresh(lambda raw, e, old: e['records'][1].update(summary='请打开 C:/synthetic/private-only 查看说明。'))

    def test_duplicate_editorial_identity_is_rejected(self):
        with self.assertRaises(ExportError):
            self.run_refresh(lambda raw, e, old: e['records'].__setitem__(1, deepcopy(e['records'][0])))

    def test_tags_must_be_bounded_plain_text(self):
        for bad in ['not a list', ['file:///private'], ['a'] * 25, ['x' * 101]]:
            with self.subTest(tags=bad), self.assertRaises(ExportError):
                self.run_refresh(lambda raw, e, old: e['records'][1].update(tags=bad))


class LocalPickerContractTests(unittest.TestCase):
    def parse(self, content, name='catalog/index.html'):
        class FakeSite:
            def __init__(self):
                self.errors = []

            def fail(self, name, message):
                self.errors.append(message)

            def check_text(self, *args):
                pass

            def add_url(self, *args, **kwargs):
                return 'catalog/index.html'

        site = FakeSite()
        Page(site, name).feed(content)
        return site.errors

    def test_catalog_json_picker_outside_form_is_allowed(self):
        self.assertEqual(self.parse('<input type="file" id="selection-import" accept=".json,application/json">'), [])

    def test_unrelated_uploads_remain_rejected(self):
        picker = '<input type="file" id="selection-import" accept=".json,application/json">'
        for content, name in [(picker, 'index.html'), ('<form action="./">'+picker+'</form>', 'catalog/index.html'),
                              (picker.replace('application/json', 'image/png'), 'catalog/index.html'),
                              (picker.replace('type="file"', 'type="image"'), 'catalog/index.html'),
                              (picker.replace('accept=', 'form="upload" accept='), 'catalog/index.html')]:
            with self.subTest(content=content, name=name):
                self.assertTrue(self.parse(content, name))


if __name__ == '__main__':
    unittest.main()
