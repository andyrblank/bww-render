# BWWM v1 format

BWWM is an XML container for multiple independent, ordinary Bagpipe Music Writer (`.bww`) texts. This page describes
the behavior implemented by `BwwmReader.Read`; it is not a general XML schema or a specification for other BWWM
versions.

## Example

The order of the definitions and blocks below is deliberately different from the display order. Each block contains
a complete BWW text, here kept in CDATA sections:

```xml
<bwwm version="1">
  <header>
    <part id="harmony" name="Harmony" order="2" />
    <part id="melody" name="Melody" description="Lead pipes" order="1" />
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

`BwwmReader.Read(xml)` returns the parts as `melody`, then `harmony`, based on their `order` attributes, and parses
each block with the ordinary BWW parser.

## Structure and ordering

The document has an unqualified, lowercase `<bwwm>` root with `version="1"`. It has exactly one direct `<header>` and
one direct `<blocks>` section. The header contains one or more `<part>` definitions; the blocks section contains
`<block>` elements. These section and element names are case-sensitive.

Each `<part>` definition requires:

| Attribute | Meaning |
|---|---|
| `id` | Non-empty, case-sensitive part key. IDs must be unique. |
| `name` | Non-empty display name. |
| `order` | Unique positive integer. Returned parts are sorted by ascending order, regardless of XML element order. Values need not be consecutive. |
| `description` | Optional description; absent means `null`. If present, its value is retained, including an empty string. |

“Non-empty” required attribute values also rejects values containing only whitespace. Values are retained as supplied;
the reader does not trim IDs or names. The order must parse as a positive integer using invariant, unsigned decimal
syntax (for example, `1`, not `+1` or ` 1`).

Every definition must have exactly one `<block part="...">` with a matching ID. A block for an undefined ID, a
duplicate block, or a definition without a block is invalid. The blocks may appear in any order. A block contains
only BWW text (ordinary XML text, CDATA, and character references are all read as text); nested elements are not
allowed. Empty or whitespace-only block text is invalid. Part definitions may not contain child elements.

The reader checks the required root, section and child element structure, but does not reject unrelated attributes or
non-element text outside the blocks. Namespaced element names do not match the required names.

## XML text and line endings

The block's `Bww` value is the XML-decoded text content. CDATA is convenient for BWW, but `]]>` cannot occur inside a
single CDATA section; split the CDATA section around that sequence if needed. XML normalizes literal CRLF and CR line
endings to LF. To retain a carriage return in the block value, encode it as `&#13;` outside CDATA (for example,
`<![CDATA[line one]]>&#13;<![CDATA[line two]]>`). XML character references are decoded before the BWW parser and
`ExportPart` receive the text.

DTD processing is prohibited and no XML resolver is configured. A document containing a DTD is rejected.

## Validation and parser diagnostics

Malformed XML is reported as `InvalidDataException` with the XML parser's line and column in the message. Invalid
BWWM structure also throws `InvalidDataException`; its message identifies the failed requirement. Passing a null
string to `Read` throws `ArgumentNullException`.

The reader validates the container structure, not the musical correctness of each block. It passes each BWW text to
`BwwParser.Parse` and stores the resulting `BwwParseResult` on that part. Ordinary BWW parser diagnostics—including
unknown or otherwise problematic BWW tokens—do not reject an otherwise structurally valid BWWM document. Their
line and column values refer to the BWW text in that block, not to the surrounding XML.

## Reading and exporting

```csharp
var arrangement = BwwmReader.Read(File.ReadAllText("arrangement.bwwm"));
foreach (var part in arrangement.Parts) // ascending header order
{
    var tune = part.Parsed.Tune;
    var diagnostics = part.Parsed.Diagnostics;
}

File.WriteAllText("melody.bww", arrangement.ExportPart("melody"));
```

`BwwmDocument.Version` is `1`. Each `BwwmPart` exposes `Id`, `Name`, `Description`, `Order`, `Bww` (the decoded
block text), and `Parsed` (the ordinary BWW parser result). `ExportPart(id)` returns only that part's BWW text,
without XML or BWWM metadata, preserving the decoded block text including its line endings. The ID lookup is
case-sensitive. An unknown ID throws `KeyNotFoundException`; a null ID throws `ArgumentNullException`.
