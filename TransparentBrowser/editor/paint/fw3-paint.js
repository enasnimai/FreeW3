// Verbindt miniPaint met FreeW3: het document openen, bewaren in FreeW3, en onthouden of er iets niet bewaard is.
import { info, save, changed, source } from '/editor/fw3.js';
import { special, pages } from '/editor/foto.js';

const paint = window.miniPaint, bytes = async blob => new Uint8Array(await blob.arrayBuffer());
const problem = text => { const p = document.createElement('p'); p.style.cssText = 'padding:24px;color:#e8eef2;font:15px "Segoe UI",sans-serif'; p.textContent = text; document.body.replaceChildren(p); };

try {
  const { name } = await info(), stem = name.replace(/\.[^.]*$/, '').replace(/-edited$/, ''), layered = /\.psd$/i.test(name);
  document.title = `${name}, miniPaint`;
  await paint.ready;
  if (special(name)) await paint.open(await (await pages(name))[0](), { name: stem + '.png' });
  else {
    const answer = await fetch(source); if (!answer.ok) throw new Error('This file is no longer available.');
    await paint.open(await answer.blob(), { name });
  }
  let kept = window.DocumentFile.get_last_change();

  // Save: naast het origineel, en daarna steeds datzelfde nieuwe bestand.
  paint.on_save = async ({ blob, name: given }) => {
    const action = window.DocumentFile.get_last_change();
    if (layered) blob = await paint.export({ type: 'PSD' });
    const end = layered ? 'psd' : (given.match(/\.([a-z]+)$/i)?.[1] ?? 'png').toLowerCase();
    if (!await save(await bytes(blob), `${stem}-edited.${end}`, true)) throw new Error('Not saved.');
    kept = action;
  };
  // Save as en Export: altijd een nieuw bestand, in het formaat dat je kiest.
  window.fw3Save = async (blob, given) => { await save(await bytes(blob), given, false); };
  setInterval(() => changed(window.DocumentFile.get_last_change() !== kept), 700);
  window.klaar = true;
} catch (error) { problem(error?.message ?? String(error)); }
