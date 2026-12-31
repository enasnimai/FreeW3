// Haalt uit miniPaint wat niet bij FreeW3 past. Klopt er iets niet meer met de bron, dan stopt het.
import { readFileSync, writeFileSync } from 'node:fs';
const root = process.argv[2] + '/';
function change(file, ...pairs) {
  let text = readFileSync(root + file, 'utf8');
  for (const [from, to, times = 1] of pairs) {
    const count = text.split(from).length - 1;
    if (count !== times) throw new Error(`${file}: ${count} keer in plaats van ${times}: ${String(from).slice(0, 80)}`);
    text = text.split(from).join(to);
  }
  writeFileSync(root + file, text);
}

// Het menu: niets van internet, geen webcam, geen snelle opslag in de browser (die staat leesbaar op schijf).
const gone = ['file/open.open_webcam', 'file/open.open_url', 'file/open.open_data_url', 'file/open.open_dir', 'file/open.open_sample', 'file/open.search', 'file/save.save_data_url',
  'file/quicksave.quicksave', 'file/quickload.quickload', 'image/remove_background.remove_background', 'image/remove_background.select_subject', 'image/upscale.upscale'];
const menu = 'src/js/config-menu.js';
let text = readFileSync(root + menu, 'utf8');
const list = text.match(/const menuDefinition = (\[[\s\S]*?\n\]);/); if (!list) throw new Error('menu');
let items = new Function(`return ${list[1]}`)(), found = new Set();
const clean = all => all.filter(i => { if (i.href || gone.includes(i.target)) { found.add(i.target); return false; } if (i.children) { i.children = clean(i.children); return i.children.length > 0; } return true; })
  .filter((i, n, rest) => !i.divider || n > 0 && n < rest.length - 1 && !rest[n - 1].divider);
items = clean(items); for (const g of gone) if (!found.has(g)) throw new Error('niet in het menu: ' + g);
writeFileSync(root + menu, text.replace(list[0], () => `const menuDefinition = ${JSON.stringify(items, null, '\t')};`));
change('src/js/config-shortcuts.js', ["\t'file/quicksave.quicksave': ['F9'],\n", ''], ["\t'file/quickload.quickload': ['F10'],\n", '']);

// Gereedschap: afbeeldingen zoeken weg, en Remove zonder model van internet.
let tools = readFileSync(root + 'src/js/config.js', 'utf8');
const media = tools.match(/\t\{\n\t\tname: 'media',[\s\S]*?\n\t\},\n/); if (!media) throw new Error('media');
tools = tools.replace(media[0], '').replace(/config\.google_webfonts_key = .*;/, "config.google_webfonts_key = '';").replace(/config\.pixabay_key = .*;/, "config.pixabay_key = '';");
const method = /method: \{\s*value: 'AI',\s*values: \['AI', 'Classic'\],\s*\},/; if (!method.test(tools)) throw new Error('remove');
if (!tools.includes("'[Add Font...]', ")) throw new Error('lettertype');
tools = tools.replace("'[Add Font...]', ", '');
writeFileSync(root + 'src/js/config.js', tools.replace(method, "method: {\n\t\t\t\tvalue: 'Classic',\n\t\t\t\tvalues: ['Classic'],\n\t\t\t},"));

// Geen code in de html zelf: dan mag de pagina die ook niet uitvoeren, wat er ook in een bestand staat.
change('src/js/libs/popup.js', ['onchange="POP.onChangeEvent();"', 'data-pop="1"', 6], ['onclick="POP.onChangeEvent();"', 'data-pop="1"'],
  ["oninput=\"document.getElementById(\\'pv' + i + '\\').innerHTML = '\n\t\t\t\t\t\t\t+ 'Math.round(this.value*100) / 100;POP.preview_handler();\" '", "data-pv=\"pv' + i + '\" '"]);
change('src/js/main.js', ["window.miniPaint = app.Embed;", `window.miniPaint = app.Embed;
document.addEventListener('change', e => { if (e.target.dataset?.pop) window.POP?.onChangeEvent(); });
document.addEventListener('input', e => { const id = e.target.dataset?.pv; if (id) { document.getElementById(id).textContent = Math.round(e.target.value * 100) / 100; window.POP?.preview_handler(); } });`]);

// De plaats waar een foto gemaakt is, gaat niet naar Google Maps, ook niet met een klik.
change('src/js/modules/image/information.js', [`'<a href="https://www.google.com/maps?q=' + coordinates + '" target="_blank" '\n\t\t\t\t\t\t+ 'rel="noopener noreferrer">' + coordinates + '</a>'`, 'coordinates']);
change('src/js/tools/media.js', ['https://pixabay.com/api/', '/geen/']);
change('src/js/tools/text.js', ['https://www.googleapis.com/webfonts/v1/webfonts', '/geen'], ['new Google_fonts_search_class().show();', '']);
change('src/js/modules/file/open.js', ['\t\tthis.maybe_file_open_url_handler();\n', '']);
change('webpack.config.js', ['devtool: "cheap-module-source-map"', 'devtool: false'], ['	plugins: [\n', `	plugins: [
		new webpack.NormalModuleReplacementPlugin(/FileSaver\\.min\\.js$/, path.resolve(__dirname, 'src/js/fw3/bewaar.js')),
		new webpack.NormalModuleReplacementPlugin(/libs\\/ai\\/ai\\.js$/, path.resolve(__dirname, 'src/js/fw3/geen-ai.js')),
		new webpack.NormalModuleReplacementPlugin(/^webfontloader$/, path.resolve(__dirname, 'src/js/fw3/geen-lettertypes.js')),
`]);
