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
- Native tables with declared grids of at most 63 columns, ordered rows/cells, horizontal
  and vertical rectangular merges, compact covered placeholders, and row/cell repetition.
  Coverage, overlaps and out-of-grid or past-end merges are checked. Repeated ordinary cells
  must be unmerged; repeated rows cannot contain vertical merges or their continuations.
  Missing trailing ordinary cells become empty native cells; covered placeholders are required.
  Paragraphs, lists and nested tables use the same conversion path inside cells. Native cells
  receive a required final empty paragraph only when empty or ending in a nested table.
- Table/row/column/cell style families support named/default/automatic scopes and named
  inheritance. Per-property lookup follows the explicit cell's declared parent chain, row
  default, column default, then family default, as specified in ODF 1.3 section 16.2. Missing
  properties fall back; explicit normal/none values reset them. This lookup is separate from
  default style selection in section 19.619. Cell text formatting precedes explicit paragraph/span
  formatting. Physical column/table widths, weighted columns against an absolute table width,
  left/center/right alignment, left indent, row height/minimum height, row splitting, initial
  repeating header rows, cell fills, padding, basic borders and vertical alignment are mapped.
  Source table names become native captions. Distinct native table styles preserve adjacent
  table identities without adding source-absent body paragraphs.
- Native run-level hyperlinks retain linked text, nested formatting, tabs/breaks and target
  boundaries. External URI/IRI spelling, including fragments, survives in external OPC
  relationships. Relative targets that escape the ODF package are resolved lexically against
  the OOXML package base, without reading any target. Tooltip and target-frame metadata and
  simple on-request/new/replace behavior are mapped. Identical external targets share one
  relationship while separate source anchors retain separate native link occurrences.
- Named point/range bookmarks, forward links and overlapping/cross-paragraph ranges retain
  native start/end positions. Source identities are indexed during the existing content/style
  pass, without buffering the document. Safe ASCII names of at most 40 characters are preserved;
  other names, empty names and case collisions receive deterministic unique native names, with
  internal references remapped. Empty/self-document targets link to a synthetic bookmark at
  the document start without adding a paragraph. Empty anchors preserve their destinations.
  Native bookmark naming is a representation limit: external deep links to renamed source
  names require the converted name. Duplicate source names or unbalanced ranges fail.
- Headings in body, table cells and ordinary lists use the same paragraph/run/whitespace,
  picture and navigation path. Source levels 1–9 map to native outline levels without inventing
  font/weight/spacing. The prose-defined absent level defaults to 1; the pinned ODF Relax NG
  schema requires the attribute, so qualified schema-valid fixtures supply it explicitly.
- The named document outline style supplies native heading numbering, character formatting
  and label layout. Undeclared outline levels have no label. Heading list-style overrides change
  the label formats while sharing document heading counters. Descending past missing ancestors
  consumes their initial values without adding paragraphs. Higher headings reset lower counters;
  suppression does not advance them. Enabled restarts use the explicit start, or zero when absent
  as qualified against the pinned source renderer. An inactive start-value does not restart.
- Headings inside ordinary lists retain their outline level and use the enclosing list counters,
  independently of document heading counters. Suppression and heading restarts work on ordinary
  item paragraphs. Native heading numbering shares the list machinery and its bound-ancestor
  editing limits described below. Levels/counters beyond native bounds fail with FormatLimit.
- Paragraph styles retain default-outline assignment metadata as native style outline levels.
  Existing ordinary paragraphs explicitly suppress that inherited outline level; existing headings
  use their own actual level. This preserves source meaning even when assignment metadata differs.
  It does not promise identical future editor style-assignment behavior. Inherited `keep-with-next`
  and `keep-together` map to native paragraph keep flags, including explicit auto/removal.
- Embedded manifest-declared PNG/JPEG parts retain their original encoded bytes, including
  recognized assets without a drawing reference. Package-member IRIs resolve percent escapes
  and ordinary dot segments within the package; external image sources are never fetched.
  Encoded-container checks cover signatures, lengths, PNG chunk checksums and required image
  headers/end markers. They do not decode pixels or certify compressed scan data.
- Native inline pictures and paragraph/character/page-relative floating pictures retain explicit
  physical dimensions, supported reference areas/alignment/offsets, square/top-bottom/run-through
  wrapping, side distances, drawing order and foreground/background placement. Baseline-relative
  inline positioning maps to native run position. First-physical-page frames preceding body blocks attach to the
  first paragraph; a one-twip carrier paragraph is required before a leading table or in an
  otherwise picture-only body. Standalone frames inside cells or following body blocks, and
  later physical pages, require pagination support and are unsupported.
- Graphic-family default/named/automatic styles resolve named inheritance onto each drawing.
  Picture names, title/description, horizontal/vertical mirrors and whole-picture hyperlinks
  survive, including repeated table content with distinct native drawing IDs. Picture clicks
  also use DrawingML hyperlink relationships; internal targets refer to mapped native bookmarks.
  Graphic style names and parent-edit propagation are not recreated as native style definitions.

Ordinary hierarchy and continuation share a native numbering instance. A restart, changed
style or discontinuous ancestor context can require a new instance with level overrides.
Ancestor symbols that cannot refer to an emitted paragraph in that instance are bound into
the level template, while the current counter remains live. This preserves labels without
inventing hidden paragraphs; editing earlier lists does not automatically update such bound
ancestor text. Bullet labels with affixes or supplementary-plane glyphs use a constant label
template in a numbered definition, since readers can truncate a native bullet to one UTF-16
character. Its visible label survives, while its editor classification differs from a plain
single-character bullet. These are representation limits, not normalization exceptions.

