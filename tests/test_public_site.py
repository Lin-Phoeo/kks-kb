"""The static publisher must preserve navigation and escape untrusted catalogue text."""
import importlib.util
from html.parser import HTMLParser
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
            class CatalogParser(HTMLParser):
                def __init__(self):
                    super().__init__(); self.forms=0; self.imports=[]; self.in_data=False; self.payload=''
                def handle_starttag(self,tag,attrs):
                    attrs=dict(attrs)
                    if tag=='form': self.forms+=1
                    if tag=='input' and attrs.get('type')=='file': self.imports.append((attrs,self.forms))
                    if tag=='script' and attrs.get('id')=='catalog-data': self.in_data=True
                def handle_endtag(self,tag):
                    if tag=='form': self.forms-=1
                    if tag=='script': self.in_data=False
                def handle_data(self,text):
                    if self.in_data: self.payload+=text
            parsed=CatalogParser(); parsed.feed(catalog)
            self.assertEqual(len(parsed.imports),1)
            field,form_depth=parsed.imports[0]
            self.assertEqual(field['id'],'selection-import')
            self.assertEqual(field['accept'],'.json,application/json')
            self.assertEqual(form_depth,0)
            self.assertNotIn('name',field)
            self.assertNotIn('form',field)
            self.assertEqual(json.loads(parsed.payload)[0]['version'],'1')
            self.assertIn('id="updated-filter"',catalog)
            self.assertIn('本轮更新 · 2026-12-06',catalog)
            for control in ('selection-count','selection-copy','selection-export','selection-message','selection-unmatched'):
                self.assertIn(f'id="{control}"',catalog)

    def test_compact_metadata_escapes_script_closing_tags(self):
        record=dict(id='kks-000000000001',slug='fixture',name='合成工具',summary='合成说明',
                    author='',version='</script><script>bad()</script>',category='界面与效率',
                    scope='studio',status='unverified',updated='2026-12-06',tags=['检索标签'])
        page=builder.catalogue([record])
        payload=page.split('id="catalog-data">',1)[1].split('</script>',1)[0]
        self.assertNotIn('<script>',payload)
        item=json.loads(payload)[0]
        self.assertEqual(item['version'],record['version'])
        self.assertEqual(item['updated'],'2026-12-06')
        self.assertEqual(item['tags'],['检索标签'])


if __name__=='__main__':unittest.main()
