# Contributing to bww-render

Thank you for helping. Bug reports with a small `.bww` that shows the problem are the most useful thing you can send.

## Ground rules

- **Only share tunes you may share.** Fixtures must be public-domain melodies in a transcription you wrote yourself (or
  one with a CC0/CC BY licence). Do not add files from the intertechnics catalog, band arrangements or other
  copyrighted settings. Tests that need the real catalog read it from `BWW_CATALOG_DIR` and are skipped without it.
- **Notation changes go to the spec first.** What a token means is decided in
  [bww-format-spec](https://github.com/andyrblank/bww-format-spec). Open an issue or pull request there, then change the
  parser here to match and regenerate `docs/bww-tokens.json` with `dotnet run --project src/BwwRender.Cli -- tokens` (add
  `--catalog <folder>` to recount the embellishment uses), which the spec
  publishes too (copy the file there).
- **One parser.** The C# parser (`src/BwwRender`) is the only one; programs in other languages (the `omr` project) use the
  CLI (`check --json`, `letters --json`, `render --format mei`). Changing what the JSON holds is a change to its
  `version` rules (see the README).
- **Labelling rules are fixed.** Melody notes only, never gracenotes. G = Low G, A = Low A, HG = High G, HA = High A.
  A D whose gracenotes run from Low G up to C is DT (throw); one whose gracenotes run from High G down to Low G is DS
  (strike); every other D is plain D. Key signatures and accidentals are ignored.

## Building and testing

You need the .NET 10 SDK (and Node.js 20 or newer for the tests of the in-browser module, if your copy has them).

```
dotnet build                                      # must give 0 warnings (warnings are errors)
dotnet test
```

Engraving tests run when native Verovio is found: in `native/out` (made by `native/build-verovio.sh`, which needs CMake and
a C++17 compiler) or in the folder `BWW_VEROVIO_NATIVE` names. Without it they are skipped with a reason.

```
native/build-verovio.sh
```

## When the output changes

- **MEI and the token tables.** `docs/bww-tokens.json` says which tokens the engraver draws; after changing `MeiWriter`, the
  parser or `Letters`, regenerate it (`tokens`, above) and run `dotnet test`; `BwwTokensJsonTests` fails when it is stale.
- **Parser shape.** `BwwRealWorldTests` pins the bars and notes of every fixture.
- **Engraver coverage.** To check that every token the parser keeps puts ink on the page over a large collection, run
  `bww-render coverage --catalog <folder>` (needs native Verovio); it must report 0 not drawn.
- **Engraved files.** `EngraverVersionTests` fails when anything that shapes the engraved output changes (MEI, timeline,
  layouts, the key line, the Verovio release). Bump `EngraverVersion.Current` and add a row with the new
  fingerprint; never change an old row. Applications use that version to know when to engrave again.

## Style

- Plain, short sentences in docs, messages and comments. Error messages say what went wrong and what to do.
- C#: nullable on, warnings as errors, the `.editorconfig` in the repository root.
- No new runtime dependencies in the core `BwwRender` package; it must stay trimmable for WebAssembly.

## Pull requests

Describe what changed and why, include a test, and run the build and the tests. CI runs them on Windows and Linux.