Paragraph/character inheritance is resolved and flattened into native style definitions. Paragraph
and character style names and references remain editable, and runs carry resolved direct
formatting to preserve nested spans and resets across Word's toggle-property rules. The source
parent-edit propagation graph is not recreated; this is a representation limit of this first
profile, not a claim of full editing equivalence. Default character properties fill properties
absent from the enclosing source formatting. When the source supplies no value, the implementation
uses Liberation Serif 12 pt, black, ordinary non-underlined/non-struck text and zero paragraph
before/after spacing. Font availability, shaping, line breaking and pagination remain the reader's
responsibility. Complex-script/East Asian font properties and language-specific behavior are not
yet mapped.

Table-family properties resolve directly onto native tables, rows and cells. Their original
row/column/cell style names and parent-edit propagation graphs are not recreated as native
style definitions. Each concrete table receives a native table style identity and its source
table name, while its resolved properties remain directly editable.

## Unsupported content and loss policy

Strict mode fails on unsupported parts, elements, attributes, style groups or property values.
AllowLossy reports warnings and omits the diagnosed feature. Unsupported document blocks and
inline elements currently omit their entire subtree, including its text; a warning explicitly
describes that loss. Unsupported style properties are omitted while supported properties remain.
Diagnostics use the source part and leave spreadsheet coordinates absent. Do not use lossy mode
when arbitrary source text must be retained.

General computed variable/dataflow fields, tracked changes, equations, embedded objects, scripts and broader authored
metadata remain follow-up work. Notes and the fields described below use
the same production content path. The [qualification assessment](qualification.md) also covers
explicit exclusion fixtures; unsupported cached subtrees remain actual diagnosed content loss.

Heading IDs/conditional styles, broader outline/index fields and unrepresented
editing metadata remain unsupported. Heading restarts in an ordinary list header, or an item
restart combined with a heading that suppresses its label, require loss permission; lossy mode
retains heading/list text and omits that restart. No pagination engine is introduced by outline
levels or keep flags.


Unsupported picture behavior includes other image formats, inline base64, external targets,
image-associated text, frame text/objects, crop/rotation/effects, conditional mirrors, unrepresented
reference areas and dynamic wrapping. Missing dimensions fail strict mode; lossy mode explicitly
reports an intrinsic-size/aspect fallback using PNG/JFIF density or 96 dpi. This fallback has no
layout-fidelity qualification. Unsupported inline margins are diagnosed and omitted. Lossy mode
reports each omitted frame/property/content group; malformed containers and missing member parts
remain errors. EXIF orientation, color management, pixel decoding and independent pagination are
outside this profile. Encoded payload preservation does not establish rendered-image equivalence.

Unsupported list behavior includes image labels, deprecated numbered-paragraph markup,
per-item style overrides, consecutive counters across levels, synchronized Latin letters
(a…z, aa, ab…), relative bullet sizing other than 100%, literal percent-number affixes and
legacy minimum label distance. Strict mode fails. Lossy mode diagnoses the changed behavior
and keeps list paragraph text: counters become independent, alphabetic overflow uses repeated
letters, unrepresented numbering sequences suppress the label, ambiguous affixes are omitted
and legacy distance uses a native separator space. Continuing an active ancestor list is
diagnosed and uses a new counter in lossy mode. List XML identities map counter references;
list-label reference fields remain unsupported.

Unsupported table behavior includes table-specific fields/formulas and typed scalar behavior beyond retained
paragraph text, covered-cell content/styling, noncontiguous repeating headers, relative column
weights without an absolute table width, and unrepresented style/layout properties. Strict mode
fails; AllowLossy diagnoses the omitted behavior. It never silently discards covered-cell text.
Repetition containing XML identities requires loss permission: only the first expanded copy
retains each identity, and later list references resolve to that copy. Ordinary repetitions
reparse the governed source row/cell, constructing fresh list counters and nested table instances.

Unmapped hyperlink destinations (including source-package members and unimplemented heading/
object fragments), named hyperlink anchors, XML-ID/RDF bookmark semantics, automatic activation
and distinct visited-link styles are diagnosed. Strict mode fails. AllowLossy preserves the
ordinary label text/formatting, omits an unmapped destination and reports omitted behavior.
Conflicting display/frame options retain the explicit frame in lossy mode. Tooltip/frame
lengths exceeding Word's 260/255-character limits are diagnosed and omitted in lossy mode.
No URI is opened or fetched. Unstyled links retain source/inherited text formatting; the
converter does not invent a browser-like link font or a visited-style history mechanism.
Repeated bookmark templates follow the existing first-copy identity policy with loss permission.

## Page and section mapping

Page geometry maps explicit width/height, physical margins, portrait/landscape orientation,
vertical alignment and decimal/alphabetic/Roman page counter formats to native section properties.
An explicit default-page-layout supplies defaults; merely defining the first master does not
select it. Referenced master pages use their styles.xml page layouts. Paragraph/table master
assignments start a new page even when the master is unchanged. Paragraph master assignments
inside table cells are ignored as ODF requires. Page numbers restart only at an actual page start.
Inherited `auto` values clear explicit break/restart behavior.

Named text sections preserve their names as native bookmark ranges. Plain section fragments and
`#name|region` resolve to those ranges; an exact ordinary bookmark fragment keeps precedence.
Section styles support inherited equal columns/gaps and positive relative column widths with
adjacent start/end indents. An unstyled nested section uses one column; leaving it restores the
enclosing columns. Geometry changes use continuous native sections, page starts use next-page
sections, and paragraph column breaks use native run controls within the existing column region.
Layout boundaries attach to existing paragraphs. A boundary after a table requires one empty
one-twip carrier paragraph outside that table. A region ending the document restores body columns
in an empty final section without adding a paragraph.

