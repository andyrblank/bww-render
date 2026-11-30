# Spike: WebAssembly sizes, Verovio's C wrapper, and the token tables

Measured on 2026-11-26 for the plan's "open a .bww in the browser" page and the native engraving backend. Machine:
Windows 11 x64 (8 cores), .NET SDK 10.0.404, Node 24.19, Docker with the `mcr.microsoft.com/dotnet/sdk:10.0.402-noble`
image (Ubuntu 24.04) for the Linux numbers. Sizes are in KiB (1024 bytes); "br" is Brotli at quality 11, which is what a
static host serves when the files are precompressed (the .NET SDK writes the `.br` files itself).

## Summary

| Question | Answer |
|---|---|
| Size of the .NET engine as a trimmed `browser-wasm` `[JSExport]` module | **1,731 KiB br** (5,705 KiB raw) without the wasm-tools workload; **1,242 KiB br** with it (native relink), 1,166 KiB with `InvariantTimezone` too |
| Size of Verovio 6.4.1's npm wasm toolkit | **1,782 KiB br** (7,253 KiB raw) for the build without Humdrum; 2,743 KiB br with Humdrum |
| First visit to an "open a .bww" page (both, Brotli) | **about 3.0 MiB** with the relinked module (3.5 MiB without), then cached. The plan estimated 4 to 6 MB. |
| Does Verovio's C wrapper build as a shared library? | **Yes, on linux-x64 as is. On win-x64 only with `CMAKE_WINDOWS_EXPORT_ALL_SYMBOLS=ON`**: as shipped, the DLL exports nothing. |
| Does the native library engrave what the Python package engraves? | **Yes**: same SVG for the same MEI and options (after renaming Verovio's random ids), 27 ms. |
| Which `bww-tokens.json` was right? | **The bww-spec copy.** The library's generator now writes it byte for byte. See the last section. |

Recommendation: the in-browser page is affordable (about 3 MiB once, less than one phone photo), so keep option C of the
plan (.NET wasm module + Verovio's wasm). The native backend is feasible for v1 on Linux; on Windows it needs one CMake
flag (or a `.def` file / an upstream export macro) and the Verovio `data/` folder shipped next to the library.

## 1. The .NET engine as a WebAssembly module

`src/BwwRender.Browser` is a stub: `BwwInterop.Open(bytes, letters, encodedBreaks)` decodes, parses, checks the bars and
returns JSON with the diagnostics, the MEI and the playback timeline (`[JSExport]`, source-generated JSON, no Blazor).
Publish settings: `PublishTrimmed`, `TrimMode=full`, `InvariantGlobalization`, `UseSystemResourceKeys`, no event
source, debugger, metadata updater or stack-trace data.

`dotnet publish src/BwwRender.Browser -c Release` without the wasm-tools workload (SDK 10.0.404):

| File | Raw | br |
|---|---:|---:|
| `dotnet.native.wasm` (the Mono runtime) | 2,932 | 954 |
| `System.Private.CoreLib.wasm` | 1,102 | 343 |
| `System.Text.Encoding.CodePages.wasm` | 671 | 166 |
| `System.Text.Json.wasm` | 130 | 47 |
| `dotnet.runtime.js` | 193 | 47 |
| `System.Private.Xml.wasm` (MeiWriter's XmlWriter) | 220 | 37 |
| `dotnet.native.js` | 142 | 30 |
| `BwwRender.wasm` (the engine) | 84 | 28 |
| 9 smaller files (interop, regex, LINQ, `BwwRender.Browser`, `dotnet.js` …) | 231 | 81 |
| **Total** | **5,705** | **1,731** |

With the wasm-tools workload (installed in the Ubuntu SDK container, SDK 10.0.402; once the workload is there a Release
publish relinks the native runtime by itself, dropping the parts of `dotnet.native.wasm` the engine never calls):

| Variant | `dotnet.native.wasm` br | CoreLib br | Total raw | **Total br** |
|---|---:|---:|---:|---:|
| No workload (above, SDK 10.0.404) | 954 | 343 | 5,705 | **1,731** |
| Workload, relinked | 454 | 342 | 4,289 | **1,242** |
| Workload, relinked, `InvariantTimezone=true` | 404 | 316 | 3,973 | **1,166** |

`InvariantTimezone` is not set in the project because, without the workload, it makes `dotnet publish` fail
(NETSDK1147). A release build of the browser module should install the workload (`dotnet workload install wasm-tools`)
and set it.

Where the rest could come from, if it matters later:
- **`System.Text.Encoding.CodePages` (166 KiB br)** is there only for the Windows-1252 fallback in `BwwText.Decode`.
  A 32-entry table for bytes 0x80 to 0x9F on top of Latin-1 gives the same text and drops the assembly.
- `System.Text.Json` (47 KiB br) could go if the interop returned strings built by hand, but source-generated JSON is
  simpler to keep right.
- AOT (`RunAOTCompilation`) makes code faster but the download bigger; not worth it for a parser that runs in 11 ms.

Speed, in Node 24 (V8, the same engine as Chrome), for `campbells-are-coming.bww` (10 bars, 46 notes):

| Step | Time |
|---|---:|
| Cold start: load `dotnet.js`, start the runtime, get the exports | 368 ms |
| First `Open` (decode, parse, bar check, MEI, timeline, JSON) | 151 ms |
| Later `Open` calls (average of 20) | 11 ms |

The MEI the wasm module writes is the same as the CLI's, except for line endings: `MeiWriter`'s `XmlWriter` uses
`Environment.NewLine`, so MEI is CRLF on Windows and LF in the browser and on Linux. Verovio ignores the difference, and
`EngraverVersionTests` normalises it so the fingerprint is the same on every OS. Pinning `NewLineChars = "\n"` in
`MeiWriter` would make the bytes equal everywhere; it is left as it was so the engine stays identical to the one it was
extracted from.

Not measured here: iPhone Safari load and memory (needs a device), and a browser page with real network timing. The
`wwwroot/index.html` stub is the page to measure them with.

## 2. Verovio's WebAssembly toolkit (npm)

`npm pack verovio@6.4.1` (27.9 MB unpacked, mostly TypeScript types and three builds). The wasm is inlined in each
build, so there is no separate `.wasm` file to cache:

| File | Raw | gzip -9 | br |
|---|---:|---:|---:|
| `dist/verovio-module.mjs` (ES module, no Humdrum) + `dist/verovio.mjs` (toolkit wrapper) | 7,253 | 2,317 | **1,782** |
| `dist/verovio-toolkit-wasm.js` (classic script, no Humdrum) | 7,252 | 2,317 | 1,782 |
| `dist/verovio-module-hum.mjs` (with Humdrum) | 12,688 | 3,787 | 2,743 |

bww-render only feeds MEI, so the build without Humdrum is the one to use. A custom Emscripten build with only MEI input
(no PAE, ABC, MusicXML) would be smaller still; not tried (needs emsdk).

## 3. Verovio's C wrapper as a shared library (for a native backend)

Source: the `version-6.4.1` tag tarball. Configured with `cmake -S cmake -DBUILD_AS_LIBRARY=ON -DNO_HUMDRUM_SUPPORT=ON
-DCMAKE_BUILD_TYPE=Release`, which builds `tools/c_wrapper.cpp` (`vrvToolkit_constructorResourcePath`,
`vrvToolkit_setOptions`, `vrvToolkit_loadData`, `vrvToolkit_renderToSVG` …) into a shared library.

| Platform | Toolchain | Result | Size | Exports | Time |
|---|---|---|---:|---|---:|
| linux-x64 | g++ 13.3, CMake 3.28 (Ubuntu 24.04 in Docker, 4 CPUs) | **builds, no changes** | 12.8 MB, 11.1 MB stripped | 60 `vrvToolkit_*` | 402 s incl. installing the compiler |
| win-x64 | MSVC 14.51 (Visual Studio 2026), Ninja | builds, but **exports nothing** | 0.96 MB | none | 87 s |
| win-x64 | same, plus `-DCMAKE_WINDOWS_EXPORT_ALL_SYMBOLS=ON` | **builds and works** | 13.5 MB (+ 42 MB import library) | 60 `vrvToolkit_*` (43,918 symbols in all) | 87 s |

Why Windows needs the flag: `c_wrapper.h` declares the functions `extern "C"` but has no `__declspec(dllexport)`, so
MSVC exports nothing and the linker drops all the code. `CMAKE_WINDOWS_EXPORT_ALL_SYMBOLS` is the smallest fix; a
`.def` file with the 60 `vrvToolkit_*` names (or an export macro upstream) would give a smaller export table.

A P/Invoke test (`LibraryImport`, UTF-8 strings) of the Windows DLL engraved `march-2-4.bww` in the desktop layout:
toolkit created in 6 ms, engraved in 27 ms, and the SVG is **identical** to what the Python package (`pip install
verovio==6.4.1`) gives for the same MEI and options, once Verovio's random element ids are renamed in order of
appearance. For comparison, the CLI's Python route takes about 280 ms per tune (mostly starting Python and importing
Verovio).

What a Native backend needs, then: one library per runtime (win-x64, linux-x64, osx-arm64 …) built in CI, Verovio's
`data/` folder (6.4 MB; only `Leipzig*` and `text/` are used by the default font) next to it, and the LGPL-3.0 terms
followed: shipped as a separate, replaceable file with its source and licence text (see NOTICE).

The build prints "cannot create ./include/vrv/git_commit.h" when the source is not a git checkout (here: a read-only
mount of the tarball); it is harmless, the version string just has no commit.

## 4. `bww-tokens.json`: which copy was right

`Website/docs/bww-tokens.json` (the private site's copy, written by its `tools/bww/make_tokens_json.py`) and
`bww-spec/bww-tokens.json` (the published spec) differ, but **only in presentation; the data is the same**:

| | Site copy | Spec copy |
|---|---|---|
| Tokens, patterns, pitches, durations, groups | same | same |
| 363 embellishments: gracenotes, family, letter on a D, canonical name, drawn flags | same | same |
| Use count per embellishment | `catalogUses` | `corpusUses` (same numbers) |
| Header fields | `generatedBy` (a path in the private repo) | `description`, `license: "CC-BY-4.0"` |
| Wording of 5 meanings | names the site or "this catalog" (`Y` "also the site's first category", `bis_'`, `wrst`, `hrst`, `cnat`) | neutral ("seen in real files", "some files") |

**The spec copy was right**: it is the public, site-neutral wording, carries the spec's licence, and its field name
does not tie the counts to one catalog. Its weakness was that no generator produced it (it had been edited by hand).

Now the library's generator, `bww-render tokens` (it was `python/tools/make_tokens_json.py` until card L3 of wave L, 2026-11-27), writes exactly that file: run over the intertechnics
catalog (`--catalog`; the Python script called it `--corpus`), its output is **byte-identical to `bww-spec/bww-tokens.json`**; run without `--catalog` it keeps the
counts already in the file, so it reproduces it in CI without the catalog. `docs/bww-tokens.json` here is that output,
and `BwwTokensJsonTests` checks it against the C# parser, `Letters` and `MeiWriter`. From now on the spec copies this
file, and the private site should adopt it too when it moves to the library (its tests read only the fields that are
unchanged).
