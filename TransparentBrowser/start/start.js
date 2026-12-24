(() => {
  const host = window.chrome.webview, $ = id => document.getElementById(id);
  const send = (start, data) => host.postMessage({ start, ...data });
  const colors = { google: '#3b78e7', bing: '#0c7fa8', duckduckgo: '#d4512b', startpage: '#5a5fc7', yahoo: '#6412c9', brave: '#e0481f' };
  const color = text => `hsl(${[...text].reduce((h, c) => (h * 31 + c.charCodeAt(0)) % 360, 7)} 55% 40%)`;
  // Eigen, eenvoudige tekens in plaats van merklogo's.
  const icons = {
    web: '<circle cx="24" cy="24" r="18"/><ellipse cx="24" cy="24" rx="8" ry="18"/><path d="M6 24h36M9 15h30M9 33h30"/>',
    'www.youtube.com': '<rect x="4" y="10" width="40" height="28" rx="8" fill="#d92323" stroke="none"/><path d="m20 17 12 7-12 7z" fill="#fff" stroke="none"/>',
    'outlook.live.com': '<rect x="5" y="11" width="38" height="27" rx="4" fill="#1a6fc4" stroke="none"/><path d="m7 14 17 13 17-13" stroke="#fff"/>',
    'nl.wikipedia.org': '<path d="M24 12c-5-4-12-4-18-2v27c6-2 13-2 18 2 5-4 12-4 18-2V10c-6-2-13-2-18 2zM24 12v27"/>',
    'www.amazon.com.be': '<path d="M5 9h6l5 21h20l5-15H13"/><circle cx="19" cy="38" r="3"/><circle cx="33" cy="38" r="3"/>',
    plus: '<path d="M24 10v28M10 24h28"/>'
  };
  const icon = name => {
    const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
    svg.setAttribute('viewBox', '0 0 48 48'); svg.setAttribute('fill', 'none'); svg.setAttribute('stroke-width', '3');
    svg.setAttribute('stroke-linecap', 'round'); svg.setAttribute('stroke-linejoin', 'round'); svg.innerHTML = icons[name];
    return svg;
  };
  const el = (tag, props, ...children) => { const e = Object.assign(document.createElement(tag), props); e.append(...children); return e; };

  let state = { engines: [], links: [] }, waiting = null, selected = -1, asked = 0, typed = '';

  // ---- Zoekmachine ----
  const badge = (e, target = el('span', { className: 'badge' })) => {
    target.textContent = e ? e.name[0].toUpperCase() : '?'; target.style.background = e ? colors[e.id] || color(e.name) : '#51617a'; return target;
  };
  const menu = open => { $('menu').hidden = !open; $('pick').setAttribute('aria-expanded', open); if (!open) { waiting = null; $('ask').hidden = true; } };
  const showEngine = () => {
    const current = state.engines.find(e => e.id === state.engine);
    badge(current, $('badge')); $('name').textContent = current ? current.name : 'Kies zoekmachine';
    $('menu').querySelectorAll('button').forEach(b => b.remove());
    for (const e of state.engines) {
      const b = el('button', { type: 'button' }, badge(e), e.name);
      b.setAttribute('role', 'menuitemradio'); b.setAttribute('aria-checked', e.id === state.engine);
      b.onclick = () => { const q = waiting; send('engine', { id: e.id }); menu(false); if (q) send('search', { q }); else $('q').focus(); };
      $('menu').append(b);
    }
    const other = el('button', { type: 'button' }, el('span', { className: 'badge', textContent: '…' }), 'Andere…');
    other.firstChild.style.background = '#17407c';
    other.onclick = () => { const q = waiting; menu(false); send('custom', { q: q || '' }); };
    $('menu').append(other);
  };
  $('pick').onclick = () => menu($('menu').hidden);

  // ---- Zoeken ----
  const list = items => {
    const ul = $('list'); ul.replaceChildren(); selected = -1;
    const q = typed.trim().toLowerCase();
    for (const text of items) {
      const span = el('span');
      // Wat je zelf typte gewoon, de aanvulling vet.
      if (text.toLowerCase().startsWith(q)) span.append(text.slice(0, q.length), el('b', { textContent: text.slice(q.length) })); else span.textContent = text;
      const li = el('li', { onmousedown: e => { e.preventDefault(); search(text); } }, $('form').querySelector('.i').cloneNode(true), span);
      li.setAttribute('role', 'option'); li.dataset.text = text; ul.append(li);
    }
    ul.hidden = !items.length; $('form').querySelector('.field').classList.toggle('open', !!items.length);
  };
  const search = q => {
    q = q.trim(); if (!q) return;
    list([]);
    if (state.engine || state.isAddress?.test(q)) return send('search', { q });
    menu(true); waiting = q; $('ask').hidden = false; $('menu').querySelector('button').focus();
  };
  $('form').onsubmit = e => { e.preventDefault(); search(selected >= 0 ? $('list').children[selected].dataset.text : $('q').value); };
  let timer = 0;
  $('q').oninput = () => {
    typed = $('q').value; clearTimeout(timer);
    if (typed.trim().length < 2 || !state.engine || !state.suggest) return list([]);
    timer = setTimeout(() => send('suggest', { q: typed.trim(), n: ++asked }), 250);
  };
  $('q').onkeydown = e => {
    const items = [...$('list').children];
    if (e.key === 'Escape') list([]);
    if (!items.length || (e.key !== 'ArrowDown' && e.key !== 'ArrowUp')) return;
    e.preventDefault();
    selected = (selected + (e.key === 'ArrowDown' ? 1 : -1) + items.length + 1) % (items.length + 1);
    if (selected === items.length) selected = -1;
    items.forEach((li, i) => li.setAttribute('aria-selected', i === selected));
    $('q').value = selected < 0 ? typed : items[selected].dataset.text;
  };
  $('q').onblur = () => list([]);

  // ---- Tegels ----
  const showTiles = () => {
    const tile = (name, pic, click, remove) => {
      const t = el('div', { className: 'tile' }, el('button', { type: 'button', onclick: click, title: name }, pic, el('span', { textContent: name })));
      if (remove) { const d = el('button', { type: 'button', className: 'del', textContent: '×', title: `${name} verwijderen`, onclick: remove }); t.append(d); }
      return t;
    };
    $('tiles').replaceChildren(
      tile('Web', icon('web'), () => state.engine ? send('web') : menu(true)),
      ...state.links.map(l => {
        let h = ''; try { h = new URL(l.url).hostname; } catch { }
        const b = el('b', { textContent: l.name[0].toUpperCase() }); b.style.background = color(h);
        return tile(l.name, icons[h] ? icon(h) : b, () => send('open', { url: l.url }), () => send('unlink', { url: l.url }));
      }),
      tile('Snelle link', icon('plus'), () => { $('add').hidden = !$('add').hidden; if (!$('add').hidden) $('addName').focus(); }));
  };
  $('addCancel').onclick = () => { $('add').hidden = true; };
  $('add').onsubmit = e => {
    e.preventDefault();
    if (!$('addUrl').value.trim()) return $('addUrl').focus();
    send('link', { name: $('addName').value, url: $('addUrl').value }); $('add').reset(); $('add').hidden = true;
  };

  // ---- Privacy ----
  const showPanel = () => $('panel').replaceChildren(...[['adblock', 'Adblocker'], ['privacy', 'Privémodus'], ['vpn', 'VPN voor deze browser'], ['expert', 'Pro Mode: alles meelezen']].map(([id, name]) =>
    el('button', { type: 'button', onclick: () => send('toggle', { what: id }) }, name, el('em', { textContent: state[id] ? 'AAN' : 'UIT', className: state[id] ? 'on' : '' }))));
  $('privacy').onclick = () => { $('panel').hidden = !$('panel').hidden; $('privacy').setAttribute('aria-expanded', !$('panel').hidden); };

  // ---- Uiterlijk ----
  const backs = { foto: 'Bergmeer', freew3: 'FreeW3 donker', blauw: 'Blauw', donker: 'Donker', groen: 'Groen', zand: 'Zand', eigen: 'Eigen afbeelding' };
  const showLook = () => {
    const l = state.look; if (!l) return;
    const own = `url("eigen.jpg?${l.version}")`;
    document.body.className = l.background; document.body.style.backgroundImage = l.background === 'eigen' ? own : '';
    $('tiles').hidden = !l.links; document.querySelector('footer').hidden = !l.privacy;
    $('backs').replaceChildren(...Object.entries(backs).filter(([id]) => id !== 'eigen' || l.own).map(([id, name]) => {
      const b = el('button', { type: 'button', className: `back ${id}`, title: name, onclick: () => look('background', id) });
      if (id === 'eigen') b.style.backgroundImage = own;
      b.setAttribute('aria-label', name); b.setAttribute('aria-pressed', id === l.background); return b;
    }));
    $('lookLinks').checked = l.links; $('lookPrivacy').checked = l.privacy;
  };
  const look = (key, value) => send('look', { key, value });

  for (const [id, key] of [['lookLinks', 'links'], ['lookPrivacy', 'privacy']]) $(id).onchange = e => look(key, e.target.checked ? '1' : '0');
  $('ownImage').onclick = () => send('image'); $('lookReset').onclick = () => send('resetlook');
  const adjust = open => { $('look').hidden = !open; $('adjust').setAttribute('aria-expanded', open); };
  $('adjust').onclick = () => adjust($('look').hidden);

  document.addEventListener('mousedown', e => {
    if (!e.target.closest('#look,#adjust')) { document.activeElement?.blur?.(); adjust(false); }
    if (!e.target.closest('.engine')) menu(false);
    if (!e.target.closest('footer')) $('panel').hidden = true;
  });
  document.addEventListener('keydown', e => { if (e.key === 'Escape') { menu(false); $('panel').hidden = true; $('add').hidden = true; adjust(false); } });

  host.addEventListener('message', e => {
    const d = e.data || {};
    if (d.state) { state = { ...d.state, isAddress: /^(https?:\/\/\S+|localhost(:\d+)?(\/\S*)?|[^\s\/]+\.[a-z]{2,}(:\d+)?(\/\S*)?)$/i }; showEngine(); showTiles(); showPanel(); showLook(); }
    if (d.suggestions && d.n === asked && document.activeElement === $('q')) list(d.suggestions);
  });
  send('ready');
})();