These are resolved conversion properties. Later edits to a Word paragraph style do not reapply
its original ODF master/break assignment. Nested source regions become sequential Word sections;
their bookmark ranges retain names rather than a nested editing model. Positive page dimensions
and column widths must fit Word's 22-inch/twip limits; column count is at most 32767.
No pagination engine chooses automatic master changes. Different-geometry next-master chains,
mirrored/left/right-only pages, page backgrounds/borders,
column separators, nonzero outer column indents, unbalanced columns, protected/conditional/hidden
or linked-section behavior require loss permission. Lossy mode retains cached section text and
diagnoses omitted behavior; external section sources are never fetched. Column changes inside
table cells, cell page/column breaks, a column break immediately before a table, and a column
break combined with changed page/column geometry also require loss permission. Negative margins
are diagnosed and become zero in lossy mode. Missing references, cycles and invalid dimensions
remain errors. Unrepresentable native geometry is a format-limit failure.

## Header and footer mapping

Headers and footers use native parts, section references and part-local hyperlink/image
relationships. Ordinary, left-page and first-page variants remain separate. Missing variants
fall back to ordinary content; absent/disabled headers and footers explicitly clear Word's
previous-section inheritance. Disabled source variants retain their cached content in an unused
part. Global even/odd settings do not change masters that use ordinary content on both sides.
First-page activation follows master changes rather than page-number parity or a repeated
assignment of the same master.
Continuous column sections inherit the preceding header/footer relationships and do not
reapply first-page activation. The reader controls automatic pagination.

Header/footer content reuses the paragraph, rich-text, list, table, picture and navigation path.
Automatic styles resolve from styles.xml for these parts; identically named content.xml styles
remain confined to the body. Bookmark names resolve across preserved parts, while bookmark
ranges must end within their body/header/footer story. List hints carry their declaring XML part
identity. Header/footer text streams from a second styles.xml pass without retained story text.
Heading counters are separate for the body and each stored header/footer variant; repeating a
part on another page does not create another source heading.

Fixed/minimum header/footer extents, body gaps, horizontal indents and dynamic spacing use
native page margins and a borderless table container. Layout properties inherit individually
from the default page layout. Explicit empty gap rows and one-twip table-ending paragraphs carry
the native layout; source paragraphs, including authored empty paragraphs, remain intact.
These containers add native structure and do not recreate ODF's editing model. Nonzero outer
margins, backgrounds, borders, padding and unrepresented layout properties require loss permission;
lossy mode reports omitted formatting and retains supported content. Page/column controls in
header/footer content and column regions inside these parts require loss permission. Notes,
variable fields and spreadsheet-style left/center/right header regions remain unsupported content.
Automatic next-master changes that select different header/footer definitions also require loss
permission; explicit master assignments remain mapped. Fixed extents must leave positive content
height after the body gap, and active header/footer minima must leave positive page body height.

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
identities and implicit-style hints. Each native list hierarchy is bounded by DOCX's nine levels;
lists inside nested table cells begin a new hierarchy and retain enclosing style context.
Sequential items reuse an instance; retained storage is proportional to definitions and
required numbering segments rather than processed item count. Scratch admission includes
overlapping builders, bound ancestor symbols and all retained level-template copies before
materialization, and refunds temporary storage after the retained representation is admitted.

Table styles and native instance identities remain owned through styles-part serialization.
Each active table owns a coarse grid/merge/frame reservation. Ordinary rows stream without a
retained row collection. Only repeated source rows/cells use an admitted UTF-8 snapshot, including
buffer-growth overlap and original list-hint positions; it remains owned through every awaited
replay. Nested table boundaries yield to prevent synchronous stack growth, with live memory
admission governing their retained frames. There is no independent nesting or processing quota.

Bookmark/name maps and external relationship targets have coarse retained reservations through
final serialization. URI parsing/name-assignment scratch is admitted before materialization.
Repeated uses of a target do not accumulate relationships. Paragraph scratch includes source
span/link frames and deferred zero-width markers: a marker following raw whitespace waits until
the whitespace is retained or discarded, preserving both text and bookmark/link positions.

Document heading counters occupy nine fixed slots. Selected heading formats/compiled-pattern
references use coarse retained storage, and sequential headings reuse one native instance.
Additional native numbering segments reflect actual restarts, format changes or counter-context
changes. Retained storage does not accumulate with every processed heading. All heading state
stays owned through awaited numbering serialization and finalization.

Page/master/section style caches use coarse retained reservations, including column-weight
builders and inheritance scratch. A streaming planning pass retains only actual layout/column
break positions; sequential ordinary paragraphs do not accumulate plan entries. Nested section
frames yield and retain admitted capacity through awaited output. Tests cover refused admission,
cancellation, delayed I/O, shared allowances, 200 nested sections and 3000 sequential paragraphs.

Recognized image identities own coarse retained map reservations. Media parts stream before
document.xml, with a fixed 320 KiB scratch allowance covering copy, validation and deflate buffers;
neither encoded length nor pixel count determines retained storage. Each live drawing owns a
coarse frame reservation plus admitted metadata/string growth. Deferred floats and body-level
page frames retain that ownership through serialization, including delayed I/O and cancellation.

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
[feature fixture](../tests/fixtures/features/README.md).

