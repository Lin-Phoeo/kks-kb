"""Build the reviewed public guide without a database, network or runtime secrets."""
from __future__ import annotations

import argparse
from collections import Counter
import hashlib
import html
import json
import re
import shutil
from pathlib import Path
from urllib.parse import quote, urlparse

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / 'site'
ORIGIN = 'https://lin-phoeo.github.io/kks-kb/'
STATUS = {'verified':'指定操作已实测','installed':'已有安装记录','available':'有公开来源','unverified':'待核实','missing':'待取得目标版本','deferred':'暂缓使用'}
SCOPE = {'studio':'Studio','maker':'Maker','game':'主游戏','tool':'外部工具','reference':'参考资料'}
ICONS = {
 'search':'M21 21l-5-5 M10.5 18a7.5 7.5 0 1 0 0-15 7.5 7.5 0 0 0 0 15',
 'arrow':'M4 12h16m-6-6 6 6-6 6',
 'bookmark':'M6 3h12v18l-6-4-6 4z',
 'moon':'M20 15A8 8 0 0 1 9 4a8.5 8.5 0 1 0 11 11Z',
 'sun':'M12 8a4 4 0 1 0 0 8 4 4 0 0 0 0-8m0-6v2m0 16v2M2 12h2m16 0h2M5 5l1.5 1.5M17.5 17.5 19 19M5 19l1.5-1.5M17.5 6.5 19 5',
 'menu':'M4 6h16M4 12h16M4 18h16',
 'close':'m6 6 12 12M6 18 18 6',
 'pose':'M12 2a2 2 0 1 0 0 4 2 2 0 0 0 0-4M4 8l8 2 8-2m-8 2v5m0 0-5 7m5-7 5 7',
 'light':'M9 18h6M10 21h4M8 15c0-3-3-3-3-7a7 7 0 0 1 14 0c0 4-3 4-3 7Z',
 'camera':'M3 6h4l2-3h6l2 3h4v14H3Zm9 3a4 4 0 1 0 0 8 4 4 0 0 0 0-8',
 'layers':'m12 3 10 6-10 6L2 9Zm-10 11 10 6 10-6M2 19l10 6 10-6',
 'window':'M3 4h18v16H3Zm0 5h18M8 9v11',
 'book':'M3 4h7l2 2 2-2h7v16h-7l-2 2-2-2H3Zm9 2v16',
 'sliders':'M4 6h16M4 12h16M4 18h16M8 3v6m8 0v6m-5 0v6',
 'external':'M14 3h7v7m0-7L10 14m0-10H3v17h17v-7',
 'check':'m5 12 4 4L19 6',
 'copy':'M8 8h13v13H8Zm-5 8V3h13',
}

def esc(x): return html.escape(str(x or ''), quote=True)
def icon(name, extra=''): return f'<svg class="icon {extra}" viewBox="0 0 24 24" aria-hidden="true"><path d="{ICONS[name]}"/></svg>'
def slug_for(r):
    slug = r.get('slug') or re.sub(r'[^a-z0-9]+','-',r['name'].lower()).strip('-')[:55]
    if not slug: slug = 'tool-' + hashlib.sha256(r['id'].encode()).hexdigest()[:10]
    if not re.fullmatch('[a-z0-9]+(?:-[a-z0-9]+)*',slug): raise ValueError('Invalid public slug')
    return slug
def paragraphs(text):
    if isinstance(text,list): return ('<ul>'+''.join(f'<li>{esc(x)}</li>' for x in text if x)+'</ul>') if any(text) else ''
    return ''.join(f'<p>{esc(x)}</p>' for x in re.split(r'\n\s*\n',str(text or '')) if x.strip())
def link(route, depth): return '../'*depth + route
def badge(r): return f'<span class="badge {esc(r["status"])}">{esc(STATUS.get(r["status"],"查看详情"))}</span>'
def bookmark(r, text=False): return f'<button class="save-button" type="button" data-save="{esc(r["slug"])}" data-name="{esc(r["name"])}" aria-label="收藏 {esc(r["name"])}" aria-pressed="false">{icon("bookmark")}'+('<span data-save-label>收藏</span>' if text else '')+'</button>'

