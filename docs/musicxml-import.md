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
The importer preserves known Celtic Pipes embellishment codes when the exported pitches agree. For other grace
sequences it matches the longest canonical BWW token. The CLI flag `--allow-piobaireachd` includes specialist
movements in pitch-based matching. The default CLI and library entry point read the first score and warn when
the archive contains other scores. Use `--all-scores` or `MusicXmlImporter.ConvertBook(stream)` for book import.
Celtic Pipes ending annotations can carry positions within bars. The importer uses those positions and carries
layout marks forward when skipping empty layout bars. Review conversion warnings before using a draft.

## Verification

The read-only CEPX corpus contained 36 valid inputs and six saved 404 pages. The C# importer produced
39 parts with 916 bars and 13 bar issues in 10 parts. All parts matched the staged Wave X melody, per-note grace
pitches and effective note lengths. The new importer restores a previously omitted first ending in one part.
The catalog round-trip checked 4,139 Celtic Pipes exports. Of 4,136 files with comparable BWW originals, 3,433
matched on melody, grace pitches, rhythm, rests, bar boundaries, meter, repeat and ending structure, and
ties and slurs. Repeat runs gave identical reports. The full library suite passed 591 tests with one optional
MusicXML schema-validation test skipped.
The Website worktree runs the new converter in-process for score jobs. Its transcription browser suite passed
with score import enabled while OMR was off. A local Linux Website image built against this checkout also converted
and saved a real three-part CEPX through the admin UI using a disposable database and no OMR service.