The frozen list-table input now passes source intent without the reference's extra body
paragraph. The supplementary ODF-schema-valid table fixture independently checks 23 paragraphs,
eight labeled list paragraphs, three native tables, exact grid widths and horizontal/vertical
merge topology. Schema-valid mutations to spans, continuations, widths and text fail intent.
Target schema/OPC checks pass; governed/unbounded/asynchronous/concurrent conversions agree.
Every admission refusal/cancellation refunds storage, including outstanding styles-part I/O.
Reference equality remains a separate failed gate with an unchanged normalization allowlist.
The inspected source/native renders differ: the pinned renderer loses repeated/inferred list
content from the source and joins adjacent native tables despite their distinct styles, changing
the first table's displayed width. A development-only separator probe restores its physical
width, while introducing a source-absent paragraph; it is not the converter output. Default
page geometry, tabs and wider visual fidelity remain unqualified. Evidence is under
`artifacts/conversion/m4-tables/`.

The ODF-schema-valid navigation fixture checks 12 ordered paragraphs, 14 native link ranges,
seven bookmark ranges/points, four external relationships, forward/case/space names, a table
repeat and a genuinely empty anchor. Independent controls change URI targets, internal anchors,
bookmark positions, label text and link extent while retaining valid native schemas. In
particular, moving unchanged text into an empty link changes its clickable range and fails
intent even though paragraph text is identical. Every admission refusal/cancellation and delayed
relationship I/O refunds storage; async-only/unbounded/concurrent and repeated-target cases pass.
The pinned source/native images were inspected: explicit blue/underlined/bold text survives;
default link appearance, margins and tab/table geometry differ. The reference omits several
native link occurrences and links the following `tail` text to the source's empty anchor.
Bookmark naming and external-fragment splitting are recorded as separate representation
differences; the native relative link uses the resolved package base. Evidence is under
`artifacts/conversion/m4-links/`.
Reference raw/payload/normalized equality and exact page-pixel equality remain failed gates.

The ODF-schema-valid image fixture checks seven native placements across eight paragraphs,
four exact PNG/JPEG payloads (one unreferenced), inline/paragraph/character/first-page anchors,
mirroring, metadata, picture clicks and table repetition. Schema-valid payload/extent/anchor/
metadata/click mutations fail independent intent. Admission refusal, cancellation, delayed media
and metadata I/O, async-only concurrency and large-payload/repeated-drawing checks pass.
The pinned reference cannot load its valid percent-escaped image-member IRI; controls isolate
that failure from ZIP integrity and image decoding. A separate source variant changes only those
IRIs to an existing member containing identical PNG bytes. It loads and renders, but exports
only one of the two repeated picture cells and rounds some extents to twips. Inspected compatible
source/native renderings retain colored pictures and mirrors, with different inline baseline,
page/margin and text layout. Neither original-source reference conversion nor visual equality
is claimed. Original/control evidence is retained under `artifacts/conversion/m4-images/`.
On the compatible variant, reference raw/payload/normalized equality fails with 17 differing
or absent parts; the normalization allowlist stays empty. Its two SDK findings concern logical
table alignment and a duplicate VML fallback shape ID. A mirrored-JPEG PNG representation is
also present in the reference; the native output retains the original JPEG and mirror transform.

The schema-valid heading fixture checks 21 paragraphs, 15 native numbering assignments,
effective outline levels, keep flags, exact labels/restarts, rich inherited formatting, repeated
cell headings, list precedence, assignment metadata and bookmarks. Independent readers resolve
native style-bound properties as well as direct paragraph properties. Valid-schema outline,
keep, label and text mutations fail intent. Native default-outline metadata never changes the
actual source heading level or turns an existing ordinary paragraph into a heading.
Pinned source/native renderings were inspected. The source renderer omits a repeated heading
cell, applies a default-outline assignment to an actual heading's number format and differs in
style inheritance, default appearance and page/text geometry. Separate schema-valid controls
qualify skipped ancestors, restart enablement/default zero and list-local suppression/restarts.
A custom-style control confirms shared heading counters but exposes reference omission of the
requested alphabetic format. Those differences remain recorded under
`artifacts/conversion/m4-headings/`; no package normalization or visual-parity waiver is added.
The reference DOCX also contains duplicate numbering overrides and validator findings. Its
complete native-label comparison is unavailable because the overrides are ambiguous; no
first/last override is silently selected. Native output passes schema and label checks.