def row(r, depth=0):
    return f'''<li class="tool-row"><div><h3><a href="{link('plugins/'+r['slug']+'/',depth)}">{esc(r['name'])}</a></h3><p>{esc(r['summary'])}</p><div class="tool-meta"><span>{esc(r['category'])}</span><span>{esc(SCOPE.get(r['scope'],r['scope']))}</span>{badge(r)}</div></div>{bookmark(r)}</li>'''

def shell(title, body, route='', active='home', description='', data=''):
    depth = len([x for x in route.strip('/').split('/') if x]); rel = '../'*depth
    navs = [('home','', '首页'),('catalog','catalog/', '全部资料'),('guide','guide/', '开始使用'),('progress','progress/', '更新与实测')]
    nav=''.join(f'<a href="{rel+u}"'+(' aria-current="page"' if k==active else '')+f'>{t}</a>' for k,u,t in navs)
    canonical=ORIGIN+route
    headscript="try{const t=localStorage.getItem('kks-public-guide:theme');if(t==='dark')document.documentElement.dataset.theme='dark'}catch{}"
    return f'''<!doctype html><html lang="zh-CN"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>{esc(title)} · KKS Studio 资料库</title><meta name="description" content="{esc(description or 'KKS Studio 插件、制作工具和使用教程。查用途、依赖、版本、实测进度与作者来源。')}"><meta name="theme-color" content="#173047"><link rel="canonical" href="{canonical}"><meta property="og:title" content="{esc(title)} · KKS Studio 资料库"><meta property="og:description" content="{esc(description)}"><meta property="og:type" content="website"><meta property="og:url" content="{canonical}"><link rel="icon" type="image/svg+xml" href="{rel}assets/favicon.svg"><script>{headscript}</script><link rel="stylesheet" href="{rel}assets/site.css"><script src="{rel}assets/app.js" defer></script></head><body><a class="skip" href="#main">跳到内容</a><header class="site-header"><div class="wrap header-inner"><a class="brand" href="{rel or './'}"><span class="brandmark" aria-hidden="true">KS</span><span class="brand-name">KKS Studio<b>资料库</b></span></a><nav class="site-nav" id="site-nav" aria-label="主要导航">{nav}</nav><div class="header-actions"><button class="icon-button" id="theme-button" type="button" aria-label="切换阅读配色">{icon('moon','theme-icon-moon')}{icon('sun','theme-icon-sun')}</button><button class="icon-button menu-button" id="menu-button" type="button" aria-expanded="false" aria-controls="site-nav" aria-label="展开导航">{icon('menu')}</button></div></div></header><main id="main" class="wrap">{body}</main><footer class="footer"><div class="wrap footer-inner"><div><strong>KKS Studio 资料库</strong><p>工具、教程与有边界的实测记录。</p></div><div class="footer-links"><a href="{rel}about/">关于资料库</a><a href="{rel}progress/">更新记录</a><a href="https://github.com/Lin-Phoeo/kks-kb/tree/pages/site" rel="noopener noreferrer">网站源码</a><a href="https://github.com/Lin-Phoeo/kks-kb/issues" rel="noopener noreferrer">反馈问题</a></div></div></footer><div class="toast" id="toast" role="status" hidden></div>{data}</body></html>'''

def search_form(home=False):
    return f'''<form class="search" {'action="catalog/"' if home else 'id="catalog-form" action="./"'} role="search">{icon('search')}<label class="visually-hidden" for="{'home-search' if home else 'catalog-search'}">搜索插件、用途或作者</label><input id="{'home-search' if home else 'catalog-search'}" name="q" type="search" placeholder="搜索插件、用途或作者" autocomplete="off">'''+('' if home else f'<button class="clear-search" type="button" id="clear-search" aria-label="清空搜索" hidden>{icon("close")}</button>')+'''<button type="submit">搜索</button></form>'''

