"""Exercise the actual browser JSON codec with Node, without browser or private data.

Portable v1: exactly {schema, action, items}; each item has exactly
{id, slug, name, status, version, url}. No timestamp or local paths are needed.
Run: python -B -m unittest discover -s tests -p test_public_selection.py
Owned-tab integration check (never launches a browser):
python -B tests/test_public_selection.py --cdp http://127.0.0.1:9223
"""
from pathlib import Path
import json
import shutil
import subprocess
import sys
import unittest

ROOT=Path(__file__).resolve().parents[1]
PRELUDE=r'''
const assert = require('node:assert/strict');
const codec = require(process.argv[1]);
const records = [
  {id:'kks-000000000002',slug:'beta',name:'测试乙',status:'unverified',version:'',path:'PRIVATE',sources:['PRIVATE']},
  {id:'kks-000000000001',slug:'alpha',name:'测试甲',status:'available',version:'1.2.3',path:'PRIVATE'}
];
const saved = new Set(['alpha', 'beta', 'missing-legacy']);
const payload = () => JSON.parse(codec.encode(records, saved));
const read = p => codec.decode(JSON.stringify(p), records);
'''


class PublicSelectionTests(unittest.TestCase):
    def js(self, code):
        node=shutil.which('node')
        self.assertIsNotNone(node,'Node is required to verify the real selection codec')
        run=subprocess.run([node,'-e',PRELUDE+code,str(ROOT/'site/assets/app.js')],
                           capture_output=True,text=True,encoding='utf-8',timeout=15)
        self.assertEqual(run.returncode,0,run.stdout+run.stderr)

    def test_export_is_stable_public_only_and_round_trips(self):
        self.js(r'''
const value = codec.encode(records, saved), p = JSON.parse(value);
assert.deepEqual(Object.keys(p), ['schema','action','items']);
assert.equal(p.schema, 'kks-public-selection/v1');
assert.equal(p.action, 'review_selection_only');
assert.deepEqual(p.items.map(r=>r.slug), ['alpha','beta']);
assert.deepEqual(Object.keys(p.items[0]), ['id','slug','name','status','version','url']);
assert.equal(p.items[0].id,'kks-000000000001');
assert.equal(p.items[0].version,'1.2.3');
assert.equal(p.items[1].version,'');
assert.equal(p.items[0].url,'https://lin-phoeo.github.io/kks-kb/plugins/alpha/');
assert.ok(!value.includes('PRIVATE'));
assert.ok(!value.includes('missing-legacy'));
assert.equal(value,codec.encode([...records].reverse(), new Set(['beta','alpha'])));
assert.deepEqual(codec.decode(value,records), {slugs:['alpha','beta'],unmatched:[],duplicates:0});
assert.deepEqual(codec.decode('\ufeff'+value,records).slugs,['alpha','beta']);
''')

    def test_duplicates_unknown_and_identity_conflicts_are_reported(self):
        self.js(r'''
const p=payload(); p.items.push({...p.items[0]});
p.items.push({...p.items[0],id:'kks-000000000003',slug:'unknown',url:'https://lin-phoeo.github.io/kks-kb/plugins/unknown/'});
assert.deepEqual(read(p), {slugs:['alpha','beta'],duplicates:1,unmatched:[{id:'kks-000000000003',slug:'unknown',reason:'当前目录未收录'}]});
const mismatch=payload();mismatch.items=[{...mismatch.items[0],id:'kks-000000000003'}];
assert.equal(read(mismatch).unmatched[0].reason,'ID 与 slug 未同时匹配');
assert.deepEqual(read(mismatch).slugs,[]);
const inconsistent=payload();inconsistent.items[1].id=inconsistent.items[0].id;
assert.throws(()=>read(inconsistent),/冲突/);
''')

    def test_import_metadata_cannot_replace_live_metadata(self):
        self.js(r'''
const p=payload();p.items[0].name='<img src=x onerror=bad()>';p.items[0].status='verified';p.items[0].version='999';
const result=read(p);const current=new Set(['beta','missing-legacy']);
for(const slug of result.slugs) current.add(slug);
assert.deepEqual([...current].sort(),['alpha','beta','missing-legacy']);
const exported=JSON.parse(codec.encode(records,current));
assert.equal(exported.items[0].name,'测试甲');
assert.equal(exported.items[0].status,'available');
assert.equal(exported.items[0].version,'1.2.3');
''')

    def test_rejects_wrong_schema_action_fields_and_container_types(self):
        self.js(r'''
for(const bad of [null,[],true,1,'x',{...payload(),schema:'local-selection'},
  {...payload(),action:'install'}, {...payload(),extra:true}, {...payload(),items:{}},
  {...payload(),items:null}, {...payload(),items:1}, {...payload(),items:'alpha'},
  {schema:codec.schema,items:[]}, JSON.parse('{"schema":"kks-public-selection/v1","action":"review_selection_only","items":[],"__proto__":{}}')]) {
  assert.throws(()=>read(bad));
}
assert.throws(()=>codec.decode('{broken',records),/有效/);
''')

    def test_rejects_wrong_item_fields_types_lengths_and_status(self):
        self.js(r'''
const invalid = [null,[],42,'alpha'];
for(const [key,value] of [['id',null],['id',42],['id','private-id'],['slug',3],['slug','../escape'],
  ['slug','a'.repeat(161)],['name',null],['name',''],['name',' '.repeat(3)],['name','x'.repeat(301)],
  ['name','x\ny'],['status','installed_automatically'],['status',{}],['version',null],
  ['version',1],['version','x'.repeat(201)],['url',null]]) invalid.push({...payload().items[0],[key]:value});
for(const key of Object.keys(payload().items[0])) {const item={...payload().items[0]};delete item[key];invalid.push(item);}
invalid.push({...payload().items[0],path:'PRIVATE'});
for(const item of invalid) assert.throws(()=>read({...payload(),items:[item]}));
''')

    def test_rejects_urls_not_pointing_at_exact_public_detail(self):
        self.js(r'''
for(const url of ['file:///private','http://127.0.0.1/plugins/alpha/','https://other.invalid/alpha/',
  'javascript:alert(1)','https://lin-phoeo.github.io/kks-kb/plugins/alpha/?path=private',
  'https://lin-phoeo.github.io/kks-kb/plugins/beta/','https://lin-phoeo.github.io/kks-kb/plugins/%61lpha/']) {
  const p=payload();p.items[0].url=url;assert.throws(()=>read(p));
}
''')

    def test_byte_and_count_limits_include_multibyte_and_export(self):
        self.js(r'''
const p=payload();p.items=Array.from({length:2000},()=>p.items[0]);
assert.equal(read(p).duplicates,1999);
p.items.push(p.items[0]);assert.throws(()=>read(p),/2000/);
assert.throws(()=>codec.decode(' '.repeat(1024*1024+1),records),/1 MiB/);
assert.throws(()=>codec.decode('汉'.repeat(400000),records),/1 MiB/);
const large=Array.from({length:2000},(_,i)=>({id:'kks-'+i.toString(16).padStart(12,'0'),slug:'tool-'+i,name:'汉'.repeat(300),status:'available',version:'1'}));
assert.throws(()=>codec.encode(large,new Set(large.map(r=>r.slug))),/1 MiB/);
const tooMany=Array.from({length:2001},(_,i)=>({...records[0],id:'kks-'+i.toString(16).padStart(12,'0'),slug:'tool-'+i}));
assert.throws(()=>codec.encode(tooMany,new Set(tooMany.map(r=>r.slug))),/2000/);
''')

    def test_invalid_late_item_produces_no_partial_result_or_mutation(self):
        self.js(r'''
const p=payload(), before=JSON.stringify(records), selections=[...saved];
p.items.push({...p.items[0],version:12});
assert.throws(()=>read(p));assert.equal(JSON.stringify(records),before);assert.deepEqual([...saved],selections);
assert.deepEqual(codec.decode(codec.encode(records,new Set()),records),{slugs:[],unmatched:[],duplicates:0});
''')