Mapping references: [ODF 1.3 Part 3, whitespace §6.1.2 and style inheritance §16.2](https://docs.oasis-open.org/office/OpenDocument/v1.3/os/part3-schema/OpenDocument-v1.3-os-part3-schema.html),
[WordprocessingML document structure](https://learn.microsoft.com/en-us/office/open-xml/word/structure-of-a-wordprocessingml-document),
and [Word toggle-property behavior](https://learn.microsoft.com/en-us/openspecs/office_standards/ms-oi29500/f7130225-2368-48f3-acae-a9d278d0fb25).
Table selection/repetition follows ODF §§19.619, 19.679 and 19.681. Native table boundaries and
the 63-cell limit follow [Word table behavior](https://learn.microsoft.com/en-us/openspecs/office_standards/ms-oi29500/232ad787-a044-4a52-851d-b4544c285aab).
Native navigation follows [Word hyperlinks](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.hyperlink),
[bookmark naming](https://learn.microsoft.com/en-us/openspecs/office_standards/ms-oi29500/da8b8f59-2af1-49d9-8553-f0c1ff2fb18d)
and [hyperlink metadata limits](https://learn.microsoft.com/en-us/openspecs/office_standards/ms-oe376/a88b0d50-6dd2-48a7-94c0-e636a6531557).
Picture mapping follows ODF §§10.4.2, 10.4.4, 19.759, 20.298–299, 20.397–400 and
[Part 2 §3.7 member-IRI resolution](https://docs.oasis-open.org/office/OpenDocument/v1.3/os/part2-packages/OpenDocument-v1.3-os-part2-packages.html),
with native [DrawingML pictures](https://learn.microsoft.com/en-us/office/open-xml/word/how-to-insert-a-picture-into-a-word-processing-document)
and [floating anchors](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.drawing.wordprocessing.anchor).
Heading/outline mapping follows ODF §§5.1.2, 16.36–37, 19.474, 19.500, 19.850, 19.863
and 19.874, with native [outline levels](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.outlinelevel).

The schema-valid page fixture checks thirteen paragraphs, nine native layout sections, explicit
page geometry, nested/unequal columns, counter restarts, section ranges and two region links.
Five schema-valid layout mutations fail intent. The pinned source/native renders were inspected:
both now have three pages and preserve the weighted column flow; link appearance and rendered
page extents differ. The initial next-column section representation produced four native pages;
that failed evidence is retained separately from the corrected run-control mapping.
The reference DOCX has nineteen paragraphs with additional empty carriers, omits some region
navigation, and fails complete intent. Its SDK finding concerns logical table alignment; package
raw/payload/normalized equality fails with ten differing parts. Repeated reference exports have
identical payloads but different raw ZIPs. No normalization rule or content-loss waiver is added.
All twelve nonempty paragraph texts agree. The typed region link resolves through a generated
reference bookmark; the plain inner-section link points to a missing destination. All five
reference Word XML parts pass the ECMA base schemas after validation-only removal of
`mc:Ignorable`; the SDK alignment finding remains recorded.
Evidence and font inventory remain under `artifacts/conversion/m4-pages/`.
Page/section mapping follows ODF §§16.9, 19.501, 19.503 and 20.328, with native
[section starts](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.sectiontype),
[columns](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.columns),
and [column break controls](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.break).

The header/footer fixture qualifies six stored variants, a master without either part,
continuous columns, scoped text/table/graphic styles, inferred list labels, a PNG and links
between stored parts and the body. Source and native schemas and native intent pass. Seven
schema-valid mutations change text, references, counters, links, images, table width or even/odd
activation and fail intent. Shared or duplicated native parts resolve through relationships;
every matching copy is checked. Ordinary empty source paragraphs are not layout carriers.

All five source/native pages were inspected. First/left/ordinary variants, clearing, colored
text, picture and footer content survive. The pinned DOCX renderer displays header labels 7/8
despite native definitions resolving 1/2; the source ODT renderer uses bullets for the inferred
list. Link appearance and small page/line geometry differ. Separate explicit-break and automatic
pagination probes qualify inherited header references at continuous column boundaries. A heading
probe repeats a stored header heading's label on both pages. A disabled-variant probe exposes
the pinned source renderer displaying cached first/left content despite `style:display=false`.
The native mapping clears those variants rather than displaying their cached content.

Reference raw/payload/normalized equality fails with thirty differing parts. The SDK reports
twenty logical `start` alignment findings. Sixteen of eighteen reference Word parts pass direct
base-schema checks; the remaining two contain markup-compatibility choices and pass a separate,
validation-only fallback projection. That projection does not change packages, intent or the
normalization allowlist. Repeated reference payloads agree, while ZIP bytes differ. The first
final reference export timed out; its process tree was stopped and awaited, and fresh isolated
exports completed. Receipts, font inventory and failed/corrected runs remain under
`artifacts/conversion/m4-headers/`. No reference or pixel parity is claimed.
Header/footer mapping follows ODF §§16.6–15, 17.5 and 19.475, with native
[header references](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.headerreference)
and [even/odd settings](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.evenandoddheaders).

## Footnotes and endnotes

Body `text:note` elements become native note references and separate footnotes/endnotes parts.
Note bodies reuse the ordinary paragraph/span/list/table/picture/link path. Empty and table-first
bodies receive a citation paragraph. Named configuration styles govern the call-site citation,
body citation and default note paragraphs; automatic name collisions do not change those named
references. Without configured citation styles, native superscript marks are the implementation
default. Cached automatic citation strings are not numbering authority. A `text:label` creates
a custom mark at both locations and does not advance the automatic counter.

Document-level configuration supports decimal, lower/upper Roman and repeated Latin-letter
numbering, nonnegative starts, continuous numbering and page restarts for footnotes. Defaults
are decimal footnotes, lower-Roman endnotes, starting at one with continuous numbering. Footnotes
appear at the page bottom; endnotes use document-end placement. Explicit settings accompany
each native section so a layout boundary does not silently change numbering. Native note IDs
are independent of source IDs; each expanded repeated cell receives a fresh note and body.
Bookmark ranges cannot cross into or out of a note. External links and images use note-local
relationships; bookmarks can link between the body and notes.

Section-specific collection/configuration, chapter restarts, note master pages, prefixes/suffixes,
synchronized letter numbering and continuation notices remain unsupported. Lossy mode diagnoses
these settings and retains note text using the documented fallback. Notes inside another note or
a header/footer remain unsupported content. Note cross-references use the native field mapping
below; broader field semantics remain unimplemented. Existing unsupported style properties still require loss
permission; configured citation styles do not add general superscript/font-scaling support.

Only note identities, marks and settings remain indexed. A later streaming content.xml pass
writes each note class; repeated copies use one admitted source snapshot at a time. Note text
is not accumulated for ordinary notes. Source/replay XML, native part buffers and metadata remain
owned through awaited I/O and cancellation cleanup.

The schema-valid authored fixture checks four references, a custom mark, starts 3/2, continued
footnotes across a page break, bold/Unicode/explicit spaces, two list labels, cross-story links,
a table and a PNG. Seven schema-valid mutations fail independent intent, including a moved
reference whose body and surrounding paragraph text remain unchanged. The native rendering
shows footnotes 3/4 and endnote ii; the pinned source renderer/export instead starts at 4/iii.
ODF §19.874.5 defines the first value, not a zero-based offset. The reference also drops the
endnote table and its cell text; native output retains it. This is substantive content loss.
The source has three rendered pages and the native target two: endnote page placement, citation
appearance, separator length and small geometry differ. No pixel or reference equality is claimed.
Initial native rendering exposed a renderer ignoring document-only numbering starts; explicit
section settings correct that result. Both runs remain under `artifacts/conversion/m4-notes/`.
Mapping follows ODF §§6.3, 16.31 and 19.874.5 and native
[footnote properties](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.footnoteproperties).

## Page and cross-reference fields

`text:page-number` and `text:page-count` become native PAGE/NUMPAGES complex fields. Explicit
decimal, lower/upper Roman and repeated Latin-letter formats use native general-format switches.
Absent page formats follow the native section numbering. `text:fixed=true` locks the field and
keeps its cached value; live fields are marked for recalculation. MERGEFORMAT retains result
formatting during a later update. No converter clock, locale, field evaluator or pagination
engine participates in conversion.

Bookmark references support text, page and direction through REF/PAGEREF fields. Source names
resolve through the existing bookmark index and safe native names, including forward references.
Note references support the same formats: NOTEREF retrieves a citation, PAGEREF its call-site
page, and REF with a direction switch its relative position. Needed note targets receive native
bookmarks around their call sites. Unreferenced note IDs introduce no native bookmarks. A
referenced repeated note requires loss permission: its reference resolves to the first expanded
copy while all native note bodies survive. Wrong note classes and malformed field markup fail.

Fields work inside ordinary paragraphs, spans, hyperlinks, lists, cells, headers/footers and
note bodies. Cached character data is literal, including significant spaces and Unicode; it
streams through the admitted paragraph buffer. Surrounding paragraph whitespace follows the
ODF interoperability rule for opaque inline fields. Empty caches still retain real fields.
Only target identities remain indexed. Source fields permitting character data cannot contain
nested spans, fields or other element content. Source attributes with unrepresented semantics
still require loss permission.

Adjacent/adjusted page selection requires page-existence checks and remains unsupported;
lossy mode retains its literal cached display without a misleading live field. The same policy
applies to unavailable destinations, chapter/list-label reference formats and unsupported number
formats. Synchronized letter sequences remain unsupported under the declared ODF 1.2/1.3
profile. Metadata, variable, sequence and other field families remain open work.

The authored fixture qualifies fifteen fields across body, header, footer and footnote stories,
page starts 3/4, total pages, Roman formatting, a locked cached value, forward targets and note
binding. Six schema-valid mutations fail intent. One moves an empty field while preserving its
instruction, cached value and paragraph text. Only explicit one-twip empty layout carriers and
native note separators are excluded from field paragraph positions; ordinary authored empties
remain significant. Independent reading accepts simple and complex field representations.
An exporter REF over a citation-only bookmark can represent the same note value as NOTEREF;
every duplicate named destination must resolve to the expected citation/body. Additional text
or a changed duplicate fails intent. Raw instructions and duplicated ranges remain package
differences. Initial dirty flags are recorded separately from operation/result fidelity.
In the actual reference export, one duplicated note range has no end marker and the other
encloses no citation; those bindings still fail intent despite passing SDK/base-schema checks.

Both source/native renderings have two pages. Live page totals and cross-references agree;
separator lengths and small geometry differ. The pinned renderer displays 3 instead of the
fixed field's authored LOCK value for both inputs, despite the native lock and preserved cache.
Its DOCX export drops that lock and changes the cache. An explicit false letter-synchronization
probe at page 28 renders ab instead of the ODF 1.3/OOXML repeated-letter bb. Original inputs,
native caches/instructions and these mismatches remain visible; rendered agreement does not
establish fixed-value or alphabetic fidelity. Evidence is under `artifacts/conversion/m4-fields/`.
Mapping follows ODF §§6.1.2, 7.3.4, 7.5.18.2, 7.7.6–7, 19.505 and 19.809 and native
[complex fields](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.fieldchar)
and [format switches](https://support.microsoft.com/en-us/word/format-field-results).

## Date and time fields

`text:date` and `text:time` become native DATE/TIME fields with literal cached displays. Fixed
fields retain the native lock; live fields request recalculation by the consuming editor.
Conversion never reads a clock, calculates a date or adjusts a timezone. Optional typed values
are checked against XML date/time lexical rules without rounding or spreadsheet serial-date
limits. They are not stored as a second, hidden native field value: the portable result is the
visible cache, instruction and locking state. Later unlocking/recalculation uses the editor's
clock, calendar and parsing behavior. A deliberately inconsistent source value/cache is not
reconciled by this converter.

Scoped `number:date-style` and `number:time-style` definitions compile to Word picture switches.
Body/notes use content automatic styles, headers/footers use styles.xml automatic styles, and
named styles provide fallback. Supported Gregorian components are two/four-digit years,
numeric or abbreviated/full textual months, days and weekdays, hours/minutes/whole seconds and
AM/PM. An AM/PM component selects twelve-hour hours; otherwise hours use twenty-four-hour form.
Literal text uses picture quoting, with separate field-argument escaping for double quotes
and backslashes. Data-style language tags become instruction-run language; text color applies
within the field. Neither property changes following text. A field without a data style uses
the editor's default date/time display.

Nonzero adjustments, alternate calendars, elapsed-time pictures, fractional-second pictures,
language-selected ordering, conditional styles and unrepresented style properties require loss
permission. Apostrophes inside picture literals have no qualified escaping rule and also require
loss permission. These cases retain diagnosed literal cached text without a misleading live
field. Zero XML durations remain supported. Missing/duplicate styles, malformed values,
invalid booleans and nested element content fail. Variables, sequences and metadata beyond the
profile below remain future work.

The authored fixture checks eleven fields across body, header, footer and footnote stories,
colliding automatic style names, named fallback, fixed/live values, French language/color,
twelve/twenty-four-hour pictures and literal quotes/backslashes. Independent intent compares
picture components and literal characters after decoding field arguments; it accepts quoted
punctuation and adjacent switch arguments without hiding changes to month/minute, hour cycle,
language, cache or scope. Ten schema-valid mutations fail intent. Source ODF, native SDK/core
schemas and cross-runtime byte equality are qualified separately from rendering.

The pinned source importer applies the header's colliding date style to body/note dates. Native
XML keeps the declaring scopes. The pinned DOCX renderer reparses locked caches: French dates
and an ambiguous numeric header date change despite the retained cache, lock and instruction
language. A paragraph-language control corrects those parses; the converter does not change
unrelated paragraph language to accommodate it. Controlled ISO caches also reproduce quoted
literal failures and doubled backslashes, while ordinary literal words work. These are visible
interoperability limitations, not passing visual evidence. Both final inputs render one page;
live timestamps differ because the external renderer runs at different times. Receipts,
failed probes and controls remain under `artifacts/conversion/m4-temporal/`.

Mapping follows [ODF 1.3](https://docs.oasis-open.org/office/OpenDocument/v1.3/os/part3-schema/OpenDocument-v1.3-os-part3-schema.html)
§§7.3.2–3 and 16.29.11–23 and ECMA-376 Part 1 §§17.16.1 and 17.16.4.1
([official standard](https://ecma-international.org/publications-and-standards/standards/ecma-376/)).

## Document properties and metadata fields

An optional ODT `meta.xml` is read through the governed package/XML path. Core DOCX properties
retain title, subject, description, language, initial creator, last modifier, creation/modification/
print timestamps, revision and keywords. Initial creator maps to `dc:creator`; the ODF last
modifier maps to `cp:lastModifiedBy`. Source generator, whole editing minutes and supported
document statistics use application properties. Character counts with and without whitespace
remain distinct. Metadata is source information: conversion neither reads a clock nor fabricates
a new author, producer identity or timestamp. Stale source statistics are retained, not recomputed.

User-defined metadata keeps its name and native value type: strings, XML doubles, booleans and
dateTime values use `vt:lpwstr`, `vt:r8`, `vt:bool` and `vt:filetime`. Text, Unicode, literal
`_xHHHH_` spelling and significant whitespace survive. XML timestamps retain lexical precision,
zones and supported XML year syntax without passing through .NET date coercion. This establishes
package preservation, not unlimited date support in every editor or typed SDK accessor.
Date-only custom values and XML durations lack corresponding native variant types; strict mode
rejects them. Lossy mode reports the type loss, retains their literal property as a string and
retains affected field caches without a misleading live field.

Keywords use a semicolon-delimited native list. Empty keywords and individual keywords containing
commas or semicolons require loss permission because their individual boundaries are ambiguous
in that representation. Other repeated singleton metadata requires loss permission and retains
the first value; duplicate user-defined names violate ODF's uniqueness rule and fail. Custom
metadata keeps exact case, while fields whose names collide under native case-insensitive lookup
or with a built-in property require diagnosed cached-text fallback. Blank custom field names
also require fallback. Last printer uses a collision-free, visibly named custom property such as
`ODF Printed By`; authored properties with that name remain intact.

TITLE, SUBJECT, COMMENTS, KEYWORDS, AUTHOR, LASTSAVEDBY, REVNUM, CREATEDATE, SAVEDATE, PRINTDATE
and custom DOCPROPERTY fields retain source caches and fixed/live state across body, spans,
hyperlinks, headers/footers and notes. Date/time metadata fields reuse the scoped picture mapping.
Custom property lookup is the documented Word extension to DOCPROPERTY. A supported dateTime
custom property can use a temporal picture; broader custom numeric pictures remain unsupported.
Creation/modification/print field values are cached snapshots independently of the retained
document property. Conversion does not reconcile stale or deliberately inconsistent caches.
Recalculation belongs to the consuming editor.

Malformed metadata values, nested property elements, invalid booleans and conflicting typed
field attributes fail. Unmapped metadata elements/attributes and statistics outside native
integer bounds require loss permission. Editing-duration metadata maps only when nonnegative,
expressible in whole minutes and within the native integer range; its formatted field remains
unsupported and retains diagnosed cached text. Templates, auto-reload links, RDF metadata,
additional statistics and broader field expressions remain future work. Spreadsheet metadata still
requires loss permission until its own preservation path exists.

The authored fixture checks 23 fields plus core/application/custom property values and types.
Independent checks resolve property parts through package relationships, preserve the two author
roles, and reject changed bindings, types, precision, values, counters and cached displays.
Fourteen schema-valid mutations include a changed relationship to another valid core part,
reduced custom floating-point precision and a changed hyperlink destination. Exact integer and
sub-tick timestamp mutations cannot disappear through floating-point or date rounding.
Equivalent read-only built-in DOCPROPERTY spelling is accepted separately from package equality.

The corrected source content, styles and metadata pass ODF 1.3. The initial source missed a
required hyperlink attribute; the failed probe remains separate. Pinned source/native renders
each have one page. The source/reference path drops a custom date field's visible value and
mis-scopes a modification-date picture; native output retains both. Keyword separators, linked
text appearance and note spacing/geometry differ. Schema/content checks do not establish visual
parity. Receipts, property/field dumps, schemas and renderings are under
`artifacts/conversion/m4-metadata/`.

Mapping follows ODF 1.3 §§4.3, 7.5 and 19.328, ECMA-376 Parts 1/2 property vocabularies and the
[Word custom DOCPROPERTY extension](https://learn.microsoft.com/en-us/openspecs/office_standards/ms-oe376/fc55f49e-2ca4-4366-8e35-bd8b228155a8).

## Variables and sequences

Declared simple string variables retain literal assignments and getters in main-body paragraphs,
spans, hyperlinks, lists and table cells. Each assignment uses a distinct native SET target;
visible setters add a REF display, and getters bind to their last preceding assignment. Later
source assignments therefore do not redirect earlier getters. Source caches remain independent
of the actual assignment value. Hidden setters retain their cached characters without showing
them. A SET field intrinsically has no displayed result.

String user variables with static values use native settings `docVars` and DOCVARIABLE fields.
Their getters work across the body, headers/footers and notes. Exact source names are retained
where native lookup is unambiguous; deterministic aliases separate case collisions and prepare
safe sequence identifiers. Field arguments escape literal quotes and backslashes. These user
variables are distinct from user-defined document properties.

Basic sequences use SEQ fields with default/increment, repeat or nonnegative integer reset
operations and Arabic, Roman or Latin formats. Named sequence occurrences have bookmarks around
the actual field. Forward value, page and direction references use REF/PAGEREF, including in
headers/footers and notes. Cached characters, visibility, attachment and target identity are
checked independently. Empty number formats retain hidden caches. Repeated cells replay state
updates; repeated reference identities retain the existing diagnosed first-copy policy.
Replayed rows/cells preserve inherited bindings for supported formula prefixes, so their
assignments and counters follow the same ordinary conversion path.

The expression profile recognizes literal string constants and basic sequence expressions in
the known ODF/OpenOffice formula namespaces. It does not evaluate general formulas or prompt for
interactive input. Numeric/date/time variables, computed user variables, chapter-dependent
sequences or declared chapter separators, caption/text/chapter reference projections and broader numbering formats require
diagnosed cached-text fallback. A state update in a note/header/footer, an omitted source
structure or an interactive input invalidates the affected definition's live mapping throughout
the conversion. Simple variable getters outside the main body also require fallback because
their page/story-dependent value cannot be established by this stream path. Undefined getters
before the first assignment require fallback; missing/duplicate declarations, conflicting types
and nested cache markup fail as malformed input.

The converter resolves the source assignment graph once. Editing an existing SET value updates
its bound REF fields in a consuming editor; inserting a new SET does not rebuild the original
ODF assignment graph. SEQ and DOCVARIABLE recalculation also belongs to the editor. Conversion
does not evaluate fields, read a clock or start an external application.

Mapping follows ODF 1.3 §§7.4.1–7.4.18 and ECMA-376 Part 1 §§17.16.5.15, 17.16.5.56–57.
Field argument escaping follows ECMA-376 Part 1 §17.16.1.

The authored source and native target each render to one page with the pinned reference.
Native header references resolve where the source renderer reports a missing sequence target.
The pinned native renderer truncates SET values containing escaped quotes or backslashes;
plain Unicode controls render correctly. The original native instructions, actual values and
complete caches pass independent checks and remain in the package. This renderer finding and
note separator/spacing differences prevent a visual-parity claim. The converter keeps the
standard's escaping rather than changing the field meaning to suit that renderer. Evidence
and isolated controls remain under `artifacts/conversion/m4-variables/`.

## Tables of contents

Document-wide, heading-based `text:table-of-content` sources map to native complex TOC fields.
The source's upper outline level maps onto Word's nine-level heading domain; actual headings
beyond that domain remain a format-limit failure. Named index/title regions use the existing
bookmark mapping. Saved title paragraphs remain outside the generated field. Direct saved entry
paragraphs retain their exact conversion-time text, whitespace, tabs, formatting, links and nested
fields, including stale labels/page caches. Conversion never generates entries or paginates.
Fields are unlocked and initially not dirty; an editor can update them later. Instructions use
the outline-range, applied-outline and hyperlink switches. Editor regeneration and rendered
layout require separate qualification from instruction/cache preservation.

Plans retain generation settings and the first/last saved paragraph positions, without a second
document model. Multiple indexes retain separate ranges. An empty saved body needs one explicit
one-twip native paragraph containing an empty field. This is an auxiliary format carrier, not
an authored empty paragraph or a visual-equivalence claim.

Source marks, additional source styles, chapter scope, disabled heading selection, explicit
relative-tab regeneration settings, entry templates and unrecognized source attributes have no
qualified generation mapping. Strict mode fails. AllowLossy diagnoses the missing behavior,
retains supported saved content and omits the complete generation instruction. A title creation
template is diagnosed separately: the stored title and mapped heading selection remain intact.
Index protection uses the existing section-protection loss policy. Non-paragraph saved cache
structures, a title after saved entries, nested indexes and indexes in cells, notes or header/footer
stories require loss permission for generation; their supported blocks still use the ordinary
content path. Other index families and unimplemented heading-fragment destinations remain open.

The authored `indexes.odt.xml` fixture checks two independent ranges, differing level bounds,
stale caches, Unicode, a styled title, rich entry text and a resolved bookmark link. Independent
intent follows the live document/style relationship graph and checks generation, cache endpoints,
stored content, run formatting and source heading levels separately. Equivalent selectors bound
to native built-in heading styles are checked against the actual selected/excluded heading sets.
Package/schema, reference
and visual results are reported independently with the feature fixtures.
