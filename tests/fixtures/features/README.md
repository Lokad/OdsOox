# Supplementary feature fixtures

`headers.odt.xml`, its styles.xml sidecar and original project-authored PNG exercise ordinary,
left-page and first-page header/footer parts, repeated/changed masters, clearing, columns, scoped
automatic styles, inherited rich text, an inferred list, an inline picture and cross-part links.
Source content/styles pass the ODF 1.3 schema. Semantic checks resolve section part relationships
and image/link targets. They recognize explicitly generated empty one-twip layout paragraphs;
an ordinary empty source paragraph remains significant. Raw package normalization stays unchanged.
Seven schema-valid changes to text, part selection, counters, local link targets, image bytes,
table width and even/odd activation fail intent. Both final renderings have five pages and preserve
header/footer selection and clearing, with explicit numbering/link/layout differences. Source
renderer disabled-variant behavior, failed attempts and successful retries remain recorded under
`artifacts/conversion/m4-headers/`.

`pages.odt.xml` and its styles.xml sidecar are authored, ODF 1.3 schema-valid parts.
Independent intent checks nine native layout sections, thirteen paragraphs including one required
after-table carrier, page sizes/margins/orientation, a Roman page-counter restart, nested column
restoration, unequal widths/indents, a native column break, section names and region links.
Schema-valid changes to geometry, columns, boundaries, counters and the column-break type fail
intent. Source/native render evidence is retained under `artifacts/conversion/m4-pages/`.
The corrected native output and source both render three pages; pixel equality remains false.

`headings.odt.xml` and `headings.odt.parts/styles.xml` are authored, ODF 1.3 schema-valid
content/style parts. Independent expectations check 21 paragraphs, 15 native numbering
assignments, exact heading labels, actual outline levels, inherited keep flags and resets,
rich formatting, repeated table headings, list precedence, bookmarks and style-assignment
metadata that deliberately differs from an actual heading's level. Native readers resolve
style-bound properties too; representation through a style must not look like missing numbering.
Valid-schema changes to outline level, keep behavior, label template or text fail intent.

Pinned source/native pages and counter probes remain under `artifacts/conversion/m4-headings/`.
The source renderer omits the second repeated heading cell and uses default-outline assignment
metadata for a heading's number format despite its explicit actual level. It differs in inherited
heading formatting, default appearance and page/text geometry. Separate controls qualify implicit
ancestor starts, inactive/enabled restarts (including zero without an explicit restart value),
and ordinary-list suppression/restarts. A custom paragraph-list-style control retains shared
heading counter values but loses the requested alphabetic format in the reference. Native output
preserves that requested format. No normalization exception or visual-parity pass covers these
differences. The prose default for absent heading levels is 1; the pinned Relax NG schema requires
the attribute, so the main feature supplies it explicitly.
The main reference DOCX has duplicate numbering overrides and validator findings. Complete
reference label intent is unavailable; ambiguous overrides are preserved instead of choosing
one or treating that tool failure as a pass.

`images.odt.xml` and its `images.odt.parts/Pictures/` sidecar form an authored ODF 1.3
schema-valid fixture. The tiny analytic PNG/JPEG assets are original MIT-licensed test material:
four colored quadrants and a transparent purple rectangle. Packaging preserves their bytes and
declares MIME identities. Independent expectations inspect eight paragraphs, seven placements,
four media parts (one unreferenced), exact payload hashes, dimensions, anchor/reference areas,
wrap/margins/order, mirrors, names/title/description and external/internal picture clicks.
Repeated table cells share the source image but receive distinct native drawing IDs. An encoded
space in a member IRI exercises IRI-to-ZIP resolution. Schema-valid mutations change payload,
extent, anchor, description or click target and must fail intent.

Pinned LibreOffice 26.8.2.2 cannot import the percent-escaped-space member IRI. Valid ZIP/ODF
and simple plain/raw-space/escaped-space controls isolate that failure. Evidence under
`artifacts/conversion/m4-images/` retains the original failure and a separate compatible variant
that substitutes an existing member containing identical PNG bytes. This is a changed source,
not an output-normalization rule. The variant exports six pictures versus the required seven:
only one of the repeated picture cells survives. Some extents round to twips. Inspected source/
native pages retain colors and mirrors, with differences in baseline, page/margin and text
layout. Missing-dimension probes are unqualified; strict mode requires explicit dimensions and
lossy intrinsic/aspect fallback is diagnosed. Reference and pixel equality are not claimed.
Compatible-reference raw/payload/normalized comparisons report 17 differing or absent parts,
without allowlist changes. The reference adds a PNG representation for the mirrored JPEG;
the native output retains JPEG bytes plus the editable mirror transform. Its SDK findings
are logical table alignment and duplicate VML fallback shape identity, kept in the receipt.

`document-links.odt.xml` validates against the pinned ODF 1.3 Relax NG schema. It contains
12 paragraphs, 14 authored hyperlinks, point/range and forward bookmarks, a cross-paragraph
range, space/case name conflicts, table-cell repetition and an empty anchor. Independent
expectations check exact linked UTF-16 ranges, resolved external/internal targets, tooltip/
frame metadata and bookmark endpoints. Source names outside the declared native ASCII/40-
character profile and case conflicts are remapped without losing internal destinations.
`OdsOox1` deliberately collides with the generated-name prefix. A synthetic top anchor serves
the whole-document link without an extra paragraph. Separate tests accept an empty source
bookmark name (legal ODF), while keeping the whole-document target distinct.

Schema-valid mutations change an external URI, internal destination, bookmark position,
linked text or clickable extent. Moving the unchanged `tail` run inside the empty anchor
keeps paragraph text identical and must still fail navigation intent. Target data is read
from native bookmark/range/link markup and resolved OPC relationships by development-only
tools. Converter internals are not consulted. Boundary tests cover Word's native name and
tooltip/frame lengths; all URI parsing, retained maps and deferred-marker growth is governed.

Pinned LibreOffice 26.8.2.2 evidence and inspected source/native pages are under ignored
`artifacts/conversion/m4-links/`. The reference exports only eight native link occurrences
and places `tail` inside the source's empty anchor, omitting the source's adjacent, relative,
whole-document and repeated link occurrences. It also omits the tooltip. Missing targets and
changed clickable ranges are semantic findings even when paragraph text remains intact.
The reference renames `Finance 2026` to `Finance_2026`, preserves both case spellings, splits
the web fragment into an anchor field; those are separately named representation differences.
The converter resolves the authored relative link against the package base and retains all
14 occurrences and the authored
empty extent. Source/default link appearance, margins, tab/table layout and exact pixels still
differ. Explicit blue/underline/bold styling survives in the native target. Byte/payload/
normalized package equality remains false, with no normalization-allowlist changes.

`tables.odt.xml` is an authored ODF 1.3 text fixture validated against the pinned Relax NG
schema. It checks a five-row, three-column table with an initial header, a 2×2 merge, repeated
rows/cells containing inferred lists, rich text, cell formatting and adjacent/nested tables.
Independent expectations cover 23 paragraphs, eight labels, all three grids and merge
continuations. Native-schema-valid changes to a span, merge state, grid width or text must fail.
Cell properties follow ODF §16.2: explicit cell declarations override row defaults, then
column defaults, then family defaults. Empty declarations inherit each missing property;
explicit normal/none values reset it. This corrects the earlier interpretation of default
style selection in §19.619. Separate tests check property fallback, family inheritance,
malformed coverage, format bounds, repeated identities, deep nesting, bounded row streaming
and every admission/cancellation point.

