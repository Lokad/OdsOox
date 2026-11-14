# Spreadsheet conversion

`SpreadsheetConverter.ConvertAsync` implements the first ODS → XLSX path on .NET 10 and
.NET 11. The separate [document converter](documents.md) implements ODT → DOCX.
The build SDK remains the prerelease .NET 11 RC3 pin.
This is a development converter with the explicit support profile below, not universal Office
compatibility or byte parity with LibreOffice.

~~~csharp
await SpreadsheetConverter.ConvertAsync(
    input,
    output,
    new SpreadsheetConversionOptions(UnsupportedContentHandling.Strict),
    hostMemoryBudget,
    diagnosticSink,
    cancellationToken);
~~~

The host implements `IMemoryBudget` and `IConversionDiagnosticSink`. The runtime package
contains no host governor or default unbounded allowance. A small unbounded example adapter
is included in the repository's package consumer for development; it is not admission control.

## Ownership and failure

Input must be readable, seekable and positioned at zero. Non-seekable input fails with
`ConversionFailure.UnsupportedInput` before reading or reserving storage; staging is not
implemented. Output must be writable and initially empty. A seekable output must have both
position and length zero. Non-seekable output is supported, and the caller must provide it
at the beginning of a fresh destination. Input and output must be distinct streams.

Both streams remain open. Input position changes. Completion means every part and the ZIP
central directory have been written and the output has been flushed. There is no complete
output buffer or transactional rollback. Discard partial output on any failure/cancellation.
Storage owned by caller streams, including a growing `MemoryStream`, remains the caller's
responsibility. Do not concurrently mutate/dispose these streams or the budget's ancestor
scopes while conversion is running.

Diagnostics are streamed to the borrowed sink, which owns any retained messages. A diagnostic
contains a stable code, severity and source part/sheet/cell where available. Diagnostics have
small bounded locations/messages rather than copies of source payloads. Independent conversions
have no shared mutable converter state; a shared sink must serialize its own storage.

| Outcome | Contract |
| --- | --- |
| Refused admission | `ConversionException`, `ResourceLimit`, `MemoryRefused` |
| Invalid ZIP/XML/identity/value | `ConversionException`, `InvalidInput`, specific diagnostic code |
| Unsupported capability/version/encryption/format bound | `ConversionException`, `UnsupportedInput` |
| Strict unsupported content | `ConversionException`, `UnsupportedContent` |
| Explicit permitted omission | Warning sent to the sink; conversion may continue |
| Cancellation | `OperationCanceledException` |
| Caller stream failure | Original `IOException` family |
| Actual allocator failure | `OutOfMemoryException`, never relabeled as admission refusal |

Invalid method arguments use the usual argument exceptions. A diagnostic error is reported
before the corresponding `ConversionException` is thrown. Sink exceptions stop conversion.
Cleanup awaits outstanding users before releasing owned storage; cancellation is not proof
that an asynchronous read or write has stopped using a buffer. A successful subsequent
conversion can reuse the same borrowed root allowance.

## Implemented profile

Inputs declare ODF 1.2 or 1.3 in the content/styles and manifest roots. Packages use single-disk
ZIP32, UTF-8 part names and stored or deflate compression. The ODS mimetype must be first,
uncompressed, without a local extra field, and agree with the manifest. Entry identities,
local/central headers, manifest references and CRC checksums of consumed parts are validated.
DTD processing is prohibited and XML external resolution is disabled. No network link is
fetched and no macro is executed. ZIP64 and encrypted input fail explicitly. Output is also
ZIP32: 65,534 parts and sizes/offsets below the ZIP64 sentinel are format bounds, not work quotas.

The runtime is not a complete ODF schema validator. In particular it accepts tables with omitted
column declarations as a compatibility case. The historical corpus contains such inputs;
[source schema findings and conforming variants](../tests/fixtures/SOURCE-SCHEMA.md) distinguish
their provenance from schema-valid source evidence. Safe parsing and target schema checks do
not establish full source conformance.

Output uses transitional SpreadsheetML/OPC namespaces, fixed ZIP timestamps, deterministic
part/relationship order and UTF-8 XML with fixed newline handling. Worksheet names are
preserved; invalid names and case-insensitive duplicates fail instead of being renamed.
The fallback style is Arial 10, General format, with the required default fills/border/XF records.
Supported source default styles override this fallback.
Strings use inline encoding. No formula is inferred from a text value beginning with `=`.

