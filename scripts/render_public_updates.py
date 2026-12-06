"""Readable timeline and notice markup; all content is validated before rendering."""
from collections import Counter
import html
from urllib.parse import quote

from public_updates import PHASES,STATUSES,validate_updates


def esc(value):return html.escape(str(value or ''),quote=True)


def stamp(r):
    return r['date'] if r['date_precision']=='day' else r['date']+' — '+r['end_date']


def notice(data,rel):
    if not data or not data['announcement']:return ''
    a=data['announcement'];target=rel+'progress/#round-'+a['round_ids'][0]
    revision=len(data['announcement_history'])
    return f'''<dialog id="site-announcement" class="announcement" aria-labelledby="announcement-title" aria-describedby="announcement-summary" data-version="{esc(a['id'])}" data-revision="{revision}" data-published="{a['published']}" data-updates-url="{rel}data/updates.json" data-progress-url="{rel}progress/"><div class="announcement-head"><p id="announcement-date">{a['published']} · 最新进展</p><button type="button" class="icon-button" id="announcement-close" aria-label="关闭进展公告" autofocus><svg class="icon" viewBox="0 0 24 24" aria-hidden="true"><path d="m6 6 12 12M6 18 18 6"/></svg></button></div><h2 id="announcement-title">{esc(a['title'])}</h2><p id="announcement-summary">{esc(a['summary'])}</p><ul id="announcement-highlights">{''.join('<li>'+esc(t)+'</li>' for t in a['highlights'])}</ul><p class="announcement-note">摘要与公开链接可浏览，原始资料继续本地留存。关闭后，同一版公告不再自动出现。</p><div class="announcement-actions"><a id="announcement-details" class="btn" href="{target}">查看这一轮记录</a><button type="button" class="btn secondary" id="announcement-dismiss">知道了，继续浏览</button></div><p class="announcement-storage" id="announcement-storage" hidden>浏览器未允许保存关闭状态，本次页面内仍不会重复提醒。</p></dialog>'''


