"""Append one reviewed public round and optionally publish a new notice version."""
import argparse
from copy import deepcopy
from datetime import datetime
import json
import os
from pathlib import Path
import shutil
import tempfile

from public_updates import load_updates,validate_round,validate_updates,canonical,require

ROOT=Path(__file__).resolve().parents[1]


def append_round(data,round_data,notice=None):
    validate_updates(data);validate_round(round_data)
    found=next((r for r in data['rounds'] if r['id']==round_data['id']),None)
    if found is not None:
        require(found==round_data,'Round ID already exists with different content')
        require(notice is None or data['announcement']==notice,'An existing round cannot replace the notice')
        return deepcopy(data)
    out=deepcopy(data);out['rounds'].append(round_data)
    final_date=round_data['end_date'] or round_data['date']
    out['coverage']['start']=min(out['coverage']['start'],round_data['date'])
    out['coverage']['end']=max(out['coverage']['end'],final_date)
    out['updated']=max(out['updated'],final_date)
    if notice is not None:
        history=out['announcement_history']
        require(notice.get('id') not in {h['id'] for h in history},'A new announcement cannot reuse any previous version ID')
        require(not history or notice.get('published','')>=history[-1]['published'],'Announcement date cannot move backwards')
        require(notice.get('published','')>=final_date,'Announcement cannot predate the new round')
        require(round_data['id'] in notice.get('round_ids',[]),'Notice must include the appended round')
        out['announcement']=deepcopy(notice);out['updated']=max(out['updated'],notice.get('published',''))
        history.append({'id':notice['id'],'published':notice['published']})
    return validate_updates(out)


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--round',type=Path,required=True);p.add_argument('--announcement',type=Path)
    p.add_argument('--updates',type=Path,default=ROOT/'site/data/updates.json')
    p.add_argument('--write',action='store_true');p.add_argument('--backup-dir',type=Path)
    args=p.parse_args();before=load_updates(args.updates)
    round_data=json.loads(args.round.read_text('utf-8-sig'));notice=json.loads(args.announcement.read_text('utf-8-sig')) if args.announcement else None
    after=append_round(before,round_data,notice);changed=canonical(before)!=canonical(after)
    if args.write and changed:
        require(args.backup_dir is not None,'--write requires a local --backup-dir outside the public source tree')
        backup=args.backup_dir.resolve();require(not backup.is_relative_to(ROOT.resolve()),'Backups belong outside the public checkout')
        backup.mkdir(parents=True,exist_ok=True);shutil.copy2(args.updates,backup/(datetime.now().strftime('%Y%m%d-%H%M%S-%f')+'-updates.json'))
        fd,tmp=tempfile.mkstemp(prefix='.updates-',suffix='.tmp',dir=args.updates.parent)
        try:
            with os.fdopen(fd,'w',encoding='utf-8') as out:json.dump(after,out,ensure_ascii=False,indent=2);out.write('\n')
            load_updates(tmp);os.replace(tmp,args.updates)
        finally:
            if os.path.exists(tmp):os.unlink(tmp)
    print(json.dumps({'changed':changed,'written':bool(args.write and changed),'rounds':len(after['rounds']),'announcement':after['announcement']['id'] if after['announcement'] else None}))


if __name__=='__main__':main()