| Feature | Strict behavior | Evidence |
| --- | --- | --- |
| Empty and multiple sheets | Preserved | Frozen `empty` input; generated multiple-sheet cases |
| Strings and Unicode | Preserved | Frozen `typed`; Unicode and escape controls |
| Blank versus explicit empty string | Preserved | Frozen `typed`, including the package consumer |
| Finite numeric scalars | Original trimmed numeric lexical value, without a double round trip | Frozen `typed`; numeric mutation controls |
| Boolean scalars | Native boolean cells, including false | Historical `typed` reference uses numeric encoding; fresh conforming reference retains booleans |
| Dates and clock values | Gregorian calendar mapped to the explicit XLSX 1900 date system; exact source records retained | Frozen `date-style`; leap-boundary and precision controls |
| Durations | Nonnegative fixed-day/hour/minute/second values mapped to numeric days and elapsed formats | More-than-24-hour, canonical value and range controls |
| Percentages and currencies | Original numeric lexical value, explicit/fallback formats and source units retained | Numeric feature grid; source-currency mutation control |
| Paragraphs, repeated spaces, tabs, line breaks | ODF paragraph whitespace rules; explicit whitespace and hard breaks preserved | Frozen `whitespace`; chunk/span/token controls |
| Literal OOXML escape patterns and scalar-string CR characters | Escaped to retain their literal value | Escape and scalar CR controls |
| Repeated rows/cells and sparse blanks | Repeated values preserved; blank ranges advance coordinates without expansion | Million-row sparse case |
| Rectangular merges, including repeated horizontal merges | Ranges and covered-cell scalar data preserved; invalid overlaps/missing coverage fail | Frozen `merge`; independent grid and topology controls |
| Manually hidden rows/columns | Preserved; hidden blank rows are emitted, column ranges stay compact | Visibility/repeat controls |
| Header rows/columns | Contiguous print titles preserved with sheet-local names and quoting | Multiple-sheet print-title controls |
| Default column declarations and neutral row/column containers | Count/bounds validated; content order retained | Generated cases |
| Cell/text styles, defaults and named inheritance | Effective formatting and named cell styles preserved; inheritance cycles/missing references fail | Independent inherited/reset/default/scope controls |
| Fonts, solid fills, borders and alignment | Supported property subset preserved, including styled blanks | Independent font/fill/border/alignment checks and target schemas |
| Conditional cell styles | Ordered literal numeric comparisons/between, differential formatting and cell/row/column bindings | Two-sheet source intent, valid-schema mutations, sparse ranges and lifetime controls; broader predicates/effects require diagnosed loss |
| Nested rich spans | Text and relative font overrides preserved across row/column defaults | Frozen `whitespace`; nested/reset/repeated-column controls |
| Absolute row heights and column widths | Supported units and Normal font metrics mapped; sparse defaults stay compact | Unit conversion, defaults and full-sheet blank-range controls |
| Automatic row height and multiline display | Source row-sizing flags and cached heights retained; hard breaks request native wrapping/fitting | Row/default/inheritance controls and actual whitespace rendering |
| Basic number formats | Decimal/grouping/optional digits, scientific, Gregorian date/time, elapsed time, percentage, currency literals and text fields | Independent format-token checks and rendered feature grid |
| Spreadsheet page layouts and table/master assignments | Common physical paper sizes, orientation, absolute margins, ordering, centering and first-page numbering | Authored two-sheet print fixture, inheritance and declaring-part scope controls |
| Print scaling and options | Integer percentages 10–400; independent axis fitting; one-page fitting; grid/headings and comment-at-end settings | Scaling, option and malformed/unsupported boundary controls |
| Print areas | Same-sheet absolute cell/range unions with quoted sheet identities; cells outside the areas remain data | Authored disjoint areas, local scope, print-title composition and data checks |
| Calc workbook/worksheet views and frozen panes | Multiple views, active sheets/cells, scrolling, frozen axes, percentage zoom, preview mode and display flags | Four-sheet/two-view source with independent binding/geometry and mutation checks |
| Printed headers/footers | Literal/multiline/rich text, page/count/sheet/file fields, left/center/right and first/even variants, fixed area reservation | Authored multipage fixture, command interpretation and schema-valid mutation controls |
| Movable split panes | Diagnose and fail | Explicit lossy fallback retains the active pane's cell/scrolling while removing movable splits |
| Formulas | Token-based OpenFormula translation, scalar caches and recalculation intent | Frozen formula case and independent three-sheet feature grid |
| Defined names | Workbook/sheet scope, constants, absolute references and same-sheet/fixed-sheet 2D relative names | Independent caller/grid-edge/whole-axis checks; worksheet displacement remains unsupported |
| Whole-cell hyperlinks | External URI relationships, internal cell/range/name locations, titles and declared fonts | Independent two-sheet fixture, target mutations, repeated-range and lifetime controls |
| Error caches | Seven native errors when explicitly marked by the Calc value-type extension | Error-versus-literal-string control; unknown errors fail |
| Unknown ODF scalar types and unmapped temporal domains | Diagnose and fail | Unsupported scalar boundary |
| Embedded PNG/JPEG pictures | Original media bytes, absolute/one-cell/two-cell anchors, mirrors, names/title/description, ordering and repeated placements | Authored two-sheet/eight-placement source with resolved graph, geometry and mutation checks |
| Cell annotations | Native Excel notes with authors, Unicode/rich text, repeated placements, fixed physical boxes, visibility and cell bindings | Authored two-sheet/ten-note fixture; independent live graph and schema-valid mutations |
| Cell validation | Literal whole/decimal/text-length checks, literal lists, live source areas and defined names; messages, actions, blank/dropdown flags and repeated bindings | Numeric/list/source fixtures, original data and valid-schema/lifetime controls; remaining predicates/date/time rules require diagnosed loss |
| Database ranges and saved filters | Native criteria, database aliases, controls and authored row visibility | Three-area source, exact predicate intent and valid-schema/live-target controls |
| Annotation timestamps, initials, text ranges, lists, hyperlinks and effects | Diagnose and fail; explicit lossy mode retains supported note/paragraph text | Loss controls distinguish unsupported metadata, behavior and additional notes on one cell |
| Sheet/cell protection, vector drawings and embedded charts/objects | Diagnose and fail; explicit lossy mode omits the diagnosed behavior/object | Source-schema-valid boundary fixtures check warnings and independently retained surrounding cells |
| Metadata, charts, other package parts/extensions | Diagnose and fail | Package and unknown-content controls |

Rows are limited to 1,048,576, columns to 16,384 and cell/note text to 32,767 UTF-16 code units.

Cell annotations use the standard comments part and one VML note drawing per worksheet, alongside
ordinary picture drawings and hyperlink relationships. Authors and text preserve literal OOXML
escape patterns. Paragraphs become note line breaks, with the existing ODF whitespace rules and
font overlays. A note's text and font base are independent of the cell value and cell text spans.
Empty notes and notes on otherwise empty cells remain actual objects without fabricated cell values.
Repeated cells/rows receive separate cell attachments and shape identities while sharing body storage.

Visibility and absolute point geometry use VML CSS; cell binding uses its Row/Column fields.
No cell-grid layout engine is needed to invent pixel anchors. Source lengths in in/cm/mm/pt/pc
are mapped to points; unspecified boxes use deterministic native defaults. Arbitrary relative
geometry, transforms, effects, resizing endpoints and other source anchor policies diagnose loss.
Note paragraphs may share left/center/right alignment; differing alignments and justification
require explicit fallback. Annotation creation dates/date strings and author initials have no
legacy note field and are diagnosed as omitted, never treated as volatile package metadata.
List structure/generated labels, clickable note text and range endpoints also require explicit
loss permission. Multiple annotations attached to one cell retain only the first in lossy mode.
No threaded-comment identities, replies or external user lookup are invented.
Repeat counts use checked bounds before advancing coordinates or entering loops. There are
no fuel counters, cumulative allocation quotas or processed-byte limits.

