"""Public progress data contract shared by the builder and publication check."""
from datetime import date
import json
from pathlib import Path
import re
from urllib.parse import unquote, urlsplit

SCHEMA = 'kks-public-updates/v1'
PHASES = {
    'research': '调研起步', 'library': '资料整理', 'rendering': '渲染与工具开发',
    'plugins': '插件与作者核对', 'repair': '问题修复', 'validation': '实机验收',
    'publishing': '网站与公开进展',
}
STATUSES = {'completed': '本轮完成', 'partial': '部分完成', 'paused': '暂缓推进'}
SLUG = re.compile(r'[a-z0-9]+(?:-[a-z0-9]+)*\Z')
PRIVATE = re.compile(
    r'(?i)(?:\bfile\s*:|(?<!\w)[a-z]:[/\\]|\\\\|/(?:Users|home)/|'
    r'\.scratch|AppData|Administrator|KKS-Plugin-Library|'
    r'discord(?:app)?\.(?:com|net)|discord\.gg|cdn\.discord|pawchive|kemono|'
    r'AZee|Acezen|<@!?\d+>|\bBearer\s+|sk-[A-Za-z0-9]{16,}|'
    r'(?:api[_-]?key|access[_-]?token|password|cookie)\s*[:=])'
)
ROUND_FIELDS = {'id','date','end_date','date_precision','phase','status','title',
                'summary','work','outcomes','verification','remaining','links','local_materials'}
NOTICE_FIELDS = {'id','published','title','summary','highlights','round_ids'}


def require(value, message):
    if not value:
        raise ValueError(message)


def text(value, label, maximum=1200):
    require(isinstance(value,str) and 0 < len(value.strip()) <= maximum, label+' must be nonempty text')
    require(not PRIVATE.search(value), label+' contains a private marker')
    require(not re.search(r'<\s*/?\s*[A-Za-z][^>]*>|[\x00-\x08\x0b\x0c\x0e-\x1f]',value),label+' contains markup/control characters')
    return value


def iso(value):
    require(isinstance(value,str) and re.fullmatch(r'\d{4}-\d{2}-\d{2}',value),'Invalid date')
    date.fromisoformat(value)
    return value


def strings(value,label,maximum=12):
    require(isinstance(value,list) and len(value)<=maximum,label+' must be a bounded list')
    for item in value: text(item,label)


def public_link(value):
    text(value,'Public link',1400)
    decoded=unquote(value)
    require(not PRIVATE.search(decoded) and not re.search(r'[\s\\<>]',value),'Unsafe link')
    require(not re.search(r'[\x00-\x1f\x7f\\<>]',decoded),'Encoded unsafe link')
    u=urlsplit(decoded)
    require(not u.username and not u.password,'Authenticated links are private')
    if u.scheme:
        require(u.scheme=='https' and u.hostname in {
            'github.com','docs.github.com','learn.microsoft.com','docs.unity3d.com',
            'www.patreon.com','patreon.com','booth.pm','www.stylekit.top',
            'motionsites.org','uidesigndaily.com'},'Unreviewed public link host')
        require(not re.search(r'\.(?:zip|7z|rar|dll|exe|dat|log|db|jsonl|unitypackage|zipmod)$',u.path,re.I),'Raw files are not public timeline links')
        require('/releases/download/' not in u.path and '/raw/' not in u.path,'Link to a public page, not original files')
    else:
        require(not u.netloc and not u.path.startswith('/') and '..' not in u.path.split('/'),'Link escapes the site')
        require(u.path in {'','catalog/','progress/','guide/','about/'} or
                re.fullmatch(r'plugins/[a-z0-9]+(?:-[a-z0-9]+)*/',u.path),'Unknown site route')
    return value