def home(records):
    top = [r for r in records if r['status']=='verified' and r['scope']=='studio']
    desired=['SceneNotes','RadialMenu','ManageableSkirts','MaterialEditor']
    featured=[]
    for term in desired:
        found=next((r for r in top if term.lower() in r['name'].lower()),None)
        if found and found not in featured:featured.append(found)
    featured=(featured+[r for r in top if r not in featured])[:4]
    routes=[('pose','摆姿与骨骼','裙骨、FK、IK 与动作','摆姿'),('light','灯光与材质','光影、液面与着色器','材质'),('camera','摄影与视角','镜头、POV 与后期','视角'),('window','界面与效率','窗口、菜单与快捷操作','界面'),('layers','场景与动画','场景组织、播放与 Timeline','Timeline'),('book','制作工具','导出、素材管理与开发','工具')]
    route_params={'摆姿':'category='+quote('姿势与骨骼'),'材质':'category='+quote('摄影与渲染'),'视角':'q='+quote('视角'),'界面':'category='+quote('界面与效率'),'Timeline':'category='+quote('动画与声音'),'工具':'scope=tool'}
    route_html=''.join(f'<a class="route" href="catalog/?{route_params[q]}">{icon(i)}<div><strong>{title}</strong><span>{desc}</span></div>{icon("arrow","arrow")}</a>' for i,title,desc,q in routes)
    content=f'''<section class="hero"><div><h1>让 Studio 的工具，<br>变得更好上手。</h1><p>找插件、看用法、查兼容。把分散的制作工具与实测记录整理在一起，从你想完成的事开始。</p>{search_form(True)}<div class="quick-search"><span>常用查找</span><a href="catalog/?q=MaterialEditor">MaterialEditor</a><a href="catalog/?q=Timeline">Timeline</a><a href="catalog/?q=姿势">姿势</a><a href="catalog/?q=灯光">灯光</a></div></div><aside class="hero-side"><p class="update-date">2026 年 12 月 1 日更新</p><h2>这一轮，验了 15 项 Studio 功能</h2><p>窗口、场景笔记、骨骼、视角和材质逐项运行；同时修复了径向菜单的光源入口。</p><a class="text-link" href="progress/">看具体结果与范围 {icon('arrow')}</a></aside></section>
    <section class="section"><div class="section-title"><h2>你想完成什么？</h2><a href="catalog/">浏览全部 {len(records)} 项</a></div><div class="routes">{route_html}</div></section>
    <section class="section split"><div><div class="section-title"><h2>最近完成实测</h2><a href="catalog/?status=verified&scope=studio">查看实测条目</a></div><ul class="tool-list" style="list-style:none;padding:0;margin:0">{''.join(row(r) for r in featured)}</ul></div><aside class="feature-panel"><h3>第一次接触这些插件？</h3><p>先确认适用软件和依赖，再读使用步骤。版本号、已安装和已实测，是三件不同的事。</p><ul class="mini-toc"><li><a href="guide/#before">安装前看什么 {icon('arrow')}</a></li><li><a href="guide/#test">如何用副本试一遍 {icon('arrow')}</a></li><li><a href="guide/#restore">出问题怎么退回 {icon('arrow')}</a></li><li><a href="about/#status">怎样理解实测状态 {icon('arrow')}</a></li></ul></aside></section>'''
    if (SOURCE/'assets/projector-on.png').exists():
        content+='''<section class="section"><div class="section-title"><h2>不止有名字，也有实际结果</h2><a href="catalog/?q=Unity%20Projectors">投影器用法</a></div><div class="demo-strip"><figure><img src="assets/projector-on.png" width="640" height="480" alt="自建平面上，投影器显示红蓝棋盘贴图" loading="lazy"><figcaption>投影器开启：ME 贴图投射到自建平面。</figcaption></figure><figure><img src="assets/projector-off.png" width="640" height="480" alt="同一场景隐藏投影器后棋盘图案消失" loading="lazy"><figcaption>工作区隐藏：同一机位的投影消失。</figcaption></figure></div></section>'''
    return shell('首页',content,description=f'{len(records)} 项 KKS 插件、制作工具与使用教程。优先整理 Studio 创作，提供用途、兼容范围、实测进度与作者来源。')

