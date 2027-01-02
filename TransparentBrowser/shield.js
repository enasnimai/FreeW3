// Draait in elke pagina en in elke worker vóór de scripts van de site. Maakt je pc minder herkenbaar:
// elke site krijgt per sessie een eigen, lichtjes andere vingerafdruk, en de motor stelt zich voor als gewone Edge.
(() => {
  const SECRET = __SECRET__, OFF = __OFF__, SECOND = new Set(__SECOND__), SHARED = new Set(__SHARED__), PLAIN = __PLAIN__, TOP = __TOP__; // TOP: de site van het tabblad, alleen ingevuld in een worker.
  const window = globalThis;
  // Een worker wacht nog op zijn script: 'location' aanraken laat de motor daar vastlopen.
  if (!TOP && (!/^(https?|about|blob|data):$/.test(location.protocol) || location.host.endsWith('.transparentbrowser.internal'))) return;

  // Alles vooraf vastnemen: een site kan de ingebouwde functies later vervangen.
  const { apply } = Reflect, { imul, floor, max } = Math, define = Object.defineProperty, describe = Object.getOwnPropertyDescriptor;
  const real = new WeakMap(), lookup = WeakMap.prototype.get.bind(real), remember = WeakMap.prototype.set.bind(real);

  // De naam van het tabblad telt, niet die van een ingebed kader: anders herkent een tracker je over sites heen.
  const chain = !TOP && location.ancestorOrigins, top = TOP || (chain && chain.length ? chain[chain.length - 1] : location.origin);
  let host = '';
  try { host = new URL(top).hostname.toLowerCase(); } catch { }
  const labels = host.split('.');
  // Net als in FreeW3 zelf: jan.github.io en piet.github.io zijn twee sites.
  const shared = [2, 3, 4].find(n => n < labels.length && SHARED.has(labels.slice(-n).join('.')));
  const size = shared ? shared + 1 : labels.length > 2 && labels.at(-1).length === 2 && SECOND.has(labels.at(-2)) ? 3 : 2;
  const site = /[\d\]]$/.test(host) || labels.length < 3 ? host : labels.slice(-size).join('.');

  // De functies zelf moeten er gewoon uitzien.
  const method = (owner, key, run) => {
    const old = owner && describe(owner, key);
    if (!old || typeof old.value !== 'function') return;
    const made = { [key](...args) { return run(old.value, this, args); } }[key];
    define(made, 'length', { value: old.value.length, configurable: true });
    remember(made, old.value);
    define(owner, key, { ...old, value: made });
  };
  const getter = (owner, key, run) => {
    const old = owner && describe(owner, key);
    if (!old || !old.get) return;
    const made = describe({ get [key]() { return run(old.get, this); } }, key).get;
    remember(made, old.get);
    define(owner, key, { ...old, get: made });
  };
  method(Function.prototype, 'toString', (old, self, args) => apply(old, lookup(self) || self, args));

  // ---- Gewone Edge ----

  if (PLAIN) {
    const own = b => b.brand !== 'Microsoft Edge WebView2';
    if (window.NavigatorUAData) {
      const proto = NavigatorUAData.prototype, known = new WeakMap();
      getter(proto, 'brands', (old, self) => {
        const all = apply(old, self, []);
        if (!known.has(all)) known.set(all, Object.freeze(all.filter(own)));
        return known.get(all);
      });
      const clean = v => { for (const k of ['brands', 'fullVersionList']) if (Array.isArray(v[k])) v[k] = v[k].filter(own); return v; };
      // Net als in de kopregels: wel welke Edge, en Windows 10 of 11, niet de exacte versie.
      const short = t => typeof t === 'string' ? t.replace(/^(\d+)(\.\d+)+$/, '$1.0.0.0') : t;
      const coarse = v => {
        if (Array.isArray(v.fullVersionList)) v.fullVersionList = v.fullVersionList.map(b => ({ brand: b.brand, version: short(b.version) }));
        if (v.uaFullVersion) v.uaFullVersion = short(v.uaFullVersion);
        const main = parseInt(v.platformVersion, 10);
        if (main >= 13) v.platformVersion = '15.0.0'; else if (main >= 10) v.platformVersion = '10.0.0';
        return v;
      };
      method(proto, 'toJSON', (old, self, args) => clean(apply(old, self, args)));
      method(proto, 'getHighEntropyValues', (old, self, args) => apply(old, self, args).then(clean).then(coarse));
    }
    // Onze eigen scripts hebben de verbinding al vast; de site heeft ze niet nodig.
    if (window.chrome) try { delete window.chrome.webview; } catch { }
  }

  if (OFF.some(o => host === o || host.endsWith('.' + o))) return;

  // ---- Per site een eigen vingerafdruk ----

  const mix = (h, v) => { h = imul(h ^ v, 0x01000193); return (h ^ (h >>> 15)) >>> 0; };
  let seed = 0x811c9dc5;
  for (const c of SECRET + '|' + site) seed = mix(seed, c.charCodeAt(0));
  const random = start => { let s = start >>> 0; return () => { s = (s + 0x6d2b79f5) >>> 0; let t = imul(s ^ (s >>> 15), 1 | s); t = (t + imul(t ^ (t >>> 7), 61 | t)) ^ t; return ((t ^ (t >>> 14)) >>> 0) / 4294967296; }; };
  const pick = (salt, list) => list[floor(random(mix(seed, salt))() * list.length)];

  // Eén stap in één kleur, en alleen op randen: een effen vlak blijft exact, en je ziet er niets van.
  const noise = data => {
    if (data.length <= 64) return data; // Een pipet of een spel dat één punt opvraagt.
    let h = seed;
    for (let i = 0, step = max(4, (data.length >> 12) & ~3); i < data.length; i += step) h = mix(h, data[i] | data[i + 1] << 8 | data[i + 2] << 16);
    const next = random(h);
    let r0 = data[0], g0 = data[1], b0 = data[2], a0 = data[3];
    for (let i = 4; i < data.length; i += 4) {
      const r = data[i], g = data[i + 1], b = data[i + 2], a = data[i + 3];
      // In een doorschijnend punt gaat een klein verschil in kleur weer verloren; daar verandert de doorzichtigheid zelf.
      if ((r !== r0 || g !== g0 || b !== b0 || a !== a0) && a > 1) { const n = next(); if (n < 0.25) data[a < 255 ? i + 3 : i + floor(n * 12)] ^= 1; }
      r0 = r; g0 = g; b0 = b; a0 = a;
    }
    return data;
  };

  // In een worker bestaat alleen de tweede.
  const readPage = window.CanvasRenderingContext2D && CanvasRenderingContext2D.prototype.getImageData, readOff = window.OffscreenCanvasRenderingContext2D && OffscreenCanvasRenderingContext2D.prototype.getImageData;
  for (const type of [window.CanvasRenderingContext2D, window.OffscreenCanvasRenderingContext2D]) {
    if (!type) continue;
    method(type.prototype, 'getImageData', (old, self, args) => {
      const image = apply(old, self, args);
      if (image.data instanceof Uint8ClampedArray) noise(image.data);
      return image;
    });
  }

  // Voor het bewaren een kopie, zodat het zichtbare beeld nooit verandert.
  const createElement = window.Document && Document.prototype.createElement, getContext = window.HTMLCanvasElement && HTMLCanvasElement.prototype.getContext;
  const draw = window.CanvasRenderingContext2D && CanvasRenderingContext2D.prototype.drawImage, put = window.CanvasRenderingContext2D && CanvasRenderingContext2D.prototype.putImageData;
  const copy = canvas => {
    try {
      const { width, height } = canvas;
      if (!width || !height || width * height > 16e6) return canvas;
      const other = apply(createElement, document, ['canvas']);
      other.width = width; other.height = height;
      const pen = apply(getContext, other, ['2d']);
      apply(draw, pen, [canvas, 0, 0]);
      const image = apply(readPage, pen, [0, 0, width, height]);
      noise(image.data);
      apply(put, pen, [image, 0, 0]);
      return other;
    } catch { return canvas; } // Bijvoorbeeld beeld van een andere site: dan geeft de echte functie haar gewone fout.
  };
  if (getContext) for (const name of ['toDataURL', 'toBlob'])
    method(HTMLCanvasElement.prototype, name, (old, self, args) => apply(old, copy(self), args));
  if (window.OffscreenCanvas) {
    const context = OffscreenCanvas.prototype.getContext, pen2d = window.OffscreenCanvasRenderingContext2D.prototype;
    method(OffscreenCanvas.prototype, 'convertToBlob', (old, self, args) => {
      let from = self;
      try {
        if (self.width && self.height && self.width * self.height <= 16e6) {
          const other = new OffscreenCanvas(self.width, self.height), pen = apply(context, other, ['2d']);
          apply(pen2d.drawImage, pen, [self, 0, 0]);
          const image = apply(readOff, pen, [0, 0, self.width, self.height]);
          noise(image.data);
          apply(pen2d.putImageData, pen, [image, 0, 0]);
          from = other;
        }
      } catch { }
      return apply(old, from, args);
    });
  }

  // De grafische kaart: het merk klopt, want de rest van de mogelijkheden verraadt dat toch. Het model is een veelvoorkomend.
  const cards = {
    Intel: ['Google Inc. (Intel)', 'ANGLE (Intel, Intel(R) UHD Graphics 630 (0x00003E9B) Direct3D11 vs_5_0 ps_5_0, D3D11)'],
    NVIDIA: ['Google Inc. (NVIDIA)', 'ANGLE (NVIDIA, NVIDIA GeForce RTX 3060 (0x00002503) Direct3D11 vs_5_0 ps_5_0, D3D11)'],
    AMD: ['Google Inc. (AMD)', 'ANGLE (AMD, AMD Radeon(TM) Graphics (0x00001638) Direct3D11 vs_5_0 ps_5_0, D3D11)']
  };
  for (const type of [window.WebGLRenderingContext, window.WebGL2RenderingContext]) {
    if (!type) continue;
    method(type.prototype, 'getParameter', (old, self, args) => {
      const value = apply(old, self, args);
      if (args[0] !== 0x9246 && args[0] !== 0x9245 || typeof value !== 'string') return value;
      const card = Object.keys(cards).find(k => value.includes(k));
      return card ? cards[card][args[0] - 0x9245] : value;
    });
    method(type.prototype, 'readPixels', (old, self, args) => {
      const result = apply(old, self, args), data = args[6];
      if (args[4] === 0x1908 && args[5] === 0x1401 && (data instanceof Uint8Array || data instanceof Uint8ClampedArray) && args.length === 7) noise(data);
      return result;
    });
  }

  // Geluid: een verschil van minder dan een duizendste decibel.
  const factor = 1 - 1e-5 - random(mix(seed, 1))() * 9e-5, done = new WeakSet();
  const channel = window.AudioBuffer && AudioBuffer.prototype.getChannelData;
  const soften = buffer => {
    if (!buffer || done.has(buffer)) return buffer;
    done.add(buffer);
    for (let c = 0; c < buffer.numberOfChannels; c++) { const data = apply(channel, buffer, [c]); for (let i = 0; i < data.length; i++) data[i] *= factor; }
    return buffer;
  };
  if (channel && window.OfflineAudioContext) {
    method(OfflineAudioContext.prototype, 'startRendering', (old, self, args) => apply(old, self, args).then(soften));
    if (window.OfflineAudioCompletionEvent) getter(OfflineAudioCompletionEvent.prototype, 'renderedBuffer', (old, self) => soften(apply(old, self, [])));
  }
  if (window.AnalyserNode) for (const name of ['getFloatFrequencyData', 'getFloatTimeDomainData'])
    method(AnalyserNode.prototype, name, (old, self, args) => { apply(old, self, args); const data = args[0]; if (data instanceof Float32Array) for (let i = 0; i < data.length; i++) data[i] *= factor; });

  // Processor en geheugen: een gewone waarde, nooit meer dan je hebt (en minstens wat bijna iedereen heeft).
  const cores = navigator.hardwareConcurrency, memory = navigator.deviceMemory;
  const coresShown = pick(2, [4, 8, 12, 16].filter(n => n <= max(cores, 4))), memoryShown = memory && pick(3, [4, 8].filter(n => n <= max(memory, 4)));
  const Nav = window.Navigator || window.WorkerNavigator;
  getter(Nav.prototype, 'hardwareConcurrency', (old, self) => (apply(old, self, []), coresShown));
  getter(Nav.prototype, 'deviceMemory', (old, self) => (apply(old, self, []), memoryShown));
})();
