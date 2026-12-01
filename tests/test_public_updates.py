import copy
import importlib.util
import json
from pathlib import Path
import sys
import tempfile
import unittest

ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'scripts'))
from public_updates import validate_updates,validate_round
from add_public_round import append_round
from render_public_updates import render_timeline,notice


def round_fixture(identity='synthetic-round',when='2026-11-01'):
    return dict(id=identity,date=when,end_date=None,date_precision='day',phase='research',
                status='partial',title='初步调研',summary='整理公开工具与已知限制。',work=['核对公开说明。'],
                outcomes=['形成来源索引。'],verification='只核说明，尚未实机。',remaining=['进行测试。'],
                links=[dict(label='查看目录',url='catalog/')],local_materials=True)


def fixture():
    return dict(schema='kks-public-updates/v1',updated='2026-11-01',
                coverage=dict(start='2026-11-01',end='2026-11-01',note='按有依据的记录整理。'),
                rounds=[round_fixture()],announcement=dict(id='notice-one',published='2026-11-01',
                title='完成首轮整理',summary='已建立公开索引。',highlights=['可按用途浏览。'],round_ids=['synthetic-round']),
                announcement_history=[dict(id='notice-one',published='2026-11-01')])


class PublicUpdatesTests(unittest.TestCase):
    def test_round_rejects_private_data_and_original_downloads(self):
        for value in ('C:/Users/person/evidence.json','file:///private/a','notes from AppData',
                      'password=not-a-real-password','https://discord.com/channels/test',
                      '<script>alert(1)</script>'):
            r=round_fixture();r['summary']=value
            with self.subTest(value=value),self.assertRaises(ValueError):validate_round(r)
        for url in ('https://github.com/example/project/releases/download/v1/file.zip',
                    '../private/','https://example.com/raw/report.json','https://github.com/u/r/blob/main/test.dll',
                    'https://user:password@github.com/u/r'):
            r=round_fixture();r['links'][0]['url']=url
            with self.subTest(url=url),self.assertRaises(ValueError):validate_round(r)

    def test_dates_status_and_notice_targets_are_checked(self):
        for mutate in (lambda d:d['rounds'].append(copy.deepcopy(d['rounds'][0])),
                       lambda d:d['announcement']['round_ids'].append('unknown'),
                       lambda d:d['rounds'][0].update(date='2026-11-31'),
                       lambda d:d['rounds'][0].update(status='fully-done'),
                       lambda d:d['rounds'][0].update(date_precision='range',end_date='2026-10-01')):
            d=fixture();mutate(d)
            with self.assertRaises(ValueError):validate_updates(d)

    def test_round_append_is_idempotent_but_conflicts_fail(self):
        original=fixture();same=append_round(original,original['rounds'][0]);self.assertEqual(same,original)
        changed=round_fixture();changed['summary']='不同的结果。'
        with self.assertRaises(ValueError):append_round(original,changed)
        new=round_fixture('next-round','2026-11-02');a=copy.deepcopy(original['announcement']);a.update(id='notice-two',published='2026-11-02',round_ids=['next-round'])
        out=append_round(original,new,a);self.assertEqual(len(out['rounds']),2);self.assertEqual(out['coverage']['end'],'2026-11-02')
        self.assertEqual(len(original['rounds']),1);self.assertEqual(out['announcement']['id'],'notice-two')
        a['id']='notice-one'
        with self.assertRaises(ValueError):append_round(original,new,a)

    def test_old_notice_ids_and_backdated_publication_cannot_hide_new_work(self):
        first=fixture();r2=round_fixture('second','2026-11-02')
        a2=copy.deepcopy(first['announcement']);a2.update(id='notice-two',published='2026-11-02',round_ids=['second'])
        second=append_round(first,r2,a2)
        r3=round_fixture('third','2026-11-03');a3=copy.deepcopy(a2);a3.update(id='notice-one',published='2026-11-03',round_ids=['third'])
        with self.assertRaises(ValueError):append_round(second,r3,a3)
        a3.update(id='notice-three',published='2026-11-01')
        with self.assertRaises(ValueError):append_round(second,r3,a3)
        a3['published']='2026-11-03';third=append_round(second,r3,a3)
        self.assertEqual([x['id'] for x in third['announcement_history']],['notice-one','notice-two','notice-three'])
        stale=copy.deepcopy(third);stale['announcement']=a2
        with self.assertRaises(ValueError):validate_updates(stale)

    def test_summary_links_and_local_materials_are_rendered_without_originals(self):
        data=fixture();data['rounds'][0]['date_precision']='range';data['rounds'][0]['end_date']='2026-11-01'
        view=render_timeline(data,dict(total=41),258)
        self.assertIn('id="round-synthetic-round"',view);self.assertIn('原始资料本地留存',view)
        self.assertIn('href="../catalog/"',view);self.assertNotIn('file:',view)
        d=notice(data,'../../');self.assertIn('data-version="notice-one"',d)
        self.assertIn('data-updates-url="../../data/updates.json"',d)
        self.assertIn('aria-labelledby="announcement-title"',d)

    def test_builder_and_artifact_checker_agree_on_every_round_and_notice(self):
        import build_public_site as b
        old=b.UPDATES
        try:
            b.UPDATES=fixture();html=b.progress([],dict(total=41))
            self.assertEqual(html.count('id="round-synthetic-round"'),1)
            self.assertEqual(html.count('data-version="notice-one"'),1)
            self.assertIn('id="site-announcement"',html)
            html=b.shell('Details','body','plugins/test/')
            self.assertIn('data-updates-url="../../data/updates.json"',html)
        finally:b.UPDATES=old


if __name__=='__main__':unittest.main()
