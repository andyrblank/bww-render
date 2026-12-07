// The in-browser engine module (src/BwwRender.Browser/wwwroot/bww-render.js, compiled from Client/bww-render.ts), run in node without a browser.
// Run: npm test (or node --test tests/js/*.test.mts)
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import {
  prepareSvg,
  playerTempo,
  openBww,
  openBwwm,
  engraveScore,
  printScorePages,
  buildBwwm,
  engraveTune,
  printPages,
  type Engine,
} from '../../src/BwwRender.Browser/wwwroot/bww-render.js';

const cases = JSON.parse(readFileSync(fileURLToPath(new URL('../BwwRender.Tests/Fixtures/web-svg-cases.json', import.meta.url)), 'utf8'));

test('the shared case list is there', () => {
  assert.ok(cases.length >= 18);
  assert.ok(cases.some((c: { expected: string | null }) => c.expected === null));
});

for (const c of cases) {
  test(`prepareSvg: ${c.name}`, () => {
    const actual = prepareSvg(c.svg, c.idPrefix, c.sourceId, c.layout, c.label);
    assert.equal(actual, c.expected);
  });
}

test('prepareSvg encodes a label like WebUtility.HtmlEncode (apostrophe and Latin-1 letters too)', () => {
  const svg = prepareSvg('<svg><g/></svg>', 'm1-', 1, 'desktop', "Farewell to Nigg's Café");
  assert.match(svg!, /aria-label="Farewell to Nigg&#39;s Caf&#233;"/);
});

test('playerTempo: the tune\'s tempo when it is 20 to 300, else 80', () => {
  for (const [from, want] of [[20, 20], [300, 300], [96, 96], [19, 80], [301, 80], [0, 80], [-5, 80], [null, 80], [undefined, 80], [NaN, 80]] as const) {
    assert.equal(playerTempo(from), want, `playerTempo(${from})`);
  }
});

