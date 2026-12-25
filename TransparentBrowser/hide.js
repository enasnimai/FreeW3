// Draait in elke pagina vóór de scripts van de site. Vraagt de browser welke elementen verborgen moeten worden.
(() => {
  const host = window.chrome && window.chrome.webview;
  if (!host || !/^https?:$/.test(location.protocol)) return;
  const send = host.postMessage.bind(host);
  const seen = new Set();
  let sheet = null, css = '', first = true, timer = 0;

  // Een constructable stylesheet wordt niet tegengehouden door het Content-Security-Policy van de site.
  const apply = text => {
    css += text;
    if (!sheet) sheet = new CSSStyleSheet();
    sheet.replaceSync(css);
    if (!document.adoptedStyleSheets.includes(sheet))
      document.adoptedStyleSheets = [...document.adoptedStyleSheets, sheet];
  };
  host.addEventListener('message', e => {
    if (e.data && typeof e.data.tbCss === 'string' && e.data.tbCss) apply(e.data.tbCss);
    if (e.data && typeof e.data.tbPick === 'string') pick(e.data.tbPick, e.data.frame || '');
  });

  // "Reclame blokkeren" in het rechtermuismenu: een selector voor wat je aanwees.
  let pointed = null;
  addEventListener('contextmenu', e => { pointed = e.composedPath()[0]; }, true);
  const area = el => { const r = el.getBoundingClientRect(); return r.width * r.height; };
  const plain = name => /^[A-Za-z_][\w-]*$/.test(name) && !/\d{3,}/.test(name); // Namen vol cijfers veranderen bij elk bezoek.
  const path = el => {
    const parts = [];
    for (; el && el !== document.documentElement; el = el.parentElement) {
      if (el === document.body) { parts.unshift('body'); break; }
      const tag = el.localName;
      if (el.id && plain(el.id)) { parts.unshift(`${tag}#${el.id}`); break; }
      let part = tag + [...el.classList].filter(plain).slice(0, 2).map(c => '.' + c).join('');
      if (el.parentElement && [...el.parentElement.children].filter(c => c !== el && c.matches(part)).length)
        part = `${tag}:nth-of-type(${[...el.parentElement.children].filter(c => c.localName === tag).indexOf(el) + 1})`;
      parts.unshift(part);
      if (part.includes('.') && document.querySelectorAll(parts.join(' > ')).length === 1) break;
    }
    return parts.join(' > ');
  };
  const wrap = el => { while (el.parentElement && el.parentElement !== document.body && area(el.parentElement) <= area(el) * 1.4) el = el.parentElement; return el; };
  const pick = (kind, frame) => {
    let el = frame ? [...document.querySelectorAll('iframe,frame,embed,object')].find(f => (f.src || f.data) === frame) || document.activeElement : pointed;
    if (el && el.nodeType !== 1) el = el.parentElement;
    if (el && el.getRootNode() !== document) el = el.getRootNode().host;
    if (!el || el === document.body || el === document.documentElement) return send({ tb: 'pick', selector: '' });
    el = wrap(el);
    if (kind === 'group') {
      // De eerste ouder waarin meer van hetzelfde staat, maar nooit het grootste deel van de pagina.
      for (let up = el; up.parentElement && up.parentElement !== document.body; up = up.parentElement) {
        const twins = [...up.parentElement.children].filter(c => c.localName === up.localName && area(c) > 0);
        if (twins.length < 2) continue;
        if (area(up.parentElement) < innerWidth * innerHeight * 0.6) el = wrap(up.parentElement);
        break;
      }
    }
    if (area(el) > innerWidth * innerHeight * 0.8) return send({ tb: 'pick', selector: '' });
    send({ tb: 'pick', selector: path(el) });
  };

  const collect = root => {
    const classes = [], ids = [];
    const visit = el => {
      if (el.id && typeof el.id === 'string' && !seen.has('#' + el.id)) { seen.add('#' + el.id); ids.push(el.id); }
      if (el.classList) for (const c of el.classList) if (!seen.has('.' + c)) { seen.add('.' + c); classes.push(c); }
    };
    if (root.nodeType === 1) visit(root);
    if (root.querySelectorAll) root.querySelectorAll('[id],[class]').forEach(visit);
    return [classes, ids];
  };
  const pending = new Set();
  const flush = () => {
    timer = 0;
    const classes = [], ids = [];
    for (const node of pending) { const [c, i] = collect(node); classes.push(...c); ids.push(...i); }
    pending.clear();
    if (first || classes.length || ids.length) send({ tb: 'hide', first, classes, ids });
    first = false;
  };
  const schedule = node => { pending.add(node); if (!timer) timer = setTimeout(flush, 40); };

  flush();
  new MutationObserver(records => {
    for (const r of records) {
      if (r.type === 'attributes') schedule(r.target);
      else for (const n of r.addedNodes) if (n.nodeType === 1) schedule(n);
    }
  }).observe(document, { childList: true, subtree: true, attributes: true, attributeFilter: ['class', 'id'] });
})();