Paragraph character data follows [ODF 1.3 §6.1.2](https://docs.oasis-open.org/office/OpenDocument/v1.3/os/part3-schema/OpenDocument-v1.3-os-part3-schema.html):
literal XML tabs, CR and LF become spaces, runs of raw spaces collapse across spans, and raw
leading/trailing paragraph spaces disappear. Explicit `text:s`, `text:tab` and `text:line-break`
tokens retain their significance at edges and beside raw spaces; nonbreaking spaces remain
unchanged. This is source-format interpretation, not normalization of comparison results.
Collapsing streams across XML chunks and applies the target text bound to the resulting value.
Scalar `office:string-value` attributes retain their literal value, including CR/LF.

Paragraph boundaries, explicit line breaks and scalar-string LF enable wrapping on the cell's
effective target format; single-line cells retain their formatting. Derived multiline formats
share the ordinary admitted style table and preserve each column/row/cell base and rich runs.
An authored `no-wrap` setting on a multiline cell fails strictly; lossy conversion enables
wrapping with a warning once per affected base style. Explicit fixed row sizes stay fixed and
can clip content as authored. Automatic fitting is delegated to the target consumer.

Styles can be named in `styles.xml` or `content.xml`; automatic styles retain their document
scope. Parents resolve through the same family's named styles. Source inheritance is resolved
into effective target formats; the source's multi-level editing hierarchy is flattened.
Named cell styles retain their names/display names and gallery entries. Equal effective
formats with the same named base are shared. Each property's lookup follows the cell style
and its named parents, row default, column default, then family default, as specified in
[ODF 1.3 sections 16.2 and 16.4](https://docs.oasis-open.org/office/OpenDocument/v1.3/os/part3-schema/OpenDocument-v1.3-os-part3-schema.html).
Absent properties continue through that chain; explicit normal/none values reset them.
Source declarations remain distinct even when their standalone native formats are equal.
Blank intersections materialize only when their combined formatting differs from the native
row or column format. These remain blank cells without invented values or empty strings.

The font subset includes one font family or declared font-face alias, absolute point size,
bold, italic, single/double underline, strike-through and RGB color. Nested spans inherit
unspecified properties from the surrounding text and each cell's base font; normal/none values
reset inherited effects. Underline line style and line type inherit independently. Other script,
language, fallback-font, decoration and paragraph-style properties remain diagnosed.
Font names are limited to 31 UTF-16 units, sizes to 1–409 points, named style names to 255 units
and distinct cell formats to 65,490. These are declared target profile bounds.

Cell properties include solid RGB/transparent background, four side borders, horizontal
left/center/right/justify, vertical top/middle/bottom, wrap, shrink-to-fit and rotations in
0–90 or 270–359 degrees. Borders support solid, dotted, dashed and double lines with declared
widths of 0.75, 1.5 or 2.25 points (0.01-point unit-conversion tolerance); zero is no line.
The supported shorthand supplies absolute width, line style and RGB color in any order;
incomplete/defaulted shorthands remain diagnosed.
Other widths require an explicit lossy warning before quantization to the XLSX line-width
classes. Padding, protection and other unimplemented properties fail
strictly. Rich numeric/boolean display text also fails strictly: XLSX numeric cells do not
carry rich string runs. Lossy conversion keeps their typed cached value with a warning.

Physical sizes accept pt, pc, in, cm and mm. Row heights map to points, up to 409; source default
heights become worksheet defaults. `use-optimal-row-height` maps to the inverse of XLSX
`customHeight`, including inherited/default settings and cached source heights. Without a
cached default height, an explicitly supplied default sizing flag uses the declared 15-point
target fallback. The converter does not measure text or calculate replacement row heights.
Column widths use 96-DPI Arial 10 Normal metrics with a
7-pixel maximum digit width and the XLSX 1/256-character quantization, up to 255 characters.
Other Normal fonts require a lossy warning before using that approximation. This metric
mapping is deterministic; it is not a claim of rendered page equality or font substitution
parity. Automatic column sizing, relative widths/heights and unsupported units remain diagnosed.
The target is not a layout or font measurement engine.

## Spreadsheet printing

Table styles resolve named parents, master pages and page layouts. Automatic page-layout
names resolve in the master page's declaring part; a same-named content layout cannot replace
a styles.xml layout. Default page-layout properties supply omitted values. Named table/page
editing hierarchies are flattened into each worksheet's effective print setup.

Common physical paper sizes map to standard native paper codes. Absolute paper/margin units
are in, cm, mm, pt and pc; side margins override the shorthand. Orientation, page order,
horizontal/vertical centering, printed grid/headings, and annotations-at-end map independently.
An absent source margin uses this profile's zero-inch fallback; no header/footer area or content
is invented. An explicit first-page number is retained, including table page zero. Layout first
pages and fitting counts must be positive. Table auto or layout continue
uses automatic native numbering. Numbers and axis page limits above 32,767 fail as format bounds.

Integer scaling percentages 10–400 and independent horizontal/vertical fitting are supported.
An omitted fitting axis is unlimited. A total-page limit of one fits one page in each direction.
Other total-page limits require loss permission and fall back to 100 percent. Fractional or
out-of-range percentages require a warning before rounding/clamping to the native range.
The converter does not calculate pagination or cell values.

Print-area lists become sheet-local _xlnm.Print_Area definitions, with same-sheet cell/range
unions, absolute target coordinates and quoted sheet names. Rectangles are ordered by their
minimum/maximum corners. Existing contiguous print titles compose with areas. Empty source
lists retain the native used-area behavior. Cross-sheet/external ranges require loss permission
before omission. Native cell/row bounds and the 8,192-character formula bound still apply.
Excluded cells remain in the workbook and in independent value checks.

Custom/incomplete paper dimensions require loss permission. Their standard OOXML
paperWidth/paperHeight values are retained, but Excel ignores them; no device-specific
printer settings are fabricated. The published transitional XSD accepts these attributes,
while the development SDK validator rejects them. These are separate schema and consumer
findings. The strict supported-paper profile produces SDK-clean setup.
See [Microsoft's pageSetup implementation notes](https://learn.microsoft.com/en-us/openspecs/office_standards/ms-oi29500/7d79dcce-d8fb-43da-a189-f0e46658da62).

Alternating/side-specific page layouts, master-page
sequences, print-only formula/zero display, independently disabled graphics printing and
nonprintable tables remain diagnosed. Lossy conversion keeps usable cell data and warns about
the affected policy. Worksheet views are separate from printing; comments and broader drawing content remain open.

Printed headers and footers preserve direct paragraphs (center section) or explicit left/center/
right regions, paragraph breaks, explicit whitespace, literal ampersands and Unicode. Paragraph
and text styles resolve named inheritance and automatic names in their declaring part. Native
commands retain font face, integer point size, bold/italic, RGB color, single/double underline
and strike-through; fractional sizes require loss permission before rounding. Section alignment
governs placement; justified paragraphs remain diagnosed.

Page number/count, sheet name and file path/name fields remain live. Native values are computed
by the opening/printing application; the converter does not paginate or use ambient filenames.
Fixed, custom-numbered, adjusted or unsupported fields require loss permission and retain their
literal caches. Date/time pictures and filename-without-extension have no qualified mapping.
Unknown inline markup keeps literal text only with a warning. Unsupported block content,
including images and tables, is omitted only with loss permission.

Ordinary, left/even and first-page stories use native variants. Missing variants inherit the
ordinary story; an explicitly empty variant stays blank. Native flags apply to both header and
footer, so a missing partner is written with its effective ordinary content. Disabled nonempty
story text requires loss permission because XLSX has no inactive per-variant storage.

Fixed absolute header/footer heights and inward gaps reserve body margins; page top/bottom
margins locate the header/footer at the paper edge. Native sections align with page margins and
scale with the document. Minimum/automatic height, dynamic spacing, nonzero outer/side margins,
padding, borders and backgrounds have no qualified layout mapping and remain diagnosed.
XLSX stores the body reservation rather than an ODF fixed clipping box; overflowing content and
future edits are not a pagination/clipping guarantee. Encoded stories, including format codes
and escaped ampersands, must fit Excel's 255 UTF-16-character bound; excess fails without truncation.

The two-sheet header/footer fixture has 151 stored cells and all six variants. Independent
native-command interpretation checks resolved text/fields, sections, font runs and page margins.
The pinned source exporter omits its named rich-span formatting and reserves fixed areas
differently around the source gap. Native import/render also exposes reference handling of
escape-looking literals, sizing and margin recomputation. Those raw findings remain separate
from semantic intent and schema checks; no exact pixels or reference package equality is claimed.
See the [feature evidence](../tests/fixtures/features/README.md). The metadata allowlist stays empty.

## Worksheet views

The separate settings.xml profile reads Calc's namespace-qualified view-settings set, indexed
Views and named Tables. Source view identities map to ordered native workbook-view IDs; every
sheet receives the matching worksheet views, including sheets without an explicit table entry.
Active/selected sheets, the active cell, scrolling, fixed percentage zoom, page-break-preview
mode and its separate zoom are retained. Grid, row/column headers, zero display, outline symbols
and sheet tabs are view settings; they do not change stored cell values.
The effective grid flag combines the global and per-sheet settings.

Native zero display also controls printed zero visibility. Strict conversion requires the
source zero-printing policy to agree with every stored view's zero-display policy. Matching
hidden-zero policies map together; different policies require a lossy warning while retaining
the view flags and actual zero values. This includes a hidden-zero view paired with the
source's default policy of printing zeros. Explicit native print options remain independent.

Frozen boundaries are absolute zero-based source coordinates. Native frozen counts are relative
to the visible origin, so a boundary at column 4 with origin at column 1 freezes three columns.
The scrollable pane retains its own origin and active pane. Source bottom-left scrolling maps
to an unsplit native view. Newer frozen-position fields also carry cell coordinates despite
their Twips names. Conflicting old/new positions require an explicit lossy warning.
Cell/scroll coordinates must fit the native 16,384-column/1,048,576-row bounds.

Missing percentages use this profile's 100-percent normal and 60-percent preview defaults;
explicit percentages outside 10–400 require a warning before clamping. Dynamic fitting and
movable splits remain unqualified. Lossy split removal uses the active pane's origin and retains
its cell. Unknown settings, custom grid colors, additional UI/drawing policies and other setting
sets remain diagnosed; settings are not silently treated as disposable metadata. Declared scalar
types, duplicate properties/maps and referenced sheet identities are checked. Settings for ODT
remain outside this spreadsheet profile. The runtime uses no office process or application API.

Native schema and independent state checks establish the mapped view graph, not a screenshot
of an interactive Excel/Calc session. PDF printing does not demonstrate frozen-pane behavior.

## Embedded pictures

Manifest-declared PNG and JPEG assets share the document converter's managed encoded-container
validator and streaming copy. Original bytes, including unreferenced recognized image members,
are retained once per source part. No raster is decoded or transcoded. Images are copied before
content XML is opened so readers never compete for the borrowed package cursor.

Sheet-level frames map to absolute DrawingML anchors. Frames directly inside cells map to
one-cell anchors with fixed extents, or two-cell anchors when end-cell/end-offset attributes
specify resizing. Native applications calculate the physical grid geometry. Explicit endpoint
coordinates supersede the source width/height attributes, as specified by ODF. Repeated cell/row
content receives distinct drawing IDs and translated anchors; absolute endpoint axes remain
fixed. A repeated endpoint crossing its starting cell requires loss permission before omission.
Drawings use source stacking order with stable document-order ties.

Absolute lengths in in/cm/mm/pt/pc map to integer EMUs with explicit rounding and the published
DrawingML coordinate bounds. Fixed extents must be present in strict mode; diagnosed lossy
fallback uses validated intrinsic dimensions/aspect ratio. Relative lengths, matrix transforms,
other graphic effects and unsupported frame content remain diagnosed. Named/default/automatic
graphic inheritance supports horizontal/vertical mirrors without changing encoded image bytes.
Image hyperlinks, vector formats, groups, cropping and richer drawing behavior remain open.

Names, titles and descriptions are DrawingML string attributes; literal escape patterns stay
literal and XML attribute CR/LF/tab values are entitized to preserve them. URI resolution
validates percent escapes, canonical member identity and declared media types. External images
are not fetched. Missing members, invalid PNG/JPEG containers or conflicting declarations fail
explicitly. Image placements do not turn empty cells into values or discard other cell data.

The original picture fixture has two sheets, eight placements, 33 nonempty cells and three
original media parts. Independent checks resolve live worksheet/drawing/image relationships
and inspect geometry, behavior, order, mirrors, alternative metadata and payload hashes.
Seventeen schema-valid mutations must fail intent. Admission/cancellation, held media/drawing/
relationship I/O, shared budgets and bounded ordinary-row metadata have focused controls.

The pinned reference cannot load the valid escaped-space member IRI, as in the document image
study. A separate source substitutes a plain member containing identical bytes; this is a source
variant, not output normalization. Native import/reexport and source/target rendering retain
separate findings for names/alternative metadata, grid/coordinate rounding and resource
rewriting. Reference package equality and pixel parity are not claimed. See the
[feature evidence](../tests/fixtures/features/README.md); the comparison allowlist stays empty.
Reference export and import/roundtrip state are separate evidence; no UI visual parity is claimed.

## Numeric values and formats

Calendar values use numeric serials with `date1904="0"`. January 1, 1900 is 1; February 28
is 59 and March 1 is 61. The converter does not invent February 29, 1900. Calendar years
1900–9999 and unzoned clock times are supported, including XML's end-of-day `24:00:00` form.
Nonzero fractional precision is limited to 100 ns. A value that would round into another
calendar day at XLSX numeric precision fails rather than changing its calendar label.
Zoned dates, pre-1900 dates, negative durations and calendar-month/year durations remain
unmapped in both policies. Fixed durations preserve days beyond 24 hours, with a range below
2,958,466 days. Equivalent zero padding/trailing fractional zeros do not consume a quota.

For numeric cells with calendar formats, only the common ODF-default/XLSX serial interval
from March 1, 1900 through 9999 is supported: earlier values cannot keep both their number
and calendar display across the 1900 discontinuity. Early typed calendar values with numeric
or elapsed formats are also diagnosed. Custom calculation/null-date settings remain unsupported.
Workbooks combining cell formulas or used validation predicates with typed calendar values
before March 1, 1900 also fail in both policies. Their
native numeric dependencies would require date-system-aware translation before calculation
or membership checking. This is a conservative workbook-wide guard; dependencies are not
evaluated to prove that an individual rule avoids the date cells. Lists (including literal
choices), numeric bounds and text-length predicates all inspect a cell's value. Unused rules
and prompt-only controls do not acquire that dependency merely from their definitions.
The converter does not silently calculate across different date epochs.

`style:data-style-name` resolves through its originating document's automatic styles and
common number styles, including inheritance/defaults. Explicit formats take precedence over
typed-value fallbacks. Fallbacks use ISO dates, ISO clock values or elapsed hours with
milliseconds, two-place percentages, and two-place amounts followed by the literal currency
code. They do not replace the original numeric scalar with a rounded display value.
Source currency codes require three uppercase letters; their syntax and original value are
preserved without a currency-registry lookup.

The compiled subset supports digit padding, grouping, maximum/minimum decimals, optional
trailing zeros, ordinary scientific exponents, quoted literal text, Gregorian fields, English
month/day names, clock fields, elapsed highest-unit fields, AM/PM, percentage scaling and
text-content placeholders. Month/minute contexts are checked before emitting an ambiguous
XLSX token. Explicit `en`/`US` locale requests carry the `409` locale tag. Other locales,
automatic/language-dependent ordering, engineering intervals, fractions, conditional/colored
formats, implicit currency symbols and unimplemented fields are diagnosed. Lossy mode can
retain a usable cache/General fallback with warnings; unsupported temporal scalar domains still
fail. Limits are 30 numeric digit/decimal positions, seven fractional-second format digits,
255 decoded format-code characters and 250 custom format codes. Tables admit their retained
capacity/strings and the bounded format-compilation scratch before use.

XLSX native cells cannot independently retain every ODF scalar type, ISO unit or exact temporal
value. For date/time/percentage/currency cells the produced package also contains a cell
`extLst/ext` record with URI `urn:lokad:odsoox:source-scalar:1`. Its `scalar` child uses namespace
`urn:lokad:odsoox:source-data:1` and original ODF `office:value-type`, scalar-value and optional
`office:currency` attributes. Dates/durations use canonical calendar/ISO-duration values;
percentage/currency values retain their trimmed numeric lexical value. This source data permits
exact recovery from the produced package; ordinary spreadsheet display/calculation uses the
native numeric value and format with the consumer's usual floating-point precision. These are
meaningful source records, not volatile metadata eligible for normalization.

`AllowLossy` permits dropping unsupported attributes, styles and unknown subtrees/parts, with
a warning for every encountered omission. Unsupported formula expressions are omitted while typed cached
values survive. Unsupported span properties are dropped while supported formatting and text survive.
Unsupported hyperlinks lose their targets while visible text survives; partial/differing anchors
retain only the first target for the whole cell with a warning. Filter-hidden rows outside a
mapped active AutoFilter retain manual hidden flags with a warning. Noncontiguous header ranges retain the first
print-title block with a warning; all cell content survives. Invalid merge topology fails in
both policies. Source metadata is meaningful content: omitting it is an explicit warning,
never a metadata-normalization exception. Unsupported scalar types, invalid input, encryption,
versions and target bounds still fail in either mode. Check the actual diagnostic stream;
permission for loss is not a claim that every unsupported feature has a useful fallback.

## Formulas and cached results

Formula prefixes resolve through the XML namespace binding; aliases of the OpenFormula 1.2
namespace work for both ODF input versions. The translator scans tokens and uses explicit
frames. It preserves operators/parentheses, quoted string contents and escaped quotes;
formula whitespace outside literals is not retained. OpenFormula and XLSX share the supported
operator precedence, including unary signs, percentages and left-associative exponentiation.
Argument separators become commas. Reference unions used as one function argument gain
parentheses so they cannot become multiple arguments; intersections become native spaces.

Bracketed A1 references retain relative/absolute row and column flags. Quoted sheet names,
apostrophes, cross-sheet and 3D ranges, and whole rows/columns have native mappings. Repeated
cells/rows expand the same authored formula content, as explicit repeated XML would; this is
not a copy/fill operation that rewrites the authored cell addresses. Formula text beginning
with `=` in an ordinary string cell remains text.

The function subset uses these standard names with their existing argument order:

- Aggregation: `SUM`, `AVERAGE`, `MIN`, `MAX`, `COUNT`, `COUNTA`, `COUNTBLANK`, `PRODUCT`, `SUMSQ`.
- Arithmetic: `ABS`, `SQRT`, `POWER`, `MOD`, `INT`, `TRUNC`, `ROUND`, `ROUNDUP`, `ROUNDDOWN`,
  `SIGN`, `EXP`, `LN`, `LOG`, `LOG10`, `SIN`, `COS`, `TAN`, `ASIN`, `ACOS`, `ATAN`, `ATAN2`, `PI`.
- Logic/type checks: `AND`, `OR`, `NOT`, `TRUE`, `FALSE`, `IF`, `IFERROR`, `ISERROR`, `ISERR`,
  `ISNA`, `ISNUMBER`, `ISTEXT`, `ISLOGICAL`, `ISBLANK`, `ISNONTEXT`, `NA`.
- Text/references: `LEN`, `LEFT`, `RIGHT`, `MID`, `LOWER`, `UPPER`, `TRIM`, `CONCATENATE`,
  `EXACT`, `REPLACE`, `REPT`, `SUBSTITUTE`, `FIND`, `ROW`, `COLUMN`, `ROWS`, `COLUMNS`, `INDEX`, `CHOOSE`.

These are translation mappings, not an implementation of a calculation engine. Explicit source
calculation settings remain diagnosed; criteria/regex, date-system-dependent, volatile, external,
vendor-prefixed and other unlisted functions are not inferred from a familiar spelling. Inline
arrays, matrix/spill formulas, labels and external source references remain unsupported. The
target profile limits formulas to 8,192 decoded characters, 64 nested functions and 255 arguments
per function. Invalid mapped grammar and coordinate bounds fail in either content policy.

Named constants and expressions/ranges retain workbook or sheet scope through native
`definedName` entries. Names resolve
case-insensitively and duplicates in a scope fail. The supported name profile uses letters,
digits and underscores, excludes target cell-reference/reserved names and limits names to 255
characters. Unprefixed named expressions default to OpenFormula; a leading equals sign is
optional. An explicit formula prefix resolves through its XML namespace binding.

Relative row/column coordinates use the offset from `table:base-cell-address` at each name
use. The base must identify one existing source worksheet and cell; dollar signs on that
base are optional. Fixed target worksheets and relative qualifiers naming the base worksheet
are supported. An omitted target worksheet follows the caller; a sheet-local name keeps its
scope when invoked from another worksheet. Fully absolute coordinates on an omitted worksheet
need no rebasing anchor. Cells, rectangular areas and whole-row/column areas retain their
reference meaning through native reference-form `INDEX` and caller `ROW`/`COLUMN` coordinates.
Derived coordinates outside the XLSX grid yield `#REF!`; zero cannot become a whole axis by
accident. Generated functions and characters count against the native nesting/length bounds.
Relative worksheet displacement and relative 3D areas remain explicitly diagnosed. Source
scopes and print-title definitions can coexist. These translations preserve original caches;
they add no calculation engine or auxiliary data grid.

Numeric lexical precision, booleans, strings (including empty strings) and missing caches remain
distinct. String formula caches use `t="str"`; they cannot retain rich text runs, so that loss
is diagnosed. A missing cache produces a formula without an invented value. Workbooks containing
formulas request automatic full recalculation on open; the OpenFormula forced-recalculation
marker also sets the cell formula's calculate flag. A spreadsheet application can recalculate
and change a cache after opening; the converter itself never computes replacement results.

The supported error constants are `#DIV/0!`, `#NAME?`, `#N/A`, `#NULL!`, `#NUM!`, `#REF!` and
`#VALUE!`. Error caches explicitly marked by `calcext:value-type="error"` in namespace
`urn:org:documentfoundation:names:experimental:calc:xmlns:calcext:1.0` use native `t="e"`.
Ordinary source strings beginning with `#` remain strings; error types are not guessed from
their text. Unmapped explicit errors fail in both policies.

## Hyperlinks

Whole-cell `text:a` anchors map to native worksheet hyperlinks. External web, mail and file URI
targets use `TargetMode="External"` relationships; internal sheet/cell/range and defined-name
fragments use `location`. Quoted sheet names, apostrophes, percent-encoded fragments and
relative/absolute A1 flags are retained in the corresponding native address. Referenced sheets,
names, files and network resources are not opened or checked for existence.

External absolute/root-relative URI spelling, query strings, fragments and percent-escape case
are preserved. Relative external links follow [ODF package IRI rules (§3.7)](https://docs.oasis-open.org/office/OpenDocument/v1.3/os/part2-packages/OpenDocument-v1.3-os-part2-packages.html):
from root `content.xml`, the first leading `../` escapes the package and becomes `./` for an XLSX
external relationship. For example, `../manual.pdf` becomes `./manual.pdf`; `../../manual.pdf`
becomes `./../manual.pdf`. Leading `./` components are processed by those source rules. This
keeps the resolved destination when input/output documents share their outer base location.
Caller streams carry no file location, so callers control output placement and any relocation.
Links into source-package members and self-document queries require a further member mapping
and remain diagnosed. XML base overrides are not implemented.

`office:title` becomes the native tooltip. Link text styles and nested rich spans use the
ordinary text-style pipeline. Numeric/formula caches retain their types and values alongside
the hyperlink; non-string display text is also retained in its native `display` attribute.
This attribute preserves the label separately from the scalar; client display still depends
on the native cell's value/format. A string scalar that disagrees with its paragraph display
continues to use the existing explicit loss policy.

XLSX cell hyperlinks cannot retain partial text spans, multiple differing anchors in one cell,
empty anchors, a separate visited-link font, link names, window/frame directives or automatic
activation. Strict mode diagnoses these cases. Lossy mode keeps text and supported fonts; where
a partial/differing anchor is otherwise usable, it keeps the first target for the whole cell
and warns about that change of scope. Unmapped targets are omitted with warnings. Malformed
percent escapes, missing targets and nested anchors fail in either policy. Missing `xlink:type`
is accepted as the simple-link compatibility case; authored schema-valid fixtures supply it.

Repeated linked cells/rows use compact rectangular `ref` ranges. Consecutive ranges with the
same column span/target can join across row records; unlinked rows interrupt them. External
destinations are interned per sheet without changing their URI spelling. The supported limit
is 65,530 native hyperlink objects per sheet, not a cumulative processed-cell quota. A range
covering 65,531 cells is separately tested from an input exceeding the object bound.

## Cell content validation

Workbook `table:content-validations` precedes sheets. Named definitions bind through
`table:content-validation-name`, including otherwise blank, repeated and covered cells.
Native `dataValidation` elements retain whole-number, decimal and text-length checks:
all six relational operators, inclusive between and not-between, with literal XML decimal
operands. The OpenFormula namespace is resolved by URI; an omitted prefix has ODF's standard
meaning. A base-cell address is inert for these literal operands. Existing values and formula
caches remain unchanged, including values that violate the stored validation rule.

`cell-content-is-in-list` also maps semicolon-separated quoted string literals. Doubled quotes
inside a literal retain one quote. Entries retain their exact characters, order, duplicates
and empty strings, including commas, semicolons, Unicode, control whitespace and formula-like
text. An unprefixed condition can contain a colon inside a literal without creating a namespace
qualifier. `table:display-list="none"` suppresses the dropdown; `unsorted` and the omitted
default retain authored order.

Literal choices use hidden native names and `veryHidden` auxiliary worksheets appended after
the original sheets. Each source cell is an inline string, not a formula. This avoids ambiguous
comma joining and the native inline-list text limit. Original sheet identities, cells, names,
unresolved references and cached values remain independent of these auxiliary cells. Generated
native names lie outside the accepted source-name profile; helper sheet names avoid both
authored sheets and helper-like worksheet identities referenced by formulas, names or links.
Supported functions do not include dynamic name construction such as `INDIRECT`.

Each entry is limited to 32,767 decoded UTF-16 code units. One list can contain at most 1,048,576
entries, the size of a native worksheet column. Used lists occupy contiguous vertical ranges;
additional source sheets are used when the next list does not fit. Unused definitions add no
auxiliary sheets or native names. These are native format limits, not processed-cell quotas.

A list can instead reference one bracketed source area or one supported defined-name identifier.
Fixed, caller-sheet and cross-sheet areas retain their source cells through native names; no
replacement choice grid is created. Rectangles, horizontal/vertical ranges and whole-row/column
areas are retained. Relative axes use the named-reference mapping. An omitted base is A1 on
the first source sheet; a specified base must identify one cell on an existing source sheet.
Unqualified areas still follow the validated cell's sheet, including when its binding is on a
later sheet. Relative worksheet displacement and areas spanning
worksheets remain unsupported. Generated references count toward the native formula limits.

For a named operand, the validation's base sheet determines name lookup; an omitted base uses
the first source sheet. A hidden sheet-local alias retains that lookup even when the validation
is used on another sheet. The original name remains a dependency, including aliases, relative
areas and supported scalar expressions. Caller coordinates and unqualified source areas remain
those of the validated cell. Undefined source-name operands and missing source-sheet references
remain unresolved; literal-list helpers cannot capture them. Invalid specified bases fail under
both policies before helper sheets are added.

Rules without a condition can retain an input prompt. Plain help/error paragraphs preserve
ODF collapsed whitespace, explicit spaces, tabs, breaks, multiple paragraphs and escaped
literal text. Native allow-blank and input/error visibility flags retain the ODF defaults
(true, false, false); stop, warning and information actions remain distinct. Titles retain
up to 32 UTF-16 code units, prompts 255 and errors 224, following the documented
[Office compatibility limits](https://learn.microsoft.com/en-us/openspecs/office_standards/ms-oi29500/0114969a-4859-443e-ae3e-0c1fdebfcc64).
Literal numeric operand text is limited to 255 code units in this profile. Longer numeric
operands or list entries/counts beyond their native bounds fail with `FormatLimit` under either
policy; they are never truncated.

Sorted list presentation requires a further collation mapping. Strict conversion fails;
explicit loss permission retains every entry in authored order and diagnoses the unsorted
presentation. Date/time conditions, general list-source expressions,
formula or cell-reference comparison operands, custom predicates and other
condition grammars remain unsupported. Strict conversion fails;
explicit loss permission omits the rule and diagnoses each bound cell record at its source
location. Rich message styles, links, macros and other unmapped content also require diagnosed
loss. No formula is evaluated, no list is sorted, and no existing invalid value is removed.
These are preserved native editing controls; schema/state checks do not certify every editor's
interactive validation behavior, Unicode-length mode or delete/paste policy.

Bindings retain compact rectangles and join adjacent rows with identical column spans/rules.
A blank rule can cover the entire XLSX grid without materializing its cells or rows.
Undefined validation-rule identities, duplicate definitions/collections, invalid flags and definitions after sheets
fail as invalid input. `validation.ods.xml` ties this profile to two sheets, four definitions,
seven native regions, plain messages and stored values. Independent checks resolve live
worksheet relationships and compare covered areas separately from rule spelling and cell data.

The separate `list-validation.ods.xml` fixture includes five literal lists plus numeric validation,
three original sheets, repeated blank bindings, empty text, original names and deliberately
unresolved name/worksheet references. Its complete intent reader follows live workbook, worksheet,
name and shared-string bindings. Every original cell and name remains checked; auxiliary sheets
and cells are accepted only as proven list sources. The qualified representations include
renamed/moved helper parts, split bindings, horizontal and shared/rich-string storage, scoped
names and unambiguous short inline lists. Native package state and these checks do not certify
an editor's dropdown item limits, future recalculation, coercion, paste or deletion behavior.

`validation-sources.ods.xml` separately checks two original sheets, six source names and 38
bindings, including two-dimensional and relative areas, base-sheet shadowing, unresolved
identities, repeated bindings, messages and original formula caches. Its independent reader follows
live package relationships and verifies source coordinates and original name dependencies, not
just current choice values. Copied sources, changed scopes, altered duplicate rules and changed
original content fail. Equivalent helper names, reference-form INDEX, split/duplicate bindings
and moved live parts pass. Pinned Calc validity auditing agrees on twelve controlled source/native
cases and observes source edits changing membership. This is in-memory auditing, not interactive
entry, dropdown UI or Excel qualification; two-dimensional list acceptance is consumer-specific.

`validation-default-base.ods.xml` checks seven rules whose bases are omitted, with every binding
on the second sheet. Its quoted first-sheet identity, relative/caller/cross-sheet rectangles,
whole-column source and shadowed source name distinguish the default origin from the caller's
sheet and coordinates. Original empty strings, formula text and stale caches remain independent
intent. Used and unused deferred definitions have bounds, admission and cancellation controls.

## Database ranges and filters

A streaming planning pass reads `table:database-ranges` before worksheets are written.
Source database-range names map to workbook defined names when they meet the existing native
name profile. Undefined sheet targets and duplicate source database names are invalid.
Name collisions with authored defined names require diagnosed loss; the authored definition
retains its meaning. Static named areas do not acquire an external data connection or table style.

One header-bearing, row-oriented rectangular range per sheet can become native `autoFilter`.
Field numbers are zero-based offsets from that range's first column. Criteria include the six
numeric/text relational operators, text begins/contains/ends and their negations, empty/nonempty,
and text selection sets. Literal Excel wildcard characters (`*`, `?`, `~`) are escaped before
generated prefix/suffix wildcards. ODF set-item children override the condition's otherwise
ignored operator/value/data-type attributes. Text comparisons use ODF's default insensitive
case policy; an explicit case-sensitive text filter is unsupported. Numeric case flags are inert.

Independent fields are joined by AND. Within a field, up to two same-type custom comparisons
can use AND/OR, and ORs of text equalities/blank selections can use native selection sets.
Nested single-child groups remain iterative. Cross-column OR, expressions requiring more
native custom clauses, regex/ranking filters, advanced criteria ranges, duplicate suppression
and copied-output filtering require loss and omit the complete predicate. Requested buttons
can remain; no surviving subset is presented as the original condition.

Stored visible and hidden rows remain unchanged; conversion does not apply predicates, sort,
discard data or recalculate formula caches. Native `filterMode` accompanies active criteria,
including saved states with no hidden rows. Button-only ranges remain inactive. Hidden button
policies cover every field, including those without criteria. Filter-hidden rows outside the
mapped active range, or a repeated row record crossing its boundary, require diagnosed loss
and retain manual hidden flags. Manual hidden rows retain their flags separately from criteria.

Filtered data fields are checked against the declared comparison type: text fields retain
string caches; numeric fields retain float/percentage/currency caches. Mixed types, date/time,
boolean/error cells, typed empty-string distinctions for empty tests and merged data regions
have no qualified mapping and require explicit loss; stored data/criteria/geometry stay intact.
Headerless/column-oriented filtering and additional per-sheet filter ranges are unsupported.
Database refresh/update policies, connections, sorting and subtotals are diagnosed separately.
This profile does not implement native structured tables or certify editor coercion, Unicode
collation, interactive reapplication or changes to a range after editing.

The three-sheet `filters.ods.xml` fixture covers offset fields, conjunctions, literal wildcard
patterns, text selections, named areas, hidden controls, repeated blank/filled rows, a formula
cache and independent stale/manual/filter visibility. State, cell data, schemas, reference
package comparisons and any interactive evidence remain separate qualification results.

## Conditional cell styles

Table-cell `style:map` definitions become ordered native conditional-formatting rules on
their original bindings. The profile supports the six `cell-content()` comparisons and
`cell-content-is-between`/`cell-content-is-not-between` with literal XML decimal operands.
An optional formula prefix resolves by namespace URI; the absent prefix means OpenFormula.
Operands keep their decimal spelling and precision. Between endpoints are ordered by exact
decimal comparison, without a floating-point round trip. Conversion never evaluates a rule
or changes source values, formulas, caches or stored row visibility.

Targets must be defined common table-cell styles. Automatic targets, missing targets and
wrong-family targets are invalid. Target formatting resolves declared named inheritance and
its declaring part's number styles; family defaults do not become conditional resets.
Native differential formats retain bold/italic/underline/
strike resets, RGB text/background, qualified side borders and non-temporal number formats. Unspecified
properties continue to use the cell's base formatting. Conditional font face/size, alignment
and thick/double border changes require diagnosed loss; equal unsupported properties do not
require a change. Checks use the actual combined cell/row/column base, including independently
inherited underline type and line style. Lossy conversion keeps the supported formatting on
the complete predicate.
These restrictions follow [Microsoft's conditional-formatting notes](https://learn.microsoft.com/en-us/openspecs/office_standards/ms-oodf2/fdd31e27-2d5b-4c4d-9f1f-dbe72345897d).

Conditional date, time and elapsed-time picture changes also require diagnosed loss. A
differential picture cannot bypass the fixed-format scalar-domain checks or rewrite stored
values to compensate for calendar epochs or temporal bounds. An equal temporal picture is
inherited from the actual fixed base, where those checks still run. This boundary is a
converter qualification limit, separate from the Excel restrictions above.

Conditional map selection follows explicit cell styles, row defaults, then column defaults.
An explicit style without maps still masks lower mappings. Native priority
and stopping rules preserve that choice even if no predicate on the explicit style matches.
Repeated cells/rows and blank bindings use compact rectangles; column defaults retain their
full-column extent. Conditional-only blank bindings need no manufactured cell values or grid
expansion. Fixed styling and named-style assignments remain separate from these rules.

String/expression operands, relative/formula predicates, nested conditional targets and unknown
map semantics are unqualified. Strict conversion fails; lossy conversion diagnoses the loss
and omits the complete ordered mapping rather than presenting a surviving subset as equivalent.
Other conditional-style families, data bars, color scales and icon sets remain unsupported.
The source style's fixed properties and original data survive loss of generation behavior.
Native rules preserve the original range bindings; applying another named style in an editor
does not reconstruct the source's style-to-rule association automatically.

The two-sheet `conditional.ods.xml` fixture distinguishes overlapping selection, exact decimal
operands, inherited targets, scoped number formats, blank/repeated bindings and all three
default layers. Independent intent checks follow live OPC relationships and partition both
space and literal thresholds without expanding the grid. Schemas, original rule state,
reference differences, bounded-print controls and interactive editor behavior are separate
evidence. Native XML does not certify all consumer calculation, coercion or editing behavior.

## Memory admission

The borrowed allowance is shared; conversion owns only its scopes/reservations. ZIP directory
and indexes are admitted before materializing retained entry objects. Shared streaming ZIP
primitives use framework deflate streams directly for asynchronous reads/writes on both targets.
Conversion-level ZIP/deflate buffers, XML part lookahead and retained names, output XML buffers, sheet/ZIP
metadata and current row storage are admitted separately. XML text is consumed in chunks;
XML lookahead grows before supplying additional token bytes, with headroom for framework
buffer expansion and attribute copies. Its high-water charge remains until reader disposal.

Rows keep compact repeated-cell records, bounded string builders, admitted nesting/run scratch
and retained rich-run arrays; they release this storage after their last awaited write.
Style definitions, declared parent chains, effective-format caches, font aliases, interned output tables and run-format
lookups form one conversion-owned admitted group through finalization. Formula tokens/frames and
output scratch have a lazy conversion-owned allowance; retained defined names and identity tables
grow in coarse admitted blocks and survive their final workbook write. Nesting is parsed
iteratively. Hyperlink ranges, destination identities and retained labels/titles form a lazy
sheet-owned admitted group through the last awaited worksheet-relationship write. Row and sheet
owners overlap admission while link strings remain in both owners' live working sets.
Current-anchor URI parsing uses reusable high-water scratch; equivalent or discarded anchors
do not accumulate retained-target charges. A repeated-anchor control checks that distinction.
Merge ranges and column declarations are retained only for the current sheet. A lazily
admitted fixed-column interval index validates coverage and overlaps without expanding merge
heights or repeated blank ranges. Sheet names, print titles and output ZIP metadata stay
charged through finalization. Capacity
estimates include old/new overlap; reservations are grouped by owner, not created per cell.
Output-part buffer admission can refuse during final part writing. The ZIP central directory
working set is admitted through the retained ZIP metadata before it is finalized. Refusal
does not trigger retries, spilling or a different conversion algorithm. These are live-storage
estimates, not measurements of all framework allocations or a claim of exact memory coverage.

## Qualification boundary

The empty, typed, merge, whitespace, date-style and formula frozen inputs pass independent source-intent, OPC and Open XML SDK checks
through the public API. The exact local NuGet consumer converts schema-valid typed, multiline, date, numeric and formula inputs outside
the checkout with an isolated cache, including formula/scoped-name inputs. Focused tests inject refusal at every admission request,
exercise malformed/duplicate/encrypted/broken packages, and hold parsing/finalization I/O open
while testing cancellation and ownership. Concurrent conversions overlap on one shared budget.
Governed and unbounded example hosts produce identical bytes. Style-specific tests refuse
and cancel every admission across named inheritance, deep spans and rich-run growth, then
reuse the same root and verify identical output. A schema-valid control that removes the
inline bold run fails the independent source-intent checker.

For the two frozen minimal inputs, the .NET 10 and .NET 11 RC3 outputs on Windows matched both
raw bytes and uncompressed parts (2/2). Against LibreOffice: raw equality 0/2, part equality 0/2,
normalized equality 0/2 with the empty allowlist. The empty case has 9 differing/missing parts;
the typed case has 10. Inline/shared strings, minimal styles, package structure and reference
generated metadata are reported differences, not normalized exceptions. The reference's
boolean type loss on the column-omitting compatibility input is not copied; the conforming
reference retains booleans. Raw comparisons are retained under ignored
`artifacts/conversion/m2/`.

The M3 merge case has 10 differing/missing parts against the frozen reference and no raw,
payload or normalized equality. Its source and supplied XLSX renderings also differ: the
XLSX lacks the reference import's default header/footer, and default page/row spacing differs.
This failed visual check stays separate from merge structure and cell-content fidelity.
The comparison, source/target rendered pages and geometry qualification receipt are retained
under ignored `artifacts/conversion/m3-geometry/`. No visual normalization or tolerance waives
the mismatch. Page styles remain open work.

The M3 style increment additionally qualified its four supported frozen fixtures across
.NET 10 and .NET 11 RC3: raw and payload equality 4/4, independent content/schema checks 4/4.
Against LibreOffice, raw/payload/normalized equality is 0/4, with 9/10/10/10 differing or missing
parts for empty/typed/merge/whitespace respectively. No representation or metadata exception
was added. Receipts and raw comparisons are under ignored `artifacts/conversion/m3-styles/qualified/`.
The first whitespace source/target render failed exact page pixels and clipped multiline text.
That retained failure is under `artifacts/conversion/m3-styles/visual/`. The multiline follow-up
preserves hard breaks through native wrapping and fitting; its independently checked outputs
and rendering are under `artifacts/conversion/m3-layout/`. Full-page pixel equality remains
separate from the multiline display check, and default column/page spacing and the absent
source-import header/footer remain open fidelity findings. No comparison allowlist changed.

The numeric increment qualifies five frozen cases (adding date-style): cross-runtime raw and
payload equality 5/5 and independent content/schema checks 5/5. Reference raw/payload/normalized
equality remains 0/5, with 9/10/10/10/9 differing or missing parts. Five schema-valid variants
preserve the same source intent and produce the same converter bytes as their historical
compatibility inputs. The numeric feature grid separately passes target validation and its
value/source-record checks; a schema-valid CAD→USD mutation is detected. Full-page grid equality
fails, and its format disagreements are recorded in the [feature findings](../tests/fixtures/features/README.md).
New comparison, conformance and rendering evidence is under `artifacts/conversion/m3-numbers/`.

The formula increment qualifies six frozen cases: cross-runtime raw/payload equality and
independent intent/schema checks are 6/6. Historical reference raw/payload/normalized equality
is 0/6, with 9/10/10/10/9/9 differing or missing parts. The schema-valid three-sheet formula
feature grid additionally checks inputs, expressions, caches, scoped names and recalculation;
schema-valid cache and name mutations fail the independent checker. Its formula spelling,
reference recalculation and rendered-page differences are recorded separately under
`artifacts/conversion/m3-formulas/`. No comparison allowlist changed.

This evidence covers the declared typed-cell, basic style, number-format and formula subset.
Relative defined-name rebasing and broader formula/layout support remain open work. The separate
[document profile](documents.md) now implements the first paragraph/style ODT path; broader
text-document coverage remains open.

The hyperlink increment additionally qualifies a schema-valid two-sheet source with 19 cell
values and 15 linked cells represented by 11 native hyperlink objects. Independent controls
change an external destination and an internal location while retaining valid target schemas;
both fail intent checks. Pinned reference differences include omitted numeric/formula links,
titles, source-label representation and relative/fragment URI representation. Full-page pixels
remain a separate check; current evidence is under `artifacts/conversion/m3-hyperlinks/`.
The existing Windows/Ubuntu CI
configuration has not run on a remote repository. Local Windows and Ubuntu 24.04 WSL2
qualification covers both frameworks; this does not claim remote CI execution.

The print increment qualifies a schema-valid two-sheet source with native common-paper setup,
inherited table/master/default layouts, disjoint print areas and title composition. Independent
checks resolve live worksheet relationships and local built-in-name scopes; eighteen valid
mutations fail intent. Both sheets' data, including a cell excluded from printing, are checked
separately. Cross-runtime bytes agree; SDK validation and print-component XSD types pass.
Whole-part XSD validation reports xml:space on text nodes because its simple ST_Xstring model
omits that attribute; those findings and the original whitespace attributes are retained.
The pinned source/reference
path loses an inherited master assignment and changes defaults/numbering; controlled direct
assignments and disabled headers isolate those differences. Each side renders three pages,
but grid/headings, header/footer content and geometry differ. Exact pixels and reference
raw/payload/normalized equality fail. Evidence is under `artifacts/conversion/m3-print/`;
no normalization exception or complete spreadsheet print-compatibility claim is introduced.

The cell-note increment qualifies a schema-valid two-sheet source with ten notes and independently
checked cell data. Live comments/VML graph checks and fourteen valid-schema mutations distinguish
text, author, font/color, attachment, visibility and fixed boxes. The pinned reference omits an
inline annotation; native import/reexport keeps all ten but changes empty authors, rounds box
geometry and emits duplicate VML shape identities. Source renders four pages, native two:
comment-at-end printing differs. Both native and reference-generated XLSX renders shrink visible
boxes despite their retained stored sizes. Textbox controls isolate that renderer behavior.
These findings remain under `artifacts/conversion/m3-comments/`; reference byte/payload/
normalized equality and exact pixels remain failed comparisons with an empty allowlist.
