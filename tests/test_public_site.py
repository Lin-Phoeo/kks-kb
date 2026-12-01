"""The static publisher must preserve navigation and escape untrusted catalogue text."""
import importlib.util
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'scripts'))
SPEC = importlib.util.spec_from_file_location('public_builder', ROOT/'scripts/build_public_site.py')
builder = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(builder)


class PublicGuideTests(unittest.TestCase):
    def test_text_is_escaped_without_creating_markup_or_handlers(self):
        r = dict(id='sample', slug='sample-tool', name='<script>bad()</script>',
                 summary='<img src=x onerror=bad()>', author='A&B', version='1.0',
                 category='界面与效率', scope='studio', status='unverified',
                 sections=[dict(title='输入 <test>',body='text <svg onload=bad()>')],
                 dependencies=[],cautions=[],verification='',sources=[])
        text = builder.plugin(r,[r])
        self.assertIn('&lt;script&gt;bad()&lt;/script&gt;',text)
        self.assertNotIn('<script>bad()',text)
        self.assertNotIn('<img src=x',text)
        self.assertNotIn('<svg onload=',text)
        self.assertNotIn('<h2>依赖与准备</h2>',text)
        self.assertIn('../../assets/site.css',text)

    def test_slug_cannot_escape_plugin_route(self):
        for value in ('../escape','a/b','a?b','x#y','x" onload="bad','_site'):
            with self.subTest(value=value), self.assertRaises(ValueError):
                builder.slug_for(dict(slug=value,id='x',name='Tool'))

    def test_build_from_synthetic_data_emits_deep_links_and_rooted_404(self):
        with tempfile.TemporaryDirectory() as tmp:
            root=Path(tmp);data=root/'catalog.json';out=root/'site'
            updates=root/'updates.json'
            from test_public_updates import fixture
            updates.write_text(json.dumps(fixture(),ensure_ascii=False),encoding='utf-8')
            record=dict(id='synthetic',slug='synthetic-tool',name='测试工具',author='测试作者',
                        version='1',summary='用于测试静态构建的合成资料。',category='界面与效率',
                        scope='studio',status='unverified',sections=[dict(title='操作',body='打开测试面板。')],
                        dependencies=[],cautions=[],verification='',sources=[])
            data.write_text(json.dumps(dict(updated='2026-12-01',records=[record],selected={}),ensure_ascii=False),encoding='utf-8')
            run=subprocess.run([sys.executable,'-B',str(ROOT/'scripts/build_public_site.py'),
                                '--data',str(data),'--updates',str(updates),'--output',str(out)],capture_output=True,text=True)
            self.assertEqual(run.returncode,0,run.stderr)
            self.assertTrue((out/'plugins/synthetic-tool/index.html').is_file())
            detail=(out/'plugins/synthetic-tool/index.html').read_text('utf-8')
            self.assertIn('href="../../catalog/',detail)
            not_found=(out/'404.html').read_text('utf-8')
            self.assertIn('src="/kks-kb/assets/app.js"',not_found)
            self.assertIn('href="/kks-kb/assets/site.css"',not_found)
            self.assertNotIn('href="assets/',not_found)
            catalog=(out/'catalog/index.html').read_text('utf-8')
            self.assertIn('../plugins/synthetic-tool/',catalog)
            self.assertIn('id="catalog-data"',catalog)


if __name__=='__main__':unittest.main()