Pinned reference output and inspected source/native renderings are retained under ignored
`artifacts/conversion/m4-tables/`. The reference does not retain the complete repeated list
content or paragraph-inferred labels and adds body paragraphs. Its DOCX has no table captions;
caption mismatch is an explicit representation difference, separate from lost text. The SDK
reports logical `start` alignments and its `true` header flag, while the published transitional
schema accepts those spellings. Validation-only processing of MCE attributes is recorded
separately. Raw/payload/normalized package equality remains false; no allowlist changes.

The native target preserves authored cell styles, content and merge topology, but its inspected
rendering is not a pixel match. The pinned renderer joins adjacent native tables with distinct
table style IDs and stretches the first table to the following table's full width. A separate
development-only DOCX probe inserts an empty paragraph between tables and restores the expected
physical grid width. That probe changes the source paragraph sequence and is not library output.
The converter gives each table a distinct native style to follow the published table-boundary
rule without introducing extra body paragraphs. Default margins, tabs and renderer coverage
remain open. These findings are distinct from native-schema and source-content passes.

`lists.odt.xml` is an authored ODF 1.3 text fixture with 22 paragraphs and 17 labeled or
suppressed-label item paragraphs. Independent expectations check text/order/whitespace and
visible native labels: nested decimal/Latin/Roman counters, headers, continuation paragraphs,
an item containing only a sublist, restarts, explicit/implicit continuation, Unicode bullets
with affixes, repeated-letter overflow and later-paragraph default-style inference. Target
controls mutate a start value, level, format and literal tab while preserving valid schemas;
all must fail independent intent checks. Tab-stop definitions are not paragraph text tabs.

The pinned LibreOffice 26.8.2.2 evidence is under `artifacts/conversion/m4-lists/`. Its source
rendering, exported DOCX markup and native target rendering are separate observations.
The source rendering continues the new sublist as `1.c)` and renders the explicit continuation
as `1.` instead of `9.`. It ignores the bullet affixes and paragraph-inferred list style and
renders synchronized alphabetic `AA, AB` despite `style:num-letter-sync="false"`. Its DOCX
export separately assigns the paragraph after the restart to the earlier numbering instance.
These disagree with the independent intent; no comparison exception hides them. The converter
uses a fresh sublist counter, honors explicit-reference precedence and preserves `AA, BB`
and the authored affixed label. ODF's numbered-paragraph equivalence informs the interpretation
that an item with no direct paragraph does not advance the enclosing visible counter.

The first target rendering also exposed implicit-ancestor and multi-character-bullet problems.
The revised target uses bound ancestor templates and a constant numbered template for affixed
bullets; both revised one-page images were inspected. A separate `2.e), 2.f)` child-restart
probe verifies the bound ancestor. Default page margins and tab positioning still differ;
full-page pixel equality fails. Semantic labels and editable native definitions have separate
checks. See the [document profile](../../../docs/documents.md) for representation limits and
unsupported behavior. These are not raw, payload or normalized package equality claims.

The exact final-source reference export first timed out at 180 seconds and was terminated;
a fresh profile with an explicit en-US locale completed on retry. Raw, payload and normalized
reference equality remain false with eleven differing/absent parts. The SDK reports 63 logical
`start` alignment values; all five Word XML parts pass the published transitional ECMA schemas
after processing only the three `mc:Ignorable` attributes for base-schema validation. The
raw reference, SDK failures and validation-only preprocessing receipt remain separate. No
source package, target package or comparison allowlist is changed by that validation step.