def check_existing_browser(endpoint):
    """Serve synthetic fixtures on a fresh loopback origin and close only our tab."""
    from functools import partial
    from http.server import SimpleHTTPRequestHandler,ThreadingHTTPServer
    import tempfile
    import threading
    from playwright.sync_api import sync_playwright,expect
    from test_public_updates import fixture

    class QuietHandler(SimpleHTTPRequestHandler):
        def log_message(self,*args):pass

    with tempfile.TemporaryDirectory(prefix='public-selection-') as td:
        folder=Path(td); output=folder/'web'; updates=fixture()
        records=[dict(id=f'kks-{i:012x}',slug=slug,name=name,version=version,
                      summary='仅供公开目录行为验证的合成资料。',author='合成作者',scope='studio',
                      status='unverified',category='界面与效率',sections=[],sources=[],
                      dependencies=[],cautions=[],updated=date,tags=[tag])
                 for i,slug,name,version,date,tag in (
                     (1,'alpha','合成甲','9.87-test','2026-12-06','独立标签甲'),
                     (2,'beta','合成乙','2.0','2026-11-30','独立标签乙'))]
        (folder/'catalog.json').write_text(json.dumps(dict(updated='2026-12-06',records=records,selected={}),ensure_ascii=False),encoding='utf-8')
        (folder/'updates.json').write_text(json.dumps(updates,ensure_ascii=False),encoding='utf-8')
        subprocess.run([sys.executable,'-B',str(ROOT/'scripts/build_public_site.py'),
                        '--data',str(folder/'catalog.json'),'--updates',str(folder/'updates.json'),
                        '--output',str(output)],check=True,capture_output=True)
        server=ThreadingHTTPServer(('127.0.0.1',0),partial(QuietHandler,directory=str(output)))
        worker=threading.Thread(target=server.serve_forever,daemon=True);worker.start()
        base=f'http://127.0.0.1:{server.server_port}'
        try:
            with sync_playwright() as pw:
                browser=pw.chromium.connect_over_cdp(endpoint)
                page=browser.contexts[0].new_page();page.set_default_timeout(10000)
                errors=[]; requests=[]
                page.on('pageerror',lambda error:errors.append(str(error)))
                page.on('request',lambda request:requests.append((request.method,request.url)))
                try:
                    page.add_init_script('''if(location.origin === %s && !localStorage.getItem('selection-test-seeded')) {
                      localStorage.setItem('kks-public-guide:saved:v1', JSON.stringify(['beta','missing-legacy']));
                      localStorage.setItem('kks-public-guide:notices-seen:v1', JSON.stringify([%s]));
                      localStorage.setItem('selection-test-seeded','1');
                    }''' % (json.dumps(base),json.dumps(updates['announcement']['id'])))
                    page.goto(base+'/catalog/',wait_until='networkidle')
                    assert page.evaluate('navigator.webdriver') is False
                    expect(page.locator('#selection-count')).to_have_text('已选 1 项')
                    expect(page.locator('[data-save="beta"]')).to_have_attribute('aria-pressed','true')
                    expect(page.locator('#selection-missing')).to_contain_text('1 项旧收藏')
                    assert page.locator('#selection-import').evaluate('(el)=>el.form === null')
                    page.locator('#updated-filter').check()
                    expect(page.locator('#catalog-list .tool-row')).to_have_count(1)
                    assert 'recent=1' in page.url
                    expect(page.locator('#filter-summary')).to_contain_text('本轮更新 2026-12-06')
                    page.reload(wait_until='networkidle')
                    expect(page.locator('#updated-filter')).to_be_checked()
                    page.goto(base+'/catalog/?updated=2026-12-06',wait_until='networkidle')
                    expect(page.locator('#updated-filter')).to_be_checked()
                    page.goto(base+'/catalog/?recent=1',wait_until='networkidle')
                    expect(page.locator('#updated-filter')).to_be_checked()
                    page.locator('[data-save="alpha"]').click()
                    expect(page.locator('#selection-count')).to_have_text('已选 2 项')
                    with page.expect_download() as event:
                        page.locator('#selection-export').click()
                    download=event.value; assert download.suggested_filename=='kks-public-selection.json'
                    target=folder/'selection.json';download.save_as(target)
                    exported=json.loads(target.read_text('utf-8'))
                    assert exported['action']=='review_selection_only'
                    assert [r['slug'] for r in exported['items']]==['alpha','beta']
                    assert all(r['url'].startswith('https://lin-phoeo.github.io/kks-kb/plugins/') for r in exported['items'])
                    assert exported['items'][0]['version']=='9.87-test'
                    page.locator('[data-save="alpha"]').click()
                    expect(page.locator('#selection-count')).to_have_text('已选 1 项')
                    unknown=dict(exported['items'][0],id='kks-000000000003',slug='unknown',url='https://lin-phoeo.github.io/kks-kb/plugins/unknown/')
                    imported=dict(exported,items=[exported['items'][0],exported['items'][0],unknown])
                    def upload(payload,name='selection.json'):
                        content=payload if isinstance(payload,bytes) else json.dumps(payload,ensure_ascii=False).encode('utf-8')
                        page.locator('#selection-import').set_input_files(dict(name=name,mimeType='application/json',buffer=content))
                    upload(imported)
                    expect(page.locator('#selection-message')).to_contain_text('新增 1 项，原已选 0 项，文件内重复 1 项；未导入 1 项')
                    expect(page.locator('#selection-count')).to_have_text('已选 2 项')
                    expect(page.locator('#selection-unmatched')).to_be_visible()
                    expect(page.locator('#selection-unmatched-list')).to_contain_text('unknown')
                    assert set(page.evaluate('JSON.parse(localStorage.getItem("kks-public-guide:saved:v1"))'))=={'alpha','beta','missing-legacy'}
                    for bad in (dict(exported,action='install'),dict(exported,items=[exported['items'][0],dict(exported['items'][1],version=12)]),b'{broken',b' '* (1024*1024+1)):
                        upload(bad)
                        expect(page.locator('#selection-message')).to_contain_text('导入失败，原有选择未改变')
                        expect(page.locator('#selection-count')).to_have_text('已选 2 项')
                    upload(imported)
                    expect(page.locator('#selection-message')).to_contain_text('新增 0 项，原已选 1 项')
                    # Exercise both clipboard outcomes without changing the user's clipboard.
                    page.evaluate('Object.defineProperty(navigator,"clipboard",{configurable:true,value:{writeText:async text=>{window.selectionCopied=text;}}})')
                    page.locator('#selection-copy').click()
                    expect(page.locator('#selection-message')).to_contain_text('已复制全部 2 项')
                    assert '合成乙' in page.evaluate('window.selectionCopied')
                    page.evaluate('Object.defineProperty(navigator,"clipboard",{configurable:true,value:{writeText:async()=>{throw Error("denied")}}})')
                    page.locator('#selection-copy').click()
                    expect(page.locator('#selection-copy-text')).to_be_visible()
                    expect(page.locator('#selection-copy-text')).to_contain_text('合成甲')
                    page.locator('#catalog-search').fill('9.87-test')
                    expect(page.locator('#result-count')).to_contain_text('“9.87-test”')
                    expect(page.locator('#catalog-list .tool-row')).to_have_count(1)
                    page.locator('#catalog-search').fill('独立标签乙')
                    expect(page.locator('#empty-state')).to_be_visible()
                    page.locator('#updated-filter').uncheck()
                    expect(page.locator('#catalog-list .tool-row')).to_have_count(1)
                    expect(page.locator('#catalog-list h3')).to_have_text('合成乙')
                    page.evaluate('history.back()')
                    expect(page.locator('#updated-filter')).to_be_checked()
                    expect(page.locator('#empty-state')).to_be_visible()
                    page.evaluate('history.forward()')
                    expect(page.locator('#updated-filter')).not_to_be_checked()
                    expect(page.locator('#catalog-list .tool-row')).to_have_count(1)
                    page.locator('#saved-filter').check()
                    page.locator('#filters [data-reset]').click()
                    expect(page.locator('#catalog-list .tool-row')).to_have_count(2)
                    expect(page.locator('#saved-filter')).not_to_be_checked()
                    expect(page.locator('#catalog-search')).to_have_value('')
                    assert page.url==base+'/catalog/'
                    expect(page.locator('#selection-count')).to_have_text('已选 2 项')
                    page.locator('#saved-filter').check()
                    page.locator('[data-save="alpha"]').click()
                    expect(page.locator('#catalog-list .tool-row')).to_have_count(1)
                    page.locator('[data-save="beta"]').click()
                    expect(page.locator('#selection-count')).to_have_text('已选 0 项')
                    expect(page.locator('#selection-export')).to_be_disabled()
                    expect(page.locator('#selection-copy')).to_be_disabled()
                    upload(exported)
                    expect(page.locator('#catalog-list .tool-row')).to_have_count(2)
                    page.set_viewport_size(dict(width=390,height=844))
                    assert page.evaluate('document.documentElement.scrollWidth <= innerWidth')
                    for name in ('selection-copy','selection-export','selection-import-button'):
                        expect(page.locator('#'+name)).to_be_visible()
                    assert not errors,errors
                    web_requests=[(method,url) for method,url in requests if not url.startswith('chrome-extension://')]
                    assert all(method=='GET' and url.startswith(base+'/') for method,url in web_requests),web_requests
                    print(json.dumps(dict(passed=True,browser='existing Chrome CDP, owned tab only',
                          checks=['legacy slug storage','selected counts','actual JSON download','merge and duplicates',
                                  'unknown identities','invalid import atomicity','file size','repeat import',
                                  'copy success/denial (stub clipboard)','version/tag search','updated URL reload',
                                  'back/forward','reset preserves selection','selected-only removal/import',
                                  '390px layout','no page errors','no upload requests']),ensure_ascii=False))
                finally:
                    page.close()
        finally:
            server.shutdown();server.server_close();worker.join(timeout=5)


if __name__=='__main__':
    if len(sys.argv)==3 and sys.argv[1]=='--cdp':check_existing_browser(sys.argv[2])
    else:unittest.main()
