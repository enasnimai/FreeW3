// Gedeeld door de lezers van FreeW3: het document ophalen en bewaren.
export const id = (new URLSearchParams(location.search).get('id') ?? '').match(/^[0-9a-f]{32}$/)?.[0] ?? '';
export const send = message => window.chrome?.webview?.postMessage(message);
export const $ = key => document.getElementById(key);
export const source = `/document/${id}`;
export async function info() {
  const answer = await fetch(source, { method: 'HEAD' });
  if (!answer.ok) throw new Error('This file is no longer available.');
  return { name: decodeURIComponent(answer.headers.get('X-Naam') ?? 'file'), size: Number(answer.headers.get('X-Grootte') ?? 0), ai: answer.headers.get('X-Ai') === '1' };
}
export async function save(bytes, name, own) {
  const answer = await fetch(`/bewaar/${id}?naam=${encodeURIComponent(name)}&eigen=${own ? 1 : 0}`, { method: 'POST', headers: { 'Content-Type': 'application/octet-stream' }, body: bytes.slice().buffer });
  const result = await answer.json();
  if (!result.ok && result.fout) alert(result.fout);
  return result.ok;
}
let last = false;
export function changed(value) { if (value !== last) send({ pdf: 'gewijzigd', waarde: last = value }); }
export function sizeText(n) { return n < 1000 ? `${n} B` : n < 1e6 ? `${(n / 1e3).toFixed(1)} kB` : n < 1e9 ? `${(n / 1e6).toFixed(1)} MB` : `${(n / 1e9).toFixed(2)} GB`; }
export function fail(error) { const p = document.createElement('p'); p.style.padding = '20px'; p.textContent = error?.message ?? String(error); document.querySelector('main').replaceChildren(p); }
