import { $, id, info, fail, send, sizeText } from './fw3.js';
try {
  const { name } = await info();
  document.title = $('naam').textContent = name;
  const answer = await fetch(`/inhoud/${id}`);
  if (!answer.ok) throw new Error('Dit archief is niet te lezen.');
  const files = await answer.json();
  const show = () => {
    const word = $('filter').value.toLowerCase(), found = files.filter(f => f.naam.toLowerCase().includes(word));
    $('aantal').textContent = `${found.length} van ${files.length} bestanden`;
    $('lijst').replaceChildren(...found.slice(0, 3000).map(f => {
      const row = document.createElement('tr'), cells = [f.naam, sizeText(f.grootte), ''].map(t => { const c = document.createElement('td'); c.textContent = t; return c; });
      const open = document.createElement('button'); open.textContent = 'Openen'; open.setAttribute('aria-label', `${f.naam} openen`); open.onclick = () => send({ pdf: 'zip', nummer: f.nummer });
      cells[2].append(open); row.append(...cells); return row;
    }));
  };
  $('filter').oninput = show; show();
} catch (error) { fail(error); }
