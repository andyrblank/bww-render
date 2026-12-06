# Engraving a BWWM score

Read the arrangement with `BwwmReader.Read`. For each selected part, pair its parsed `BwwmPart` with the positive,
stable numeric source ID used by the application:

```csharp
var parts = new[]
{
    new MeiScorePart(123, arrangement.Parts[0]),
    new MeiScorePart(456, arrangement.Parts[1]),
};
var mei = MeiWriter.WriteScore(parts);
var score = await TuneSheets.EngraveScoreAsync(parts, engraver, cancellationToken);
```

The caller supplies parts in staff order and unique source IDs. Each note and gracenote ID is the standalone ID prefixed
with `s` and its source ID: source 123's timeline note `n1` is `s123n1` in the score. Part descriptions label staves;
where a description is blank, the part name is used. Use `Timeline.Build(part.Part.Parsed.Tune)` for each part's
unmodified playback timeline.

The parts must have the same written bar count, meter and duration in every bar, and matching repeat, ending and bracket
marks. `WriteScore` throws `ArgumentException` if they differ or the IDs are not distinct positive numbers. Line breaks
come from the first part; the phone layout reflows automatically. `ScoreLayouts` gives the four-layout request without
engraving. The result has one desktop and phone SVG, print pages with and without letters, and the engraver log.
Standalone tune output and layouts are unchanged.