function fakeEngine({
  svg = '<svg viewBox="0 0 1 1" id="r"><g id="n1"/></svg>',
  pages = 1,
  parse,
  bwwm,
  score,
  builtBwwm,
}: {
  svg?: string;
  pages?: number;
  parse?: Record<string, unknown>;
  bwwm?: Record<string, unknown>;
  score?: Record<string, unknown>;
  builtBwwm?: Record<string, unknown>;
} = {}) {
  const calls: unknown[][] = [];
  const engine: Engine = {
    layouts: {
      desktop: { scale: 46 },
      phone: { scale: 34 },
      print: { scale: 50 },
      scoreDesktop: { scale: 46, spacingStaff: 16 },
      scorePhone: { scale: 34, spacingStaff: 16 },
      scorePrint: { scale: 50, spacingStaff: 16 },
    },
    version: '2026-12-05',
    interop: {
      Open(_bytes, letters, encodedBreaks) {
        calls.push(['Open', letters, encodedBreaks]);
        return JSON.stringify(parse ?? {
          ok: true, note: null, title: 'Tune', bars: 8, notes: 31, tempo: 90, timeline: { events: [] },
          diagnostics: [{ line: 3, column: 4, message: 'odd' }], barIssues: ['bar 2 is short'],
          mei: encodedBreaks ? '<mei breaks/>' : '<mei reflowed/>',
        });
      },
      OpenBwwm(_bytes, letters, encodedBreaks) {
        calls.push(['OpenBwwm', letters, encodedBreaks]);
        return JSON.stringify(bwwm ?? {
          ok: true,
          note: null,
          title: 'Two Part Tune',
          parts: [
            {
              id: 'p1', name: 'Piper 1', description: 'Melody', order: 1, title: 'Two Part Tune', type: 'March',
              composer: 'Trad', meters: ['4/4'], bars: 8, notes: 32, tempo: 88, diagnostics: [], barIssues: [],
              mei: encodedBreaks ? '<mei p1/>' : '<mei p1 reflow/>', timeline: { events: [], totalBeats: 64 },
              bww: '& 4_4 LA_4 !t', playsTogether: true, stacks: true, compatibilityReason: null,
            },
            {
              id: 'p2', name: 'Piper 2', description: null, order: 2, title: 'Two Part Tune', type: 'March',
              composer: 'Trad', meters: ['4/4'], bars: 8, notes: 32, tempo: 88, diagnostics: [], barIssues: [],
              mei: encodedBreaks ? '<mei p2/>' : '<mei p2 reflow/>', timeline: { events: [], totalBeats: 64 },
              bww: '& 4_4 C_4 !t', playsTogether: true, stacks: true, compatibilityReason: null,
            },
          ],
        });
      },
      CombineToScore(reqJson) {
        const req = JSON.parse(reqJson);
        calls.push(['CombineToScore', req.encodedBreaks, req.parts.length]);
        return JSON.stringify(score ?? {
          ok: true,
          note: null,
          mei: req.encodedBreaks ? '<score-mei breaks/>' : '<score-mei reflow/>',
        });
      },
      BuildBwwm(reqJson) {
        const req = JSON.parse(reqJson);
        calls.push(['BuildBwwm', req.parts.length]);
        return JSON.stringify(builtBwwm ?? { ok: true, note: null, xml: '<bwwm version="1"/>' });
      },
    },
    verovioModule: {},
    VerovioToolkit: class {
      setOptions(o: Record<string, unknown>) { calls.push(['options', o]); }
      loadData(mei: string) { calls.push(['load', mei]); return mei !== 'bad'; }
      getPageCount() { return pages; }
      renderToSVG(n: number) { return svg.replace('id="r"', `id="r${n}"`); }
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
});

test('openBwwm engraves each part and preserves compatibility metadata', async () => {
  const { engine } = fakeEngine();
  const res = await openBwwm(engine, new Uint8Array([1, 2]));
  assert.equal(res.ok, true);
  assert.equal(res.title, 'Two Part Tune');
  assert.equal(res.parts.length, 2);
  assert.match(res.parts[0].desktopSvg, /id="m1-r1"/);
  assert.match(res.parts[1].desktopSvg, /id="m2-r1"/);
  assert.equal(res.parts[1].stacks, true);
  assert.equal(res.parts[1].tempo, 88);
});

test('engraveScore and printScorePages prepare k- / kp- / k9n- SVGs with score layouts', async () => {
  const { engine, calls } = fakeEngine({ pages: 2 });
  const score = await engraveScore(engine, [
    { sourceId: 1, id: 'p1', name: 'Piper 1', order: 1, bww: '& 4_4 LA_4 !t' },
    { sourceId: 2, id: 'p2', name: 'Piper 2', order: 2, bww: '& 4_4 C_4 !t' },
  ], undefined, { title: 'Boys' });
  assert.equal(score.ok, true);
  assert.match(score.desktopSvg, /id="k-r1"/);
  assert.match(score.phoneSvg, /id="kp-r1"/);
  assert.ok(calls.some((c) => c[0] === 'options' && (c[1] as { spacingStaff?: number }).spacingStaff === 16));

  const printed = printScorePages(engine, score.mei, 'Boys');
  assert.equal(printed.length, 2);
  assert.match(printed[1], /id="k91-r2"/);
  assert.match(printed[1], /Boys, score page 2/);
});

test('buildBwwm delegates to interop.BuildBwwm', () => {
  const { engine } = fakeEngine();
  const built = buildBwwm(engine, [{ id: 'p1', name: 'Piper 1', order: 1, bww: '& 4_4 LA_4 !t' }]);
  assert.equal(built.ok, true);
  assert.equal(built.xml, '<bwwm version="1"/>');
});

test('engraveTune returns every page; printPages prepares them as m9<n>- print pages', () => {
  const { engine, calls } = fakeEngine({ pages: 2 });
  const pages = engraveTune(engine, '<mei/>', { scale: 50 });
  assert.equal(pages.length, 2);
  assert.deepEqual(calls.find((c) => c[0] === 'options')![1], { scale: 50 });
  const printed = printPages(engine, '<mei/>', 'Tune');
  assert.equal(printed.length, 2);
  assert.match(printed[1], /id="m91-r2"/);
  assert.match(printed[1], /kt-music--print/);
  assert.match(printed[1], /aria-label="Tune, page 2"/);
});

test('the module can be imported without a browser', () => {
  assert.equal(typeof globalThis.document, 'undefined');
});