def validate_round(r):
    require(isinstance(r,dict) and set(r)==ROUND_FIELDS,'Unexpected round fields')
    require(isinstance(r['id'],str) and SLUG.fullmatch(r['id']),'Invalid round identity')
    iso(r['date'])
    require(r['date_precision'] in {'day','range'},'Invalid date precision')
    if r['date_precision']=='range':
        iso(r['end_date']);require(r['end_date']>=r['date'],'Reversed date range')
    else:require(r['end_date'] is None,'A precise day cannot include a range')
    require(r['phase'] in PHASES and r['status'] in STATUSES,'Unknown round category')
    text(r['title'],'Round title',100);text(r['summary'],'Round summary',600)
    for field in ('work','outcomes','remaining'):strings(r[field],field)
    require(r['work'] and r['outcomes'],'A round needs actual work and results')
    text(r['verification'],'Verification',900)
    require(type(r['local_materials']) is bool,'Expected local-materials flag')
    require(isinstance(r['links'],list) and len(r['links'])<=8,'Too many public links')
    for link in r['links']:
        require(isinstance(link,dict) and set(link)=={'label','url'},'Unexpected link metadata')
        text(link['label'],'Link label',100);public_link(link['url'])
    return r


def validate_updates(data):
    require(isinstance(data,dict) and set(data)=={'schema','updated','coverage','rounds','announcement','announcement_history'},'Unexpected updates fields')
    require(data['schema']==SCHEMA,'Unknown updates schema');iso(data['updated'])
    coverage=data['coverage'];require(isinstance(coverage,dict) and set(coverage)=={'start','end','note'},'Unexpected coverage fields')
    iso(coverage['start']);iso(coverage['end']);require(coverage['start']<=coverage['end']<=data['updated'],'Invalid coverage interval')
    text(coverage['note'],'Coverage',1000)
    rounds=data['rounds'];require(isinstance(rounds,list) and 0<len(rounds)<=500,'Invalid round count')
    ids=set()
    for r in rounds:
        validate_round(r);require(r['id'] not in ids,'Duplicate round ID');ids.add(r['id'])
        require(coverage['start']<=r['date']<=coverage['end'],'Round outside covered period')
        require((r['end_date'] or r['date'])<=coverage['end'],'Round ends outside covered period')
    history=data['announcement_history']
    require(isinstance(history,list) and len(history)<=5000,'Invalid announcement history')
    notice_ids=set();prior_date=''
    for version in history:
        require(isinstance(version,dict) and set(version)=={'id','published'},'Unexpected announcement history fields')
        require(isinstance(version['id'],str) and SLUG.fullmatch(version['id']) and version['id'] not in notice_ids,'Reused announcement identity')
        iso(version['published']);require(prior_date<=version['published']<=data['updated'],'Announcement history dates moved backwards')
        notice_ids.add(version['id']);prior_date=version['published']
    a=data['announcement']
    if a is not None:
        require(isinstance(a,dict) and set(a)==NOTICE_FIELDS,'Unexpected announcement fields')
        require(isinstance(a['id'],str) and SLUG.fullmatch(a['id']),'Invalid announcement identity');iso(a['published'])
        require(a['published']<=data['updated'],'Announcement is newer than data')
        text(a['title'],'Announcement title',100);text(a['summary'],'Announcement summary',500)
        strings(a['highlights'],'Announcement highlights',5);require(a['highlights'],'No announcement highlights')
        require(isinstance(a['round_ids'],list) and 0<len(a['round_ids'])<=6,'Invalid announcement references')
        require(len(set(a['round_ids']))==len(a['round_ids']) and set(a['round_ids'])<=ids,'Announcement references unknown rounds')
        require(history and history[-1]=={'id':a['id'],'published':a['published']},'Active notice must be the latest history version')
        require(all((r['end_date'] or r['date'])<=a['published'] for r in rounds if r['id'] in a['round_ids']),'Notice predates its referenced round')
    return data


def load_updates(path):
    return validate_updates(json.loads(Path(path).read_text('utf-8-sig')))


def canonical(data):
    return json.dumps(data,ensure_ascii=False,sort_keys=True,separators=(',',':'))