List rules follow [ODF 1.3 Part 3, §§5.3, 16.32–16.34, 17.19–17.20 and 19.784–19.786](https://docs.oasis-open.org/office/OpenDocument/v1.3/os/part3-schema/OpenDocument-v1.3-os-part3-schema.html).
Target fields follow the [native numbering-level text](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.leveltext)
and [restart semantics](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.levelrestart).

These original MIT-licensed sources supplement the eight-input frozen study. They do not
replace its files or change its historical counts. `conformant/` contains the source-schema
variants documented in [SOURCE-SCHEMA.md](../SOURCE-SCHEMA.md).

`number-formats.ods.xml` validates against the published ODF 1.3 Relax NG schema pinned by
that audit. Package it with `FixtureTool create` before conversion. `expectations.json`
independently checks cell values, the ISO date format and the converter's source-scalar
retention contract. Changing CAD to USD in that record is a schema-valid negative control.
It is not a requirement that another converter use the same extension representation.

The pinned LibreOffice 26.8.2.2 source rendering and XLSX export differ from several authored
format properties. Retained local evidence is under ignored `artifacts/conversion/m3-numbers/`.
The comparison allowlist remains empty, and full-page pixel equality fails.

| Cell | Authored property | Observed reference | Converter behavior |
| --- | --- | --- | --- |
| D2 | Explicit `$` currency-symbol text, with scalar ISO unit CAD | Displays/saves a CAD label | Retains the explicit glyph and the CAD unit separately |
| A4 | Maximum four decimals, minimum two; value 12345.6789 | Displays 12,345.68; exports a two-decimal format | Displays all four nonzero decimals |
| B4 | Scientific-number field, value 0.00012345 | Displays .00; exports the same decimal format as A4 | Emits a scientific format and retains the numeric value |
| C4 | Literal `q"\;` followed by a number | The quoted/escaped literal is changed | Preserves the literal characters |

These are explicit format findings, not metadata exceptions or byte parity. The ODF rules
for [currency symbols, scientific numbers and literal text (§16.29)](https://docs.oasis-open.org/office/OpenDocument/v1.3/os/part3-schema/OpenDocument-v1.3-os-part3-schema.html)
and optional trailing zeros (§19.356) guide the converter's mapping. Native amounts and dates
are checked independently; the rendered pages show presentation differences. Default page
geometry and source-import header/footer differences remain visible as well.

`formulas.ods.xml` also validates against the same ODF 1.3 schema. The three sheets exercise
cross-sheet references and quoted apostrophes, scoped names, a union passed as one function
argument, scalar/string/boolean caches, a deliberately absent cache and the forced-recalculation
marker. The expectations check every input cell and the formula sheet independently, including
defined-name scope/expression and recalculation intent. Native-schema-valid cache and name
mutations are negative controls. Target formula spelling is a separate representation contract;
another converter can spell an equivalent expression differently.
All three source and target pages were rendered with the pinned tools; exact page pixels differ.
The inspected formula page retains the arithmetic, text and scoped-name results after the
renderer recalculates the target. Default column/page geometry and source-import header/footer
differences remain visible, including adjacent header labels in the target.

Fresh pinned reference evidence is under ignored `artifacts/conversion/m3-formulas/`. Its grid
export encodes the `B2` boolean formula cache as numeric 1 while retaining `B5` as a native boolean,
recalculates the absent `C5` cache to 5, and exports the forced marker in `A5` as a leading `=`.
The converter retains the authored cache types/absence and writes the forced marker as native
calculation flags. Quoting simple sheet names, preserving union argument boundaries and name
ordering also differ from the reference representation. No such difference is normalized away.

A separate repeat probe has schema-valid ODF column/row repeats containing formulas. The pinned
reference imports only the first formula cell. Its [importer at the pinned revision](https://github.com/LibreOffice/core/blob/9dea406ab7695df6325b11b0e19fdca8db4b7276/sc/source/filter/xml/xmlcelli.cxx#L1437)
explicitly records that repeated formula cells are not implemented. The converter expands the
authored identical content, preserving every formula and cache; an explicit-content control
checks the resulting addresses and expressions. This observation is a reference limitation on
that case, not permission to drop repeated content or a claim of universal reference failure.

Mappings follow [OpenFormula syntax (§5)](https://docs.oasis-open.org/office/OpenDocument/v1.3/os/part4-formula/OpenDocument-v1.3-os-part4-formula.html),
the [ODF named-expression/base-cell rules](https://docs.oasis-open.org/office/OpenDocument/v1.3/os/part3-schema/OpenDocument-v1.3-os-part3-schema.html)
and the [SpreadsheetML formula grammar](https://learn.microsoft.com/en-us/openspecs/office_standards/ms-xlsx/3d025add-118d-4413-9856-ab65712ec1b0).
The library translates formulas and retains supplied results; it does not evaluate them.

`hyperlinks.ods.xml` validates against the same published ODF 1.3 schema. Its two sheets include
19 independently expected cell values and 15 linked cells: rich-text web links, mail and relative
file destinations, quoted internal cells/ranges, a defined name, typed/formula caches and compact
repeats. The expected URI for the relative file uses the package escape rule in
[ODF part 2 §3.7](https://docs.oasis-open.org/office/OpenDocument/v1.3/os/part2-packages/OpenDocument-v1.3-os-part2-packages.html).
Native-schema-valid external and internal target mutations fail independent intent checks.

Fresh pinned reference evidence is under ignored `artifacts/conversion/m3-hyperlinks/`. The
reference drops the links on numeric `A3` and formula `B3` while retaining their scalar caches;
the converter retains both caches and links. The reference also omits the authored titles,
uses only the first plain run (`Guide `) for `A1`'s hyperlink display attribute, and writes a
different range-location spelling at `B2`. In this case the loss also affects actual content:
the reference source rendering and XLSX export omit `A1`'s nested bold `web` run. The converter
retains `Guide web` and the bold run, as independently asserted from the authored source.
This text loss is not a display-metadata exception. External fragments are split into native `location` fields,
the relative file is rebased to its export directory, and percent-escape hex case changes.
Those URI representations need resolved-target evidence; they are not blanket semantic losses
or normalization exceptions. The converter preserves absolute target spelling and resolves
relative package escapes without reading any target. Repeated cells use a compact native range.

Mappings use the [SpreadsheetML hyperlink fields](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.spreadsheet.hyperlink)
and the [Excel hyperlink-object limit](https://support.microsoft.com/en-us/excel/excel-specifications-and-limits).
Partial or differing anchors, empty anchors and unrepresented link behavior remain explicit
diagnostics; the support profile documents their strict/lossy outcomes.
The first source PDF export timed out and was terminated; the failed attempt remains under
`visual/`. A fresh isolated retry under `visual-retry/` produced both two-page renderings.
The first pages were inspected: target labels, rich text and link coloring survive; full-page
pixels differ, including source-import header/footer and page/column geometry. Rendering alone
does not establish which cells retain live editable hyperlinks.

`notes.odt.xml` and its styles/PNG sidecar are original MIT fixtures for native footnotes and
endnotes. Four calls cover starts 3/2, a custom `*` mark, continued numbering across a page break,
exact attachment positions, Unicode/explicit spaces, bold text, two list items, internal/external
links, an endnote table and an inline image. Source content/styles pass ODF 1.3; native SDK/core
schemas and independent intent pass. Seven schema-valid mutations change bodies, attachment IDs,
positions, custom numbering, settings or table width and fail intent.

The pinned source import/export adds one to both configured note starts and loses the endnote
table/cell. Native output keeps the normative starts and cell. Final render inspection covers
three source pages and two native pages: native footnotes show 3/4 and endnote ii. Endnote page
placement, citation appearance, separator width and small geometry differ. Initial native output
had only global starts, which the pinned DOCX renderer ignored; explicit section properties fix
the starts and keep continuous numbering. That failed run remains visible under `qualified/`.

Final native outputs are 5998 bytes and identical across .NET 10/11. Reference raw/payload/
normalized equality fails with seventeen differing parts; the metadata allowlist stays empty.
Repeated reference payloads agree while ZIP bytes differ. The reference has eighteen SDK logical
`start` alignment findings; all eight reference Word parts pass the base ECMA schemas after
validation-only removal of `mc:Ignorable`. Native Word parts pass both independent validators.
Receipts, renderings, original/corrected runs and hashed font inventory are retained under
`artifacts/conversion/m4-notes/`. These checks do not claim universal note or layout support.

`fields.odt.xml` and its styles sidecar are original MIT ODF 1.3 inputs for fifteen page/count,
bookmark and note-reference fields across body, header, footer and footnote stories. Cached
display text is authored intent. Native fields retain locking, formatting and prepared targets;
independent reading resolves simple/complex representations, exact cached characters, attachment
positions and note-call-site bindings. Six schema-valid mutations fail intent, including an
empty field moved without changing its instruction, cache or surrounding paragraph text.
Generated one-twip carriers and native note separators are distinct from authored empty paragraphs.

Both inspected source/native renderings have two pages, numbered 3/4. Live totals, forward text/
page/direction references and note references agree; separator length and small geometry differ.
The pinned renderer ignores the fixed LOCK cache in both inputs and displays 3. Its DOCX export
also drops the field lock and overwrites that cache. The native XML preserves both. An explicit
false letter-synchronization probe at page 28 has cached bb and the standard repeated-letter
instruction, but the pinned source/native renderings display ab. These are substantive value/
behavior findings; rendered agreement is not a fixed-value or alphabetic fidelity pass.
Raw outputs, source audits, field dumps, repeated-reference comparisons, schemas, renderings and
font inventory are retained under `artifacts/conversion/m4-fields/`. No metadata waiver is added.
Both native and reference outputs pass SDK validation and all eight Word-part base XSD checks.
The reference's duplicated note name includes an unclosed range and an empty range; its note
binding therefore fails independent intent. A REF over a valid citation-only range can express
the same value as NOTEREF, but every matching duplicate must be checked. Reference header PAGE
cache 4 also differs from authored cache 3 after rendering its final page. These cache and
binding differences remain visible with sixteen differing package parts and failed raw/payload/
normalized comparisons. Repeated reference payloads agree while raw ZIP bytes differ.

`temporal.odt.xml` and its styles sidecar are original MIT ODF 1.3 inputs for eleven DATE/TIME
fields. Expectations are authored directly from source intent and the native picture definitions,
including literal quotes/backslashes, French language/color, twelve/twenty-four-hour clocks,
fixed/live caches, named fallback and colliding content/header style names. Ten schema-valid
mutations change picture components, calendar switches, caches, locking, language, color, scope
or escaping and fail independent intent. An equivalent adjacent argument with unquoted picture
punctuation passes. Both supported runtimes produce the same bytes; SDK/core schemas pass.

Both source/native renders have one page, with substantive value/format differences. The source
importer applies the header's date style to body/notes. Native output keeps those scopes, but the
pinned DOCX renderer reparses French and ambiguous numeric fixed caches using paragraph language.
A paragraph-language control fixes those parses without changing field XML. Quoted-literal and
backslash controls using ISO caches reproduce separate picture-import failures; plain literal
words work. Native XML preserves the authored caches, locking, escaped instructions and locale.
Live external timestamps differ by render time. No pixel or reference equality is claimed.
Evidence and hashed fonts are under `artifacts/conversion/m4-temporal/`; the initial source had
misordered text properties and failed RNG validation. Corrected content/styles pass; the failed
probe remains visible. Apostrophe literals are explicitly unsupported rather than assigned an
unqualified escape. No metadata exception is introduced.

`metadata.odt.xml` and its styles/meta sidecars are original MIT ODF 1.3 inputs for native
document properties and 23 bound fields across body, headers/footers and a footnote. Intent is
authored from source properties, not converter output. It distinguishes initial author and last
modifier, exact names/Unicode/literal escape spelling, XML scalar types, timestamps, statistics,
scoped date/time pictures, fixed/live caches and a linked bold field. Fourteen schema-valid
mutations fail independent property/field/navigation intent, including a relationship to another
valid core part and a double-to-single precision change. Read-only built-in DOCPROPERTY spelling
can express the same field intent. Large integers and timestamp fractions are checked without
rounding away changed values.

The initial source omitted required `xlink:type`; its failed schema audit and renders remain
under `artifacts/conversion/m4-metadata/probe*`. Corrected content/styles/meta pass ODF 1.3.
Both final renders have one page. The pinned source/reference path loses the custom date field
display and applies the header's picture to a modification-date field. Native output retains
the value and declaring scope. Keyword delimiters, link appearance, note spacing and geometry
differ; pixels fail. Native XML properties/caches and actual rendered values remain separate
checks. The qualification receipt, independent property schemas, field dumps, repeated-reference
comparisons and font inventory are under `artifacts/conversion/m4-metadata/`.

`variables.odt.xml` and its styles sidecar are original MIT ODF 1.3 inputs covering 25 native
stateful fields: three simple string assignments and their getters, static user values across
body/table/note/header/footer stories, hidden caches, quoted formula literals, sequence increment,
repeat and Roman reset operations, plus forward value/page/direction references. The source
parts pass ODF 1.3. Independent authored intent resolves values, assignment/counter identities,
native settings through their package relationship, reference ranges, positions and visibility; fourteen schema-valid mutations
must fail. Generated native names are not hard-coded into intent. Exact package comparisons,
source conformance, native schemas, semantic checks and renderings remain separate evidence.

The pinned source renderer misses the header sequence target; native rendering resolves it.
The native renderer truncates quote/backslash SET literals even though the instructions follow
ECMA's escaping and preserve complete values/caches. A separate plain Unicode control renders
correctly. One page on both sides, differing note geometry and unequal raster bytes do not
establish visual parity. Evidence and controls are under `artifacts/conversion/m4-variables/`.

`print.ods.xml` and its styles sidecar are original MIT ODF 1.3 inputs for two worksheets,
inherited table/master assignments, colliding automatic page-layout names, default/side margins,
Letter landscape and A4 portrait paper, percentage/axis fitting, numbering, order, centering,
grid/headings, two disjoint print areas and a print-title row. Independent values include every
nonempty cell on both sheets and a literal escape-pattern cell outside the print area.
Eighteen schema-valid mutations change print settings, area/title identities or a live worksheet
relationship while leaving the canonical old worksheet present. Each must fail intent.
Equivalent physical paper codes and boolean spellings pass without normalizing package bytes.
String controls distinguish one-pass ST_Xstring decoding, literal eight-digit patterns and
patterns formed across separate rich runs.

The source parts pass ODF 1.3. Both supported runtimes emit identical native bytes; the strict
fixture passes SDK checks and its print components pass the published XSD complex types.
Whole-part XSD validation retains xml:space-on-text findings: the published schema models
text as simple ST_Xstring, while the SDK and documented whitespace model permit xml:space.
Original attributes and package bytes remain unchanged. A separate custom-paper probe retains
standard dimension attributes with a lossy warning: the published XSD accepts them, the SDK
rejects the two attributes, and Excel ignores them. These results stay separate.

The pinned source/reference path loses the inherited first-sheet master assignment, inserts a
default sheet-name header/page footer, ignores the default left margin on the second sheet and
retains first-page 7 despite its table's automatic override. Direct-master and explicit-margin/
disabled-header controls isolate those import choices. The direct-master control restores
landscape paper, 85-percent scaling and first-page 3; disabling headers removes the reference
export's empty header/footer body allowance. Mixed shorthand/side margins still differ. Native output keeps
the authored effective geometry and options. Source and native each render three pages, with
all intended print regions present and excluded cells absent from printing but retained as data.
Header/footer, grid/headings, positioning and exact pixels differ; there is no visual parity.
Raw, payload and normalized reference equality fail with the comparison allowlist unchanged.
Evidence, source/native page rasters, controls and font hashes are under
`artifacts/conversion/m3-print/`. Final source/native hashes match the completed review renders;
a fresh reference attempt during concurrent delivery testing timed out and remains recorded.

`views.ods.xml` and its settings sidecar are original MIT ODF 1.3 inputs for four sheets
and two stored views. Intent is authored from the source settings, separately from converter
and reference output. It checks ordered workbook-view bindings, active/selected sheets, grid/
headers/zeros/outline/tabs, normal and preview zoom, preview mode, active cells, unsplit scrolling,
frozen row/column boundaries and nonzero visible origins. Every nonempty cell on all four sheets
is checked, including a stored zero and a literal escape-pattern string.

Twenty-two schema-valid mutations change settings or retarget a live worksheet/workbook while
leaving the old canonical parts present. All must fail independent intent. Worksheet-view
element order and equivalent boolean/numeric spellings can retain meaning without normalizing
package bytes. Unknown settings and unsupported movable/dynamic views remain explicit losses.
Source part conformance, target schema checks, memory/cancellation behavior and view meaning
are independent gates.

The pinned source exporter keeps only the last stored view. A native XLSX import/reexport keeps
the first native view; separate single-view controls recover each view's active sheet, frozen
counts, scrolled origins and current zoom. The four-sheet source includes a boundary at column 4/
row 5 with visible origin column 1/row 2, which correctly becomes three frozen columns/rows.
A headless native-to-ODS export emits no stored views, so it does not prove UI-state fidelity.
The native import/reexport controls lose the separately stored future preview-zoom values;
their independent intent failures remain even when frozen geometry and current zoom agree.
Neither PDF printing nor schema validity establishes interactive visual parity. Original
reference/repeat outputs, native import controls and state dumps are retained under
`artifacts/conversion/m3-views/`; no comparison allowlist exception is introduced.

### Spreadsheet printed headers and footers

`print-headers.ods.xml` and its original MIT-licensed `styles.xml` sidecar define two sheets,
151 nonempty cells, all six ordinary/even/first header/footer variants and missing-partner
fallback. Left/center/right content includes named rich spans, multiline text, Unicode, a literal
escape pattern, page number/count and sheet-name fields. Fixed page areas include inward gaps.

Independent target interpretation resolves live OPC worksheet relationships and decodes native
commands into section/text/field/font runs and page margins. Seventeen schema-valid mutations
change visible content, a live field into a different field or a lookalike literal, regions,
formatting, variant activation, scaling/alignment, margins, a missing footer or a live worksheet
target while leaving the old part present. All must fail. Font-type case and equivalent boolean
spellings preserve intent without package normalization. Every cell remains checked separately.

The pinned source exporter omits the named span formatting and subtracts the inward gap from
its fixed text area reservation compared with the native mapping. Its header/footer text,
variants and field identities remain inspectable separately. Native reexport recomputes header
height and omits scaling flags. The native import renderer visibly prints the escaped underscore
prefix in an escape-looking literal; the source PDF retains the authored literal. The reference
XLSX itself uses the same escaped spelling as the native output. Neither the literal nor valid
ST_Xstring escaping is removed to make pixels agree. Raw source/reference/native/import outputs,
96-DPI source/target rasters, font/renderer identities and failed independent reference intent
are retained under `artifacts/conversion/m3-headers/`. Visual parity and reference byte/payload/
normalized equality remain unqualified; no normalization exception is introduced.

### Spreadsheet embedded pictures

`pictures.ods.xml` and its MIT-licensed sidecar reuse the original analytic PNG/JPEG assets
from the document image fixture. Two sheets have eight placements and 33 nonempty cells:
absolute placement, fixed cell placement, an explicit cell-resizing endpoint, four repeated
picture cells and a mirrored JPEG. All three original media members are retained, including
the unused PNG. Fixed row/column/page dimensions separate anchor intent from implicit defaults.

Independent target checks follow actual workbook, worksheet, drawing and image relationships,
including an alternate live drawing with the old canonical part left present. They check
placement count/order, move/resize policy, coordinates/extents, names/title/description, mirrors
and image identities. Original media MIME/hash multiplicity is checked separately. Seventeen
schema-valid mutations change those properties, bindings or an unreferenced media part and
must fail. Equivalent coordinate/boolean spellings preserve intent without package normalization.

The pinned reference reproduces its known failure on the valid percent-escaped-space member
IRI. A separate compatible source refers to an added plain member containing identical bytes;
the original source and failure remain retained. Native import/reexport preserves usable
picture anchors but rewrites names/alternative metadata, rounds coordinates and rewrites
resources. Original JPEG bytes plus an editable mirror remain the native representation.
Source/reference/native/import outputs, raw failed intent, source audits, font/renderer
identities and source/target rasters are retained under `artifacts/conversion/m3-images/`.
Reference raw/payload/normalized equality and exact pixels remain separate failed comparisons.
No metadata or representation exception waives the findings.

### Spreadsheet cell notes

`comments.ods.xml` and its MIT-licensed style sidecar define ten notes on two sheets:
rich Unicode/escaped-literal text, multiple authors, numeric/formula cells, inline annotation,
four repeated otherwise-empty cells, an empty visible note, explicit boxes and hidden notes.
The cell values, formula cache and hyperlink remain separate from annotation text.

Independent checks follow the live workbook, worksheet, comments and VML relationships and
compare authors, text, per-character fonts/colors, cell binding, visibility and physical boxes.
Fourteen schema-valid mutations change those properties or retarget live parts with original
canonical parts left present. Equivalent run splitting, author order and boolean spelling
preserve meaning without normalizing package bytes.

The pinned reference loses the inline annotation. Native import/reexport keeps all ten notes
but changes empty authors, rounds boxes and emits duplicate VML shape identities. Four source
pages versus two native pages reflect different comment-at-end printing. The PDF renderer
shrinks visible note boxes even when stored sizes survive reexport; separate missing/fixed
textbox controls produce identical rasters, and the reference-generated XLSX also shrinks.
Source text, original package metadata, stored geometry and rendered appearance remain distinct.
Annotation dates/initials, lists, clickable text and range endpoints require diagnosed loss;
no threaded-comment evaluator or external identity lookup is added. Raw sources, reference,
native/import outputs, controls, fonts and rendered pages remain under
`artifacts/conversion/m3-comments/`; no normalization exception is introduced.

### Spreadsheet validation

`validation.ods.xml` is an MIT-licensed, schema-valid two-sheet source with four named
validation definitions and seven native regions. It covers whole-number between bounds,
a decimal comparison, text-length not-between, an optional prompt, all three error actions,
suppressed messages, explicit whitespace and literal escape patterns. Repeated blank cells
retain their bindings, and the existing invalid quantity 99 remains stored.

Independent intent checks follow the live workbook/worksheet relationship graph and compare
covered areas without expanding the grid. Seventeen schema-valid mutations alter a rule,
operand precision, policy/message, range, overlap or live worksheet target and must fail.
Equivalent numeric/boolean spelling and rectangle splitting/reordering pass separately.
The public API tests also cover the entire blank grid, covered cells, loss diagnostics,
message compatibility bounds, admission refusal, cancellation, outstanding I/O and reuse.

The source passes the unmodified ODF 1.3 RELAX NG grammar/datatypes through Jing `-i`;
supplementary DTD ID/IDREF compatibility checking is excluded because the published schema
itself fails those checks. An invalid source boolean is rejected. Native outputs validate
through SDK/OPC checks and are byte-identical across .NET 10/11 on Windows and Ubuntu WSL2.
These results do not certify interactive editor or visual behavior. Raw source, native
outputs, failed reference runs and comparison evidence are retained under
`artifacts/conversion/m3-validation/` with an empty normalization allowlist.

The published `CT_DataValidations` type passes independently for both native containers;
an invalid-operator negative control fails. Whole-worksheet XSD checking retains the known
`xml:space`/simple-`ST_Xstring` finding on sheet one; sheet two passes. No production
text or attribute is removed to make the component result stand in for a whole-part pass.

Pinned LibreOffice 26.8.2.2 produced no output before the 240-second first-run and 900-second
fresh-profile retry limits. A separately schema-valid control with all validation definitions
and bindings removed also produced no output before its 300-second limit. Each owned process
tree was terminated, with logs and identities retained. Repeat-reference and native-import
exports were not started after the failed primary run. Reference raw/payload/normalized
comparisons, reference intent and editor behavior are therefore unavailable, not passing or
equal. These runs do not establish a validation-specific reference defect. No PDF rendering
is offered as proof of validation UI behavior.

### Spreadsheet database filters

`filters.ods.xml` is an MIT-licensed three-sheet source with three named database areas.
It combines text selections, two numeric bounds, a literal `~*?` substring and a nonempty
condition; an offset second range hides every button, and a third range has controls only.
It retains repeated rows, blank filtered rows, manual hiding, a formula cache and a stale saved
state: two visible quantities of 35 remain visible despite an upper-bound criterion of 30.
The converter does not apply filtering or replace saved visibility with computed results.

Independent checks resolve live worksheet relationships and compare field offsets, criteria,
numeric precision, wildcard patterns, joins, buttons, names, all cells/caches and saved hidden
rows. Equivalent criterion spelling/order and an OR of literal equalities can preserve selection
meaning without normalizing package bytes. Shared strings and an alternate live worksheet
also preserve intent; obsolete canonical parts cannot satisfy a changed live target.
Source schema and native SDK/OPC checks remain separate from raw reference or editor evidence.
The fixture uses the unmodified ODF 1.3 RNG grammar/datatypes with Jing `-i`; supplementary
DTD ID/IDREF checking is excluded as described above. Raw evidence is kept under
`artifacts/conversion/m3-filters/`.

The intent reader also accepts these fixture-specific static full areas as resolved native
tables with the authored name, complete bounds and header identities. It does not certify
formula references using database/table names or subsequent table resizing. A table-backed
positive and four valid-schema name/bounds/header/live-target mutations qualify that rule;
the old canonical table remains present in the live-target control. No package normalizer
or metadata exception is added.

Pinned LibreOffice 26.8.2.2 exports all three areas as tables and retains the saved hidden
rows, but drops the first range's text selection and numeric bounds. It changes the literal
substring wildcard pattern and represents the nonempty condition as a selection of the
otherwise ignored value. It omits the second table's filter entirely when buttons are hidden.
Those are criterion/control findings; the table representation itself preserves the named area.
Both reference outputs pass SDK/OPC checks but fail the independent intent, with a separate
recalculation-policy difference retained. Reference repeats have identical uncompressed
payloads and different raw ZIP bytes. Native/reference raw, payload and normalized comparisons
remain unequal with the empty allowlist.

All three native AutoFilter containers pass the published `CT_AutoFilter` type; an invalid
operator control fails. Whole-worksheet XSD checks retain the known `xml:space`/simple-string
findings on all three sheets. These component checks do not stand in for a whole-part pass,
and no production text/attributes are removed. No PDF is offered as evidence of filter UI behavior.

Native XLSX import/reexport and a control using the reference-generated XLSX both reached
their 300-second execution limits without output; owned trees were terminated and identified
in retained receipts. Import compatibility is unavailable evidence. These failures do not
establish a native-file-specific defect or waive the successful source exports' criterion loss.

### Document tables of contents

`indexes.odt.xml` is an MIT-licensed authored source with two named heading-based TOCs.
Its saved titles, labels and page caches deliberately differ from the actual headings.
It covers different upper levels, Unicode, title/entry formatting, tabs, a bookmark link
and a heading beyond the first index's range. Conversion must preserve the saved content
and native generation instructions independently, without generating or paginating entries.

The ODF 1.3 RELAX NG/type check passes; a malformed boolean is rejected. Native document
and style parts pass SDK/OPC and the published WordprocessingML schemas. The schema loader
supplies the separately published XML namespace schema through an import wrapper; it does
not rewrite production XML or published types. An invalid field-marker control is rejected.
Native output is 2,276 bytes and matches across Windows/Linux and .NET 10/.NET 11 in the
development evidence. Final delivery/source identities are recorded separately.

Independent intent follows the active document/style relationships. It checks field selectors,
start/end positions, names, cache policy, complete saved text, rich runs, actual heading levels
and link destinations. An alternate live part, split instructions/text runs, style-bound outline
level and equivalent flag/switch spellings pass. Schema-valid mutations of those meanings fail;
changed cache text is checked even when its generator field is removed.

Entry/source/title templates, marks, additional source styles, chapter scope, explicit relative
tabs, heading XML-ID/legacy outline fragments and other index families are not universally
mapped. The document profile describes strict/lossy boundaries; a cache-only fallback must
never be reported as native generation support. No editor-regeneration or visual pass is claimed.
An earlier minimal source reference attempt timed out with no output. The current fixture's
pinned LibreOffice 26.8.2.2 reference and repeat both completed. Saved text, rich runs, heading
levels, destinations and generation selection pass: its native built-in heading styles allow
equivalent TOC selectors without the applied-outline switch. It loses both named index
identities and the stored title-region identity. Nine SDK findings concern logical numbering
alignment. Raw XSD checks pass two of five reference parts; all five core parts pass after
removing only `mc:Ignorable` on validation copies. Original packages and raw failures remain
retained. Native/reference raw, payload and normalized equality fail. Reference repeat payloads
agree while raw ZIP bytes differ. No metadata normalization exception is added.

Importing the native DOCX and exporting ODT reconstructs the two outline bounds, 2/1. The
export is ODF 1.4; it is parser evidence, not a Microsoft Word regeneration check. Source PDF
export reached its 180-second limit without output, and the renderer terminated its owned
process tree. Target rendering was not started. Visual comparison is unavailable; execution
arguments, input hashes, logs and the failed outcome remain under the same evidence directory.

### Spreadsheet conditional cell styles

`conditional.ods.xml` and its MIT-licensed style sidecar define two sheets with ordered,
overlapping literal conditions, exact decimal thresholds, declared parent formatting and
scoped number styles. Cell, row and column bindings include explicit styles without maps,
repeated blanks, a formula cache, Unicode and a literal escape pattern. Conversion preserves
the original data and rule state without evaluating the conditions.

Independent intent resolves the live worksheet/style relationships and partitions rectangles
and numeric thresholds without expanding the grid. It checks fixed formatting and every
conditional outcome. Twenty-two valid-schema mutations alter rules, stopping, precision,
bindings, formatting, original data or live targets and must fail. Equivalent splitting,
priorities, table indexes and scalar spellings pass without package normalization.

The source content/style parts pass the ODF 1.3 grammar/datatype check with Jing `-i`;
removing a required map target fails. Native output passes SDK/OPC validation. All nine
conditional-format containers and four differential formats pass the unmodified published
component types; invalid operators and border styles fail. Whole styles.xml passes, while
both whole worksheets retain the known `xml:space`/simple-string XSD finding. No production
attribute or text is removed to substitute component validity for whole-part validity.

The pinned LibreOffice 26.8.2.2 exports only five rules on the first sheet and none on the
default-binding sheet. It rounds the authored threshold, changes a number format and loses
an inherited border. Both reference outputs pass SDK/OPC but fail independent intent.
Reference repeat payloads agree while raw ZIP bytes differ. Native/reference raw, payload
and normalized comparisons all fail with the normalization allowlist unchanged.

An initial native prototype incorrectly turned family defaults into conditional resets.
Source rendering, pinned reference differential properties and ODF 1.3 sections 16.2/16.4
exposed the defect. The corrected path retains the actual cell/row/column property cascade
and applies only declared target properties, including explicit named-parent resets.
Separate tests distinguish absent properties from equal-looking explicit resets and check
base-dependent underline/unsupported-property behavior. Reference default-style quirks remain
findings rather than replacing normative intent. Prototype, corrected output, schemas,
reference audits and bounded-print visual controls remain under
`artifacts/conversion/conditional/`. Native XML and render controls do not certify editor
recalculation, coercion or future style editing.

The corrected bounded-print control changes only two print-area attributes; removing those
attributes reproduces the original source XML canonically. Source and target each render
two pages. The explicit near-zero rule retains blue/bold text with its double underline,
and the low rule retains the base weight. Default-bound rules, masked-region font colors,
implicit sheet headers/footers and geometry still differ in the pinned renderer. Exact pixels
remain unequal; the live package's base/rule intent and this failed visual comparison stay
separate evidence.

A later boundary probe exposed an early-calendar gap: changing numeric serial 12 to a
conditional date picture bypassed the fixed-format guard and displayed a different date in
XLSX. Conditional date/time/elapsed-time changes now require diagnosed loss; supported font
effects and original values remain. Equal pictures inherit the fixed base and retain its
ordinary scalar checks. The failing probe and stopped pre-fix delivery remain preserved;
neither schema validity nor a rule's future evaluation waives that scalar-domain mismatch.

### Document table-cell property fallback

`table-cascade.odt.xml` and its MIT-licensed style sidecar distinguish empty declarations
from explicit resets. A named column parent supplies blue/bold 13-point Arial, a cyan fill
and a left border; the row supplies italic. An empty explicit cell keeps those properties,
and a second cell uses the row default. The third explicitly clears bold/color/background
while inheriting the row's italic and column's size/border. Unicode and a literal escape
pattern remain original text.

Independent checks follow the live document/style relationships and inspect every text run
and the authored cell properties. Eleven valid-schema mutations change fonts, decorations, resets, borders,
fill, text or a live part while leaving the old canonical part present; all must fail.
Equivalent paragraph-style color, split runs, boolean spellings and an explicit unit grid
span preserve intent. Source content/styles and native document/styles pass their published
schemas; malformed source-family and native-size controls fail. Native SDK/OPC and intent
checks pass on both Windows runtimes, producing identical 2,047-byte output. Full delivery
and source/binary identities are recorded separately.

The pinned LibreOffice 26.8.2.2 export process reached its 300-second limit and its owned
process tree was terminated. A later directory audit found an inspectable 4,965-byte DOCX
written before termination; the earlier no-output statement was incorrect. The file has an
SDK table-alignment finding and fails independent text/name, inherited font and cell-property
checks. Native/reference raw, payload and normalized comparisons all fail. The timed-out
execution remains a failed run; no completed repeat is established. Rendering remains separate
evidence, with no visual pass claimed here. Raw probes, current native parts, schema controls,
reference file and execution audit are retained under `artifacts/conversion/table-cascade/`.
No normalization exception waives content or property loss.

Source and native each render one page. Source default-style selection and text/cell appearance
differ from the native declared property cascade; margins and table geometry also differ.
The native XML specifies no underline or strike-through, and retains the authored fills and
left borders. Those package properties and the pinned renderer's appearance are checked
separately. Exact pixels remain unequal.

### Spreadsheet literal validation lists

`list-validation.ods.xml` is an original MIT ODF 1.3 workbook with five literal lists and an
ordinary whole-number rule. It preserves commas, semicolons, doubled quotes, duplicates, an
empty entry, Unicode and literal escape text, a formula-looking choice, trailing whitespace
and a choice beyond the inline-list limit. Native lists use independent hidden range sources;
none/default/unsorted dropdown modes and the original messages/actions remain distinct.

The three authored sheets include helper-like names, repeated blank bindings, stored empty
text, numeric values that violate their rule, original global/local names and deliberately
unresolved name/worksheet references with cached values. Source content passes ODF 1.3 Jing
`-i`; strict native output passes SDK/OPC and complete source/list intent on .NET 10 and
.NET 11, on Windows and Ubuntu WSL2, with identical 4,465-byte outputs. Clean delivery gates
pass 1,511 tests and 32 installed-package inputs per framework and OS, with zero-warning
Release builds, locked restore and exact local package assets. The previous 31 consumer
outputs are unchanged; 73 test cases are added and the earlier unsupported literal-list
argument becomes a range-expression refusal control. The pinned SDK is prerelease RC3.
These are stored-state checks, not editor/UI or visual qualification.

The fixture-specific reader follows live workbook, worksheet, defined-name and shared-string
bindings. Every original cell/name and unresolved reference stays checked. Auxiliary sheets
and cells are allowed only as verified list sources. Valid-schema mutations change entries,
order/duplicates, flags, ranges, scopes, dependencies, source content or active parts while
leaving canonical copies present. Equivalent renaming, horizontal/shared/rich/inline storage,
local names, multiple helper sheets and split bindings retain intent without normalizing ZIPs.

Two development probes exposed defects before delivery. A quote-pair scan skipped its
periodic cancellation check; a deterministic admission-triggered case now verifies stopping
before the format-bound error. Another prototype preserved cached cell XML while creating a
helper sheet that captured a formerly missing worksheet reference. Formula, defined-name,
hyperlink and 3D-reference controls preserve the missing target; helper naming uses the
retained referenced identities. The original failures and corrected documents remain under
`artifacts/tests/list-validation/` and `artifacts/conversion/list-validation/`.

The pinned reference and its independent repeat both finish and pass SDK/OPC validation.
Their uncompressed payloads and empty-allowlist normalized packages match; raw ZIP bytes
differ. Native/reference raw, payload and normalized equality all fail. The reference
truncates the long choice and omits its second entry, changes the suppressed-dropdown flag,
recalculates the original unresolved-name cache, and replaces the unresolved worksheet
expression with `#REF!`. Name case alone and an unused second list operand are equivalent
representations. The punctuation rule uses an `x12ac:list` compatibility choice which the
intent reader does not resolve; that reader finding alone does not establish lost choices.
The extension, fallback and raw package remain inspectable. No normalization exception is added.

Unmodified native workbook/styles and the defined-name/data-validation schema components
pass published XSD checks. Complete worksheets retain only the existing `xml:space` versus
simple `ST_Xstring` schema findings; attributes are not stripped to obtain a pass. A streamed
native-count probe checks all 1,048,576 entries, a following list on another helper sheet,
unused-definition omission, and refusal of an oversized list without truncation. This is
format-bound evidence, not an editor item-limit or performance claim.

The pinned source/native render completes at 96 DPI with four source pages and three native
pages; exact pixels differ. Inspection shows differing default geometry, headers/footers,
clipping and an additional nearly empty source page. The source displays recalculated errors
while the native render displays the stored `99` caches. Original helper-like sheets print;
the added hidden source sheet does not. These pages cannot establish dropdown behavior or
interactive input rejection, and no visual or editor pass is claimed.

The pinned native-XLSX import reconstructs all five list names and sixteen ordered source
values, including empty/duplicate/formula-looking entries, Unicode, whitespace and the long
choice. It retains the hidden source and suppressed-dropdown state; empty strings may use
ODF empty-cell serialization. This is development parser evidence, not interactive Excel
qualification. Exact consumed source ZIPs differ in their packager's OS container fields;
all entry payloads match. The four native OS/runtime probes use identical full input bytes.

A separate case-specific audit resolves the actual `x12ac:list` choices in both completed
reference outputs and preserves all nine punctuation-list entries. Their base fallbacks split
the comma-containing choice. Four changed-choice controls are detected. This distinction
refines the general intent reader's unresolved-extension finding; it adds no normalization
rule or claim that all consumers support the [Office 2013 extension](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.office2010.excelac.list).

A first clean qualification exposed an incorrectly escaped equivalent-name control; the
reader now decodes named-range expressions consistently and the control protects literal
escape-like text. The failed source snapshot and results remain retained. A queued Windows
build overlapped that correction and produced mixed revision metadata; its exact binaries
and owned-process audit are retained, and it is excluded from passing qualification. A fresh
clean build completed after those readers exited. Exact delivery evidence and current
source/package bindings are under `artifacts/conversion/list-validation/delivery/` and
`artifacts/tests/list-validation/delivery-v2/`. Packages remain local and unpublished.

### Spreadsheet relative named references

`relative-names.ods.xml` is an original MIT ODF 1.3 workbook with two sheets and fifteen
source name identities. An apostrophe-containing sheet name, global/local shadowing,
aliases, constants, caller-sheet references, mixed fixed/relative axes, named ranges and
whole-row/column areas have independently authored offsets. Every formula cache is deliberately
`99`, including a use whose derived row is zero. Original numeric cells, Unicode/literal
escape text, stored empty strings and blanks remain separate expectations.

The fixture reader follows live OPC workbook/worksheet/shared-string relationships and
checks every original cell, formula and cache. A development-only symbolic reference reader
checks each name from both caller sheets at eight asymmetric/grid-edge positions. Expected
areas come from the authored offsets, independently of the conversion writer. Equivalent
guard predicates, parentheses, function case, reference-form `INDEX` area numbers, whole-grid
notation and local copies of caller-sheet globals pass. Every local copy is checked; a changed
duplicate fails. Other valid-schema mutations change offsets, bounds, axes, scopes, aliases,
original cells or live parts while preserving stale canonical copies. These comparisons do
not normalize package bytes or provide a general spreadsheet evaluator.

Source content passes ODF 1.3 Jing `-i`; native output passes SDK/OPC and complete intent.
Unmodified workbook/styles and the published defined-name XSD component pass. Complete native
worksheets keep their four existing `xml:space`/simple `ST_Xstring` findings; no attributes are
removed. Missing-name and invalid-scope schema controls fail independently of content checks.
Native formula nesting/length include generated reference functions. Invalid bases fail in
both policies, and worksheet displacement/relative 3D areas remain explicitly unsupported.
Admission/cancellation, held workbook writes, shared concurrent budgets and repeated base
identity storage have focused public-API controls. A first resource fixture used cell-like
`Name1` identities and was corrected to `Name_1`; its failed run remains retained.

Pinned LibreOffice 26.8.2.2 runs explicitly set ODFRecalcMode and OOXMLRecalcMode to 0. Native
import/recalculation matches all independently expected formula results, including local
names invoked from the other sheet and whole-axis `ROWS`/`COLUMNS`. All stale caches change.
Source recalculation instead returns zero for the two boundary uses whose derived row is
zero. The expected error follows the relative-offset rules in ODF Part 3 §§19.597.8/19.639
and the invalid-reference rules in Part 4 §5.8; the discrepancy is retained.

Completed reference export/repeat pass SDK. Their uncompressed payloads and empty-allowlist
normalized packages agree, while raw archives differ. Native/reference raw, payload and
normalized comparisons all fail. The reference replaces five negative-relative definitions
with qualified `#REF!`, expands three caller-sheet globals into sheet-local copies and changes
original caches. Local-copy representation alone is not content loss; unresolved relative A1
forms remain a reader limitation, separate from confirmed changed definitions/caches. No
metadata exception hides those differences. Forced recalculation is development evidence;
Excel editing and rendered appearance remain unqualified. Source, schema, native intent and
reference evidence are under `artifacts/conversion/relative-names/` and
`artifacts/assessment/m3-relative-names-v2/`. The pinned build SDK is prerelease RC3.

### Spreadsheet live validation sources

`validation-sources.ods.xml` is an original MIT ODF 1.3 workbook with two sheets, six
source names and 38 validation bindings. It includes fixed/caller/cross-sheet, horizontal,
whole-axis, rectangular and relative areas; named aliases/scalars; base-sheet shadowing;
unresolved names/sheets; repeated bindings; messages; Unicode/literal escapes; and original
formula caches, empty strings and blanks. Live choices stay in their original worksheets.

The independent reader follows active workbook/worksheet/shared-string relationships and
compares source coordinates and original name dependencies. It rejects snapshots with equal
current choices, changed lookup scopes, altered duplicates, changed original content and stale
canonical parts. Equivalent helper names, reference-form INDEX, split/duplicate bindings,
boolean spellings and moved live parts pass. Original caller names can use verified local
copies with or without a global fallback; every selected copy is checked. Formula comparisons
decode native string escapes and preserve case inside quoted string literals.

Source content passes Jing ODF 1.3 grammar/datatype validation. Native output passes SDK/OPC
and complete intent. Unmodified workbook/styles and the published defined-name/validation
component types pass XSD; complete worksheets retain 60 `xml:space`/simple `ST_Xstring`
findings. Invalid source booleans, native scopes and validation types fail their schema controls.
No production attributes are removed. Admission/cancellation, held workbook I/O, concurrent
budgets and mixed literal/live-source capture have public-API controls.

Pinned LibreOffice 26.8.2.2 validity auditing compares twelve controlled source/native inputs.
All 976 trials agree, including text versus numeric scalar choices, relative names/areas,
caller sheets, local/global shadowing, omitted bases and two-dimensional membership. Thirty-six
source edits independently change membership. A further view-selection probe keeps relative
results when native active cells move away from A1. The shared explicit caller references
also retain all 31 expected results in the prior relative-name workbook after forced native
recalculation. UNO setters plus `showInvalid()` are in-memory auditing, not interactive entry,
dropdown UI or Excel qualification. Two-dimensional list UI remains consumer-specific.

The authored reference export and repeat finish and pass SDK/OPC. Repeat payloads and
empty-allowlist normalized packages agree while raw ZIPs differ. Native/reference raw, payload
and normalized comparisons all fail. Raw inspection distinguishes changed base-sheet name
lookup, dropdown suppression, message whitespace, relative `#REF!` definitions, stored empty
strings and caches from equivalent local caller-name copies and unused list operators.
Relative A1 forms outside the bounded reader grammar remain reader limitations, not automatic
content-loss findings. No visual pass is claimed. Raw probes, schemas, reference comparisons
and current native/source evidence remain under `artifacts/conversion/validation-sources/`
and `artifacts/assessment/m3-validation-sources-v2/`. Packages remain local; SDK 11 remains
prerelease RC3.

A later calendar-domain control exposes a gap that schema and reference-coordinate checks
cannot catch: an ODF January 1900 date member is numeric 2, its mapped XLSX date is numeric 1,
and an ordinary validated numeric 2 stays 2. The retained source-scalar record does not repair
the native membership calculation. The March control remains 61 on both sides. Used validation
predicates therefore share the existing early-calendar dependency guard with cell formulas,
including literal-list and text-length checks which also inspect the validated cell's value.
Both input orders and strict/lossy policies fail explicitly; unused definitions and prompt-only
controls do not invent a value dependency.
The guard is workbook-wide and does not evaluate whether a particular criterion avoids the
date cells. Raw counterexamples remain under `artifacts/assessment/m3-validation-calendar-v1/`;
ordinary live-source qualification and this corrected boundary stay separately recorded.

### Omitted validation bases

`validation-default-base.ods.xml` is an original MIT ODF 1.3 workbook with two source sheets,
two scoped `Choice` names and seven list bindings, all on the second sheet. None of its rule
definitions specifies a base. The first sheet, `Choices O'Brien`, determines the default A1
origin and name-lookup scope. Unqualified and first-sheet-relative source references still follow
the binding's caller sheet; fixed cross-sheet references retain the quoted original target.
The fixture includes a two-dimensional area, a relative whole-column source, text versus numeric
choices, empty strings and deliberately stale formula caches.

The existing independent live-source reader checks every authored source area and name dependency,
the complete original cell intent and the worksheet order. Valid-schema changes to caller/relative
sources, offsets, lookup scope, caches and empty strings must fail. Deferred compilation uses the
same bounded reference parser once the first sheet is known, without reopening the package or
snapshotting source choices. Used and unused source areas have bounds/refusal/cancellation controls;
their aliases remain owned through held native-name output and concurrent borrowed-budget use.
