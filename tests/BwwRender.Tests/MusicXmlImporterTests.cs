using System.IO.Compression;
using System.Text;
using BwwRender;

namespace BwwRender.Tests;

public sealed class MusicXmlImporterTests
{
    private const string Note = """
        <note><pitch><step>D</step><octave>5</octave></pitch><duration>1</duration><type>quarter</type></note>
        """;

    private const string QuarterMeter = """
        <attributes><divisions>1</divisions><time><beats>1</beats><beat-type>4</beat-type></time></attributes>
        """;

    private static byte[] Utf8(string xml) => Encoding.UTF8.GetBytes(xml);

    private static MusicXmlImportResult Convert(string xml)
    {
        using var input = new MemoryStream(Utf8(xml));
        return MusicXmlImporter.Convert(input);
    }

    private static string Score(string content = Note, string identification = "", string title = "Test score") => $"""
        <score-partwise version="4.0">
          <work><work-title>{title}</work-title></work>
          {identification}
          <part-list><score-part id="P1"><part-name>Melody</part-name></score-part></part-list>
          <part id="P1"><measure number="1">{QuarterMeter}{content}</measure></part>
        </score-partwise>
        """;

    private static MemoryStream Zip(params (string Path, byte[] Bytes)[] files)
    {
        var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, bytes) in files)
            {
                using var entry = zip.CreateEntry(path).Open();
                entry.Write(bytes);
            }
        }

        output.Position = 0;
        return output;
    }

    private static BwwTune Parse(MusicXmlImportedPart part)
    {
        var parsed = BwwParser.Parse(part.Bww);
        Assert.Empty(parsed.Diagnostics);
        return parsed.Tune;
    }

    [Theory]
    [MemberData(nameof(BwwFixtures.AllNames), MemberType = typeof(BwwFixtures))]
    public void Writer_round_trip_preserves_tune_structure_and_grace_sequences(string fixture)
    {
        var expected = BwwFixtures.Load(fixture);
        var part = Assert.Single(Convert(MusicXmlWriter.Write(expected)).Parts);
        var actual = Parse(part);

        Assert.Equal(expected.Title, actual.Title);
        Assert.Equal(expected.Composer, actual.Composer);
        Assert.Equal(expected.TuneType, actual.TuneType);
        Assert.Equal(expected.KeySharps, actual.KeySharps);
        Assert.Equal(expected.Meter, actual.Meter);
        Assert.Equal(expected.Measures.Select(m => (m.LeftBar, m.RightBar, m.Ending, m.SystemBreakAfter)),
            actual.Measures.Select(m => (m.LeftBar, m.RightBar, m.Ending, m.SystemBreakAfter)));
        Assert.Equal(expected.Notes.Select(n => (n.Pitch, n.Duration, n.Dots, string.Join(' ', n.Graces))),
            actual.Notes.Select(n => (n.Pitch, n.Duration, n.Dots, string.Join(' ', n.Graces))));
        Assert.Empty(part.BarIssues);
    }

    [Fact]
    public void Writer_round_trip_preserves_ties_tuplets_and_rests()
    {
        var expected = BwwFixtures.Tune("& 2_4 ^3s C_8 D_8 E_8 ^3e F_4 ! ^ts B_4 B_8 ^te REST_8 !I");
        var part = Assert.Single(Convert(MusicXmlWriter.Write(expected)).Parts);
        var actual = Parse(part);

        Assert.Equal(expected.Notes.Select(n => (n.InTuplet, n.TupletStart, n.TupletEnd, n.TieStart, n.TieEnd)),
            actual.Notes.Select(n => (n.InTuplet, n.TupletStart, n.TupletEnd, n.TieStart, n.TieEnd)));
        Assert.Equal(expected.Measures[1].TrailingRests, actual.Measures[1].TrailingRests);
        Assert.Empty(part.BarIssues);
    }

    [Fact]
    public void Writer_round_trip_keeps_each_named_part_in_score_order()
    {
        var xml = MusicXmlWriter.WriteScore(
            [
                new MusicXmlPart("Pipes & drums", [BwwFixtures.Tune("& 1_4 D_4 !I")]),
                new MusicXmlPart("Harmony", [BwwFixtures.Tune("& 1_4 E_4 !I")]),
            ],
            new MusicXmlOptions { Title = "Evening march", Composer = "A. Piper" });

        var result = Convert(xml);

        Assert.Equal(new[] { ("P1", "Pipes & drums"), ("P2", "Harmony") }, result.Parts.Select(p => (p.Id, p.Name)));
        Assert.All(result.Parts, p =>
        {
            var tune = Parse(p);
            Assert.Equal("Evening march", tune.Title);
            Assert.Equal("A. Piper", tune.Composer);
        });
        Assert.Equal(new[] { "D", "E" }, result.Parts.Select(p => Assert.Single(Parse(p).Notes).Pitch));
    }

    [Fact]
    public void Namespaced_score_timewise_keeps_named_parts()
    {
        const string xml = """
            <score-timewise version="4.0" xmlns="urn:test:musicxml">
              <part-list>
                <score-part id="p"><part-name>Pipes</part-name></score-part>
                <score-part id="h"><part-name>Harmony</part-name></score-part>
              </part-list>
              <measure number="1">
                <part id="p">
                  <attributes><divisions>1</divisions><time><beats>1</beats><beat-type>4</beat-type></time></attributes>
                  <note><pitch><step>D</step><octave>5</octave></pitch><duration>1</duration><type>quarter</type></note>
                </part>
                <part id="h">
                  <attributes><divisions>1</divisions><time><beats>1</beats><beat-type>4</beat-type></time></attributes>
                  <note><pitch><step>F</step><octave>5</octave></pitch><duration>1</duration><type>quarter</type></note>
                </part>
              </measure>
            </score-timewise>
            """;

        var result = Convert(xml);

        Assert.Equal(new[] { ("p", "Pipes"), ("h", "Harmony") }, result.Parts.Select(p => (p.Id, p.Name)));
        Assert.Equal(new[] { "D", "F" }, result.Parts.Select(p => Assert.Single(Parse(p).Notes).Pitch));
    }

    [Theory]
    [InlineData("Catalogue%0AMarch+80+BPM", "", 80)]
    [InlineData("March80BPM", "", 80)]
    [InlineData("March80BPM", "<direction><sound tempo=\"90\"/></direction>", 90)]
    public void Celtic_style_supplies_tune_type_and_fallback_tempo(string style, string direction, int expectedTempo)
    {
        var metadata = $"""
            <identification>
              <creator type="composer">A%2E+Piper</creator>
              <rights>Sample+rights+notice</rights>
              <miscellaneous><miscellaneous-field name="music-style">{style}</miscellaneous-field></miscellaneous>
            </identification>
            """;

        var tune = Parse(Assert.Single(Convert(Score(direction + Note, metadata, "A+test+tune")).Parts));

        Assert.Equal("A test tune", tune.Title);
        Assert.Equal("A. Piper", tune.Composer);
        Assert.Equal("March", tune.TuneType);
        Assert.Equal(expectedTempo, tune.Tempo);
        Assert.Contains("Sample rights notice", tune.Footer, StringComparison.Ordinal);
    }

    [Fact]
    public void Celtic_layout_placeholders_are_omitted_and_explicit_measure_rests_are_preserved()
    {
        const string identification = """
            <identification><encoding><software>CelticPipes</software></encoding></identification>
            """;
        var xml = Score(identification: identification).Replace("</part>", $"""
            <measure number="2"><print new-system="yes"/></measure>
            <measure number="3"><note><rest measure="yes"/><duration>1</duration></note></measure>
            <measure number="4">{Note}</measure></part>
            """, StringComparison.Ordinal);

        var part = Assert.Single(Convert(xml).Parts);
        var tune = Parse(part);

        Assert.Equal(3, tune.Measures.Count);
        Assert.Empty(tune.Measures[1].Notes);
        Assert.Equal(new[] { 4 }, tune.Measures[1].TrailingRests);
        Assert.Equal(new[] { "D", "D" }, tune.Notes.Select(note => note.Pitch));
        Assert.Contains(part.Warnings, w => w.Contains("measure 2", StringComparison.OrdinalIgnoreCase)
            && (w.Contains("empty", StringComparison.OrdinalIgnoreCase) || w.Contains("placeholder", StringComparison.OrdinalIgnoreCase)));
    }

    [Theory]
    [InlineData("strla", "strla", false)]
    [InlineData("strb", "ag", true)]
    public void Celtic_export_keeps_the_grace_token_only_when_the_marker_matches_the_written_pitch(
        string markedCode, string expectedCode, bool warn)
    {
        var grace = $"""
            <note><grace/><pitch><step>A</step><octave>4</octave></pitch><type>32nd</type>
              <notations><other-notation>bww-code:{markedCode}</other-notation></notations></note>
            """;
        var part = Assert.Single(Convert(Score(grace + Note)).Parts);

        Assert.Equal(expectedCode, Assert.Single(Assert.Single(Parse(part).Notes).EmbellishmentNames));
        Assert.Equal(warn, part.Warnings.Any(w => w.Contains("did not match", StringComparison.Ordinal)));
    }

    [Fact]
    public void Celtic_explicit_footer_and_rights_survive_without_generated_page_number()
    {
        const string identification = """
            <identification>
              <rights>Copyright test</rights>
              <encoding><software>CelticPipes 4</software></encoding>
              <miscellaneous>
                <miscellaneous-field name="footer-left-text">Source footer</miscellaneous-field>
                <miscellaneous-field name="footer-centre-text">Page 1 of 1</miscellaneous-field>
                <miscellaneous-field name="footer-right-text">Written with CelticPipes</miscellaneous-field>
              </miscellaneous>
            </identification>
            """;
        var part = Assert.Single(Convert(Score(identification: identification)).Parts);

        Assert.Equal("Source footer", Parse(part).Footer);
        Assert.Contains("\"Copyright test\",(F,L", part.Bww, StringComparison.Ordinal);
        Assert.Contains("\"Source footer\",(F,L", part.Bww, StringComparison.Ordinal);
        Assert.DoesNotContain("Page 1 of 1", part.Bww, StringComparison.Ordinal);
    }

    [Fact]
    public void Celtic_four_keeps_each_title_line_and_the_final_title_is_used_by_bww()
    {
        const string identification = "<identification><encoding><software>CelticPipes 4</software></encoding></identification>";
        var part = Assert.Single(Convert(Score(identification: identification, title: "hdp&#10;Evening march")).Parts);

        Assert.Contains("\"hdp\",(T", part.Bww, StringComparison.Ordinal);
        Assert.Equal("Evening march", Parse(part).Title);
    }

    [Fact]
    public void Standard_musicxml_metadata_keeps_literal_plus_characters()
    {
        var tune = Parse(Assert.Single(Convert(Score(title: "Pipes+Drums")).Parts));
        Assert.Equal("Pipes+Drums", tune.Title);
    }

    [Fact]
    public void Piobaireachd_matching_is_opt_in_but_grace_pitches_are_preserved_either_way()
    {
        var source = BwwFixtures.Tune("& 4_4 chechere LA_1 !I");
        var xml = MusicXmlWriter.Write(source);
        var defaultNote = Assert.Single(Parse(Assert.Single(Convert(xml).Parts)).Notes);
        using var input = new MemoryStream(Utf8(xml));
        var optedIn = MusicXmlImporter.Convert(input, new MusicXmlImportOptions(AllowPiobaireachd: true));
        var piobNote = Assert.Single(Parse(Assert.Single(optedIn.Parts)).Notes);

        Assert.Equal(source.Notes.Single().Graces, defaultNote.Graces);
        Assert.Equal(defaultNote.Graces, piobNote.Graces);
        Assert.DoesNotContain("chechere", defaultNote.EmbellishmentNames);
        Assert.Contains("chechere", piobNote.EmbellishmentNames);
    }

    [Fact]
    public void Archive_keeps_declared_score_ahead_of_fallback_candidates()
    {
        const string container = """
            <container><rootfiles><rootfile full-path="scores/tune.musicxml"/></rootfiles></container>
            """;
        using var input = Zip(("a.musicxml", Utf8(Score(title: "Fallback"))),
            ("META-INF/container.xml", Utf8(container)),
            ("scores/tune.musicxml", Utf8(Score(title: "Declared"))));

        var part = Assert.Single(MusicXmlImporter.Convert(input).Parts);

        Assert.Equal("Declared", Parse(part).Title);
        Assert.True(input.CanRead);
    }

    [Fact]
    public void Cepx_reports_additional_declared_scores_and_uses_the_first()
    {
        const string container = """
            <container><rootfiles>
              <rootfile full-path="first.musicxml"/>
              <rootfile full-path="second.musicxml"/>
            </rootfiles></container>
            """;
        using var input = Zip(("META-INF/container.xml", Utf8(container)),
            ("first.musicxml", Utf8(Score(title: "First"))),
            ("second.musicxml", Utf8(Score(title: "Second"))));

        var part = Assert.Single(MusicXmlImporter.Convert(input).Parts);

        Assert.Equal("First", Parse(part).Title);
        Assert.Contains(part.Warnings, w => w.Contains("Multiple score documents", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ConvertBook_preserves_all_scores_in_declared_order()
    {
        const string container = """
            <container><rootfiles>
              <rootfile full-path="z.xml"/><rootfile full-path="a.xml"/>
            </rootfiles></container>
            """;
        using var input = Zip(("a.xml", Utf8(Score(title: "Second"))), ("z.xml", Utf8(Score(title: "First"))),
            ("META-INF/container.xml", Utf8(container)));

        var scores = MusicXmlImporter.ConvertBook(input);

        Assert.Equal(["First", "Second"], scores.Select(s => Parse(Assert.Single(s.Parts)).Title));
        Assert.All(scores, score => Assert.Empty(Assert.Single(score.Parts).Warnings));
    }

    [Fact]
    public void Cepx_tolerates_broken_container_and_reads_nested_mxl()
    {
        const string container = """
            <?xml version="1.0" encoding="UTF-8"
            <container><rootfiles><rootfile full-path="score.mxl" media-type="application/vnd.recordare.musicxml"/>
            """;
        using var nested = Zip(("tune.xml", Utf8(Score())));
        using var input = Zip(("META-INF/container.xml", Utf8(container)), ("score.mxl", nested.ToArray()));

        var part = Assert.Single(MusicXmlImporter.Convert(input).Parts);

        Assert.Equal("Test score", Parse(part).Title);
    }

    [Fact]
    public void An_ordinary_musicxml_doctype_works_without_resolving_a_dtd()
    {
        const string doctype = """<!DOCTYPE score-partwise SYSTEM "https://example.invalid/unavailable.dtd">""";
        using var input = new MemoryStream(Utf8(doctype + Score()));

        var score = MusicXmlImporter.Convert(input);

        Assert.Single(score.Parts);
    }

    [Fact]
    public void External_entity_references_are_rejected()
    {
        const string doctype = """
            <!DOCTYPE score-partwise [
              <!ENTITY external SYSTEM "https://example.invalid/unavailable.txt">
            ]>
            """;
        using var input = new MemoryStream(Utf8(doctype + Score(title: "&external;")));

        Assert.Throws<InvalidDataException>(() => MusicXmlImporter.Convert(input));
    }

    [Fact]
    public void Saved_html_is_reported_as_html()
    {
        using var input = new MemoryStream(Utf8("<!DOCTYPE html><html><title>404</title></html>"));

        var error = Assert.Throws<InvalidDataException>(() => MusicXmlImporter.Convert(input));

        Assert.Contains("HTML", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Archive_refuses_an_oversized_expanded_score()
    {
        using var input = new MemoryStream();
        using (var zip = new ZipArchive(input, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var entry = zip.CreateEntry("score.musicxml").Open();
            var zeros = new byte[1024 * 1024];
            for (var i = 0; i < 33; i++)
                entry.Write(zeros);
        }
        input.Position = 0;

        Assert.Throws<InvalidDataException>(() => MusicXmlImporter.Convert(input));
    }

    [Fact]
    public void Dropped_chord_notes_and_bad_bar_lengths_are_visible_to_callers()
    {
        const string chord = """
            <note><chord/><pitch><step>F</step><octave>5</octave></pitch><duration>1</duration><type>quarter</type></note>
            """;
        var xml = Score(content: Note + chord).Replace("</part>", $"""
            <measure number="2">{Note}{Note}</measure>
            <measure number="3">{Note}</measure></part>
            """, StringComparison.Ordinal);

        var part = Assert.Single(Convert(xml).Parts);

        Assert.Equal(new[] { "D", "D", "D", "D" }, Parse(part).Notes.Select(n => n.Pitch));
        Assert.Contains(part.Warnings, w => w.Contains("chord", StringComparison.OrdinalIgnoreCase));
        var issue = Assert.Single(part.BarIssues);
        Assert.Equal(2, issue.Bar);
        Assert.Equal(2, issue.Beats);
        Assert.Equal(1, issue.Expected);
    }
}
