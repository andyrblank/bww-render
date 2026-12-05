# Direct MusicXML import

- [x] Review the ABC reference tools and the existing BWW token model.
- [x] Read plain MusicXML, MXL and CEPX in C#.
- [x] Convert each score part to a BWW draft and return conversion and bar findings.
- [x] Expose the converter through the library and CLI.
- [x] Run the library suite and compare the local CEPX corpus with the existing Wave X results.
- [x] Verify Website admin uploads against the direct converter with photo OMR off.

## References and conversion

[xml2abc](https://github.com/willem179/xml2abc) documents how a MusicXML converter handles voices,
measure boundaries and repeats. [bww2abc](https://raw.githubusercontent.com/eeferg/bmw2abc_converter/main/docs/bww2abc_original.js)
illustrates why reversing ABC cannot identify the original BWW token. A single strike and a regular grace note can
both become the same ABC grace note. The C# importer maps directly to the engine's existing BWW tokens and checks
the output with its parser and bar checker. The two GPL projects serve as references.

The importer keeps a single melody voice in each named score part. It warns about chord notes and secondary voices.
Grace-note sequences are matched to the longest canonical BWW token. The CLI flag `--allow-piobaireachd` enables
specialist movement names. An archive that declares several individual scores yields the first readable score and
a warning. Review conversion warnings before using a draft.

## Verification

The read-only CEPX corpus contained 36 valid inputs and six saved 404 pages. The C# importer produced
39 parts with 916 bars. For all 39 parts, melody pitches, per-note grace pitches, effective note lengths, and repeat
and ending structure matched the staged Wave X baseline. Both converters found 13 bar issues in 10 parts. Repeat
runs produced identical BWW text from the same input. Both of the multi-score CEPX books warned that only their first
score was read. The synthetic tests include MusicXML round-trips, MXL/CEPX archive handling, metadata, limits and CLI
output. The full library suite passed 579 cases with one optional MusicXML schema-validation test skipped.
The Website worktree runs the new converter in-process for score jobs. Its transcription browser suite passed
with score import enabled while OMR was off. A local Linux Website image built against this checkout also converted
and saved a real three-part CEPX through the admin UI using a disposable database and no OMR service.
