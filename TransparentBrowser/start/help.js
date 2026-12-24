const items = [...document.querySelectorAll('.item')], zoek = document.getElementById('zoek'), stand = document.getElementById('stand');
const plat = t => t.toLowerCase().normalize('NFD').replace(/[\u0300-\u036f]/g, '');
const tekst = new Map(items.map(i => [i, plat(i.textContent)]));
zoek.oninput = () => {
  const woorden = plat(zoek.value).split(/\s+/).filter(Boolean);
  const raak = items.filter(i => { const past = woorden.every(w => tekst.get(i).includes(w)); i.hidden = !past; return past; });
  for (const i of items) i.open = woorden.length > 0 && raak.length <= 3 && !i.hidden;
  stand.textContent = !woorden.length ? '' : raak.length === 0 ? 'Niets gevonden. Probeer een ander woord.' : raak.length === 1 ? '1 onderwerp' : raak.length + ' onderwerpen';
};
const toon = () => { const doel = document.getElementById(decodeURIComponent(location.hash.slice(1))); if (doel && doel.matches('details')) { doel.hidden = false; doel.open = true; doel.scrollIntoView(); } };
addEventListener('hashchange', toon);
toon();
