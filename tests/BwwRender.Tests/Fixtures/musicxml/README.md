# MusicXML schema for the validation test

`MusicXmlWriterTests.Every_fixture_validates_against_the_musicxml_4_xsd` validates the writer's output when
`musicxml.xsd` is in this folder (with `xml.xsd` and `xlink.xsd` next to it, if the schema imports them). The test is
skipped, with a reason, when it is not.

The official schema is published by the W3C Music Notation Community Group
(https://www.w3.org/2021/06/musicxml40/) under the W3C Software and Document licence, which allows copying with the
licence notice. Copy the `.xsd` files here together with the schema's own copyright header (it stays in the files).
