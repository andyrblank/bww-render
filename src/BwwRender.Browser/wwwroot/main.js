// The demo page's script: opens a .bww with bww-render.js and shows the desktop sheet with its letters.
// The engine is next to this page (the published folder holds _framework/). Verovio's JavaScript is not part of the
// publish: serve native/out/verovio-js (see native/fetch-verovio-js.sh) and name it with ?verovio=<folder url>,
// default ./verovio/.
import { loadEngine, openBww } from './bww-render.js';

const query = new URLSearchParams(location.search);
const verovioBase = query.get('verovio') ?? './verovio/';
const $ = (selector) => document.querySelector(selector);
const status = (text) => { $('#status').textContent = text; };

$('#file').addEventListener('change', async (event) => {
  const file = event.target.files[0];
  if (!file) return;
  $('#result').hidden = true;
  try {
    status('Loading the music engine…');
    const engine = await loadEngine({ engineBase: './', verovioBase });
    status(`Reading ${file.name}…`);
    const tune = await openBww(engine, new Uint8Array(await file.arrayBuffer()), undefined, {
      fallbackTitle: file.name.replace(/\.bww$/i, ''),
      beforeEngrave: () => { status('Engraving…'); return new Promise(requestAnimationFrame); },
    });
    if (!tune.ok) { status(tune.note); return; }
    $('#title').textContent = tune.title;
    $('#problems').replaceChildren(...tune.problems.map((text) => Object.assign(document.createElement('li'), { textContent: text })));
    $('#problems').hidden = tune.problems.length === 0;
    $('#sheet').innerHTML = tune.desktopSvg;
    $('#result').hidden = false;
    status(`${tune.title}: ${tune.bars} bars, ${tune.notes} notes, tempo ${tune.tempo}. Shown from your computer; nothing was uploaded.`);
  } catch (error) {
    status(`The music engine could not load: ${error.message}`);
  }
});