def render_timeline(data,selected,total):
    validate_updates(data)
    order={r['id']:i for i,r in enumerate(data['rounds'])}
    rounds=sorted(data['rounds'],key=lambda r:(r['end_date'] or r['date'],r['date'],order[r['id']]),reverse=True)
    counts=Counter(r['phase'] for r in rounds);coverage=data['coverage']
    phases=''.join(f'<option value="{key}">{name}（{counts[key]}）</option>' for key,name in PHASES.items() if counts[key])
    statuses=''.join(f'<option value="{key}">{name}</option>' for key,name in STATUSES.items())
    cards=[]
    for r in rounds:
        def listing(field):return '<ul>'+''.join('<li>'+esc(t)+'</li>' for t in r[field])+'</ul>'
        links=''.join(f'<a href="{esc(u["url"] if u["url"].startswith("https://") else "../"+u["url"])}">{esc(u["label"])}</a>' for u in r['links'])
        links=('<div class="round-links">'+links+'</div>') if links else '<p class="round-source-note">本轮依据为本地保留的整理与验证记录，尚无独立公开成果链接。</p>'
        pending=('<h4>当轮留下的后续事项</h4><p class="round-followup-note">以下是这一轮结束时的状态，可能已在后续轮次解决。</p>'+listing('remaining')) if r['remaining'] else ''
        local='<span class="local-records">原始资料本地留存</span>' if r['local_materials'] else ''
        dates=f'<time datetime="{r["date"]}">{r["date"]}</time>'
        if r['date_precision']=='range':dates+=f'<span class="range-to">至</span><time datetime="{r["end_date"]}">{r["end_date"]}</time>'
        cards.append(f'''<article class="round-entry" id="round-{r['id']}" data-phase="{r['phase']}" data-status="{r['status']}" data-date="{r['end_date'] or r['date']}" data-start="{r['date']}" data-sequence="{order[r['id']]}"><div class="round-date"><div>{dates}</div><span>{PHASES[r['phase']]}</span></div><div class="round-content"><div class="round-heading"><h3><a href="#round-{r['id']}">{esc(r['title'])}</a></h3><span class="round-status {r['status']}">{STATUSES[r['status']]}</span></div><p class="round-summary">{esc(r['summary'])}</p><div class="round-outcomes">{listing('outcomes')}</div><details><summary>展开本轮工作与验证范围</summary><h4>这一轮做了什么</h4>{listing('work')}<h4>怎样确认</h4><p>{esc(r['verification'])}</p>{pending}<div class="round-materials">{local}<span>页面仅公开脱敏摘要与可公开链接</span></div></details>{links}</div></article>''')
    early=min(rounds,key=lambda r:(r['date'],r['id']))
    rows=[('指定操作已有实测',selected.get('verified',19)),('保留版本或成员',selected.get('retained',9)),('已有暂缓决定',selected.get('deferred',6)),('缺目标完整版本',selected.get('missing',4)),('Maker流程后置',selected.get('maker_deferred',2)),('缺兼容播放样本',selected.get('missing_sample',1))]
    phasesummary=''.join(f'<a href="?phase={key}#round-list" data-phase-jump="{key}"><strong>{name}</strong><span>{counts[key]} 轮记录</span></a>' for key,name in PHASES.items() if counts[key])
    return f'''<header class="page-head journey-head"><nav class="breadcrumb" aria-label="当前位置"><a href="../">首页</a><span>/</span><span>项目历程</span></nav><h1>从最初调研，到每一轮落地</h1><p>查资料、核版本、试运行、修问题，再把结果整理成大家能用的说明。每轮做过的事、得到的结果和留下的缺口，都沿时间记录在这里。</p><div class="journey-actions"><a class="btn" href="#round-list">看最新进展</a><a class="btn secondary" href="#current-results">当前成果</a><a class="btn secondary" href="?order=oldest#round-{early['id']}" id="from-start">从起点看</a><button class="btn secondary" type="button" data-announcement-open>查看最新公告</button></div></header><section class="journey-overview" aria-label="时间线范围"><p><strong>{coverage['start']} — {coverage['end']}</strong><span> · 共 {len(rounds)} 轮有依据的阶段记录</span></p><p>{esc(coverage['note'])}</p><div class="journey-phases">{phasesummary}</div></section><section class="round-browser" aria-labelledby="rounds-heading"><div class="section-title"><h2 id="rounds-heading">每一轮，具体做了什么</h2><span id="round-count" role="status">{len(rounds)} 轮记录</span></div><div class="round-toolbar"><div class="field"><label for="round-search">搜索这段历程</label><input id="round-search" type="search" placeholder="例如：光照、排序、性能、场景保存"></div><div class="field"><label for="round-phase">阶段</label><select id="round-phase"><option value="">全部阶段</option>{phases}</select></div><div class="field"><label for="round-status">结果</label><select id="round-status"><option value="">全部状态</option>{statuses}</select></div><div class="field"><label for="round-order">顺序</label><select id="round-order"><option value="newest">最新在前</option><option value="oldest">从起点看</option></select></div><button class="reset" id="round-reset" type="button">清除筛选</button></div><p id="round-hash-note" class="round-hash-note" role="status" hidden>已展开链接指向的轮次，并恢复显示全部阶段。</p><div id="round-list">{''.join(cards)}</div><div id="round-empty" class="empty" hidden><h3>没有匹配的轮次</h3><p>换一个关键词，或清除阶段与状态筛选。</p><button class="btn secondary" type="button" data-round-reset>查看全部记录</button></div><noscript><p>以下为完整时间线；启用 JavaScript 后可搜索、筛选和切换顺序。</p></noscript></section><section class="journey-current" id="current-results"><h2>现在走到哪里</h2><div class="progress-summary"><div><h3>原选 {selected.get('total',41)} 项（2026-12-01快照）</h3><table class="status-table"><thead><tr><th scope="col">状态</th><th scope="col">数量</th></tr></thead><tbody>{''.join(f'<tr><td>{t}</td><td>{n}</td></tr>' for t,n in rows)}</tbody></table></div><div><h3>目录与验证分开看</h3><p>公开目录有 {total} 项；2026-12-01的 Studio 验收覆盖原选中的 {selected.get('studio_verified',15)} 项、{selected.get('studio_checks',398)} 条对应检查。收录、安装和功能验证是不同范围；后续结果见上方最新轮次。</p><p>当时未取得的完整版本、缺少的播放样本和暂缓工作继续保留；已经完成的一轮，也会写明尚未覆盖的角色、服装和组合。</p><a class="text-link" href="../catalog/">回到完整资料目录</a></div></div></section>'''
