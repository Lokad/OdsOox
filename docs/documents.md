# Text-document conversion profile

`TextDocumentConverter.ConvertAsync` converts a seekable ODT package to DOCX. It takes explicit
`TextDocumentConversionOptions`, a borrowed `IMemoryBudget`, a diagnostic sink and a cancellation
token. Input starts at zero; output starts empty and may be non-seekable. Both caller streams
remain open. Completion includes ZIP finalization and output flushing. Discard partial output
on failure or cancellation; the caller governs its own stream storage and output growth.

```csharp
await TextDocumentConverter.ConvertAsync(input, output,
    new TextDocumentConversionOptions(UnsupportedContentHandling.Strict),
    memoryBudget, diagnostics, cancellationToken);
```

## Implemented mapping

- ODF 1.2/1.3 ZIP32 packages with matching ODT mimetype and manifest identities. The shared
  managed package reader checks paths, duplicates, compression, checksums and part references.
  XML prohibits DTDs and external resolution. Encryption, ZIP64 and non-seekable input fail.
- Ordered paragraphs, including authored empty paragraphs, Unicode text and nested spans.
  Raw XML whitespace collapses across span boundaries according to ODF paragraph rules.
  `text:s`, `text:tab` and `text:line-break` preserve explicit whitespace, including at edges.
  DOCX uses preserved text, native tabs and breaks; SpreadsheetML escape spelling is not applied.
- Named paragraph/character styles in styles.xml and automatic styles in content.xml.
  Parent lookup stays within the same family and uses named styles. Automatic styles take
  precedence for body references. Missing references, duplicate identities and inheritance cycles
  fail. Font-face aliases resolve within their declaring XML part.
- Basic effective run formatting: font family, size, bold/normal, italic/normal, color,
  solid single/double underline, explicit underline removal and solid strike-through/removal.
  Paragraph formatting includes left/center/right/justified/logical start/end alignment,
  physical before/after spacing, left/right indents and first-line/hanging indents.
  Supported physical units are pt, in, cm, mm and pc, rounded to native half-points/twips.
  Font sizes are limited to 1–1638 points. Relative lengths are unsupported; fallback font lists
  fail in strict mode and retain only their diagnosed first family in lossy mode.
- Native numbered and bulleted lists, list headers, multiple paragraphs per item and nesting
  through the nine DOCX levels. The first direct paragraph receives the label; remaining
  paragraphs and headers retain text alignment without advancing a counter. Items containing
  only sublists introduce no paragraph or parent label/counter increment. Each sublist starts
  its own counter unless continuation is requested. Decimal, repeated Latin letters (a…z,
  aa, bb…), lower/upper Roman numerals, suppressed labels and Unicode bullets are mapped.
- List styles use the same named/automatic scopes and declaring-part font aliases as text
  styles. Enclosing styles and lower-level definitions supply missing levels. Paragraph-style
  list references are discovered before output, including a later paragraph that determines an
  unstyled list's default. Modern label alignment maps margins, first-line/hanging indents,
  label tabs, separators and label fonts. Legacy before/width positioning with zero minimum
  label distance is mapped. List display names preserve XML attribute whitespace.
- Item restarts, style starts and discontinuous continuation through `text:continue-list`
  and matching-style `text:continue-numbering` use native numbering instances. Explicit list
  references take precedence over the Boolean flag. Counter values use the DOCX integer range;
  exceeding it or the nine-level bound fails with FormatLimit, not a processing quota.

Ordinary hierarchy and continuation share a native numbering instance. A restart, changed
style or discontinuous ancestor context can require a new instance with level overrides.
Ancestor symbols that cannot refer to an emitted paragraph in that instance are bound into
the level template, while the current counter remains live. This preserves labels without
inventing hidden paragraphs; editing earlier lists does not automatically update such bound
ancestor text. Bullet labels with affixes or supplementary-plane glyphs use a constant label
template in a numbered definition, since readers can truncate a native bullet to one UTF-16
character. Its visible label survives, while its editor classification differs from a plain
single-character bullet. These are representation limits, not normalization exceptions.

Effective source inheritance is resolved and flattened into native style definitions. Paragraph
and character style names and references remain editable, and runs carry resolved direct
formatting to preserve nested spans and resets across Word's toggle-property rules. The source
parent-edit propagation graph is not recreated; this is a representation limit of this first
profile, not a claim of full editing equivalence. Default character properties fill properties
absent from the enclosing source formatting. When the source supplies no value, the implementation
uses Liberation Serif 12 pt, black, ordinary non-underlined/non-struck text and zero paragraph
before/after spacing. Font availability, shaping, line breaking and pagination remain the reader's
responsibility. Complex-script/East Asian font properties and language-specific behavior are not
yet mapped.

## Unsupported content and loss policy

Strict mode fails on unsupported parts, elements, attributes, style groups or property values.
AllowLossy reports warnings and omits the diagnosed feature. Unsupported document blocks and
inline elements currently omit their entire subtree, including its text; a warning explicitly
describes that loss. Unsupported style properties are omitted while supported properties remain.
Diagnostics use the source part and leave spreadsheet coordinates absent. Do not use lossy mode
when arbitrary source text must be retained.

