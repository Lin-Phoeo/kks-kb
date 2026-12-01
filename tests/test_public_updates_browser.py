"""Notice lifecycle and chronological navigation using only synthetic public records."""
import copy
from functools import partial
from http.server import SimpleHTTPRequestHandler,ThreadingHTTPServer
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import threading
import unittest

from test_public_updates import fixture,round_fixture

ROOT=Path(__file__).resolve().parents[1]


class QuietHandler(SimpleHTTPRequestHandler):
    extensions_map={'.js':'text/javascript','.css':'text/css','.json':'application/json','.svg':'image/svg+xml'}
    def log_message(self,*args):pass


class PublicUpdatesBrowserTests(unittest.TestCase):
    def test_browser_notice_versions_privacy_keyboard_and_timeline(self):
        from playwright.sync_api import sync_playwright,expect
        with tempfile.TemporaryDirectory(prefix='public-update-test-') as td:
            folder=Path(td);catalog=folder/'catalog.json';updates=folder/'updates.json';output=folder/'web'
            data=fixture();second=round_fixture('synthetic-two','2026-11-02');second.update(phase='repair',status='completed',title='第二轮修复',remaining=[])
            data['rounds'].append(second);data['updated']='2026-11-02';data['coverage']['end']='2026-11-02'
            records=[dict(id='fixture',slug='fixture-tool',name='合成工具',summary='公开页面的测试内容。',scope='studio',status='unverified',category='界面与效率',sections=[],sources=[],dependencies=[],cautions=[])]
            catalog.write_text(json.dumps(dict(updated='2026-11-02',records=records,selected={})),encoding='utf-8');updates.write_text(json.dumps(data),encoding='utf-8')
            subprocess.run([sys.executable,'-B',str(ROOT/'scripts/build_public_site.py'),'--data',str(catalog),'--updates',str(updates),'--output',str(output)],check=True,capture_output=True)
            server=ThreadingHTTPServer(('127.0.0.1',0),partial(QuietHandler,directory=str(output)))
            worker=threading.Thread(target=server.serve_forever,daemon=True);worker.start()
            base=f'http://127.0.0.1:{server.server_port}'
            try:
                with sync_playwright() as pw:
                    cdp=os.environ.get('KKS_PUBLIC_CDP')
                    browser=pw.chromium.connect_over_cdp(cdp) if cdp else pw.chromium.launch(headless=True,channel=os.environ.get('KKS_TEST_BROWSER_CHANNEL','chromium'))
                    context=browser.contexts[0] if cdp else browser.new_context(viewport={'width':1280,'height':800})
                    page=context.new_page();page.set_default_timeout(12000);errors=[];page.on('pageerror',lambda e:errors.append(str(e)))
                    try:
                        page.goto(base+'/progress/',wait_until='domcontentloaded')
                        dialog=page.locator('#site-announcement');expect(dialog).to_be_visible()
                        expect(page.locator('#announcement-close')).to_be_focused()
                        for _ in range(8):
                            page.keyboard.press('Tab');self.assertTrue(page.evaluate('document.getElementById("site-announcement").contains(document.activeElement)'))
                        page.keyboard.press('Escape');expect(dialog).not_to_be_visible()
                        page.reload(wait_until='domcontentloaded');expect(dialog).not_to_be_visible()
                        expect(page.locator('.round-entry:visible')).to_have_count(2)
                        page.locator('#round-phase').select_option('repair');expect(page.locator('.round-entry:visible')).to_have_count(1)
                        page.locator('#round-status').select_option('partial');expect(page.locator('#round-empty')).to_be_visible()
                        page.evaluate('history.back()');expect(page.locator('.round-entry:visible')).to_have_count(1)
                        page.locator('#round-reset').click();page.locator('#round-order').select_option('oldest')
                        self.assertEqual(page.locator('.round-entry').first.get_attribute('id'),'round-synthetic-round')
                        page.goto(base+'/progress/?phase=repair#round-synthetic-round',wait_until='domcontentloaded')
                        expect(page.locator('#round-synthetic-round')).to_be_visible();self.assertTrue(page.locator('#round-synthetic-round details').evaluate('(x)=>x.open'))
                        page.locator('[data-announcement-open]').first.click();expect(dialog).to_be_visible()
                        page.locator('#announcement-dismiss').click();expect(dialog).not_to_be_visible();expect(page.locator('[data-announcement-open]').first).to_be_focused()
                        # A new version is returned by the same-origin public data endpoint.
                        fresh=copy.deepcopy(data);fresh['announcement'].update(id='notice-two',published='2026-11-02',title='第二轮完成公告',round_ids=['synthetic-two'])
                        fresh['announcement_history'].append(dict(id='notice-two',published='2026-11-02'))
                        page.route('**/data/updates.json',lambda route:route.fulfill(json=fresh))
                        page.reload(wait_until='domcontentloaded');expect(dialog).to_be_visible();expect(page.locator('#announcement-title')).to_have_text('第二轮完成公告')
                        self.assertTrue(page.locator('#announcement-details').get_attribute('href').endswith('#round-synthetic-two'))
                        page.evaluate("document.getElementById('announcement-close').click();window.closedVersionSavedSynchronously=JSON.parse(localStorage.getItem('kks-public-guide:notices-seen:v1')).includes('notice-two')")
                        self.assertTrue(page.evaluate('window.closedVersionSavedSynchronously'))
                        page.reload(wait_until='domcontentloaded');expect(dialog).not_to_be_visible()
                        page.unroute('**/data/updates.json');page.route('**/data/updates.json',lambda route:route.fulfill(json={'schema':'wrong','announcement':{'title':'wrong'}}))
                        page.reload(wait_until='domcontentloaded');expect(dialog).not_to_be_visible()
                        page.unroute('**/data/updates.json')
                        # A page left open can see a new release without a navigation.
                        live=copy.deepcopy(fresh);live['announcement'].update(id='notice-live',published='2026-11-02',title='保持页面打开时的新进展',round_ids=['synthetic-two'])
                        live['announcement_history'].append(dict(id='notice-live',published='2026-11-02'))
                        page.route('**/data/updates.json',lambda route:route.fulfill(json=live))
                        page.evaluate('Date.now=(()=>{const now=Date.now();return ()=>now+65000})();window.dispatchEvent(new Event("focus"))')
                        expect(dialog).to_be_visible();expect(page.locator('#announcement-title')).to_have_text('保持页面打开时的新进展')
                        self.assertIn('update=notice-live',page.locator('#announcement-details').get_attribute('href'))
                        # Hold the native close event until an in-flight newer response arrives.
                        race=copy.deepcopy(live);race['announcement'].update(id='notice-race',title='关闭期间抵达的新公告')
                        race['announcement_history'].append(dict(id='notice-race',published='2026-11-02'))
                        page.unroute('**/data/updates.json');page.route('**/data/updates.json',lambda route:route.fulfill(json=race))
                        page.evaluate('''() => {
                            const d=document.getElementById('site-announcement');
                            window.holdClose=e=>e.stopImmediatePropagation();
                            d.addEventListener('close',window.holdClose,true);d.close();
                            Date.now=(()=>{const n=Date.now();return ()=>n+65000})();
                            window.dispatchEvent(new Event('focus'));
                        }''')
                        page.wait_for_timeout(150)
                        expect(page.locator('#announcement-title')).to_have_text('保持页面打开时的新进展')
                        page.evaluate("const d=document.getElementById('site-announcement');d.removeEventListener('close',window.holdClose,true);d.dispatchEvent(new Event('close'))")
                        expect(page.locator('#announcement-title')).to_have_text('关闭期间抵达的新公告')
                        self.assertFalse(page.evaluate("JSON.parse(localStorage.getItem('kks-public-guide:notices-seen:v1')).includes('notice-race')"))
                        page.locator('[data-announcement-open]').first.click();expect(dialog).to_be_visible()
                        self.assertTrue(page.evaluate("document.body.classList.contains('announcement-open')"))
                        page.locator('#announcement-close').click();page.unroute('**/data/updates.json')
                        # Keep the highest response if an older CDN response arrives while open.
                        page.locator('[data-announcement-open]').first.click()
                        lower=copy.deepcopy(race);lower['announcement'].update(id='notice-older-cache',title='旧缓存版本')
                        lower['announcement_history'].append(dict(id='notice-older-cache',published='2026-11-02'))
                        higher=copy.deepcopy(lower);higher['announcement'].update(id='notice-newest',title='应保留的最高版本')
                        higher['announcement_history'].append(dict(id='notice-newest',published='2026-11-02'))
                        def response_for(version):
                            def respond(route):route.fulfill(json=version)
                            return respond
                        for version in (higher,lower):
                            page.route('**/data/updates.json',response_for(version))
                            with page.expect_response('**/data/updates.json'):
                                page.evaluate('Date.now=(()=>{const n=Date.now();return ()=>n+65000})();window.dispatchEvent(new Event("focus"))')
                            page.wait_for_timeout(50);page.unroute('**/data/updates.json')
                        page.locator('#announcement-close').click()
                        expect(page.locator('#announcement-title')).to_have_text('应保留的最高版本')
                        self.assertFalse(page.evaluate("JSON.parse(localStorage.getItem('kks-public-guide:notices-seen:v1')).includes('notice-newest')"))
                        # Browsers that reject storage still support closing/manual reopening.
                        page.add_init_script("Storage.prototype.getItem=function(){throw new Error('blocked')};Storage.prototype.setItem=function(){throw new Error('blocked')};")
                        page.set_viewport_size({'width':390,'height':700});page.reload(wait_until='domcontentloaded');expect(dialog).to_be_visible()
                        self.assertLessEqual(dialog.bounding_box()['width'],390)
                        self.assertFalse(page.evaluate('document.documentElement.scrollWidth>innerWidth'))
                        page.locator('#announcement-dismiss').click();expect(dialog).not_to_be_visible()
                        page.locator('[data-announcement-open]').first.click();expect(dialog).to_be_visible();page.keyboard.press('Escape');expect(dialog).not_to_be_visible()
                        self.assertEqual(errors,[])
                    finally:
                        page.close()
                        if not cdp:context.close();browser.close()
            finally:server.shutdown();server.server_close();worker.join(timeout=3)


if __name__=='__main__':unittest.main()