def catalogue(records):
    cats=Counter(r['category'] for r in records)
    nav='<a href="./" data-category="" class="active" aria-current="true"><span>全部资料</span><span class="count">'+str(len(records))+'</span></a>'
    nav+=''.join(f'<a href="?category={quote(c)}" data-category="{esc(c)}"><span>{esc(c)}</span><span class="count">{n}</span></a>' for c,n in cats.items())
    options=lambda values:''.join(f'<option value="{k}">{v}</option>' for k,v in values.items())
    content=f'''<header class="page-head"><nav class="breadcrumb" aria-label="当前位置"><a href="../">首页</a><span>/</span><span>全部资料</span></nav><h1>找到合适的工具</h1><p>完整目录按用途整理。先查能做什么，再看它适用于哪里、怎么使用。</p></header><button class="filter-toggle" id="filter-toggle" aria-expanded="false" aria-controls="filters">{icon('sliders')}分类与筛选</button><div class="catalog-shell"><aside class="filters" id="filters"><div class="filter-title">按用途浏览</div><nav class="category-nav" aria-label="资料分类">{nav}</nav><div class="field"><label for="scope-filter">适用范围</label><select id="scope-filter"><option value="">全部范围</option>{options(SCOPE)}</select></div><div class="field"><label for="status-filter">验证状态</label><select id="status-filter"><option value="">全部状态</option>{options(STATUS)}</select></div><label class="check-label"><input type="checkbox" id="saved-filter">只看我的收藏</label><button class="reset" type="button" data-reset>清除所有筛选</button></aside><div class="catalog-body">{search_form()}<p class="filter-summary" id="filter-summary">全部分类与适用范围</p><div class="results-bar"><p id="result-count" aria-live="polite">{len(records)} 项</p><label class="visually-hidden" for="sort">排序</label><select class="sort-select" id="sort"><option value="recommended">Studio 与实测优先</option><option value="name">名称 A–Z</option><option value="updated">最近更新</option></select></div><ul class="catalog-list" id="catalog-list" style="list-style:none;padding:0;margin:0">{''.join(row(r,1) for r in records)}</ul><section class="empty" id="empty-state" hidden><h2>暂时没有匹配的条目</h2><p>试试插件名中的一个词，或放宽分类和适用范围。</p><button class="btn secondary" type="button" data-reset>清除筛选，查看全部</button></section><button id="load-more" class="btn secondary load-more" type="button" hidden>再看 40 项</button><p class="result-end" id="result-end" hidden></p><noscript><p class="notice">当前显示完整目录。浏览器未启用 JavaScript，仍可直接打开每项资料。</p></noscript></div></div>'''
    compact=[{k:r.get(k,'') for k in ('id','slug','name','author','summary','category','scope','status','updated','tags')} for r in records]
    js=json.dumps(compact,ensure_ascii=False,separators=(',',':')).replace('<','\\u003c').replace('&','\\u0026')
    return shell('全部资料',content,'catalog/','catalog',f'搜索 {len(records)} 项 KKS 插件与制作工具，按用途、适用范围和验证状态筛选。',f'<script type="application/json" id="catalog-data">{js}</script>')