Tables/merges, hyperlinks, bookmarks, images, headings/outline semantics, sections,
page layouts, headers/footers, notes, fields, tracked changes, equations, embedded objects,
scripts and authored metadata have no mapping in this first increment. Package parts other than
content.xml/styles.xml are diagnosed. This is the first M4 production path; those features remain
required follow-up work, alongside the spreadsheet profile and qualification milestones.

Unsupported list behavior includes image labels, deprecated numbered-paragraph markup,
per-item style overrides, consecutive counters across levels, synchronized Latin letters
(a…z, aa, ab…), relative bullet sizing other than 100%, literal percent-number affixes and
legacy minimum label distance. Strict mode fails. Lossy mode diagnoses the changed behavior
and keeps list paragraph text: counters become independent, alphabetic overflow uses repeated
letters, unrepresented numbering sequences suppress the label, ambiguous affixes are omitted
and legacy distance uses a native separator space. Continuing an active ancestor list is
diagnosed and uses a new counter in lossy mode. List XML identities map counter references;
general bookmark/field behavior is not implemented.

## Ownership and qualification

Each conversion owns a scope within the borrowed budget. Coarse reservations admit framework
ZIP/deflate buffers, package indexes, XML lookahead/name tables, retained style/font tables,
each output XML part and the current paragraph. Text is written in bounded chunks; large
paragraphs and repeated spaces do not require whole-paragraph storage. Nested span capacity
and iterative style-resolution scratch are admitted with growth overlap. These are estimates
of live storage, not processed-input quotas. Admission refusal is immediate and distinct from
invalid input, cancellation and actual allocation failure. All outstanding I/O and disposal
complete before their storage reservations are released. No mutable state is shared across
conversions.

List storage admits style definitions, compiled patterns, native instances, referenced XML
identities and implicit-style hints. The active list stack is bounded by DOCX's nine levels.
Sequential items reuse an instance; retained storage is proportional to definitions and
required numbering segments rather than processed item count. Scratch admission includes
overlapping builders, bound ancestor symbols and all retained level-template copies before
materialization, and refunds temporary storage after the retained representation is admitted.

The first fixture is the frozen, ODF-schema-valid `paragraphs.odt`. Independent expectations
check paragraph count/order, exact whitespace, Unicode and bold text; target validation checks
DOCX schemas, OPC relationships and content types. Public tests additionally exercise source
style inheritance, nested resets, deep structures, bounded large text, genuine asynchronous
streams, deterministic output, every admission refusal/cancellation and delayed finalization.
An isolated consumer converts the ODT through the actual locally packed package on both runtimes.
Reference byte/package equality and source/target rendered pixels are reported separately below.

The frozen paragraph fixture passes independent intent and target validation on .NET 10 and
prerelease .NET 11 RC3. Raw and uncompressed output bytes match between those runtimes.
Reference raw/payload/normalized equality is 0/1, with ten differing or absent parts and an
unchanged empty normalization allowlist. A pinned LibreOffice/Ghostscript render produces one
page per side; exact pixels differ. Both pages were inspected: text order, the emoji, bold
run, tab and line break survive, with different default body margins and tab positioning.
Page and tab-layout fidelity remain open. Evidence is under `artifacts/conversion/m4-text/`.

A separately schema-valid default-character-style probe demonstrates a reference omission:
its character default requests bold, while the named paragraph supplies a font size but no
weight. The reference exports the paragraph size and italic character style while omitting
the default bold property. The converter fills that absent weight from the character default;
an independent public test also checks that it cannot replace the explicit paragraph size.
The probe and raw reference are retained. This discrepancy is not normalized or copied.

The supplementary ODF-schema-valid list fixture checks 22 ordered paragraphs, 17 item
paragraphs and exact labels through an independent reader of native DOCX numbering. Native
schema/OPC and source-intent checks pass, including controls for changed starts, levels,
formats and literal tabs. Output raw/payload bytes match on .NET 10 and prerelease .NET 11 RC3.
The revised list and separate child-restart renderings were inspected; bound ancestors and
complete affixed bullets survive. Page pixels still differ, including default margins/tabs.
Pinned-reference discrepancies and the source-counter interpretation are recorded with the
[feature fixture](../tests/fixtures/features/README.md). Tables remain outside this increment;
the frozen list-table input still requires their implementation.

Mapping references: [ODF 1.3 Part 3, whitespace §6.1.2 and style inheritance §16.2](https://docs.oasis-open.org/office/OpenDocument/v1.3/os/part3-schema/OpenDocument-v1.3-os-part3-schema.html),
[WordprocessingML document structure](https://learn.microsoft.com/en-us/office/open-xml/word/structure-of-a-wordprocessingml-document),
and [Word toggle-property behavior](https://learn.microsoft.com/en-us/openspecs/office_standards/ms-oi29500/f7130225-2368-48f3-acae-a9d278d0fb25).
