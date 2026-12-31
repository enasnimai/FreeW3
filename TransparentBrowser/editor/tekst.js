import { $, id, source, info, save, changed, fail, send } from './fw3.js';

const Max = 30_000_000;
const load = names => new Promise((ok, no) => { window.require.config({ paths: { vs: '/editor/monaco/vs' } }); window.require(names, ok, no); });

try {
  const { name, size, ai } = await info(); $('ai').hidden = !ai;
  document.title = $('naam').textContent = $('naam').title = name;
  if (size > Max) throw new Error('This file is too large to edit here (more than 30 MB). Export it to open it elsewhere.');
  const bytes = new Uint8Array(await (await fetch(source)).arrayBuffer());

  // Dezelfde codering en regeleinden teruggeven als het bestand had.
  const coding = bytes[0] === 0xEF && bytes[1] === 0xBB && bytes[2] === 0xBF ? 'utf-8-bom' : bytes[0] === 0xFF && bytes[1] === 0xFE ? 'utf-16le' : bytes[0] === 0xFE && bytes[1] === 0xFF ? 'utf-16be' : 'utf-8';
  let text, used = coding;
  if (coding === 'utf-8') {
    try { text = new TextDecoder('utf-8', { fatal: true }).decode(bytes); } catch { text = new TextDecoder('windows-1252').decode(bytes); used = 'windows-1252'; }
  } else text = new TextDecoder(coding.replace('-bom', '')).decode(bytes);
  const high = new Map([...'€‚ƒ„…†‡ˆ‰Š‹ŒŽ‘’“”•–—˜™š›œžŸ'].map(c => { for (let i = 128; i < 160; i++) if (new TextDecoder('windows-1252').decode(new Uint8Array([i])) === c) return [c, i]; }));
  function encode(value) {
    if (used === 'utf-8') return new TextEncoder().encode(value);
    if (used === 'utf-8-bom') { const body = new TextEncoder().encode(value), all = new Uint8Array(body.length + 3); all.set([0xEF, 0xBB, 0xBF]); all.set(body, 3); return all; }
    if (used === 'windows-1252') {
      const all = new Uint8Array(value.length);
      for (let i = 0; i < value.length; i++) { const code = value.charCodeAt(i), b = code < 128 || code > 159 && code < 256 ? code : high.get(value[i]); if (b === undefined) { used = 'utf-8'; return encode(value); } all[i] = b; }
      return all;
    }
    const all = new Uint8Array(value.length * 2 + 2), view = new DataView(all.buffer), little = used === 'utf-16le';
    view.setUint16(0, 0xFEFF, little);
    for (let i = 0; i < value.length; i++) view.setUint16(i * 2 + 2, value.charCodeAt(i), little);
    return all;
  }

  await load(['vs/editor/editor.main']);
  const monaco = window.monaco;
  const model = monaco.editor.createModel(text, undefined, monaco.Uri.file('/' + name));
  if (model.getLanguageId() === 'plaintext') {
    const guess = { psm1: 'powershell', psd1: 'powershell', cmd: 'bat', jsonc: 'json', conf: 'ini', cfg: 'ini', reg: 'ini', env: 'ini', bash: 'shell', zsh: 'shell', wsf: 'xml', svg: 'xml', vbs: 'vb' }[name.split('.').pop().toLowerCase()];
    if (guess) monaco.editor.setModelLanguage(model, guess);
  }
  const options = { theme: 'vs-dark', automaticLayout: true, wordWrap: 'on', minimap: { enabled: innerWidth > 900 }, fontSize: 14, scrollBeyondLastLine: false, links: false, unicodeHighlight: { ambiguousCharacters: true, invisibleCharacters: true, nonBasicASCII: false } };
  const editor = monaco.editor.create($('editor'), { ...options, model });
  let original = text, diff = null, clean = model.getAlternativeVersionId(), frame = null;
  const active = () => diff?.getModifiedEditor() ?? editor;

  const store = async () => {
    const value = model.getValue(monaco.editor.EndOfLinePreference.TextDefined, false), version = model.getAlternativeVersionId();
    if (await save(encode(value), name, true)) { original = value; clean = version; changed(model.getAlternativeVersionId() !== clean); }
  };
  model.onDidChangeContent(() => changed(model.getAlternativeVersionId() !== clean));
  $('bewaar').onclick = store;
  addEventListener('keydown', e => { if (e.ctrlKey && !e.altKey && e.key.toLowerCase() === 's') { e.preventDefault(); e.stopPropagation(); store(); } }, true);
  $('zoek').onclick = () => { active().focus(); active().trigger('', 'actions.find'); };
  $('vervang').onclick = () => { active().focus(); active().trigger('', 'editor.action.startFindReplaceAction'); };
  $('terugloop').onclick = e => { const on = e.target.getAttribute('aria-pressed') !== 'true'; e.target.setAttribute('aria-pressed', on); active().updateOptions({ wordWrap: on ? 'on' : 'off' }); };
  const show = () => { const p = active().getPosition(); $('plaats').textContent = `Line ${p.lineNumber}, column ${p.column} · ${used}`; };
  editor.onDidChangeCursorPosition(show); show();

  $('vergelijk').onclick = e => {
    const on = !diff; e.target.setAttribute('aria-pressed', on);
    if (on) {
      const box = document.createElement('div'); box.style.cssText = 'position:absolute;inset:0;z-index:5'; $('editor').append(box);
      diff = monaco.editor.createDiffEditor(box, { ...options, minimap: { enabled: false }, renderSideBySide: innerWidth > 800 });
      diff.setModel({ original: monaco.editor.createModel(original, model.getLanguageId()), modified: model }); diff.box = box;
    } else { const old = diff.getModel().original; diff.dispose(); diff.box.remove(); old.dispose(); diff = null; editor.focus(); }
  };

  for (const language of monaco.languages.getLanguages().map(l => [l.id, l.aliases?.[0] ?? l.id]).sort((a, b) => a[1].localeCompare(b[1]))) $('taal').append(new Option(language[1], language[0]));
  $('taal').value = model.getLanguageId();
  $('taal').onchange = e => monaco.editor.setModelLanguage(model, e.target.value);

  if (/\.x?html?$/i.test(name)) {
    $('bekijk').hidden = false;
    $('bekijk').onclick = e => {
      const on = !frame; e.target.setAttribute('aria-pressed', on);
      if (on) { frame = document.createElement('iframe'); frame.sandbox = ''; frame.title = 'Preview without scripts and without internet'; frame.src = `/bekijk/${id}`; frame.style.cssText = 'position:absolute;inset:0;width:100%;height:100%;border:0;background:#fff;z-index:6'; $('editor').append(frame); }
      else { frame.remove(); frame = null; }
    };
    if (new URLSearchParams(location.search).has('bekijk')) $('bekijk').click();
  }
  $('ai').onclick = () => { const s = active().getSelection(), part = s && !s.isEmpty() ? model.getValueInRange(s) : model.getValue(); send({ pdf: 'ai', tekst: part.slice(0, 30000) }); };
  window.klaar = true;
} catch (error) { fail(error); }