def plugin(r,records):
    parts=[];toc=[]
    def section(id,title,body):
        if body:parts.append(f'<section id="{id}"><h2>{title}</h2>{body}</section>');toc.append((id,title))
    sections=r.get('sections',[])
    if sections:
        text=''
        for i,x in enumerate(sections):
            if isinstance(x,str):text+=paragraphs(x);continue
            title=x.get('title') or f'使用说明 {i+1}';body=x.get('body',x.get('content',''))
            if title in ('用途与范围','版本与验证') and (body==r['summary'] or body==r.get('verification')):continue
            if body:text+=f'<div class="instruction"><h3>{esc(title)}</h3>{paragraphs(body)}</div>'
        section('usage','如何使用',text)
    else:section('usage','如何使用','<p>这项资料尚无独立验证过的完整操作步骤。先阅读下方作者说明，确认适用宿主和前置条件。</p>')
    section('dependencies','依赖与准备',paragraphs(r.get('dependencies',[])))
    section('compatibility','兼容与注意',paragraphs(r.get('cautions',[])))
    verification=r.get('verification','')
    if isinstance(verification,dict):verification=verification.get('scope') or verification.get('summary') or ''
    section('verification','验证记录',f'<p>{esc(verification or "当前没有可据此认定全部功能通过的独立实测。版本和来源信息仅用于查找。")}</p><p><a href="../../progress/">查看本轮进度与验证方法</a></p>')
    sources=[]
    for x in r.get('sources',[]):
        u=x.get('url','');host=urlparse(u).hostname or ''
        if urlparse(u).scheme!='https':continue
        sources.append(f'<li><a href="{esc(u)}" rel="noopener noreferrer">{esc(x.get("label") or host)}{icon("external")}</a><span>{esc(host)}</span></li>')
    section('sources','作者与原始来源','<ul class="source-list">'+''.join(sources)+'</ul>' if sources else '<p>当前没有收录可独立核对的公开作者地址，获取信息仍待补充。</p>')
    related=[x for x in records if x['category']==r['category'] and x['slug']!=r['slug']][:4]
    section('related','同类工具','<ul class="related-list">'+''.join(f'<li><a href="../{x["slug"]}/">{esc(x["name"])} {icon("arrow")}</a></li>' for x in related)+'</ul>' if related else '')
    top=f'''<header class="page-head article-header"><nav class="breadcrumb" aria-label="当前位置"><a href="../../">首页</a><span>/</span><a href="../../catalog/?category={quote(r['category'])}">{esc(r['category'])}</a></nav><h1>{esc(r['name'])}</h1><p>{esc(r['summary'])}</p><div class="article-meta">{badge(r)}<span>{esc(SCOPE.get(r['scope'],r['scope']))}</span>{('<span>作者 '+esc(r['author'])+'</span>') if r.get('author') else ''}{('<span>'+esc(r['version'])+'</span>') if r.get('version') else ''}</div><div class="article-actions"><a class="btn" href="#usage">查看用法 {icon('arrow')}</a>{bookmark(r,True)}<button class="btn secondary" id="share-button" type="button">{icon('copy')}复制链接</button></div></header>'''
    aside='<aside class="reading-toc"><strong>本页内容</strong><nav aria-label="本页目录">'+''.join(f'<a href="#{id}">{title}</a>' for id,title in toc)+'</nav></aside>'
    return shell(r['name'],top+'<div class="reader"><article class="prose">'+''.join(parts)+'</article>'+aside+'</div>','plugins/'+r['slug']+'/','catalog',r['summary'])

