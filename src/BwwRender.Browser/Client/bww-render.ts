/**
 * bww-render in the browser: the whole of "open a .bww or .bwwm and engrave it" that is not a site's own page work.
 *
 * The module is published next to `_framework/` (the .NET WebAssembly build of bww-render). It reads a file's bytes in
 * the page (nothing is uploaded), parses them with the .NET exports (notes, letters, MEI, timeline, BWWM), engraves
 * the MEI with Verovio's WebAssembly toolkit, and prepares the SVG for inlining.
 *
 * Nothing here touches `document` or `window` at load time, so the module imports cleanly in node.
 *
 * @module bww-render
 */

const DANGEROUS = /<\s*(script|foreignObject|iframe|object|embed)\b|javascript:/i;
const EVENT_HANDLER = /<[^>]*\son[a-z]+\s*=/i;

export const PLAYER_TEMPO = Object.freeze({ min: 20, max: 300, fallback: 80 });

export type LayoutOptions = Record<string, string | number | boolean>;

export interface LayoutsMap {
  desktop?: LayoutOptions;
  phone?: LayoutOptions;
  print?: LayoutOptions;
  scoreDesktop?: LayoutOptions;
  scorePhone?: LayoutOptions;
  scorePrint?: LayoutOptions;
}

export interface VerovioToolkitInstance {
  setOptions(options: LayoutOptions): void;
  loadData(mei: string): boolean;
  getPageCount(): number;
  renderToSVG(pageNumber: number): string;
  destroy?: () => void;
}

export interface BwwInteropExports {
  Open(bytes: Uint8Array, letters: boolean, encodedBreaks: boolean): string;
  OpenBwwm?(bytes: Uint8Array, letters: boolean, encodedBreaks: boolean): string;
  CombineToScore?(requestJson: string): string;
  BuildBwwm?(requestJson: string): string;
  EngraverVersion?(): string;
  Layouts?(): string;
}

export interface Engine {
  interop: BwwInteropExports;
  verovioModule: unknown;
  VerovioToolkit: new (verovioModule: unknown) => VerovioToolkitInstance;
  layouts: Required<Pick<LayoutsMap, 'desktop' | 'phone' | 'print'>> & LayoutsMap;
  version: string | null;
}

export interface OpenedTune {
  ok: boolean;
  note: string | null;
  title: string;
  bars: number;
  notes: number;
  tempo: number;
  tuneTempo: number | null;
  problems: string[];
  mei: string;
  desktopSvg: string;
  phoneSvg: string;
  timeline: unknown;
}

export interface OpenedArrangementPart {
  id: string;
  name: string;
  description: string | null;
  order: number;
  sourceId: number;
  title: string;
  type: string;
  composer: string;
  meters: string[];
  bars: number;
  notes: number;
  tempo: number;
  tuneTempo: number | null;
  problems: string[];
  mei: string;
  desktopSvg: string;
  phoneSvg: string;
  timeline: unknown;
  bww: string;
  playsTogether: boolean;
  stacks: boolean;
  compatibilityReason: string | null;
}

export interface OpenedArrangement {
  ok: boolean;
  note: string | null;
  title: string;
  parts: OpenedArrangementPart[];
}

export interface ScorePartSpec {
  sourceId: number;
  id: string;
  name: string;
  description?: string | null;
  order: number;
  bww: string;
}

export interface EngravedScore {
  ok: boolean;
  note: string | null;
  mei: string;
  desktopSvg: string;
  phoneSvg: string;
}

export interface BuiltBwwm {
  ok: boolean;
  note: string | null;
  xml: string;
}

interface RawDiagnostic {
  line: number;
  column: number;
  message: string;
}

interface RawOpenResult {
  ok: boolean;
  note?: string | null;
  title?: string;
  bars?: number;
  notes?: number;
  tempo?: number | null;
  diagnostics?: RawDiagnostic[];
  barIssues?: string[];
  mei?: string;
  timeline?: unknown;
}

interface RawOpenBwwmPart extends RawOpenResult {
  id: string;
  name: string;
  description?: string | null;
  order: number;
  type?: string;
  composer?: string;
  meters?: string[];
  bww: string;
  playsTogether: boolean;
  stacks: boolean;
  compatibilityReason?: string | null;
}

interface RawOpenBwwmResult {
  ok: boolean;
  note?: string | null;
  title?: string;
  parts?: RawOpenBwwmPart[];
}

export function playerTempo(fromTune: number | null | undefined): number {
  return typeof fromTune === 'number' && fromTune >= PLAYER_TEMPO.min && fromTune <= PLAYER_TEMPO.max
    ? fromTune
    : PLAYER_TEMPO.fallback;
}

