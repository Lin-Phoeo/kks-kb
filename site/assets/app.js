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
    if (e.key === '/' && !e.ctrlKey && !e.metaKey && !/INPUT|TEXTAREA|SELECT/.test(document.activeElement.tagName)) { const s = $('#catalog-search') || $('#home-search'); if (s) { e.preventDefault(); s.focus(); } }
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
})();