def progress(records,selected):
    # The selected 41 and latest 15 are distinct, bounded sets, not whole-catalogue coverage.
    matched=[r for r in records if r.get('selected_index') in (3,5,6,8,9,12,14,15,17,19,24,27,29,38,40)]
    if len(matched)!=15:
        names=['StudioFixes','Drag-Resize','SceneNotes','RadialMenu','ManageableSkirts','StudioVoice','TimelinePOVSwitchX','KKS_PovX','Extra Move Axis','Mune Restoration','DynamicBoneDistribution','LiquidShader','Unity Projectors','DragDoll PLUS','AntiGravity']
        matched=[]
        for n in names:
            r=next((r for r in records if n.lower() in r['name'].lower()),None)
            if r and r not in matched:matched.append(r)
    rows=[('指定操作已有实测',19),('保留现有版本或成员',9),('已有暂缓决定',6),('缺目标完整版本',4),('Maker 工作流后置',2),('缺兼容播放样本',1)]
    body=f'''<header class="page-head"><nav class="breadcrumb"><a href="../">首页</a><span>/</span><span>更新与实测</span></nav><h1>做到哪里，清楚记下来</h1><p>记录具体功能的结果，也保留尚未覆盖的部分。目录收录和游戏内验证分别计数。</p></header><div class="progress-summary"><div><h2>原选 41 项的当前状态</h2><table class="status-table"><thead><tr><th scope="col">状态</th><th scope="col">项目数</th></tr></thead><tbody>{''.join(f'<tr><td>{t}</td><td>{n}</td></tr>' for t,n in rows)}</tbody></table></div><div><h2>实测是怎样做的</h2><p>在独立的 KKS Studio 中，使用原厂衣装和自建场景，执行真实插件与原生操作，再检查保存、重新加载和渲染结果。</p><p>部分交互用确定性输入驱动，不代表全部物理鼠标操作。某项通过，也不代表所有角色、服装或插件组合都通过。</p><p class="notice">完整目录有 {len(records)} 项。这里的 41 项是既定选单，本轮 15 项是其中的 Studio 功能；请不要将这些分母混在一起。</p></div></div><div class="timeline"><section class="update-entry"><time datetime="2026-12-01">2026 / 12 / 01</time><div><h3>完成 15 项 Studio 指定操作验证</h3><p>398 条对应检查通过，涵盖界面、笔记、摆姿、声音、POV、动态骨、投影与液面。每个条目写明具体通过的操作和适用范围。</p><ul class="verified-grid">{''.join(f'<li><a href="../plugins/{r["slug"]}/">{esc(r["name"])}</a></li>' for r in matched)}</ul></div></section><section class="update-entry"><time datetime="2026-12-01">2026 / 12 / 01</time><div><h3>修复径向菜单的光源入口</h3><p>Char Light 的原生按钮路径与面板可见性判断已修正。正式版 1.0.0 的五种菜单动作通过，原插件和配置保留。</p><p><a href="https://github.com/Lin-Phoeo/kks-kb/pull/29">查看修复源码与验证记录</a></p></div></section><section class="update-entry"><time datetime="2026-11-30">2026 / 11 / 30</time><div><h3>保留已有工具的使用记录</h3><p>物件自然排序、场景播放、LUT、Skybox 迁移及纹理导出等工具已有各自的教程和验证边界。需要升级时先看兼容说明。</p><p><a href="../catalog/?q=Skybox">查 Skybox</a> · <a href="../catalog/?q=FYUV">查 FYUV</a> · <a href="../catalog/?q=ScenePlayer">查 ScenePlayer</a></p></div></section><section class="update-entry"><time>下一步</time><div><h3>把缺口留在明处</h3><p>StripTease2 Lite 仍缺兼容的已制作形变轨道；四个目标完整包尚未取得。Maker 收藏和分眉流程后置，主游戏专用功能不继续扩大验证。</p><p><a href="../catalog/?status=missing">查看待取得版本</a> · <a href="../catalog/?scope=maker">Maker 相关资料</a></p></div></section></div>'''
    return shell('更新与实测',body,'progress/','progress','查看 KKS Studio 插件整理和实测进度，区分已验证操作、缺件、暂缓和未覆盖范围。')

