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
  });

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
