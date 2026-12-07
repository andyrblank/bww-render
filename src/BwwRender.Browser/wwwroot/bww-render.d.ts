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
export declare const PLAYER_TEMPO: Readonly<{
    min: 20;
    max: 300;
    fallback: 80;
}>;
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
export declare function playerTempo(fromTune: number | null | undefined): number;
export declare function prepareSvg(svg: string, idPrefix: string, sourceId: number, layout: string, label?: string | null): string | null;
export declare function loadEngine({ engineBase, verovioBase }?: {
    engineBase?: string;
    verovioBase: string;
}): Promise<Engine>;
export declare function engraveTune(engine: Engine, mei: string, options: LayoutOptions): string[];
export declare function printPages(engine: Engine, mei: string, title: string, layouts?: LayoutsMap): string[];
export declare function printScorePages(engine: Engine, scoreMei: string, title: string, layouts?: LayoutsMap): string[];
export declare function openBww(engine: Engine, bytes: Uint8Array, layouts?: LayoutsMap, options?: {
    fallbackTitle?: string;
    beforeEngrave?: () => void | Promise<void>;
}): Promise<OpenedTune>;
export declare function openBwwm(engine: Engine, bytes: Uint8Array, layouts?: LayoutsMap, options?: {
    fallbackTitle?: string;
    beforeEngrave?: () => void | Promise<void>;
}): Promise<OpenedArrangement>;
export declare function engraveScore(engine: Engine, parts: ScorePartSpec[], layouts?: LayoutsMap, options?: {
    title?: string;
    beforeEngrave?: () => void | Promise<void>;
}): Promise<EngravedScore>;
export declare function buildBwwm(engine: Engine, parts: Array<{
    id: string;
    name: string;
    description?: string | null;
    order: number;
    bww: string;
}>): BuiltBwwm;
