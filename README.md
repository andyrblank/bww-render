# bww-render

Read, check and engrave **Bagpipe Music Writer** (`.bww`) files. bww-render turns a `.bww` tune into clean sheet music
(SVG, PDF) or a **note-lettered** sheet for pipers who know the notes but don't read music fluently: every melody note
gets its name printed above it, and gracenotes are never labelled.

```
bww-render render tune.bww -o out/ --format svg,pdf,mei
```

It is a .NET 10 library plus a command-line tool. It also converts MusicXML and Celtic Pipes scores into draft BWW.
The tool speaks JSON (`check --json`, `letters --json`) for programs
written in other languages. Engraving is done by [Verovio](https://www.verovio.org/) (LGPL-3.0), which bww-render
loads as a separate native library, in a worker process of its own; see [NOTICE](NOTICE).

The format itself is described in [bww-format-spec](https://github.com/andyrblank/bww-format-spec). The token tables
in [`docs/bww-tokens.json`](docs/bww-tokens.json) are generated from this library's parser and published there too.

## Here There Be Dragons

This project was spun out of a sheet music organizer website built for a volunteer bagpipe band. The code was developed with the help of AI agents (Claude, GitHub Copilot, Codex, and Antigravity/Gemini) both to save time and as a learning experience in agent-assisted development. While the agents were guided with coding and test-driven development practices, there may still be bugs or rough edges.

It is released as open source in the hope that it will be useful to others and improved by the community—issues and pull requests are welcome. It is provided as-is with no warranty (see [LICENSE](LICENSE)), so use at your own risk.

## In the browser

`src/BwwRender.Browser` is the library compiled to WebAssembly plus `wwwroot/bww-render.js`, one ES module with everything a
page needs to open a `.bww` and show it with letters: `loadEngine`, `openBww`, `engraveTune`, `printPages`, `prepareSvg` (the
JS twin of `WebSvg.Prepare`) and `playerTempo` (the twin of `PlayerTempo.For`); the JSDoc block at its top explains the
`layouts` argument. `dotnet publish src/BwwRender.Browser -c Release` puts the module, the demo page and `_framework/` together
in `src/BwwRender.Browser/bin/Release/net10.0/publish/wwwroot/`. Verovio's JavaScript is not in the publish: run
`native/fetch-verovio-js.sh` and serve its output (`native/out/verovio-js`) at `verovio/` next to the page, or open the
demo as `index.html?verovio=<url of that folder>`. Any static server will do if it sends `.mjs` and `.js` as JavaScript and
`.wasm` as `application/wasm`. The module's node tests: `node --test tests/js/*.test.mjs`.

## What you get

| Piece | Package | What it does |
|---|---|---|
| Core | `BwwRender` | Parser (with line/column diagnostics), embellishment table, bar check, note letters, playback timeline (repeats and endings expanded), MEI 5 writer, MusicXML 4.0 writer (`MusicXmlWriter`), direct MusicXML/MXL/CEPX import (`MusicXmlImporter`), Verovio layouts. No dependencies; trimmable. |
| Engraving | `BwwRender.Verovio` | One engraver: `NativeWorkerEngraver` runs Verovio 6.4.1 (its C library, built with `native/build-verovio.sh`) in a worker process per call, so a crash or a hang ends only the worker. The worker is `BwwRender.Verovio.Worker`, a console program shipped with the CLI and built from `BwwRender.Verovio.Native`, which calls the library in its own process and is not public. See [native/README.md](native/README.md) for why and for the timings. |
| PDF | `BwwRender.Pdf` | Draws the SVG pages onto A4 or US Letter PDF pages with Svg.Skia, using bundled fonts so every OS gives the same file. |
| CLI | `BwwRender.Cli` | The `bww-render` dotnet tool (below). |

## Letters

Melody notes are named **G** (Low G), **A** (Low A), **B**, **C**, **D**, **E**, **F**, **HG** (High G) and **HA**
(High A); key signatures and accidentals are ignored. Two D embellishments get their own label, in red:

- **DT**, a D throw: gracenotes from Low G up to C before the D (for example `thrd`).
- **DS**, a D strike: gracenotes from High G down to Low G before the D (for example `gstd`).

Every other D is a plain D. On a PDF the key `HG = High G  HA = High A  G = Low G  A = Low A  DT = D throw  DS = D strike`
is printed at the foot of every lettered page.

## Command line

Install the tool (once it is published):

```
dotnet tool install -g BwwRender.Cli
```

Or run it from a clone: `dotnet run --project src/BwwRender.Cli -- <command> ...`.

`svg` and `pdf` need Verovio's native library and its `data` folder. Build them once with `native/build-verovio.sh`
(CMake and a C++17 compiler; the result is `native/out/`, which the tool finds when it runs from a clone). Anywhere else,
give their places with `--verovio-data <folder>` and `--verovio-library <file>`, or the environment variables
`BWW_VEROVIO_DATA` and `BWW_VEROVIO_LIBRARY` (or `BWW_VEROVIO_NATIVE`, a folder laid out like `native/out`). Without them
`render` says what is missing and how to get it.

```
bww-render render <file|folder> -o <dir> [--format svg,pdf,mei,timeline] [--letters|--no-letters]
                  [--layout desktop|phone|a4|letter] [--verovio-data <folder>] [--verovio-library <file>]
                  [--timeout <seconds>]
bww-render check <file|folder> [--tsv <report.tsv>] [--json]
bww-render letters <file> [--json]
bww-render import <score.musicxml|score.mxl|score.cepx> -o <dir> [--allow-piobaireachd] [--all-scores]
bww-render tokens [--catalog <folder>] [--out <file>]
bww-render coverage --catalog <folder> [--out <file>] [--workers <n>] [--verovio-data <folder>]
                       [--verovio-library <file>] [--timeout <seconds>]
bww-render --version
```

- `render` writes `<name>.svg` (one tall page for `desktop` and `phone`; `<name>-1.svg`, `<name>-2.svg` … for paper
  layouts), `<name>.pdf` (A4, or US Letter with `--layout letter`), `<name>.mei` and `<name>.timeline.json`. A folder is
  rendered file by file, keeping its subfolders. `mei` and `timeline` need no Verovio.
- `check` parses each file and checks that every bar adds up to the time signature (pickups, split bars and the short
  bars around repeats are allowed). It exits with 1 when any file has problems, so it works in CI.
- `letters` prints the note names bar by bar:

  ```
  $ bww-render letters march.bww
  Example March, March, 2/4
  Bar 1: A B   (repeat from here)
  Bar 2: C A DT
  Bar 3: E F HG E
  Bar 4: HA   (repeat back)
  ```

- `import` converts MusicXML (`.musicxml` or `.xml`), compressed MusicXML (`.mxl`) or a Celtic Pipes archive
  (`.cepx`) directly to BWW. Each part gets a separate `<score>-part-01.bww` file, numbered in score order.
  It reports per-part conversion warnings and bar-length findings to stderr. BWW parts hold one pipe melody
  each, so additional voices and chord notes within a part are omitted. The importer keeps embedded
  Celtic Pipes embellishment codes when they agree with the pitches and matches other grace groups by pitch.
  By default it reads the first score from a book and warns that other scores are available.
  Use `--all-scores` to read each score in the archive's order and write numbered
  `<book>-score-01-part-01.bww` files for a multi-score book. Review the drafts before using them.
  `--allow-piobaireachd` includes piobaireachd moves in grace-note matching. Import needs only .NET and
  leaves existing output files in place. Exit code 0 means the parts were written, including drafts with
  warnings. Exit code 1 means the input or output failed, and 2 indicates a usage error.

  In .NET, `MusicXmlImporter.Convert(stream)` returns the parts in score order, with their IDs and display
  names, BWW text, conversion warnings, and bar issues. Use `MusicXmlImporter.ConvertBook(stream)` for all scores.
- `tokens` writes the token tables of the format spec, [`docs/bww-tokens.json`](docs/bww-tokens.json), from the library's
  parser, `Letters` and `MeiWriter`; the spec repository publishes the same file, byte for byte. `--out` defaults to
  `docs/bww-tokens.json`. `--catalog <folder>` counts how often each embellishment is used in the `.bww` files under
  it (the `corpusUses` fields); without it the counts already in the output file are kept, so the command reproduces
  the committed file from the repository alone. Run it again after changing the parser, the letters or the MEI writer;
  `BwwTokensJsonTests` and `TokensCommandTests` check the result.
- `coverage --catalog <folder>` engraves every `.bww` under a folder with the native worker (A4 print layout, letters,
  page header and footer) and writes a markdown report (`--out`, default `COVERAGE.md`) of the tokens that put nothing
  on the page, per class: notes, gracenotes, letters, rests, accidentals, fermatas, text marks, time signatures,
  ties, slurs, tuplets, endings, title, tune type, composer and footer. It exits with 1 when any token is missing.
  `--workers <n>` sets how many engravings run at once (default: the processor count, at most 8). It needs native
  Verovio like `render` (`--verovio-data`, `--verovio-library`, `--timeout`). Over the 4195-file intertechnics catalog
  it takes about two minutes and reports 0 not drawn.



The tune above, as BWW:

```bww
& sharpf sharpc 2_4 I!'' gg LAr_8 'la Bl_16 ! dbc Cr_8 eg LAl_8 thrd D_4 ! gg Er_8 'e Fl_16 dbhg HGr_8 'hg El_16 ! tg HA_4 ''!I
```

### JSON output

`check --json` and `letters --json` write one JSON document to stdout, in UTF-8, with LF line endings, and nothing
else (the text report is not printed; problems with the arguments still go to stderr). The exit codes are the same as
without `--json`: `check` exits with 1 when any file has problems, `letters` with 1 when the file cannot be read.
Names are camelCase; `version` (now 1) changes only when a property is removed or changes meaning, so new properties
may appear. Line and column numbers are 1-based; `bar` numbers count the pickup bar and follow the file.

`check <file|folder> --json` is always `{"version", "files": [...]}`, one entry per file, sorted by path (a single
file gives one entry). Each entry has `file` (the path relative to the folder), `title`, `type`, `composer`, `meters`
(for example `["4/4"]`), `barCount`, `noteCount`, `clean` (readable, has notes, no diagnostics, no bar issues),
`error` (why the file could not be read, else null), `diagnostics` (`line`, `column`, `message`), `barIssues`
(`bar`, `beats`, `expected`, `message`) and `sha256` of the file's bytes.

```
$ bww-render check bad.bww --json
{
  "version": 1,
  "files": [
    {
      "file": "bad.bww", "title": "", "type": "", "composer": "", "meters": ["4/4"],
      "barCount": 1, "noteCount": 2, "clean": false, "error": null,
      "diagnostics": [{"line": 1, "column": 11, "message": "unknown token 'zzz'"}],
      "barIssues": [], "sha256": "EF11FEC0..."
    }
  ]
}
```

`letters <file> --json` describes one file: `version`, `file`, `title`, `type`, `composer`, `meters`, `error`,
`diagnostics` (as above) and `staves`: the printed lines of music in order, each `{"staff": 1, "bars": [...]}`. A bar is
`{"bar", "letters", "repeatStart", "repeatEnd", "ending", "bracket"}`: `letters` are the melody notes' names in playing
order (gracenotes and rests are never named; DT and DS as in the table above), `ending` is the ending's label (`"1."`,
`"2."`, `"2 of 2 & 4"`) or null, and `bracket` is `"si"`, `"do"`, `"bis"`, `"intro"` or null. A file that cannot be read
gives `error` and empty lists.

```
$ bww-render letters march.bww --json
{
  "version": 1, "file": "march.bww", "title": "Example March", "type": "March", "composer": "Example",
  "meters": ["2/4"], "error": null, "diagnostics": [],
  "staves": [
    {"staff": 1, "bars": [
      {"bar": 1, "letters": ["A", "B"], "repeatStart": true, "repeatEnd": false, "ending": null, "bracket": null},
      {"bar": 2, "letters": ["C", "A", "DT"], "repeatStart": false, "repeatEnd": false, "ending": null, "bracket": null},
      {"bar": 3, "letters": ["E", "F", "HG", "E"], "repeatStart": false, "repeatEnd": false, "ending": null, "bracket": null},
      {"bar": 4, "letters": ["HA"], "repeatStart": false, "repeatEnd": true, "ending": null, "bracket": null}
    ]}
  ]
}
```

(The real output has one property per line; it is shortened here.) `render --format mei` writes the MEI for a file, so a
program needs no other parser: `check --json`, `letters --json` and `render --format mei` are what the `omr` project
uses.

## Library

```csharp
using BwwRender;
using BwwRender.Engraving;
using BwwRender.Pdf;
using BwwRender.Verovio;

var text = BwwText.Decode(File.ReadAllBytes("tune.bww"), out _)!;   // UTF-8, else Windows-1252 like BMW saves
var parsed = BwwParser.Parse(text);                                    // parsed.Diagnostics: line, column, message
var issues = BarCheck.Run(parsed.Tune);                                // bars that don't add up
var timeline = Timeline.Build(parsed.Tune);                            // notes in playing order, in beats

var mei = MeiWriter.Write(parsed.Tune, new MeiOptions { Letters = true, EncodedBreaks = true, Header = true });
var engraver = new NativeWorkerEngraver(new NativeWorkerOptions(
    Worker: "BwwRender.Verovio.Worker.dll", VerovioData: "native/out/data", VerovioLibrary: "native/out/win-x64/verovio.dll"));
var result = await engraver.EngraveAsync(mei, [MusicLayouts.DesktopLayout(), MusicLayouts.PrintLayout()]);

File.WriteAllText("tune.svg", result.Pages[MusicLayouts.Desktop][0]);
File.WriteAllBytes("tune.pdf", new SkiaPdfMaker().Make(result.Pages[MusicLayouts.Print], Letters.KeyLine));
```

The shared sheet recipe is in the library too:

- `TuneSheets.EngraveAsync(tune, engraver, ct)` engraves the desktop, print, phone and plain-print sheets with one
  engraver call and returns an `EngravedTune` (SVG pages, `Timeline`, log); `TuneSheets.Layouts(tune)` gives the
  MEI and the four layouts it uses. A desktop or phone layout of more than one page throws `EngravingException`.
- `WebSvg.Prepare(svg, idPrefix, sourceId, layout, label)` makes Verovio's SVG safe and unique to inline in a page, or
  returns null for anything that is not plain engraved SVG. Its cases are in `tests/BwwRender.Tests/Fixtures/web-svg-cases.json`.
- `PlayerTempo.For(tuneTempo)` is the tune's tempo when it is 20 to 300, else 80.

`EngraverVersion.Current` changes whenever the engraved output would; an application that caches engraved files can
store it and engrave again when it changes.

### Multi-part BWWM

Version 1 `.bwwm` is XML holding one complete ordinary BWW text per part. The [BWWM v1 format documentation](docs/bwwm-format.md)
describes the implemented structure, ordering, validation, XML text and line-ending behavior, diagnostics, and export.
For example:

```xml
<bwwm version="1">
  <header>
    <part id="melody" name="Melody" description="Lead pipes" order="1" />
    <part id="harmony" name="Harmony" order="2" />
  </header>
  <blocks>
    <block part="harmony"><![CDATA[Bagpipe Reader:1.0
MIDINoteMappings,(54,56,58,59,61,63,64,66,68,56,58,60,61,63,65,66,68,70,55,57,59,60,62,64,65,67,69)
FrequencyMappings,(370,415,466,494,554,622,659,740,831,415,466,523,554,622,699,740,831,932,392,440,494,523,587,659,699,784,880)
InstrumentMappings,(71,71,45,33,1000,60,70)
GracenoteDurations,(20,40,30,50,100,200,800,1200,250,250,250,500,200)
FontSizes,(90,100,88,80,250)
TuneFormat,(1,0,M,L,500,500,500,500,P,0,0)
"Example",(T,C,0,0,Times New Roman,18,700,0,0,18,0,0,0)
& 2_4 C_4 D_4 !t
]]></block>
    <block part="melody"><![CDATA[Bagpipe Reader:1.0
MIDINoteMappings,(54,56,58,59,61,63,64,66,68,56,58,60,61,63,65,66,68,70,55,57,59,60,62,64,65,67,69)
FrequencyMappings,(370,415,466,494,554,622,659,740,831,415,466,523,554,622,699,740,831,932,392,440,494,523,587,659,699,784,880)
InstrumentMappings,(71,71,45,33,1000,60,70)
GracenoteDurations,(20,40,30,50,100,200,800,1200,250,250,250,500,200)
FontSizes,(90,100,88,80,250)
TuneFormat,(1,0,M,L,500,500,500,500,P,0,0)
"Example",(T,C,0,0,Times New Roman,18,700,0,0,18,0,0,0)
& 2_4 LA_4 B_4 !t
]]></block>
  </blocks>
</bwwm>
```

Each header `part` needs a non-empty, case-sensitive stable `id` and `name`, and a unique positive integer `order`.
`description` is optional. Order values need not be consecutive; ascending `order`, not the sequence of either XML
elements or blocks, determines the returned order. Each definition must have exactly one non-empty `block` whose
`part` matches its ID; blocks cannot refer to undefined parts. BWW is text, normally CDATA (split CDATA sections if
the text contains `]]>`). XML normalizes literal line endings to LF; encode carriage returns as `&#13;` outside
CDATA if they must be retained. DTDs are not accepted.

```csharp
var arrangement = BwwmReader.Read(File.ReadAllText("arrangement.bwwm"));
foreach (var part in arrangement.Parts) // header order
{
    var tune = part.Parsed.Tune;
    var diagnostics = part.Parsed.Diagnostics; // ordinary BWW parser diagnostics
}
File.WriteAllText("melody.bww", arrangement.ExportPart("melody"));
```

`BwwmReader.Read` throws `InvalidDataException` for malformed XML or invalid BWWM structure. Each part exposes `Id`,
`Name`, `Description`, `Order`, `Bww` and `Parsed` (`BwwParseResult`). BWW diagnostics remain on the part rather than
rejecting the document, just as with standalone parsing. `ExportPart` returns the XML-decoded BWW text and throws
`KeyNotFoundException` for an unknown ID. Standalone `.bww` reading and the CLI are unchanged.

## Building and testing

```
dotnet build
dotnet test
```

Engraving tests need native Verovio: run `native/build-verovio.sh`, or set `BWW_VEROVIO_NATIVE` to a folder that holds
`<rid>/<library>` and `data/` (what the script makes). Without it they are skipped with a reason. Tests that need the real intertechnics catalog (which is
not in this repository) run only when `BWW_CATALOG_DIR` points at a copy of it.

See [CONTRIBUTING.md](CONTRIBUTING.md) for how changes are made, and [docs/spike.md](docs/spike.md) for the WebAssembly
measurements behind the planned in-browser build.

## Licence

MIT, see [LICENSE](LICENSE). Verovio, the Bitstream Vera fonts and the other third-party parts keep their own licences;
see [NOTICE](NOTICE).