function htmlEncode(text: string): string {
  return String(text).replace(/[&<>"'\u00A0-\u00FF]/g, (ch) => {
    switch (ch) {
      case '&': return '&amp;';
      case '<': return '&lt;';
      case '>': return '&gt;';
      case '"': return '&quot;';
      case "'": return '&#39;';
      default: return `&#${ch.charCodeAt(0)};`;
    }
  });
}

export function prepareSvg(
  svg: string,
  idPrefix: string,
  sourceId: number,
  layout: string,
  label: string | null = null,
): string | null {
  let text = String(svg).replace(/^\uFEFF+/, '').trim();
  if (!/^<svg[\s>]/.test(text) || DANGEROUS.test(text) || EVENT_HANDLER.test(text)) return null;
  const ids = new Set([...text.matchAll(/(?<=\s)id="([^"]*)"/g)].map((m) => m[1]));
  text = text.replace(/<style\b[\s\S]*?<\/style>/gi, (block) =>
    block.replace(/#([A-Za-z_][\w-]*)/g, (m, id) => (ids.has(id) ? `#${idPrefix}${id}` : m)));
  text = text.replace(/(?<=\s)id="([^"]*)"/g, (_m, id) => `id="${idPrefix}${id}"`);
  text = text.replace(/href="#([^"]*)"/g, (_m, id) => `href="#${idPrefix}${id}"`);
  text = text.replace(/url\(#([^)"']*)\)/g, (_m, id) => `url(#${idPrefix}${id})`);
  text = text.replace(/<desc\b[^>]*>[\s\S]*?<\/desc>/gi, '');
  const name = label == null ? '' : ` role="img" aria-label="${htmlEncode(label)}"`;
  return `<svg class="kt-music kt-music--${layout}" data-music-source="${sourceId}" data-music-layout="${layout}"${name}` + text.slice(4);
}

const loading = new Map<string, Promise<Engine>>();

function folder(base: string | undefined, fallback?: string): string {
  const root = typeof document !== 'undefined' && document.baseURI ? document.baseURI : import.meta.url;
  const url = new URL(base ?? fallback ?? './', root).href;
  return url.endsWith('/') ? url : `${url}/`;
}

export function loadEngine({ engineBase, verovioBase }: { engineBase?: string; verovioBase: string } = {} as { verovioBase: string }): Promise<Engine> {
  if (!verovioBase) return Promise.reject(new TypeError('loadEngine needs verovioBase, the folder holding verovio-module.mjs.'));
  const engine = folder(engineBase, new URL('./', import.meta.url).href).replace(/_framework\/$/, '');
  const verovio = folder(verovioBase);
  const key = `${engine}|${verovio}`;
  if (!loading.has(key)) {
    const started = loadFrom(engine, verovio);
    loading.set(key, started);
    started.catch(() => loading.delete(key));
  }
  return loading.get(key)!;
}

async function loadFrom(engine: string, verovio: string): Promise<Engine> {
  const [{ dotnet }, { default: createVerovioModule }, { VerovioToolkit }] = await Promise.all([
    import(`${engine}_framework/dotnet.js`),
    import(`${verovio}verovio-module.mjs`),
    import(`${verovio}verovio.mjs`),
  ]);
  const runtime = await dotnet.create();
  const exports = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
  const interop: BwwInteropExports = exports.BwwRender.Browser.BwwInterop;
  return {
    interop,
    verovioModule: await createVerovioModule(),
    VerovioToolkit,
    layouts: JSON.parse(interop.Layouts!()),
    version: interop.EngraverVersion?.() ?? null,
  };
}

export function engraveTune(engine: Engine, mei: string, options: LayoutOptions): string[] {
  const toolkit = new engine.VerovioToolkit(engine.verovioModule);
  try {
    toolkit.setOptions(options);
    if (!toolkit.loadData(mei)) throw new Error('Verovio could not read the music.');
    const pages: string[] = [];
    for (let n = 1; n <= toolkit.getPageCount(); n++) pages.push(toolkit.renderToSVG(n));
    return pages;
  } finally {
    toolkit.destroy?.();
  }
}

export function printPages(engine: Engine, mei: string, title: string, layouts?: LayoutsMap): string[] {
  const options = layouts?.print ?? engine.layouts.print;
  return engraveTune(engine, mei, options)
    .map((page, i) => prepareSvg(page, `m9${i}-`, 1, 'print', `${title}, page ${i + 1}`))
    .filter((page): page is string => page !== null);
}

export function printScorePages(engine: Engine, scoreMei: string, title: string, layouts?: LayoutsMap): string[] {
  const options = layouts?.scorePrint ?? engine.layouts.scorePrint ?? layouts?.print ?? engine.layouts.print;
  return engraveTune(engine, scoreMei, options)
    .map((page, i) => prepareSvg(page, `k9${i}-`, 1, 'print', `${title}, score page ${i + 1}`))
    .filter((page): page is string => page !== null);
}

function formatProblems(diagnostics: RawDiagnostic[] = [], barIssues: string[] = []): string[] {
  return diagnostics
    .map((d) => `Line ${d.line}, column ${d.column}: ${d.message}`)
    .concat(barIssues.map((b) => `Bar check: ${b}`));
}

export async function openBww(
  engine: Engine,
  bytes: Uint8Array,
  layouts?: LayoutsMap,
  options: { fallbackTitle?: string; beforeEngrave?: () => void | Promise<void> } = {},
): Promise<OpenedTune> {
  const fail = (note: string, title = ''): OpenedTune => ({
    ok: false, note, title, bars: 0, notes: 0, tempo: PLAYER_TEMPO.fallback, tuneTempo: null,
    problems: [], mei: '', desktopSvg: '', phoneSvg: '', timeline: null,
  });
  const parsed: RawOpenResult = JSON.parse(engine.interop.Open(bytes, true, true));
  if (!parsed.ok) return fail(parsed.note || 'This file could not be read.');
  const reflowed: RawOpenResult = JSON.parse(engine.interop.Open(bytes, true, false));
  const problems = formatProblems(parsed.diagnostics, parsed.barIssues);
  const title = parsed.title || options.fallbackTitle || 'Untitled tune';
  const label = `${title}, sheet music with letters`;

  await options.beforeEngrave?.();
  let desktop: string, phone: string;
  try {
    desktop = engraveTune(engine, parsed.mei ?? '', layouts?.desktop ?? engine.layouts.desktop)[0];
    phone = engraveTune(engine, reflowed.mei ?? '', layouts?.phone ?? engine.layouts.phone)[0];
  } catch (error) {
    const message = error instanceof Error ? error.message : String(error);
    return fail(`This tune could not be engraved: ${message}`, title);
  }
  const desktopSvg = prepareSvg(desktop, 'm1-', 1, 'desktop', label);
  const phoneSvg = prepareSvg(phone, 'm1p-', 1, 'phone', label);
  if (desktopSvg === null || phoneSvg === null) return fail('The engraved music was not plain SVG, so it is not shown.', title);

  return {
    ok: true,
    note: parsed.note ?? null,
    title,
    bars: parsed.bars ?? 0,
    notes: parsed.notes ?? 0,
    tempo: playerTempo(parsed.tempo),
    tuneTempo: parsed.tempo ?? null,
    problems,
    mei: parsed.mei ?? '',
    desktopSvg,
    phoneSvg,
    timeline: parsed.timeline ?? null,
  };
}

export async function openBwwm(
  engine: Engine,
  bytes: Uint8Array,
  layouts?: LayoutsMap,
  options: { fallbackTitle?: string; beforeEngrave?: () => void | Promise<void> } = {},
): Promise<OpenedArrangement> {
  const fail = (note: string, title = ''): OpenedArrangement => ({ ok: false, note, title, parts: [] });
  if (!engine.interop.OpenBwwm) return fail('This copy of the engine does not support .bwwm files.');

  const parsed: RawOpenBwwmResult = JSON.parse(engine.interop.OpenBwwm(bytes, true, true));
  if (!parsed.ok) return fail(parsed.note || 'This .bwwm file could not be read.');
  const reflowed: RawOpenBwwmResult = JSON.parse(engine.interop.OpenBwwm(bytes, true, false));
  if (!reflowed.ok) return fail(reflowed.note || 'This .bwwm file could not be read.');

  const title = parsed.title || options.fallbackTitle || 'Untitled arrangement';
  const rawParts = parsed.parts ?? [];
  const reflowParts = reflowed.parts ?? [];
  if (rawParts.length === 0) return fail('This .bwwm file contains no parts.', title);

  await options.beforeEngrave?.();
  const parts: OpenedArrangementPart[] = [];
  for (let i = 0; i < rawParts.length; i++) {
    const p = rawParts[i];
    const r = reflowParts[i] ?? p;
    const sourceId = i + 1;
    const partTitle = p.title || title;
    const label = `${partTitle} (${p.name}), sheet music with letters`;
    let desktop: string, phone: string;
    try {
      desktop = engraveTune(engine, p.mei ?? '', layouts?.desktop ?? engine.layouts.desktop)[0];
      phone = engraveTune(engine, r.mei ?? '', layouts?.phone ?? engine.layouts.phone)[0];
    } catch (error) {
      const message = error instanceof Error ? error.message : String(error);
      return fail(`Part "${p.name}" could not be engraved: ${message}`, title);
    }
    const desktopSvg = prepareSvg(desktop, `m${sourceId}-`, sourceId, 'desktop', label);
    const phoneSvg = prepareSvg(phone, `m${sourceId}p-`, sourceId, 'phone', label);
    if (desktopSvg === null || phoneSvg === null) {
      return fail(`The engraved music for "${p.name}" was not plain SVG, so it is not shown.`, title);
    }

    parts.push({
      id: p.id,
      name: p.name,
      description: p.description ?? null,
      order: p.order,
      sourceId,
      title: partTitle,
      type: p.type ?? '',
      composer: p.composer ?? '',
      meters: p.meters ?? [],
      bars: p.bars ?? 0,
      notes: p.notes ?? 0,
      tempo: playerTempo(p.tempo),
      tuneTempo: p.tempo ?? null,
      problems: formatProblems(p.diagnostics, p.barIssues),
      mei: p.mei ?? '',
      desktopSvg,
      phoneSvg,
      timeline: p.timeline ?? null,
      bww: p.bww,
      playsTogether: p.playsTogether,
      stacks: p.stacks,
      compatibilityReason: p.compatibilityReason ?? null,
    });
  }

  return { ok: true, note: parsed.note ?? null, title, parts };
}

export async function engraveScore(
  engine: Engine,
  parts: ScorePartSpec[],
  layouts?: LayoutsMap,
  options: { title?: string; beforeEngrave?: () => void | Promise<void> } = {},
): Promise<EngravedScore> {
  const fail = (note: string): EngravedScore => ({ ok: false, note, mei: '', desktopSvg: '', phoneSvg: '' });
  if (!engine.interop.CombineToScore) return fail('This copy of the engine does not support combined scores.');

  const breaksRes: { ok: boolean; note?: string | null; mei?: string } = JSON.parse(
    engine.interop.CombineToScore(JSON.stringify({ parts, letters: true, encodedBreaks: true })),
  );
  if (!breaksRes.ok) return fail(breaksRes.note || 'Could not combine the selected parts into a score.');

  const reflowRes: { ok: boolean; note?: string | null; mei?: string } = JSON.parse(
    engine.interop.CombineToScore(JSON.stringify({ parts, letters: true, encodedBreaks: false })),
  );
  if (!reflowRes.ok) return fail(reflowRes.note || 'Could not combine the selected parts into a score.');

  await options.beforeEngrave?.();
  let desktop: string, phone: string;
  try {
    desktop = engraveTune(
      engine,
      breaksRes.mei ?? '',
      layouts?.scoreDesktop ?? engine.layouts.scoreDesktop ?? engine.layouts.desktop,
    )[0];
    phone = engraveTune(
      engine,
      reflowRes.mei ?? '',
      layouts?.scorePhone ?? engine.layouts.scorePhone ?? engine.layouts.phone,
    )[0];
  } catch (error) {
    const message = error instanceof Error ? error.message : String(error);
    return fail(`The combined score could not be engraved: ${message}`);
  }

  const label = `${options.title || 'Combined score'}, score with letters`;
  const firstSourceId = parts[0]?.sourceId ?? 1;
  const desktopSvg = prepareSvg(desktop, 'k-', firstSourceId, 'desktop', label);
  const phoneSvg = prepareSvg(phone, 'kp-', firstSourceId, 'phone', label);
  if (desktopSvg === null || phoneSvg === null) return fail('The engraved score was not plain SVG, so it is not shown.');

  return { ok: true, note: null, mei: breaksRes.mei ?? '', desktopSvg, phoneSvg };
}

export function buildBwwm(engine: Engine, parts: Array<{ id: string; name: string; description?: string | null; order: number; bww: string }>): BuiltBwwm {
  if (!engine.interop.BuildBwwm) return { ok: false, note: 'This copy of the engine does not support building .bwwm files.', xml: '' };
  const result: { ok: boolean; note?: string | null; xml?: string } = JSON.parse(
    engine.interop.BuildBwwm(JSON.stringify({ parts })),
  );
  return { ok: result.ok, note: result.note ?? null, xml: result.xml ?? '' };
}
