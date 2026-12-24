import { $, source, info, save, changed, fail, send } from './fw3.js';
const Max = 100e6; // Meer beeldpunten kan de motor niet betrouwbaar tekenen.
try {
  const { name } = await info(), canvas = $('doek'), box = $('vak');
  document.title = $('naam').textContent = $('naam').title = name;
  const picture = new Image(); picture.src = source;
  try { await picture.decode(); } catch { throw new Error('Dit beeldformaat kan FreeW3 niet lezen.'); }
  // Een svg zonder maten krijgt er zelf een.
  const start = { w: picture.naturalWidth || 1024, h: picture.naturalHeight || 1024 };
  if (start.w * start.h > Max) throw new Error('Dit beeld is te groot om hier te bewerken.');
  let now = document.createElement('canvas'); now.width = start.w; now.height = start.h; now.getContext('2d').drawImage(picture, 0, 0, start.w, start.h);
  const past = []; let scale = 0, clean = now;

  const fit = () => Math.min(1, (box.clientWidth - 20) / now.width, (box.clientHeight - 20) / now.height);
  function draw() {
    const s = scale || fit(), ratio = devicePixelRatio || 1;
    canvas.style.width = `${now.width * s}px`; canvas.style.height = `${now.height * s}px`;
    canvas.width = Math.max(1, Math.min(now.width, Math.round(now.width * s * ratio))); canvas.height = Math.max(1, Math.min(now.height, Math.round(now.height * s * ratio)));
    const c = canvas.getContext('2d'); c.imageSmoothingQuality = 'high'; c.drawImage(now, 0, 0, canvas.width, canvas.height);
    canvas.style.imageRendering = s > 2 ? 'pixelated' : '';
    $('zoom').textContent = `${Math.round(s * 100)}%`; $('gegevens').textContent = `${now.width} × ${now.height}`; $('terug').disabled = past.length === 0;
    changed(now !== clean);
  }
  function make(w, h, paint) {
    const next = document.createElement('canvas'); next.width = Math.max(1, Math.round(w)); next.height = Math.max(1, Math.round(h));
    const c = next.getContext('2d'); c.imageSmoothingQuality = 'high'; paint(c, next);
    past.push(now); if (past.length > 10) past.shift(); now = next; draw();
  }
  const turn = right => make(now.height, now.width, (c, n) => { c.translate(right ? n.width : 0, right ? 0 : n.height); c.rotate(right ? Math.PI / 2 : -Math.PI / 2); c.drawImage(now, 0, 0); });
  const zoom = by => { scale = Math.min(32, Math.max(.02, (scale || fit()) * by)); draw(); };
  $('min').onclick = () => zoom(1 / 1.25); $('plus').onclick = () => zoom(1.25); $('pas').onclick = () => { scale = scale ? 0 : 1; draw(); };
  $('links').onclick = () => turn(false); $('rechts').onclick = () => turn(true); $('spiegel').onclick = () => make(now.width, now.height, (c, n) => { c.translate(n.width, 0); c.scale(-1, 1); c.drawImage(now, 0, 0); });
  $('terug').onclick = () => { now = past.pop() ?? now; draw(); };
  $('vorige').onclick = () => send({ pdf: 'beeld', stap: -1 }); $('volgende').onclick = () => send({ pdf: 'beeld', stap: 1 });
  box.addEventListener('wheel', e => { if (e.ctrlKey) { e.preventDefault(); zoom(e.deltaY < 0 ? 1.15 : 1 / 1.15); } }, { passive: false });
  addEventListener('resize', draw);
  addEventListener('keydown', e => {
    if (e.target.matches('input,select')) return;
    if (e.ctrlKey && e.key === 'z') $('terug').click(); else if (e.ctrlKey && e.key === 's') { e.preventDefault(); $('bewaar').click(); }
    else if (e.key === 'ArrowLeft') $('vorige').click(); else if (e.key === 'ArrowRight') $('volgende').click(); else if (e.key === '+') zoom(1.25); else if (e.key === '-') zoom(1 / 1.25); else if (e.key === 'Escape' && cropping) crop(false);
  });

  // ---- Bijsnijden ----
  let cropping = false, area = null, from = null; const frame = $('kader');
  function crop(on) { cropping = on; area = null; frame.hidden = true; $('snijok').hidden = true; $('snij').setAttribute('aria-pressed', on); box.classList.toggle('snijden', on); }
  $('snij').onclick = () => crop(!cropping);
  const point = e => { const r = canvas.getBoundingClientRect(); return { x: Math.min(1, Math.max(0, (e.clientX - r.left) / r.width)), y: Math.min(1, Math.max(0, (e.clientY - r.top) / r.height)) }; };
  box.onpointerdown = e => { if (!cropping || e.button) return; from = point(e); box.setPointerCapture(e.pointerId); e.preventDefault(); };
  box.onpointermove = e => {
    if (!from) return; const to = point(e); area = { x: Math.min(from.x, to.x), y: Math.min(from.y, to.y), w: Math.abs(to.x - from.x), h: Math.abs(to.y - from.y) };
    const r = canvas.getBoundingClientRect(), b = box.getBoundingClientRect(); frame.hidden = false;
    Object.assign(frame.style, { left: `${r.left - b.left + box.scrollLeft + area.x * r.width}px`, top: `${r.top - b.top + box.scrollTop + area.y * r.height}px`, width: `${area.w * r.width}px`, height: `${area.h * r.height}px` });
  };
  box.onpointerup = () => { from = null; $('snijok').hidden = !(area && area.w * now.width >= 1 && area.h * now.height >= 1); };
  $('snijok').onclick = () => { const a = area; crop(false); make(a.w * now.width, a.h * now.height, (c, n) => c.drawImage(now, Math.round(a.x * now.width), Math.round(a.y * now.height), n.width, n.height, 0, 0, n.width, n.height)); };

  // ---- Formaat, met vaste verhouding ----
  $('maat').onclick = () => { const on = $('maten').hidden; $('maten').hidden = !on; $('maat').setAttribute('aria-pressed', on); $('breed').value = now.width; $('hoog').value = now.height; };
  $('breed').oninput = () => { $('hoog').value = Math.max(1, Math.round($('breed').value * now.height / now.width)); };
  $('hoog').oninput = () => { $('breed').value = Math.max(1, Math.round($('hoog').value * now.width / now.height)); };
  $('maatok').onclick = () => {
    const w = +$('breed').value, h = +$('hoog').value; if (!(w >= 1 && h >= 1 && w * h <= Max)) { alert('Die maten kunnen niet.'); return; }
    // In halve stappen verkleinen geeft een scherper resultaat.
    let step = now; while (step.width / 2 > w && step.height / 2 > h) { const half = document.createElement('canvas'); half.width = step.width >> 1; half.height = step.height >> 1; const c = half.getContext('2d'); c.imageSmoothingQuality = 'high'; c.drawImage(step, 0, 0, half.width, half.height); step = half; }
    make(w, h, (c, n) => c.drawImage(step, 0, 0, n.width, n.height)); $('maat').click();
  };

  // ---- Bewaren ----
  const own = { png: 'image/png', jpg: 'image/jpeg', jpeg: 'image/jpeg', jfif: 'image/jpeg', webp: 'image/webp' }[name.split('.').pop().toLowerCase()];
  $('soort').value = own ?? 'image/png';
  $('bewaar').onclick = async () => {
    const type = $('soort').value, end = { 'image/png': 'png', 'image/jpeg': 'jpg', 'image/webp': 'webp' }[type]; let out = now;
    if (type === 'image/jpeg') { out = document.createElement('canvas'); out.width = now.width; out.height = now.height; const c = out.getContext('2d'); c.fillStyle = '#fff'; c.fillRect(0, 0, out.width, out.height); c.drawImage(now, 0, 0); } // Jpg kent geen doorzichtigheid.
    const blob = await new Promise(ok => out.toBlob(ok, type, .92)), kept = now;
    // Altijd als nieuw bestand: opnieuw samenpersen kost kwaliteit, en het origineel blijft zo bestaan.
    if (blob && await save(new Uint8Array(await blob.arrayBuffer()), name.replace(/\.[^.]*$/, '') + '-bewerkt.' + end, false)) { clean = kept; draw(); }
  };
  draw(); window.klaar = true;
} catch (error) { fail(error); }
