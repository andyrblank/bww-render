# BWW cross-check

Our reading of BWW ([bww-format-spec](https://github.com/andyrblank/bww-format-spec), `BwwParser`, and the Python twin `bwwlib` that was removed on 2026-11-27) came from the catalog and our own code.
On 2026-11-25 we checked it against other people's readers and one engraver. This page lists what they agree on, every
difference, and what we decided. Repeat the check when one of the sources changes.

## Sources

| Source | What it is | Licence | Version read | How we used it |
|---|---|---|---|---|
| **BMW symbol map** (`bmw32.ini`) | Bagpipe Music Writer's own table of its 658 symbols: each symbol's category (melody note, embellishment, time line, sign …) and the notes BMW plays for it. Found in the bww-to-lilypond repository. | None stated | as in bww-to-lilypond `a4242cb` | The main reference. A script compared every symbol with our parser and every embellishment's notes with our table. Facts only; nothing copied into this repo. |
| [tomvodi/limepipes-plugin-bww](https://github.com/tomvodi/limepipes-plugin-bww) | Go parser to a music model | MIT | `f738dc2` (2026-08-09) | Read its symbol mapper, tokenizer and mergers (ties, tuplets, time lines, header lines). |
| [graham-macmaster/bww-to-lilypond](https://github.com/graham-macmaster/bww-to-lilypond) | Python BWW → LilyPond converter | None stated | `a4242cb` (2023-10-18) | Read how it writes ties, slurs and embellishments. |
| [DavidGriffith/bww2tex](https://github.com/DavidGriffith/bww2tex) | C (lex/yacc) BWW → TeX converter | GPL-3.0 | `ddd6320` (2017-05-23) | Read which names its lexer knows. Its drawings are TeX macros outside the repo, so it gives no gracenotes. |
| [WebPiper](https://webpiper.org/) | Online BWW editor that engraves in the browser | Closed source | v1.7.0 | Engraved our own test tune, [`tests/BwwRender.Tests/Fixtures/crosscheck/marks-test.bww`](../tests/BwwRender.Tests/Fixtures/crosscheck/marks-test.bww), by hand and compared it with ours. No catalog tunes were sent. |

The source code was read in a scratch folder and never run.

## Where everyone agrees

- **Embellishments.** All 221 names in our table are BMW symbols, and for 217 of them our gracenotes are exactly the
  notes BMW plays (the other 4 are difference 5 below).
- **Everything else BMW defines is read without a diagnostic:** all 109 melody-note symbols, rests, dots and
  double dots (`''la`), all 35 time signatures (including `21_8` and `12_16`), barlines and repeats, endings `'1` to
  `'28` and `'224`, the tuplets `^2s` … `^76s`, accidentals, fermatas and the signs. limepipes lists the same tuplets and
  time lines.
- **Header lines.** limepipes accepts `Bagpipe Reader`, `Bagpipe Music Writer Gold` and `Bagpipe Musicworks Gold`
  first lines; so do we (1,252 catalog files use a "Gold" one).
- **WebPiper draws as we do:** a dot or double dot belongs to the note before it; triplet brackets; fermatas;
  naturals; the common-time symbol; meter changes; first and second endings; the gracenotes of the grips.

## Differences and decisions

| # | Difference | Before | What the others do | Decision |
|---|---|---|---|---|
| 1 | `'si` `'do` `'bis` `'intro` | A text label ("Singling") above the next note | BMW files them with the endings (time lines). limepipes reads them as time lines. WebPiper draws a bracket labelled "Singling", "Doubling", "bis", "Introduction" up to `_'`. The catalog closes every `'si`, `'do` and `'intro` with `_'` (235 of 235). | **Fixed.** A bracket over the bars up to `_'` (`BwwMeasure.Bracket`), drawn like an ending with WebPiper's labels. Playback ignores it. |
| 2 | `bis_'` | Layout only ("the bracket carries on to the next staff") | BMW: "end of a bis time line". WebPiper ends the bis bracket there. The catalog closes `'bis` with `bis_'` 35 times and with `_'` 5 times. | **Fixed.** It closes a `'bis` bracket. Inside a first-time ending (11 catalog files) it still changes nothing. |
| 3 | Labels of `'22` … `'28` and `'224` | "2." and "2., 4." | WebPiper prints "2of3" and "2of2&4". BMW-printed sheets print "2 of 2". | **Fixed.** "2 of 2", "2 of 3", "2 of 2 & 4". Which time plays is unchanged. |
| 4 | `codasection` | Unknown token | BMW: a sign (where the coda section starts) | **Fixed.** Read as a text mark and drawn as a coda sign. Not used in the catalog. |
| 5 | Grips `ggrpf`, `hgrpf`, `tgrpf`, `tgrphg` | `LG F LG` in the grip | BMW plays `LG D LG`. WebPiper draws `LG F LG`, as we do. limepipes and bww2tex don't list the notes. | **Kept.** What's drawn agrees with WebPiper; BMW may draw and play these differently. No catalog tune uses them. Open: check against a BMW-printed sheet if one turns up. |
| 6 | 117 more piobaireachd movements, cadences and echo beats (`gedre`, `tarlg`, `cade`, `echob`, the `p…` abbreviations …), plus a few light-music ones (`dbstf`, `dbsthg`, `lem`, `deda`, `tra8`) | Reported as unknown tokens, and not in our list | BMW defines them all and gives the notes it plays. bww2tex knows many by name. WebPiper draws `pt`/`pc`/`pl` as T/c/L under the note before, draws the movements and cadences as gracenotes, and doesn't know `edre`, `dare` or `chedare`. | **Fixed in G6.** 142 are expanded with BMW's notes (pitches only), drawn as gracenotes before their note; the 24 abbreviations are a T, c or L under the note before, with no effect on playback. 153 catalog files that had diagnostics now parse. Only `flick`, `hflick` and `sp2` (catalog only, no reference) are still reported. |
| 7 | A tie mark over different pitches (`^ts B_4 C_4 D_4 ^te`) | A slur from the first note to the last; every note plays (G1) | bww-to-lilypond and limepipes mark every note as tied. WebPiper draws an arc between each pair of notes. | **Kept.** A tie between different pitches can't be played as a tie. Open: whether BMW draws one arc or a chain; the OMR training images should match what BMW prints. |
| 8 | A dot whose pitch isn't its note's (`F_4 'e`) | Accepted silently | WebPiper warns ("does not match the note it follows") | **Kept.** The catalog writes it often, and the dot still belongs to the note before. |
| 9 | `segno`, `fine`, `coda`, D.C., D.S. | Drawn | WebPiper draws none of them; BMW defines them as signs | **Kept.** |
| 11 | Two endings with the same number next to each other (`'23` then `'224`) | Drawn as one bracket with the first label | WebPiper draws two | **Fixed.** The writers start a new bracket when the label changes. Found while comparing the test tune. |
| 12 | `segno` and `coda` on screen | An empty box: drawn as text in Verovio's music font, which browsers don't have | WebPiper draws none | **Fixed.** Written as MEI `<repeatMark func="segno">`/`"coda"`, which Verovio draws as a real glyph. A G1 bug, found while comparing the test tune. |
| 10 | Tokens only this catalog uses: `!!t`, `''!It`, `!It`, `wrst`, `hrst`, `cnat`, `!gg`, `flick`, `hflick`, `sp2` | Read (or reported) | Not in BMW's map | **Kept** as catalog quirks. The canonical form (section 7 of the format doc) doesn't use them. |

## What changed in the code

- `BwwMeasure.Bracket` (C#, and `Measure.bracket` in the removed Python twin); `_'` closes the ending, or else the bracket; `bis_'` closes
  `'bis`.
- `MeiWriter` (and the Python `bwwlib.to_mei`, now removed) draws a bracket as an `<ending>` with its label. Where an ending and a bracket overlap,
  the ending is drawn.
- Ending labels as BMW prints them; `codasection` drawn as a coda sign; neighbouring endings with different labels
  drawn apart; segno and coda written as `<repeatMark>`.
- `bww-tokens.json`: new meanings, `bis_'` now drawn, and `notExpanded` grown from 52 to 169 names (then 3 after G6).
- `EngraverVersion` `2026-11-25.2`, so sheets engraved before are engraved again.
- Tests: `BwwCrossCheckTests` (the Python twin's own tests went with it).