def guide():
    sections=[('before','安装前，先核对四件事','<ol><li><strong>适用软件：</strong>KKS、KK、HS2 和 Unity 工具不能只凭相似名称互换；Studio、Maker、主游戏入口也不同。</li><li><strong>版本与档次：</strong>Free、Lite、Plus、完整版分别核对。来源更新不等于本机已经升级。</li><li><strong>前置依赖：</strong>确认 BepInEx、KKSAPI、MaterialEditor、Timeline 等所需版本。只补确实需要的部分。</li><li><strong>备份：</strong>保留原插件、配置和场景副本，记录本次改动。</li></ol>'),('find','从你要做的事找工具','<p>在完整目录输入用途，例如“裙骨”“笔记”“视角”“投影”。再用适用范围和验证状态缩小结果。知道插件名字时，可以直接搜索名称或作者。</p><p>条目页把操作、依赖和兼容信息放在一起；“作者与原始来源”提供进一步核对的入口。</p>'),('test','用一个小场景试一遍','<ol><li>新建测试场景，使用普通着装的角色或简单物件。</li><li>一次只验证一个功能：先看开关是否生效，再看关闭、撤销是否恢复。</li><li>需要保存的数据，另存新文件，退出软件后重新打开核对。</li><li>遇到异常，记录插件版本、具体动作与日志，不要只凭“成功加载”判断功能正确。</li></ol>'),('restore','出问题，先恢复到已知可用状态','<p>退出软件后，将本次新增的插件移出加载目录，并恢复对应配置备份。保留失败样本和日志，用副本定位；不要用下载到的旧包覆盖已经验证过的本地修订。</p><p>独立兼容补丁通常可以单独移除；会改变场景数据的工具，应按它的专属教程回退。</p>'),('status','怎样阅读这份资料库','<p>“指定操作已实测”只覆盖条目里明确列出的动作；“已有安装记录”不等于完整功能通过；“有公开来源”只说明能查到作者资料。</p><p>目录包含工具、依赖和参考资料，并不是推荐全部安装。按自己的制作流程选用，保留可以稳定工作的组合。</p>')]
    body='<header class="page-head"><nav class="breadcrumb"><a href="../">首页</a><span>/</span><span>开始使用</span></nav><h1>先把一个功能用顺</h1><p>不必一次装完所有插件。从一个明确的制作问题开始，给自己留下可以退回的路。</p></header><div class="reader"><article class="prose">'+''.join(f'<section id="{i}"><h2>{t}</h2>{b}</section>' for i,t,b in sections)+'</article><aside class="reading-toc"><strong>本页内容</strong><nav>'+''.join(f'<a href="#{i}">{t}</a>' for i,t,b in sections)+'</nav></aside></div>'
    return shell('开始使用',body,'guide/','guide','KKS Studio 插件安装、试用、兼容核对和回退的简明阅读指南。')

def about():
    body='''<header class="page-head"><nav class="breadcrumb"><a href="../">首页</a><span>/</span><span>关于资料库</span></nav><h1>一份持续整理的 Studio 参考</h1><p>把能用的工具说明白，把做过的验证记清楚。</p></header><div class="reader"><article class="prose"><section id="content"><h2>这里有什么</h2><p>插件与制作工具的用途、操作说明、版本信息、依赖、兼容注意事项和作者公开来源。目录优先服务 KKS Studio，也保留 Maker、主游戏与外部工具作为参考。</p><p>这是独立整理的资料站，与游戏或插件作者不存在官方隶属关系。未取得或未实测的信息会保留对应状态。</p></section><section id="status"><h2>状态说明</h2><ul>'''+''.join(f'<li><strong>{v}：</strong>{d}</li>' for v,d in [('指定操作已实测','运行过条目中写明的操作；不代表所有功能和组合。'),('已有安装记录','有安装或加载记录，尚不能据此确认完整功能。'),('有公开来源','有可查的公开作者或项目资料。'),('待核实','仍缺独立验证或准确兼容信息。'),('待取得目标版本','缺少对应版本或档次，其他 Lite/Free 不代替它。'),('暂缓使用','已有兼容或任务安排上的暂缓决定。')])+'''</ul></section><section id="sources"><h2>来源与边界</h2><p>公开页保留重新整理的说明及作者公开链接，不提供社区聊天归档、成员资料、私人场景、第三方整包或本机原始日志。外链内容、版本及可用性可能变化，应以作者当前说明为准。</p><p>条目发现渠道不等于发行授权。需要付费、账号或许可的资源，请从作者规定的渠道取得。</p></section><section id="privacy"><h2>阅读与隐私</h2><p>搜索在浏览器本地进行。收藏和阅读配色仅存于当前浏览器，可通过浏览器设置清除；没有账号、广告追踪或数据分析脚本。GitHub Pages 提供静态托管，网络请求由托管平台处理。</p></section><section id="feedback"><h2>发现不准确的地方</h2><p>欢迎通过 <a href="https://github.com/Lin-Phoeo/kks-kb/issues">GitHub Issue</a> 提交具体条目、版本、复现步骤或作者来源。不要附带账号凭据和私人文件。</p><p>界面结构参考了 <a href="https://www.stylekit.top/zh/styles">StyleKit</a> 的阅读型设计、<a href="https://motionsites.org/style">MotionSites</a> 的分类发现，以及 <a href="https://uidesigndaily.com/">UI Design Daily</a> 的信息组织；未复制其素材或模板。</p></section></article></div>'''
    return shell('关于资料库',body,'about/','about','了解资料库的内容、状态含义、来源边界与隐私。')

