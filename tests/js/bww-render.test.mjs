// The in-browser engine module (src/BwwRender.Browser/wwwroot/bww-render.js), run in node without a browser.
// Run: node --test tests/js/*.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { prepareSvg, playerTempo, openBww, engraveTune, printPages } from '../../src/BwwRender.Browser/wwwroot/bww-render.js';

// The same cases the C# WebSvg tests run, so the two implementations cannot drift apart.
const cases = JSON.parse(readFileSync(fileURLToPath(new URL('../BwwRender.Tests/Fixtures/web-svg-cases.json', import.meta.url)), 'utf8'));

test('the shared case list is there', () => {
  assert.ok(cases.length >= 18);
  assert.ok(cases.some((c) => c.expected === null));
});

for (const c of cases) {
  test(`prepareSvg: ${c.name}`, () => {
    const actual = prepareSvg(c.svg, c.idPrefix, c.sourceId, c.layout, c.label);
    assert.equal(actual, c.expected);
  });
}

test('prepareSvg encodes a label like WebUtility.HtmlEncode (apostrophe and Latin-1 letters too)', () => {
  const svg = prepareSvg('<svg><g/></svg>', 'm1-', 1, 'desktop', "Farewell to Nigg's Café");
  assert.match(svg, /aria-label="Farewell to Nigg&#39;s Caf&#233;"/);
});

test('playerTempo: the tune\'s tempo when it is 20 to 300, else 80', () => {
  for (const [from, want] of [[20, 20], [300, 300], [96, 96], [19, 80], [301, 80], [0, 80], [-5, 80], [null, 80], [undefined, 80], [NaN, 80], ['120', 80]]) {
    assert.equal(playerTempo(from), want, `playerTempo(${from})`);
  }
});

// A stand-in for the engine: the .NET exports and Verovio's toolkit, recording what the module asks of them.
function fakeEngine({ svg = '<svg viewBox="0 0 1 1" id="r"><g id="n1"/></svg>', pages = 1, parse } = {}) {
  const calls = [];
  const engine = {
    layouts: { desktop: { scale: 46 }, phone: { scale: 34 }, print: { scale: 50 } },
    interop: {
      Open(bytes, letters, encodedBreaks) {
        calls.push(['Open', letters, encodedBreaks]);
        return JSON.stringify(parse ?? {
          ok: true, note: null, title: 'Tune', bars: 8, notes: 31, tempo: 90, timeline: { events: [] },
          diagnostics: [{ line: 3, column: 4, message: 'odd' }], barIssues: ['bar 2 is short'],
          mei: encodedBreaks ? '<mei breaks/>' : '<mei reflowed/>',
        });
      },
    },
    verovioModule: {},
    VerovioToolkit: class {
      setOptions(o) { calls.push(['options', o]); }
      loadData(mei) { calls.push(['load', mei]); return mei !== 'bad'; }
      getPageCount() { return pages; }
      renderToSVG(n) { return svg.replace('id="r"', `id="r${n}"`); }
      destroy() { calls.push(['destroy']); }
    },
  };
  return { engine, calls };
}

test('openBww gives both sheets prepared with m1- and m1p-, the problems, the tempo and the timeline', async () => {
  const { engine, calls } = fakeEngine();
  const r = await openBww(engine, new Uint8Array([1]), undefined, { fallbackTitle: 'x' });
  assert.equal(r.ok, true);
  assert.equal(r.title, 'Tune');
  assert.equal(r.bars, 8);
  assert.equal(r.notes, 31);
  assert.equal(r.tempo, 90);
  assert.deepEqual(r.problems, ['Line 3, column 4: odd', 'Bar check: bar 2 is short']);
  assert.deepEqual(r.timeline, { events: [] });
  assert.equal(r.mei, '<mei breaks/>');
  assert.match(r.desktopSvg, /^<svg class="kt-music kt-music--desktop" data-music-source="1" data-music-layout="desktop" role="img" aria-label="Tune, sheet music with letters"/);
  assert.match(r.desktopSvg, /id="m1-r1"/);
  assert.match(r.phoneSvg, /kt-music--phone/);
  assert.match(r.phoneSvg, /id="m1p-r1"/);
  assert.deepEqual(calls.filter((c) => c[0] === 'Open'), [['Open', true, true], ['Open', true, false]]);
  assert.deepEqual(calls.filter((c) => c[0] === 'options').map((c) => c[1]), [{ scale: 46 }, { scale: 34 }]);
  assert.equal(calls.filter((c) => c[0] === 'destroy').length, 2);
});

test('openBww uses the layouts it is given, and names an untitled tune after the fallback', async () => {
  const { engine, calls } = fakeEngine({ parse: { ok: true, title: '', bars: 1, notes: 1, tempo: null, timeline: null, diagnostics: [], barIssues: [], mei: 'm' } });
  const r = await openBww(engine, new Uint8Array(), { desktop: { a: 1 }, phone: { b: 2 } }, { fallbackTitle: 'march' });
  assert.equal(r.title, 'march');
  assert.equal(r.tempo, 80);
  assert.deepEqual(calls.filter((c) => c[0] === 'options').map((c) => c[1]), [{ a: 1 }, { b: 2 }]);
});

test('openBww reports a file that cannot be read, an engraving failure and SVG that is not plain', async () => {
  const unreadable = await openBww(fakeEngine({ parse: { ok: false, note: 'Not a .bww file.' } }).engine, new Uint8Array());
  assert.deepEqual([unreadable.ok, unreadable.note], [false, 'Not a .bww file.']);

  const bad = await openBww(fakeEngine({ parse: { ok: true, title: 'T', bars: 1, notes: 1, diagnostics: [], barIssues: [], mei: 'bad' } }).engine, new Uint8Array());
  assert.equal(bad.ok, false);
  assert.match(bad.note, /could not be engraved: Verovio could not read the music/);

  const scripted = await openBww(fakeEngine({ svg: '<svg><script>x</script></svg>' }).engine, new Uint8Array());
  assert.equal(scripted.ok, false);
  assert.match(scripted.note, /not plain SVG/);
});

test('engraveTune returns every page; printPages prepares them as m9<n>- print pages', () => {
  const { engine, calls } = fakeEngine({ pages: 2 });
  const pages = engraveTune(engine, '<mei/>', { scale: 50 });
  assert.equal(pages.length, 2);
  assert.deepEqual(calls.find((c) => c[0] === 'options')[1], { scale: 50 });
  const printed = printPages(engine, '<mei/>', 'Tune');
  assert.equal(printed.length, 2);
  assert.match(printed[1], /id="m91-r2"/);
  assert.match(printed[1], /kt-music--print/);
  assert.match(printed[1], /aria-label="Tune, page 2"/);
});

test('the module can be imported without a browser', () => {
  assert.equal(typeof globalThis.document, 'undefined');
});
