(() => {
  'use strict';
  const $ = (s, r = document) => r.querySelector(s);
  const $$ = (s, r = document) => [...r.querySelectorAll(s)];
  const savedKey = 'kks-public-guide:saved:v1';
  let saved = new Set();
  try { const a = JSON.parse(localStorage.getItem(savedKey) || '[]'); if (Array.isArray(a)) saved = new Set(a.filter(x => typeof x === 'string')); } catch {}
  let timer;
  function notify(message) { const el = $('#toast'); if (!el) return; el.textContent = message; el.hidden = false; clearTimeout(timer); timer = setTimeout(() => { el.hidden = true; }, 2600); }
  function syncSaved() { $$('[data-save]').forEach(b => { const on = saved.has(b.dataset.save); b.setAttribute('aria-pressed', String(on)); b.setAttribute('aria-label', `${on ? '取消收藏' : '收藏'} ${b.dataset.name || ''}`); const t = b.querySelector('[data-save-label]'); if (t) t.textContent = on ? '已收藏' : '收藏'; }); }
  document.addEventListener('click', e => {
    const b = e.target.closest('[data-save]'); if (!b) return;
    const rowIndex = catalogue ? [...catalogue.children].indexOf(b.closest('li')) : -1;
    const id = b.dataset.save; if (saved.has(id)) saved.delete(id); else saved.add(id);
    try { localStorage.setItem(savedKey, JSON.stringify([...saved])); notify(saved.has(id) ? '已收藏，可在目录中查看' : '已取消收藏'); } catch { notify('本次已更新收藏；浏览器未允许保存到下次访问'); }
    syncSaved();
    if (catalogue && state.saved) {
      apply(false);
      const next = catalogue.children[Math.min(Math.max(rowIndex, 0), catalogue.children.length - 1)];
      (next?.querySelector('[data-save]') || $('#empty-state [data-reset]'))?.focus();
    }
  });
  syncSaved();
  const menu = $('#menu-button'), nav = $('#site-nav');
  menu?.addEventListener('click', () => { const open = menu.getAttribute('aria-expanded') !== 'true'; menu.setAttribute('aria-expanded', String(open)); nav.classList.toggle('open', open); });
  document.addEventListener('keydown', e => {
    if (e.key === 'Escape') { menu?.setAttribute('aria-expanded', 'false'); nav?.classList.remove('open'); }
    if (e.key === '/' && !document.querySelector('dialog[open]') && !e.ctrlKey && !e.metaKey && !/INPUT|TEXTAREA|SELECT/.test(document.activeElement.tagName)) { const s = $('#catalog-search') || $('#home-search'); if (s) { e.preventDefault(); s.focus(); } }
  });
  const theme = $('#theme-button');
  theme?.addEventListener('click', () => { const dark = document.documentElement.dataset.theme !== 'dark'; document.documentElement.dataset.theme = dark ? 'dark' : 'light'; theme.setAttribute('aria-label', dark ? '切换为浅色阅读' : '切换为深色阅读'); try { localStorage.setItem('kks-public-guide:theme', dark ? 'dark' : 'light'); } catch {} });
  $('#share-button')?.addEventListener('click', async () => {
    try { await navigator.clipboard.writeText(location.href); notify('已复制本页链接'); } catch { notify('可从浏览器地址栏复制本页链接'); }
  });
  const catalogue = $('#catalog-list');
  const filterPanel = $('#filters'), filterToggle = $('#filter-toggle');
  filterToggle?.addEventListener('click', () => { const on = filterToggle.getAttribute('aria-expanded') !== 'true'; filterToggle.setAttribute('aria-expanded', String(on)); filterPanel.classList.toggle('open', on); });
  let data = [], view = [], limit = 40;
  const norm = s => String(s || '').normalize('NFKC').toLocaleLowerCase().replace(/[\s_\-/]+/g, ' ').trim();
  const state = { q: '', category: '', scope: '', status: '', saved: false, sort: 'recommended' };
  const statusNames = { verified: '指定操作已实测', installed: '已有安装记录', available: '有公开来源', unverified: '待核实', missing: '待取得目标版本', deferred: '暂缓使用' };
  const scopeNames = { studio: 'Studio', maker: 'Maker', game: '主游戏', tool: '外部工具', reference: '参考资料' };
  function fromURL() { const p = new URLSearchParams(location.search); state.q = p.get('q') || ''; state.category = p.get('category') || ''; state.scope = p.get('scope') || ''; state.status = p.get('status') || ''; state.saved = p.get('saved') === '1'; state.sort = p.get('sort') || 'recommended'; }
  function syncControls() { $('#catalog-search').value = state.q; $('#scope-filter').value = state.scope; $('#status-filter').value = state.status; $('#saved-filter').checked = state.saved; $('#sort').value = state.sort; $$('[data-category]').forEach(a => { const on = a.dataset.category === state.category; a.classList.toggle('active', on); if (on) a.setAttribute('aria-current', 'true'); else a.removeAttribute('aria-current'); }); $('#clear-search').hidden = !state.q; }
  function updateURL(mode) { const p = new URLSearchParams(); if (state.q) p.set('q', state.q); if (state.category) p.set('category', state.category); if (state.scope) p.set('scope', state.scope); if (state.status) p.set('status', state.status); if (state.saved) p.set('saved', '1'); if (state.sort !== 'recommended') p.set('sort', state.sort); const url = location.pathname + (p.size ? '?' + p.toString() : ''); if (url !== location.pathname + location.search) history[mode === 'push' ? 'pushState' : 'replaceState'](null, '', url); }
  function iconBookmark() { const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); svg.setAttribute('viewBox', '0 0 24 24'); svg.setAttribute('class', 'icon'); svg.setAttribute('aria-hidden', 'true'); const path = document.createElementNS(svg.namespaceURI, 'path'); path.setAttribute('d', 'M6 3h12v18l-6-4-6 4z'); svg.append(path); return svg; }
  function row(r) {
    const li = document.createElement('li'); li.className = 'tool-row'; const main = document.createElement('div'); const h = document.createElement('h3'); const a = document.createElement('a'); a.href = `../plugins/${r.slug}/`; a.textContent = r.name; h.append(a); const p = document.createElement('p'); p.textContent = r.summary; const meta = document.createElement('div'); meta.className = 'tool-meta';
    for (const text of [r.category, scopeNames[r.scope] || r.scope, r.author && `作者 ${r.author}`]) { if (!text) continue; const s = document.createElement('span'); s.textContent = text; meta.append(s); }
    const badge = document.createElement('span'); badge.className = 'badge ' + r.status; badge.textContent = statusNames[r.status] || '查看详情'; meta.append(badge); main.append(h, p, meta);
    const b = document.createElement('button'); b.type = 'button'; b.className = 'save-button'; b.dataset.save = r.slug; b.dataset.name = r.name; b.append(iconBookmark()); li.append(main, b); return li;
  }
  function apply(url = true) {
    if (!catalogue || !data.length) return;
    const terms = norm(state.q).split(' ').filter(Boolean); const compact = norm(state.q).replace(/ /g, '');
    view = data.filter(r => (!state.category || r.category === state.category) && (!state.scope || r.scope === state.scope) && (!state.status || r.status === state.status) && (!state.saved || saved.has(r.slug)) && (!terms.length || terms.every(t => r.search.includes(t)) || r.search.replace(/ /g, '').includes(compact)));
    if (state.sort === 'name') view.sort((a, b) => a.name.localeCompare(b.name, 'zh-CN', { numeric: true, sensitivity: 'base' }));
    else if (state.sort === 'updated') view.sort((a, b) => (b.updated || '').localeCompare(a.updated || '') || a.rank - b.rank);
    else view.sort((a, b) => a.rank - b.rank);
    catalogue.replaceChildren(...view.slice(0, limit).map(row)); syncSaved(); syncControls();
    $('#result-count').textContent = `${view.length} 项${state.q ? ` · “${state.q}”` : ''}`;
    $('#empty-state').hidden = view.length !== 0; $('#load-more').hidden = view.length <= limit;
    $('#result-end').hidden = view.length === 0 || view.length > limit; $('#result-end').textContent = `已显示全部 ${view.length} 项`;
    const labels = [state.category, scopeNames[state.scope], statusNames[state.status], state.saved ? '仅收藏' : ''].filter(Boolean); $('#filter-summary').textContent = labels.length ? labels.join(' / ') : '全部分类与适用范围';
    if (url) updateURL(url);
  }
  if (catalogue) {
    try { data = JSON.parse($('#catalog-data').textContent).map((r, i) => ({ ...r, search: norm([r.name, r.summary, r.author, r.category, ...(r.tags || [])].join(' ')), rank: (r.status === 'verified' ? 0 : 1000) + (r.scope === 'studio' ? 0 : 300) + i })); } catch { $('#result-count').textContent = '搜索暂不可用，下方条目仍可直接阅读'; }
    fromURL(); apply(false);
    let pending;
    $('#catalog-search').addEventListener('input', e => { clearTimeout(pending); pending = setTimeout(() => { state.q = e.target.value; limit = 40; apply(); }, 100); });
    $('#catalog-form').addEventListener('submit', e => { e.preventDefault(); state.q = $('#catalog-search').value; limit = 40; apply(); });
    $('#clear-search').addEventListener('click', () => { state.q = ''; limit = 40; apply(); $('#catalog-search').focus(); });
    $$('[data-category]').forEach(a => a.addEventListener('click', e => { if (e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return; e.preventDefault(); state.category = a.dataset.category; limit = 40; apply('push'); }));
    for (const [id, key] of [['scope-filter', 'scope'], ['status-filter', 'status'], ['sort', 'sort']]) $( '#' + id).addEventListener('change', e => { state[key] = e.target.value; limit = 40; apply('push'); });
    $('#saved-filter').addEventListener('change', e => { state.saved = e.target.checked; limit = 40; apply('push'); });
    $$('[data-reset]').forEach(b => b.addEventListener('click', () => { Object.assign(state, {q:'',category:'',scope:'',status:'',saved:false,sort:'recommended'}); limit = 40; apply('push'); }));
    $('#load-more').addEventListener('click', () => { const old = limit; limit += 40; apply(false); const link = catalogue.children[old]?.querySelector('a'); link?.focus(); });
    window.addEventListener('popstate', () => { fromURL(); limit = 40; apply(false); });
  }
  if ($('.reading-toc') && 'IntersectionObserver' in window) {
    const obs = new IntersectionObserver(entries => { for (const e of entries) if (e.isIntersecting) { $$('.reading-toc a').forEach(a => a.classList.toggle('active', a.hash === '#' + e.target.id)); } }, {rootMargin:'-90px 0px -65% 0px'});
    $$('.prose section[id]').forEach(el => obs.observe(el));
  }

  // One reviewed data source drives both the chronological record and the notice.
  const roundList = $('#round-list');
  if (roundList) {
    const rounds = $$('.round-entry', roundList);
    const controls = {q:$('#round-search'), phase:$('#round-phase'), status:$('#round-status'), order:$('#round-order')};
    const state = {q:'',phase:'',status:'',order:'newest'};
    const text = new Map(rounds.map(r => [r, norm(r.textContent)]));
    function readRoundURL() { const p = new URLSearchParams(location.search); for (const k of Object.keys(state)) state[k] = p.get(k) || (k === 'order' ? 'newest' : ''); }
    function applyRounds(write=false) {
      for (const k of Object.keys(state)) controls[k].value = state[k];
      const tokens = norm(state.q).split(' ').filter(Boolean);
      const sorted = [...rounds].sort((a,b) => (a.dataset.date.localeCompare(b.dataset.date) || a.dataset.start.localeCompare(b.dataset.start) || Number(a.dataset.sequence)-Number(b.dataset.sequence)) * (state.order === 'oldest' ? 1 : -1));
      let count=0;
      for (const r of sorted) {
        r.hidden = !!((state.phase && r.dataset.phase !== state.phase) || (state.status && r.dataset.status !== state.status) || !tokens.every(t => text.get(r).includes(t)));
        if (!r.hidden) count++;
        roundList.append(r);
      }
      $('#round-count').textContent = `${count} / ${rounds.length} 轮记录`;
      $('#round-empty').hidden = count !== 0;
      if (write) {
        const p = new URLSearchParams(); for (const [k,v] of Object.entries(state)) if (v && !(k === 'order' && v === 'newest')) p.set(k,v);
        const url=location.pathname+(p.size?'?'+p.toString():'');
        if (url !== location.pathname+location.search+location.hash) history[write === 'push'?'pushState':'replaceState'](null,'',url);
      }
    }
    function revealRound() {
      if (!location.hash.startsWith('#round-')) return;
      const id=decodeURIComponent(location.hash.slice(1)); const target=rounds.find(r=>r.id===id); if (!target) return;
      if (target.hidden) { state.phase='';state.status='';state.q='';applyRounds();$('#round-hash-note').hidden=false; }
      target.querySelector('details').open=true;
      requestAnimationFrame(()=>target.scrollIntoView({block:'start',behavior:'auto'}));
    }
    function resetRounds() { Object.assign(state,{q:'',phase:'',status:'',order:'newest'});applyRounds('push'); }
    readRoundURL();applyRounds();revealRound();
    controls.q.addEventListener('input',()=>{state.q=controls.q.value;applyRounds('replace');});
    for (const k of ['phase','status','order']) controls[k].addEventListener('change',()=>{state[k]=controls[k].value;applyRounds('push');});
    $('#round-reset').addEventListener('click',resetRounds);$$('[data-round-reset]').forEach(b=>b.addEventListener('click',resetRounds));
    $$('[data-phase-jump]').forEach(a=>a.addEventListener('click',e=>{if(e.ctrlKey||e.metaKey||e.shiftKey||e.altKey)return;e.preventDefault();state.phase=a.dataset.phaseJump;state.status='';state.q='';applyRounds('push');$('#rounds-heading').scrollIntoView({block:'start'});}));
    $('#from-start')?.addEventListener('click',e=>{if(e.ctrlKey||e.metaKey||e.shiftKey||e.altKey)return;e.preventDefault();Object.assign(state,{q:'',phase:'',status:'',order:'oldest'});applyRounds('push');history.replaceState(null,'',location.pathname+location.search+e.currentTarget.hash);revealRound();});
    window.addEventListener('popstate',()=>{readRoundURL();applyRounds();revealRound();});window.addEventListener('hashchange',revealRound);
  }

  const announcement=$('#site-announcement');
  if (announcement && typeof announcement.showModal === 'function') {
    const key='kks-public-guide:notices-seen:v1';
    const memorySeen=new Set();let current=announcement.dataset.version;let revision=Number(announcement.dataset.revision);let openedVersion=null;let opener=null;let busy=false;let queued=null;let autoEnabled=true;
    let destination=new URL(announcement.dataset.progressUrl,location.href);let lastCheck=0;
    function seen() {
      try { const values=JSON.parse(localStorage.getItem(key)||'[]'); if(Array.isArray(values))for(const id of values)if(typeof id==='string')memorySeen.add(id); } catch {}
      return memorySeen.has(current);
    }
    function indicator() { const unread=!seen();$$('.notice-dot').forEach(d=>d.hidden=!unread);$$('[data-announcement-open]').forEach(b=>b.setAttribute('aria-label',unread?'查看最新进展公告，有新内容':'查看最新进展公告')); }
    function open(manual=false) {
      indicator();if(openedVersion || announcement.open || (!manual && (!autoEnabled || seen())))return;
      opener=document.activeElement;openedVersion=current;announcement.showModal();document.body.classList.add('announcement-open');
      $('#announcement-close').focus();
    }
    function acknowledge(version) {
      if(!version)return;
      memorySeen.add(version);
      try {localStorage.setItem(key,JSON.stringify([...memorySeen].slice(-80)));$('#announcement-storage').hidden=true;}catch{$('#announcement-storage').hidden=false;}
      indicator();
    }
    function closed() {
      const dismissed=openedVersion;openedVersion=null;acknowledge(dismissed);document.body.classList.remove('announcement-open');
      if(opener?.isConnected && typeof opener.focus==='function')opener.focus();
      if(queued){const next=queued;queued=null;install(next.a,next.revision);indicator();}
    }
    function dismiss() {acknowledge(openedVersion);announcement.close();}
    function install(a,nextRevision) {
      current=a.id;revision=nextRevision;announcement.dataset.version=a.id;announcement.dataset.revision=String(revision);announcement.dataset.published=a.published;
      $('#announcement-date').textContent=a.published+' · 最新进展';$('#announcement-title').textContent=a.title;$('#announcement-summary').textContent=a.summary;
      const list=$('#announcement-highlights');list.replaceChildren(...a.highlights.map(t=>{const li=document.createElement('li');li.textContent=t;return li;}));
      const href=new URL(destination.href);href.searchParams.set('update',a.id);href.hash='round-'+a.round_ids[0];$('#announcement-details').href=href.href;
    }
    function valid(a,rows) {
      const safe=s=>typeof s==='string' && s.trim().length>0 && s.length<=1000;
      return a && /^[a-z0-9]+(?:-[a-z0-9]+)*$/.test(a.id) && /^\d{4}-\d{2}-\d{2}$/.test(a.published) &&
        safe(a.title)&&safe(a.summary)&&Array.isArray(a.highlights)&&a.highlights.length>0&&a.highlights.length<=5&&a.highlights.every(safe)&&
        Array.isArray(a.round_ids)&&a.round_ids.length>0&&a.round_ids.length<=6&&a.round_ids.every(id=>/^[a-z0-9]+(?:-[a-z0-9]+)*$/.test(id)&&rows.some(r=>r&&r.id===id));
    }
    async function refresh(initial=false) {
      if(busy || document.visibilityState==='hidden' || (!initial && Date.now()-lastCheck<45000))return;
      busy=true;lastCheck=Date.now();const abort=new AbortController();const timeout=setTimeout(()=>abort.abort(),4000);
      try {
        const url=new URL(announcement.dataset.updatesUrl,location.href);
        if(url.origin!==location.origin)throw new Error('Unexpected updates origin');
        const response=await fetch(url,{cache:'no-store',credentials:'omit',signal:abort.signal});
        if(!response.ok)throw new Error('No public updates');
        const data=await response.json();
        if(data.schema==='kks-public-updates/v1' && data.announcement===null)autoEnabled=false;
        if(data.schema==='kks-public-updates/v1'&&Array.isArray(data.rounds)&&Array.isArray(data.announcement_history)&&valid(data.announcement,data.rounds)) {
          autoEnabled=true;
          const a=data.announcement;
          const history=data.announcement_history;const last=history[history.length-1];
          const newestRevision=Math.max(revision,queued?.revision || 0);
          const newestDate=queued?.a.published || announcement.dataset.published;
          if(a.id!==current && history.length>newestRevision && last?.id===a.id && last.published===a.published && a.published>=newestDate){
            if(openedVersion || announcement.open)queued={a,revision:history.length};else install(a,history.length);
          }
        }
      }catch{}finally{clearTimeout(timeout);busy=false;indicator();if(!announcement.open)open();}
    }
    $$('[data-announcement-open]').forEach(b=>{b.hidden=false;b.addEventListener('click',()=>open(true));});
    $('#announcement-close').addEventListener('click',dismiss);$('#announcement-dismiss').addEventListener('click',dismiss);
    $('#announcement-details').addEventListener('click',dismiss);announcement.addEventListener('close',closed);
    announcement.addEventListener('cancel',()=>acknowledge(openedVersion));
    announcement.addEventListener('keydown',e=>{
      if(e.key!=='Tab')return;
      const controls=$$('button:not([disabled]),a[href]',announcement).filter(el=>el.getClientRects().length);
      const first=controls[0],last=controls[controls.length-1];
      if(e.shiftKey && document.activeElement===first){e.preventDefault();last.focus();}
      else if(!e.shiftKey && document.activeElement===last){e.preventDefault();first.focus();}
    });
    announcement.addEventListener('click',e=>{const box=announcement.getBoundingClientRect();if(e.target===announcement && (e.clientX<box.left||e.clientX>box.right||e.clientY<box.top||e.clientY>box.bottom))dismiss();});
    window.addEventListener('storage',e=>{if(e.key===key){indicator();if(announcement.open && seen())announcement.close();}});
    let interval=setInterval(()=>refresh(),60000);
    document.addEventListener('visibilitychange',()=>{if(document.visibilityState==='visible')refresh();});window.addEventListener('focus',()=>refresh());
    window.addEventListener('pagehide',()=>clearInterval(interval));
    window.addEventListener('pageshow',e=>{if(e.persisted){clearInterval(interval);interval=setInterval(()=>refresh(),60000);refresh();}});
    indicator();refresh(true);
  }
})();
