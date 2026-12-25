// Whole-channel downloads: a button in the channel header opens a panel that lists every video of the channel.
// Omni does the listing, remembers what was downloaded and runs the queue; this file only shows and picks.
(() => {
  const BUTTON = 'omni-channel-control', PANEL = 'omni-channel-panel';
  const HEADERS = ['yt-page-header-renderer yt-flexible-actions-view-model', '#page-header yt-flexible-actions-view-model', 'ytd-c4-tabbed-header-renderer #buttons', 'yt-page-header-renderer', '#channel-header'];
  const TABS = [['videos', '影片'], ['shorts', 'Shorts'], ['streams', '直播']];
  const BLOCKED = { live: '直播中', upcoming: '未開始', members: '會員限定' };
  const CHUNK = 120, MAX_START = 10000;
  let dispose, observer, mountTimer;
  const channelOf = url => { const u = new URL(url); return u.hostname === 'www.youtube.com' ? u.pathname.match(/^\/(@[^/]+|channel\/UC[\w-]{22}|c\/[^/]+|user\/[^/]+)(?:\/|$)/)?.[1] : undefined; };
  const el = (tag, className, text) => { const n = document.createElement(tag); if (className) n.className = className; if (text !== undefined) n.textContent = text; return n; };
  const clock = s => { if (!s) return ''; s = Math.round(s); const h = Math.floor(s / 3600), m = Math.floor(s / 60) % 60, r = String(s % 60).padStart(2, '0'); return h ? `${h}:${String(m).padStart(2, '0')}:${r}` : `${m}:${r}`; };

  const CSS = `:host{all:initial;position:fixed!important;inset:0!important;margin:0!important;padding:0!important;border:0!important;width:100vw!important;height:100vh!important;max-width:none!important;max-height:none!important;background:#0009!important;color-scheme:dark}
*{box-sizing:border-box}[hidden]{display:none!important}
.box{position:absolute;inset:24px;max-width:1240px;margin:auto;display:flex;flex-direction:column;background:#18222d;color:#edf2ff;border:1px solid #40516b;border-radius:12px;font:14px/1.5 Roboto,"Noto Sans TC","Microsoft JhengHei",sans-serif;overflow:hidden}
header,.tools,.batch,footer{display:flex;align-items:center;gap:8px;flex-wrap:wrap;padding:12px 18px}
header{padding-bottom:4px}h2{font-size:19px;font-weight:600;margin:0;min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.gap{flex:1}.dim{color:#91a5c2}.version{font-size:12px;color:#91a5c2;white-space:nowrap}
button{font:inherit;color:inherit;background:#222f40;border:1px solid #34465b;border-radius:8px;padding:7px 13px;cursor:pointer;white-space:nowrap}
button:hover{background:#2b3b5b}button:focus-visible,input:focus-visible,.card:focus-visible{outline:2px solid #8c9eff;outline-offset:2px}
button[aria-selected=true],button[aria-pressed=true]{background:#34487a;border-color:#8c9eff}
button.go{background:#4f63d9;border-color:#4f63d9;color:#fff;font-weight:600;padding:9px 20px}button.go:hover{background:#5d71e6}button:disabled{opacity:.5;cursor:default}
input{font:inherit;color:inherit;background:#111923;border:1px solid #34465b;border-radius:8px;width:78px;padding:6px 8px}
.status{padding:0 18px 10px;margin:0;color:#91a5c2;overflow-wrap:anywhere}.status[data-kind=error]{color:#ff9aa8}.status[data-kind=ok]{color:#6fd6a0}
.batch{margin:0 18px 10px;padding:10px 12px;background:#111923;border:1px solid #34465b;border-radius:8px}.batch p{margin:0;flex-basis:100%;overflow-wrap:anywhere}.batch .why{color:#e9b65c}.batch progress{flex:1;min-width:120px;accent-color:#6eabf2}
.list{flex:1;overflow-y:auto;overscroll-behavior:contain;padding:4px 18px 18px;border-top:1px solid #34465b}
.grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(190px,1fr));gap:14px;padding-top:14px}
.card{cursor:pointer;border-radius:8px;user-select:none}.pic{position:relative;aspect-ratio:16/9;background:#111923;border-radius:8px;overflow:hidden;border:2px solid transparent}
.card[aria-checked=true] .pic{border-color:#8c9eff}.pic img{width:100%;height:100%;object-fit:cover;display:block}
.tick{position:absolute;left:6px;top:6px;width:22px;height:22px;border-radius:5px;background:#111923d9;border:2px solid #edf2ff;display:grid;place-items:center;font:700 14px/1 sans-serif}
.card[aria-checked=true] .tick{background:#4f63d9}.card[aria-checked=true] .tick::after{content:"✓"}
.mark{position:absolute;right:6px;top:6px;padding:2px 7px;border-radius:5px;font-size:12px;background:#168245;color:#fff}.mark[data-state=queue]{background:#2f5fa8}.mark[data-state=failed]{background:#a33648}.mark[data-state=block]{background:#8d5b0d}
.time{position:absolute;right:6px;bottom:6px;padding:1px 6px;border-radius:4px;background:#000c;font-size:12px}
.name{margin:6px 2px 0;display:-webkit-box;-webkit-line-clamp:2;-webkit-box-orient:vertical;overflow:hidden;overflow-wrap:anywhere}
.card.had .pic img{opacity:.45}.empty{padding:48px 0;text-align:center;color:#91a5c2}
footer{border-top:1px solid #34465b}.where{min-width:0;flex:1;overflow-wrap:anywhere}
@media(max-width:700px){.box{inset:8px}.grid{grid-template-columns:repeat(auto-fill,minmax(140px,1fr))}}`;

  function openPanel(url) {
    document.getElementById(PANEL)?.remove();
    const host = el('div'); host.id = PANEL; host.setAttribute('popover', 'manual');
    const root = host.attachShadow({ mode: 'open' });
    root.innerHTML = `<style>${CSS}</style><div class="box" role="dialog" aria-modal="true" aria-label="下載整個頻道">
<header><h2>正在讀取頻道…</h2><span class="gap"></span><span class="version"></span><button class="reload" type="button">重新讀取</button><button class="close" type="button" aria-label="關閉">✕</button></header>
<div class="tools"><div class="tabs" role="tablist" style="display:flex;gap:8px"></div></div>
<div class="tools"><button class="all" type="button">全選（跳過已下載）</button><button class="none" type="button">全不選</button><span class="dim">第</span><input class="from" type="number" min="1" aria-label="由第幾條"><span class="dim">至</span><input class="to" type="number" min="1" aria-label="至第幾條"><span class="dim">條</span><button class="range" type="button">選取這段</button></div>
<p class="status" role="status"></p><div class="batch" hidden></div>
<div class="list"><div class="grid" role="group" aria-label="影片"></div><p class="empty" hidden></p><div class="more" style="height:1px"></div></div>
<footer><span class="where dim"></span><button class="mode" data-mode="mp4" type="button">MP4</button><button class="mode" data-mode="mp3" type="button">MP3</button><button class="go" type="button"></button></footer></div>`;
    const $ = s => root.querySelector(s);
    const grid = $('.grid'), status = $('.status'), list = $('.list'), batchBox = $('.batch'), go = $('.go');
    const tabs = new Map(TABS.map(([key, label]) => [key, { key, label, items: [], count: 0, done: false, error: null, all: false }]));
    let tab = tabs.get(new URL(url).pathname.match(/\/(shorts|streams)\/?$/)?.[1] || 'videos'), mode = 'mp4', listing = '', next = 0, reply, batch, alive = true, sending = false, shown = 0, anchor = -1, pollTimer, listed = false, requested = Promise.resolve();
    const picked = new Set(), byId = new Map(), cards = new Map(), retrying = new Set();
    const events = new AbortController();

    const say = (text, kind = '') => { status.textContent = text; status.dataset.kind = kind; };
    // One request at a time, so a click never overtakes a listing that is still on its way.
    const ask = (query, requestId) => {
      const run = async () => {
        if (!chrome.runtime?.id) throw new Error('擴充功能已更新，請重新整理 YouTube 頁面');
        let timer;
        try {
          const answer = await Promise.race([chrome.runtime.sendMessage({ type: 'channel', url, query, requestId }), new Promise((_, reject) => { timer = setTimeout(() => reject(new Error('Omni 沒有回應；請查看 Omni 是否正常運作')), 25000); })]);
          if (!answer?.ok) throw new Error(answer?.error || 'Omni 沒有回覆');
          return answer.channel;
        } finally { clearTimeout(timer); }
      };
      return requested = requested.catch(() => {}).then(run);
    };
    const have = item => item[mode] === 'done' || item[mode] === 'queue';
    const pickable = item => !have(item) && !item.block;

    function paint(item) {
      const card = cards.get(item.id); if (!card) return;
      card.setAttribute('aria-checked', picked.has(item.id)); card.classList.toggle('had', have(item));
      const mark = card.querySelector('.mark'), state = item[mode];
      mark.hidden = !state && !item.block; mark.dataset.state = state || 'block';
      mark.textContent = state ? { done: '已下載', queue: '已在清單', failed: '上次失敗' }[state] : BLOCKED[item.block] || '';
    }
    function addCards() {
      for (const item of tab.items.slice(shown, shown + CHUNK)) {
        const number = ++shown;
        const card = el('div', 'card'); card.setAttribute('role', 'checkbox'); card.tabIndex = 0; card.title = item.title; card.setAttribute('aria-label', `${number}. ${item.title}`);
        const pic = el('div', 'pic'), img = el('img'); img.loading = 'lazy'; img.alt = ''; img.src = `https://i.ytimg.com/vi/${item.id}/mqdefault.jpg`;
        pic.append(img, el('span', 'tick'), el('span', 'mark')); if (item.duration) pic.append(el('span', 'time', clock(item.duration)));
        card.append(pic, el('div', 'name', `${number}. ${item.title}`)); cards.set(item.id, card);
        const toggle = shift => {
          const index = number - 1, on = !picked.has(item.id);
          if (shift && anchor >= 0) for (const i of tab.items.slice(Math.min(anchor, index), Math.max(anchor, index) + 1)) { if (i === item || pickable(i)) { on ? picked.add(i.id) : picked.delete(i.id); paint(i); } }
          else { on ? picked.add(item.id) : picked.delete(item.id); paint(item); }
          if (!on) tab.all = false;
          anchor = index; totals();
        };
        card.addEventListener('click', e => { if (item[mode] === 'queue') say('這條影片已在 Omni 的下載清單'); else toggle(e.shiftKey); });
        card.addEventListener('keydown', e => { if (e.key === ' ' || e.key === 'Enter') { e.preventDefault(); card.click(); } });
        grid.append(card); paint(item);
      }
    }
    const fill = () => { while (shown < tab.items.length && list.scrollHeight - list.scrollTop - list.clientHeight < 900) addCards(); };
    function showTab(key) { tab = tabs.get(key); shown = 0; anchor = -1; cards.clear(); grid.replaceChildren(); list.scrollTop = 0; fill(); totals(); }
    function totals() {
      $('.tabs').replaceChildren(...[...tabs.values()].map(t => { const b = el('button', '', `${t.label} ${t.count}${t.done ? '' : '…'}`); b.type = 'button'; b.setAttribute('role', 'tab'); b.setAttribute('aria-selected', t === tab); b.addEventListener('click', () => showTab(t.key)); return b; }));
      root.querySelectorAll('.mode').forEach(b => b.setAttribute('aria-pressed', b.dataset.mode === mode));
      const n = picked.size; go.textContent = sending ? '正在加入…' : `下載 ${n} 條`; go.disabled = sending || !n;
      $('.where').textContent = reply ? `已選 ${n} 條，儲存到 ${mode === 'mp3' ? reply.mp3Directory : reply.mp4Directory}（可在 Omni 更改）` : '';
      const empty = $('.empty'); empty.hidden = !!tab.items.length || !tab.done; empty.textContent = tab.error ? '讀取失敗：' + tab.error : '這個頻道沒有' + tab.label;
    }
    function selectAll() { tab.all = true; for (const i of tab.items) if (pickable(i)) { picked.add(i.id); paint(i); } totals(); }

    function showBatch() {
      batchBox.hidden = !batch; if (!batch) return;
      const working = batch.active > 0, left = batch.active + batch.paused, line = el('p');
      line.textContent = left ? `${working ? '下載中' : '已暫停'}：完成 ${batch.done}／${batch.total}${batch.failed ? `，失敗 ${batch.failed}` : ''}${batch.current ? '。' + batch.current : ''}` : `上次下載：完成 ${batch.done}／${batch.total}${batch.failed ? `，失敗 ${batch.failed}` : ''}`;
      const bar = el('progress'); bar.max = batch.total; bar.value = batch.done + batch.failed; bar.setAttribute('aria-label', '下載進度');
      const parts = [line]; if (left) parts.push(bar);
      const action = (label, name) => { const b = el('button', '', label); b.type = 'button'; b.addEventListener('click', async () => { b.disabled = true; if (name === 'retry') for (const f of ['mp4', 'mp3']) for (const id of batch[f].failed) retrying.add(f + id); try { take(await ask({ action: name, from: -1 })); say(''); } catch (e) { say(e.message, 'error'); } schedule(); }); parts.push(b); };
      if (working) action('全部暫停', 'pause'); if (batch.paused) action(`繼續餘下 ${batch.paused} 條`, 'resume'); if (batch.failed) action(`重試失敗的 ${batch.failed} 條`, 'retry');
      if (batch.stopped) parts.push(el('p', 'why', batch.stopped));
      for (const f of batch.failures.slice(-3)) parts.push(el('p', 'why', `${f.title}：${f.error}`));
      batchBox.replaceChildren(...parts);
    }
    function take(answer) {
      if (!alive) return;
      reply = answer; $('.version').textContent = `擴充功能 ${chrome.runtime.getManifest().version} · Omni ${answer.appVersion}`;
      if (answer.name) $('h2').textContent = answer.name;
      for (const t of answer.tabs) Object.assign(tabs.get(t.tab), { count: t.count, done: t.done, error: t.error });
      if (answer.items.length || answer.next) {
        if (answer.listing !== listing) { listing = answer.listing; byId.clear(); picked.clear(); for (const t of tabs.values()) t.items = []; showTab(tab.key); }
        next = answer.next;
        for (const item of answer.items) { const t = tabs.get(item.tab); if (!t || byId.has(item.id)) continue; byId.set(item.id, item); t.items.push(item); if (t.all && pickable(item)) picked.add(item.id); }
      }
      batch = answer.batch;
      if (batch) for (const format of ['mp4', 'mp3']) {
        const mark = (id, state) => { const i = byId.get(id); if (i && i[format] !== state) { i[format] = state; paint(i); } };
        const failed = new Set(batch[format].failed);
        for (const id of batch[format].done) mark(id, 'done');
        for (const id of failed) if (byId.get(id)?.[format] !== 'done') mark(id, 'failed');
        for (const key of [...retrying]) if (key.startsWith(format) && !failed.has(key.slice(3))) { retrying.delete(key); if (byId.get(key.slice(3))?.[format] === 'failed') mark(key.slice(3), 'queue'); }
      }
      showBatch(); fill(); totals();
    }
    const known = () => [...tabs.values()].reduce((n, t) => n + t.count, 0);
    function schedule() {
      clearTimeout(pollTimer); if (!alive) return;
      const reading = !listed; if (!reading && !(batch && batch.active)) return;
      pollTimer = setTimeout(poll, reading ? (reply && next < known() ? 0 : 1200) : 5000);
    }
    async function poll(refresh = false) {
      if (!alive) return;
      if (document.hidden && listed) return schedule();
      try {
        const reading = !listed; take(await ask(reading ? { action: 'list', listing, from: next, refresh } : { action: 'list', from: -1 }));
        if (reading) {
          const all = [...tabs.values()]; listed = all.every(t => t.done) && next >= known();
          const errors = all.filter(t => t.error).map(t => `${t.label}：${t.error}`);
          if (errors.length) say('部分影片未能讀取。' + errors.join('　'), 'error');
          else say(listed ? `已讀取整個頻道，共 ${byId.size} 條` : `正在讀取頻道，已找到 ${byId.size} 條…`);
        }
        schedule();
      } catch (e) { if (alive) { say(e.message, 'error'); if (!reply) $('h2').textContent = '未能讀取頻道'; } }
    }
    function reload() { listed = false; listing = ''; next = 0; for (const t of tabs.values()) t.all = false; say('正在讀取頻道…'); clearTimeout(pollTimer); poll(true); }

    async function start() {
      if (sending || !picked.size) return;
      const ids = [...picked]; if (ids.length > MAX_START) return say(`一次最多加入 ${MAX_START} 條，請分批選取`, 'error');
      sending = true; totals(); const requestId = crypto.randomUUID(), format = mode;
      try {
        const again = ids.filter(id => byId.get(id)?.[format] === 'done');
        const answer = await ask({ action: 'start', format, ids, again, from: -1 }, requestId); if (!alive) return;
        for (const id of ids) { const i = byId.get(id); if (i) i[format] = 'queue'; }
        picked.clear(); for (const t of tabs.values()) t.all = false; for (const id of ids) paint(byId.get(id));
        take(answer); say(`已加入 Omni：${answer.added} 條${answer.skipped ? `，跳過 ${answer.skipped} 條（已下載或已在清單）` : ''}。可以關閉這個面板，Omni 會繼續下載`, 'ok');
      } catch (e) { say(e.message, 'error'); }
      sending = false; if (alive) { totals(); schedule(); }
    }
    const close = () => { alive = false; clearTimeout(pollTimer); events.abort(); host.remove(); closePanel = null; };

    $('.close').addEventListener('click', close); $('.reload').addEventListener('click', reload); go.addEventListener('click', start);
    $('.all').addEventListener('click', selectAll);
    $('.none').addEventListener('click', () => { tab.all = false; for (const i of tab.items) if (picked.delete(i.id)) paint(i); totals(); });
    $('.range').addEventListener('click', () => {
      const a = Number($('.from').value), b = Number($('.to').value);
      if (!Number.isInteger(a) || !Number.isInteger(b) || a < 1 || b < a) return say('請輸入有效範圍，例如 1 至 50', 'error');
      const part = tab.items.slice(a - 1, b), wanted = part.filter(pickable); for (const i of wanted) { picked.add(i.id); paint(i); }
      say(`已選取第 ${a} 至 ${Math.min(b, tab.items.length)} 條${part.length > wanted.length ? `，跳過 ${part.length - wanted.length} 條` : ''}`); totals();
    });
    root.querySelectorAll('.mode').forEach(b => b.addEventListener('click', () => {
      if (mode === b.dataset.mode) return; mode = b.dataset.mode; chrome.storage?.local.set({ channelMode: mode });
      // Downloaded marks are per format: drop what the new format already has.
      for (const i of byId.values()) { if (have(i)) picked.delete(i.id); else if (tabs.get(i.tab).all && pickable(i)) picked.add(i.id); paint(i); } totals();
    }));
    list.addEventListener('scroll', fill, { passive: true }); window.addEventListener('resize', fill, { signal: events.signal });
    host.addEventListener('click', e => { if (e.composedPath()[0] === host) close(); });
    // YouTube's keyboard shortcuts must not react to typing in the panel.
    for (const type of ['keydown', 'keyup', 'keypress']) host.addEventListener(type, e => { e.stopPropagation(); if (type === 'keydown' && e.key === 'Escape') close(); });
    document.addEventListener('visibilitychange', () => { if (!document.hidden) schedule(); }, { signal: events.signal });

    document.documentElement.append(host); host.showPopover?.(); $('.close').focus(); totals(); say('正在讀取頻道…');
    (async () => { const saved = await chrome.storage?.local.get('channelMode').catch(() => null); if (saved?.channelMode === 'mp3') mode = 'mp3'; totals(); poll(); })();
    return close;
  }
  let closePanel;

  function mount() {
    const channel = channelOf(location.href); if (!channel) { dispose?.(); return; }
    const current = document.getElementById(BUTTON); if (current?.isConnected && current.dataset.channel === channel) return;
    dispose?.(); current?.remove();
    const header = HEADERS.map(s => document.querySelector(s)).find(n => n?.getClientRects().length); if (!header) return;
    const root = el('div'); root.id = BUTTON; root.dataset.channel = channel; const shadow = root.attachShadow({ mode: 'open' });
    shadow.innerHTML = `<style>:host{display:inline-flex;vertical-align:middle;margin:0 8px}button{all:unset;box-sizing:border-box;display:inline-flex;align-items:center;height:36px;padding:0 16px;border-radius:18px;background:var(--yt-spec-badge-chip-background,#303030);color:var(--yt-spec-text-primary,#f1f1f1);font:500 14px/1.2 Roboto,"Noto Sans TC",sans-serif;white-space:nowrap;cursor:pointer}button:hover{filter:brightness(1.2)}button:focus-visible{outline:2px solid #8c9eff;outline-offset:2px}</style><button type="button" aria-haspopup="dialog">↓ 下載頻道</button>`;
    shadow.querySelector('button').addEventListener('click', e => { e.preventDefault(); e.stopPropagation(); closePanel?.(); closePanel = openPanel(location.href); });
    header.append(root);
    dispose = () => { root.remove(); dispose = null; };
  }
  function navigate() {
    clearTimeout(mountTimer); observer?.disconnect(); observer = null;
    if (!channelOf(location.href)) { closePanel?.(); dispose?.(); return; }
    mount();
    // The header arrives late and YouTube may replace it.
    observer = new MutationObserver(() => { if (!document.getElementById(BUTTON)?.isConnected) { clearTimeout(mountTimer); mountTimer = setTimeout(mount, 150); } });
    observer.observe(document.querySelector('ytd-app') || document.body, { childList: true, subtree: true });
  }
  window.addEventListener('yt-navigate-start', () => closePanel?.()); window.addEventListener('yt-navigate-finish', navigate); window.addEventListener('popstate', navigate); navigate();
})();
