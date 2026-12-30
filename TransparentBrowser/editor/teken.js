// Wat de fotobewerker met de punten doet. Zonder scherm, zodat het los te testen is.

/** Helderheid, contrast en kleur, in procent; dezelfde filter als het voorbeeld op het scherm. */
export const lightFilter = (bright, contrast, colour) => `brightness(${bright}%) contrast(${contrast}%) saturate(${colour}%)`;

/** Scherper: elk punt tegen zijn vier buren. In stroken, zodat ook een grote foto in het geheugen past. */
export function sharpen(from, c, strength = .35) {
  const { width, height } = from, read = from.getContext('2d', { willReadFrequently: true }), Rows = 256;
  for (let top = 0; top < height; top += Rows) {
    const rows = Math.min(Rows, height - top), above = top > 0 ? 1 : 0, below = top + rows < height ? 1 : 0;
    const source = read.getImageData(0, top - above, width, rows + above + below), s = source.data, out = c.createImageData(width, rows), o = out.data, line = width * 4;
    for (let y = 0; y < rows; y++) for (let x = 0; x < width; x++) {
      const i = (y + above) * line + x * 4, k = y * line + x * 4;
      const up = i - line >= 0 ? i - line : i, down = i + line < s.length ? i + line : i, left = x ? i - 4 : i, right = x < width - 1 ? i + 4 : i;
      for (let n = 0; n < 3; n++) o[k + n] = s[i + n] * (1 + 4 * strength) - strength * (s[up + n] + s[down + n] + s[left + n] + s[right + n]);
      o[k + 3] = s[i + 3];
    }
    c.putImageData(out, 0, top);
  }
}

/** Een vak in hele punten binnen het beeld, uit twee hoeken van 0 tot 1. */
export function area(a, b, width, height) {
  const x = Math.floor(Math.min(a.x, b.x) * width), y = Math.floor(Math.min(a.y, b.y) * height);
  return { x, y, w: Math.min(width, Math.ceil(Math.max(a.x, b.x) * width)) - x, h: Math.min(height, Math.ceil(Math.max(a.y, b.y) * height)) - y };
}

/** Zwart vak: de punten zelf worden vervangen, er blijft niets van over. */
export function blackOut(c, r) { c.save(); c.globalCompositeOperation = 'copy'; c.beginPath(); c.rect(r.x, r.y, r.w, r.h); c.clip(); c.fillStyle = '#000'; c.fillRect(r.x, r.y, r.w, r.h); c.restore(); }

/** Onscherp, voor het uitzicht. Grove blokken, en die weer uitgesmeerd. */
export function blur(from, c, r) {
  const block = Math.max(6, Math.round(Math.min(r.w, r.h) / 6)), small = document.createElement('canvas');
  small.width = Math.max(1, Math.round(r.w / block)); small.height = Math.max(1, Math.round(r.h / block));
  const s = small.getContext('2d'); s.imageSmoothingQuality = 'high'; s.drawImage(from, r.x, r.y, r.w, r.h, 0, 0, small.width, small.height);
  c.save(); c.beginPath(); c.rect(r.x, r.y, r.w, r.h); c.clip(); c.imageSmoothingEnabled = true; c.imageSmoothingQuality = 'high'; c.drawImage(small, r.x, r.y, r.w, r.h); c.restore();
}

export function arrow(c, x1, y1, x2, y2, size, colour) {
  const angle = Math.atan2(y2 - y1, x2 - x1), length = Math.hypot(x2 - x1, y2 - y1), head = Math.min(size * 4, length * .6), ex = x2 - Math.cos(angle) * head * .8, ey = y2 - Math.sin(angle) * head * .8;
  c.save(); c.strokeStyle = c.fillStyle = colour; c.lineWidth = size; c.lineCap = 'round';
  c.beginPath(); c.moveTo(x1, y1); c.lineTo(ex, ey); c.stroke();
  c.beginPath(); c.moveTo(x2, y2); for (const side of [-1, 1]) c.lineTo(x2 - Math.cos(angle + side * .45) * head, y2 - Math.sin(angle + side * .45) * head); c.closePath(); c.fill(); c.restore();
}

/** Tekst met een dun randje in de tegenkleur, zodat ze op elke achtergrond leesbaar is. */
export function text(c, words, x, y, size, colour) {
  const [r, g, b] = [1, 3, 5].map(i => parseInt(colour.slice(i, i + 2), 16));
  c.save(); c.font = `600 ${size}px "Segoe UI", sans-serif`; c.textBaseline = 'middle'; c.lineJoin = 'round'; c.lineWidth = Math.max(2, size / 9);
  c.strokeStyle = r * .3 + g * .59 + b * .11 > 128 ? '#000' : '#fff'; c.fillStyle = colour;
  c.strokeText(words, x, y); c.fillText(words, x, y); c.restore();
}