def main():
    parser=argparse.ArgumentParser();parser.add_argument('--output',type=Path,default=ROOT/'_site');parser.add_argument('--data',type=Path,default=SOURCE/'data/catalog.json');args=parser.parse_args()
    output=args.output.resolve();input_file=args.data;payload=json.loads(input_file.read_text('utf-8-sig'));records=payload['records']
    seen=set()
    for r in records:
        r['slug']=slug_for(r)
        if r['slug'] in seen:raise ValueError('Duplicate slug '+r['slug'])
        seen.add(r['slug']);r.setdefault('summary','');r.setdefault('category','其他资料');r.setdefault('scope','reference');r.setdefault('status','unverified');r.setdefault('author','');r.setdefault('version','')
    records.sort(key=lambda r:(r['scope']!='studio',r['status']!='verified',r['category'],r['name'].casefold()))
    output.mkdir(parents=True,exist_ok=True);(output/'assets').mkdir(exist_ok=True);shutil.copytree(SOURCE/'assets',output/'assets',dirs_exist_ok=True)
    def write(route,text):
        p=output/route;p.parent.mkdir(parents=True,exist_ok=True);p.write_text(text,encoding='utf-8')
    write('index.html',home(records));write('catalog/index.html',catalogue(records));write('guide/index.html',guide());write('progress/index.html',progress(records,payload.get('selected',{})));write('about/index.html',about())
    for r in records:write('plugins/'+r['slug']+'/index.html',plugin(r,records))
    not_found=shell('没有找到页面','<section class="page-head"><h1>这个地址暂时没有内容</h1><p>资料可能已经调整位置。回到目录，按插件名称重新查找。</p><p><a class="btn" href="/kks-kb/catalog/">打开资料目录</a></p></section>')
    # Pages serves this shell at any missing depth; its local assets and navigation must use the project root.
    not_found=re.sub(r'(href|src)="(?!https:|/|#)([^"]*)"',lambda m:m[1]+'="/kks-kb/'+('' if m[2]=='./' else m[2])+'"',not_found)
    write('404.html',not_found)
    payload['records']=records;write('data/catalog.json',json.dumps(payload,ensure_ascii=False,indent=2)+'\n');write('.nojekyll','')
    urls=['','catalog/','guide/','progress/','about/']+['plugins/'+r['slug']+'/' for r in records]
    write('sitemap.xml','<?xml version="1.0" encoding="UTF-8"?><urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">'+''.join(f'<url><loc>{ORIGIN+u}</loc><lastmod>{payload.get("updated","2026-12-01")}</lastmod></url>' for u in urls)+'</urlset>')
    write('robots.txt','User-agent: *\nAllow: /\nSitemap: '+ORIGIN+'sitemap.xml\n')
    print(json.dumps({'records':len(records),'pages':len(urls)+1,'output':str(output)},ensure_ascii=False))

if __name__=='__main__':main()
