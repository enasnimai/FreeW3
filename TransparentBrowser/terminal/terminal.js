// De terminal zelf. Het programma stuurt { uit, grootte, plak } en krijgt { in, maat, gelezen, kopie, wilPlakken } terug.
const term = new Terminal({
  fontFamily: '"Cascadia Mono", Consolas, monospace', fontSize: 15, cursorBlink: true, scrollback: 10000, rightClickSelectsWord: false, screenReaderMode: false,
  theme: { background: '#0f1317', foreground: '#d7dde2', cursor: '#00e5ff', selectionBackground: '#2f5561' }
});
const pas = new FitAddon.FitAddon(), stuur = m => chrome.webview.postMessage(m);
term.loadAddon(pas);
term.open(document.getElementById('t'));
const maat = () => { pas.fit(); stuur({ maat: [term.cols, term.rows] }); };
new ResizeObserver(maat).observe(document.getElementById('t'));
const tekst = new TextEncoder();
const naarBasis = b => { let s = ''; for (const x of b) s += String.fromCharCode(x); return btoa(s); };
term.onData(d => stuur({ in: naarBasis(tekst.encode(d)) }));
term.onBinary(d => stuur({ in: btoa(d) }));
const kopieer = () => { const s = term.getSelection(); if (s) stuur({ kopie: s }); return !!s; };
const vraagPlakken = () => stuur({ wilPlakken: term.modes.bracketedPasteMode });
document.addEventListener('mouseup', e => { if (e.button === 0) setTimeout(kopieer); });
document.addEventListener('contextmenu', e => { e.preventDefault(); e.stopPropagation(); vraagPlakken(); }, true);
term.attachCustomKeyEventHandler(e => {
  if (e.type !== 'keydown') return true;
  if (e.ctrlKey && e.shiftKey && e.code === 'KeyC') { e.preventDefault(); kopieer(); return false; }
  if (e.ctrlKey && e.shiftKey && e.code === 'KeyV' || e.shiftKey && e.key === 'Insert') { e.preventDefault(); vraagPlakken(); return false; }
  return true;
});
// Plakken loopt altijd langs het programma: dat waarschuwt als er meer dan één regel in zit.
document.addEventListener('paste', e => { e.preventDefault(); e.stopPropagation(); }, true);
chrome.webview.addEventListener('message', e => {
  const m = e.data;
  if (m.uit !== undefined) { const b = Uint8Array.from(atob(m.uit), c => c.charCodeAt(0)); term.write(b, () => stuur({ gelezen: b.length })); }
  if (m.plak !== undefined) { term.paste(m.plak); term.focus(); }
  if (m.grootte !== undefined) { term.options.fontSize = m.grootte; maat(); }
  if (m.focus) term.focus();
  if (m.regel !== undefined) term.write('\r\n\x1b[33m' + m.regel.replace(/[\x00-\x1f]/g, ' ') + '\x1b[0m\r\n');
});
maat();
stuur({ klaar: true });
term.focus();
