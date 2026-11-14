# Conversion reference and fidelity

## Primary reference


Use a pinned LibreOffice build as the primary development-only reference for both ODS→XLSX and
ODT→DOCX. Record exact version/build identity, executable or distribution hash, OS, filter,
locale, timezone, fonts and relevant settings with each corpus. Generate fixtures offline
using a separate temporary user profile and output directory per run. Preserve original
inputs and raw reference outputs with hashes and redistribution provenance.

Use explicit filters, verified against the selected build:

- XLSX: xlsx:Calc Office Open XML
- DOCX: docx:Office Open XML Text

LibreOffice documents [conversion filters](https://help.libreoffice.org/latest/en-US/text/shared/guide/convertfilters.html)
and [headless startup/profile arguments](https://help.libreoffice.org/latest/en-US/text/shared/guide/start_parameters.html).
Use soffice.com for Windows console operation. Reference runs must have timeouts, capture logs,
check produced files and finish/terminate their own process tree before profile cleanup.
The runtime package never invokes or requires LibreOffice.

A smaller spreadsheet-only tool such as [Gnumeric ssconvert](https://gnome.pages.gitlab.gnome.org/gnumeric/manual/sect-files-ssconvert.html)
can provide selected independent checks, but is not a replacement reference for ODT. Avoid
building two baseline infrastructures before evidence warrants an additional oracle.

## Exactness ladder

Prefer matching the pinned reference bytes within each declared support profile. Report
separate results; do not label a semantic comparison as byte-exact.

1. **Raw package bytes:** retain hashes and first differences of complete ZIP files. Repeat
   reference conversion first to identify the reference's own nondeterminism.
2. **Package payload bytes:** compare entry names and exact uncompressed part bytes. Report
   ZIP order, timestamps, extra fields, compression and packaging overhead separately.
   Ignoring compression differences is a declared container comparison, not raw byte parity.
3. **Explicit normalization:** narrowly allowlist proven volatile conversion-generated metadata,
   identified by part and XML name/path. Preserve source-authored title, author, custom fields
   and other document metadata by default. Do not drop complete metadata parts indiscriminately.
4. **Representation differences:** namespace spelling, attribute order, relationship IDs, style
   indexes or shared-string choices are not metadata. Any exception needs a named rule with
   evidence that resolved references and meaning remain identical. Default to reporting the
   mismatch; do not silently broaden the normalizer to make a conversion pass.
5. **Semantic and visual validation:** independently validate OPC relationships/content types,
   target schemas and expected document meaning. Check data, formulas, types, rich text, styles,
   number formats, geometry and embedded assets. For layout-sensitive fixtures compare rendered
   source/target using pinned fonts/settings; report visual tolerances separately from exactness.

Never normalize text whitespace broadly, formula/cached values, date systems, displayed number
formats, style properties, hyperlink targets or embedded media as incidental metadata. Those
are substantive differences until demonstrated otherwise. Negative controls must show that the
comparison catches changed cells/formulas/styles/text and broken relationships.

OdsOox output must be deterministic for fixed input/options/runtime profile: explicit ZIP
timestamps, stable part/relationship/style ordering and no ambient locale or clock. Test repeat
conversion and concurrency separately. Cross-runtime compressed-byte stability must be measured;
an exact uncompressed payload match is a separately named result.

LibreOffice is a reference implementation, not authority to reproduce a confirmed defect.
Adjudicate disagreements with the original document, [ODF specifications](https://docs.oasis-open.org/office/OpenDocument/v1.3/)
and [ECMA-376](https://ecma-international.org/publications-and-standards/standards/ecma-376/),
with independent expected-value checks. Preserve the raw mismatch and document each justified
deviation. The initial [frozen reference study](../tests/fixtures/REFERENCE.md) pins LibreOffice
26.8.2.2 on Windows for eight authored inputs declaring ODF 1.3. The later
[source schema audit](../tests/fixtures/SOURCE-SCHEMA.md) distinguishes the six historical
column-omitting ODS sources from schema-valid variants. The original study records 16/16 exact uncompressed
repeat comparisons, 0/16 raw archive repeat matches, 7/8 schema checks, 6/8 independent source
intent checks and 1/2 exact rendered-page checks. The metadata allowlist is empty. The recorded
boolean-type loss, DOCX findings and default-font differences must remain visible. This is
reference evidence only. The [spreadsheet converter profile](spreadsheets.md) now qualifies
empty/typed/merge/whitespace/date-style/formula conversions independently; reference raw, payload and
normalized equality remain 0/6. It preserves native boolean types on the historical compatibility
input; the reference also preserves booleans on its schema-valid variant.
Merge and whitespace renderings still differ. The initial whitespace target clipped multiline
text; native wrapping/fitting now preserves hard breaks, while column/page geometry remains
open. Content checks do not waive the remaining visual fidelity findings.

The first [text-document profile](documents.md) qualifies the frozen paragraph fixture through
the public ODT→DOCX API and installed package. Source and target schemas and independent text/
whitespace/bold expectations pass. Reference raw/payload/normalized equality remains 0/1; native
output bytes match across the two supported runtimes. Source/target page pixels differ in default
margins and tab placement. The frozen reference rendering pass does not establish a converter
visual pass. Broader document coverage remains M4 work, with no new normalization exceptions.

The document table increment additionally qualifies the frozen list-table fixture and a
schema-valid merge/repeat/nesting grid. It preserves source paragraphs without the reference's
extra body paragraph. Grid, merge, cell text and list intent are checked independently of
package equality and rendered appearance. The pinned renderer joins adjacent target tables
despite distinct native styles; a separator probe confirms the width effect and remains a
separate artifact. Source/default-style, repeat and visual findings are documented with the
[feature fixtures](../tests/fixtures/features/README.md), with the empty allowlist unchanged.

The navigation increment separately checks resolved hyperlink ranges and bookmark endpoints.
A valid-schema change that links unchanged following text to an empty anchor must fail even
when paragraph text is identical. The pinned reference exhibits that change on the authored
navigation fixture and omits several destinations. Bookmark-name mapping, external fragment
spelling and relative URI rebasing are representation differences; they do not waive missing
clickable destinations. Native content/schema checks and rendered-page/package mismatches stay
separate, with source and target images retained.

The image increment checks original PNG/JPEG hashes separately from native placement and
clickable ranges. Valid-schema changes to payloads, extents, anchor areas, descriptions or picture
click targets must fail the independent intent check. Container checks do not certify compressed
pixels. The pinned reference cannot load a valid percent-escaped member IRI; that evidence is
unavailable, never a passing comparison. A separately recorded source variant uses an existing
member with identical PNG bytes and permits reference/render inspection. Its omitted repeated
picture cell, rounded extents and differing layout remain visible without normalization exceptions.

## Daily and live checks

Relative-name qualification checks native reference results at independent caller coordinates,
including scope, mixed axes, whole rows/columns and both grid edges. It checks original cells,
formula uses and caches separately. Development-only symbolic reading is a bounded fixture
profile, not a spreadsheet calculation engine. Pinned source/native import probes explicitly
set both ODFRecalcMode and OOXMLRecalcMode to 0 (hard recalculation), since retained stale caches
cannot prove correct references. On the authored relative-name fixture, native recalculation
matches every independently expected value/error. Source import instead returns zero for two
uses whose derived row is zero; that discrepancy remains recorded against the ODF offset/error
rules. Reference export also changes stored caches and negative-relative definitions. Raw,
payload and normalized native/reference comparisons fail; repeat reference payloads agree
while raw archives differ. No metadata exception or Excel editor/visual pass follows from
those calculation checks.

Header/footer qualification resolves part references, local relationships, scoped styles and
stored numbering separately from rendered repetitions. Check every duplicated equivalent part;
do not choose an arbitrary first/last copy or count duplication alone as content loss. Explicit
one-twip layout carriers have a named semantic rule; ordinary source empty paragraphs remain
significant and their removal fails intent. Raw normalization remains unchanged. Separate probes
cover continuous-column inheritance, automatic pagination and disabled source variants. Renderer
counter/visibility findings and timed-out attempts remain recorded alongside successful retries.

Page/section intent checks explicit geometry, native boundary positions, column widths and gaps,
page-counter formats/restarts and column-break controls separately from paragraph text. Schema-valid
mutations must fail intent. Pinned source/native renders qualify page count and visible flow;
native section properties alone do not prove correct pagination. The page fixture caught an
extra rendered page from a next-column section representation; native column run controls retain
the existing region and correct that flow. Original failed and corrected evidence remain recorded.
Equal page counts do not waive text, link appearance, layout or package differences.

Heading intent additionally checks actual outline levels separately from style-assignment
defaults, and resolves native style-bound numbering before deriving labels. Schema-valid
outline/keep/label/text mutations fail independently of ZIP equality. The pinned reference
omits a repeated heading cell and changes numbering when assignment metadata differs from the
actual heading level; original inputs and source/native renders remain visible. Counter probes
cover implicit ancestors, enabled restarts and ordinary-list precedence. Broader page layout,
fields and editor behavior remain separate qualification work.

The note increment checks reference-to-body binding and attachment positions separately from
paragraph text, with native automatic/custom citations, settings, lists, rich text, navigation,
a table and an image. Its source validates against ODF 1.3. Native output validates through SDK
and core XSD checks and is byte-identical across the two runtimes. The pinned source renderer
and reference export add one to the configured starts; the reference also drops the endnote
table and cell text. Native output keeps the normative starts and cell. This loss cannot become
a metadata or representation exception. Three source pages versus two native pages, citation
appearance, separators and small geometry remain explicit visual differences. Reference raw,
payload and normalized comparisons fail; repeat payloads agree while raw ZIPs differ.
The eighteen SDK logical-alignment findings and eight passing reference core-XSD parts remain
separate results. No normalization exception is introduced.

The field increment preserves native page/count and bookmark/note-reference instructions plus
literal cached displays. Independent checks distinguish the field's operation, target, locking,
position and result from plain paragraph text. A moved empty field fails intent even when all
characters and the instruction/cache remain unchanged. Simple/complex representations resolve
to the same declared meaning; raw instruction spelling and initial dirty flags stay visible in
package comparisons and field dumps. Numeric Arabic switch casing is semantically equivalent;
Roman/Latin switch case still determines displayed case. No normalization rule is added.
The pinned renderer ignores a fixed page field's LOCK cache, and its export drops the lock and
changes the value. A separate explicit ODF 1.3 letter probe shows renderer overflow behavior
differing from repeated-letter semantics. These findings cannot be excused as display metadata.
Reference export duplicates a note's named citation range and uses REF for its value. Semantic
reading checks every duplicate range for the same citation/body, accepting the citation-only REF
representation without selecting an arbitrary copy. A changed duplicate fails intent; original
instructions/ranges and all package differences remain visible.
The actual field reference export contains one unclosed and one empty note range; their bindings
fail intent even though SDK and base XSD checks pass. The recomputed final-page header cache
is reported separately from the changed fixed value and failed note binding.

Keep a small licensed/authored frozen corpus and expected reference outputs for offline CI.

Temporal qualification compares date/time picture components, literal characters, locale/color,
locking, caches and story positions independently of raw instruction spelling. Quoted punctuation
and an adjacent picture argument can express the same intent; changed calendar switches and
month/minute or twelve/twenty-four-hour components fail. This semantic rule does not normalize
packages or waive cached text. The authored source and native target schemas pass independently.
Pinned source import mis-scopes colliding date styles, and pinned native rendering reparses locked
localized caches and mishandles literal quote/backslash escaping. Paragraph-language and ISO-cache
controls isolate those findings. One rendered page on each side does not establish visual or
value fidelity. Original failed probes remain alongside final evidence; the allowlist stays empty.
A separate opt-in/live job regenerates and compares using the exact pinned reference. Missing
tools mean unavailable evidence, never a pass. The fixture generator must not use OdsOox to
generate its own expected conversion. Track supported, unsupported, lossy and deferred cases
explicitly so unsupported content cannot disappear behind a green count.

Metadata qualification resolves native property parts through OPC relationships before checking
source values, types and field bindings. Initial author and last modifier are distinct; the
cache is checked independently of the property used on recalculation. A schema-valid change to
an alternate core part, custom scalar type or precision, property name/value, picture or field
cache must fail. Integer and timestamp comparisons cannot round away changed values. A built-in
read-only DOCPROPERTY representation can express the same field meaning; raw packages remain
different. The pinned source/reference path's missing custom date display and mis-scoped picture
remain substantive findings. Producer/timestamp changes and renderer-selected keyword delimiters
are recorded separately, without adding normalization exceptions or waiving cached text.

Variable qualification compares the native state graph independently of displayed text. Every
SET has its authored value and distinct assignment identity; each REF reads the intended preceding
assignment. Static DOCVARIABLE lookups resolve settings values through the package relationship, and SEQ fields retain counter
identity, increment/repeat/reset action and number format. Sequence references enclose the actual
target field at its intended position. Caches, hidden runs, locks and story attachment are separate
checks. SET caches are retained in field dumps but do not contribute visible characters, following
the field's normative empty display. A visible setter's source display is checked on its REF;
an auxiliary SET cache can differ without changing that display or the assignment value.
This semantic rule does not remove any package bytes. Generated aliases are representation choices; changed
bindings, state values, caches or visibility fail intent. Raw and normalized package comparisons
continue to retain every byte with an empty exception allowlist.
Instruction reading accepts switch order, explicit default increment, optional MERGEFORMAT and
reference hyperlink switches while still checking number formats, state actions and destinations.

Pinned variable rendering resolves native header targets that source import misses, but
truncates standard-escaped SET literals. Separate plain Unicode, quote and backslash controls
isolate that renderer behavior; preserved native values/caches are not treated as visual proof.
Note geometry and exact raster differences remain explicit, with no new normalization rule.

Spreadsheet print qualification resolves worksheet relationships and sheet-local built-in names
before checking physical paper size, margins, scaling mode/limits, order, numbering and options.
Equivalent paper codes and boolean spellings can express the same intent; they remain different
package bytes. Mutations of print areas, title rows, sheet scope, live worksheet targets and
settings must fail independently of schema validation. Cells outside print areas remain data.
The semantic string reader decodes four-digit ST_Xstring escapes once per text item, without
treating eight-digit XML-name escapes or patterns spanning rich runs as string escapes.

Custom paper attributes are permitted by the published transitional schema but ignored by Excel
and rejected by the SDK's legacy pageSetup model. They require explicit loss permission; retain
the measurements and report the separate validator/consumer limitations. Do not invent printer
settings or erase valid attributes to make a validator pass. Reference import/export and rendered
page differences remain evidence, not metadata exceptions.

The published SpreadsheetML XSD also models text nodes as simple ST_Xstring and rejects
xml:space, which the SDK and the documented whitespace model allow. Keep those raw whole-part
findings. A separate component check can validate each print element against the unmodified
published complex type through a temporary global declaration; it is a component pass, not a
whole-package XSD pass. Do not remove significant whitespace attributes from production output.
See [Microsoft's shared-string whitespace example](https://learn.microsoft.com/en-us/office/open-xml/spreadsheet/working-with-the-shared-string-table).

View qualification checks native workbook-view order/IDs and follows live sheet relationships
before checking active/selected sheets, origins, frozen counts, active panes/cells, zoom and
display policies. Reordering worksheet views by their IDs and equivalent numeric/boolean
spellings can preserve intent without normalizing package bytes. Retargeting a live worksheet
while leaving the old canonical part present must fail. Stored zeros and cell strings remain
independent data checks. An office export that keeps only one source view fails the declared
multi-view intent. PDF pages cannot prove UI freezing; schema, state and any actual visual
evidence must be named separately.

Validation qualification resolves live worksheet relationships before checking covered cell
areas, kind, operation, exact literal operands, blank policy, messages and error actions.
Existing cell values remain an independent check, including a cached value that violates
its authored rule. Schema-valid changes to ranges, numeric precision, flags, text or the live
worksheet target must fail intent. Equivalent rectangle splitting, numeric lexical forms and
boolean spellings can preserve declared meaning without normalizing package bytes. Duplicate
or overlapping bindings fail. Native XML and schemas establish stored editing controls;
PDF pages cannot establish dropdown behavior, input rejection, paste/delete policy or an
editor's Unicode-length mode. Missing reference files are unavailable evidence. If a process
times out but writes a file, audit the file separately and retain the failed execution outcome.

Literal validation-list qualification checks both source choices and original workbook data.
Native auxiliary sheets are accepted only after resolving live list names/ranges and proving
their entry values; they do not exempt original cells, names, blank/empty distinctions or
unresolved references. A schema-valid package can still truncate a choice or capture a missing
worksheet identity. Keep those findings distinct from SDK/component/whole-part validation and
from interactive editor behavior. Equivalent native names, placements, shared/inline strings
and compact binding splits are intent-reader representations, not package normalization rules.
An unused second list operand and case changes to a standalone name are also representation
differences. The pinned list export uses an `x12ac:list` compatibility choice for punctuation;
the current reader does not resolve that extension, so its missing-direct-formula finding is
not proof of content loss. Separately inspect actual truncated choices, changed dropdown
flags, recomputed caches and erased reference expressions. Keep all raw output available.

Filter qualification checks the live range and zero-based field offsets, complete logical
criteria, exact numeric operands, literal wildcard escaping and control visibility. It checks
saved visible/hidden rows and every cell/cache independently; a stale saved filter state is
not corrected by evaluating the predicate. Valid-schema mutations of those properties,
database range names or the live worksheet target must fail. Equivalent clause/column ordering,
numeric/boolean spelling, case-insensitive criteria and literal-selection disjunctions can
preserve meaning without normalizing packages. Native XML is stored editing state; it does not
prove future recalculation, refresh, collation or editor filtering behavior. Source schema,
SDK/OPC, component XSD, raw reference comparison and interactive evidence remain separate.

Table-cell formatting qualification separates ODF default style selection from per-property
lookup through explicit/named-parent, row, column and family declarations. Empty styles must
not invent resets. Check each inherited font/cell property and explicit reset against authored
intent, including live native document/style bindings. Styles and split runs can represent
the same text formatting; valid-schema changes to that meaning must fail independently.
Source/target schemas, reference output and rendered layout remain separate evidence.

TOC qualification distinguishes generation instructions and selected heading levels from saved
title/entry text, formatting, links and stale page caches. Check the live OPC document/styles and
field endpoints, including fields spanning paragraphs; an orphan unchanged part cannot certify
the active document. Schema-valid selector, endpoint, cache, style and target mutations must fail
independent intent. Reference import/export, editor regeneration and rendered layout remain
separate evidence, with no normalization exception for changed cached content.

Conditional-format qualification checks live worksheet/style relationships, original data and
exact literal bounds independently of displayed colors. Fixture intent partitions the plane
at range boundaries and the numeric domain at every threshold, using exact integer arithmetic
in development tooling. It compares base formatting and every resulting branch, including
overlapping rules, stopping, explicit-style masking and full-column defaults. Equivalent
range splitting, priorities, format-table indexes and boolean/numeric spellings may preserve
meaning; changed rules, bindings, values or formatting must fail valid-schema controls.
This fixture-specific check is not a production evaluator or an interactive editor certificate.
Fixed formatting follows the ODF property cascade before conditional patches apply. A target's
declared named-parent chain contributes differential properties; family defaults are final
fallbacks for the base, not resets implied by the target. Equal standalone native formats do
not establish equivalent source declarations. Keep renderer/reference default-style defects
separate from the source-intent expectation.

Live-list qualification checks source coordinates and original name dependencies independently
of current cell values. A copied choice range is not equivalent to a live reference. Resolve
name lookup from the validation's authored base, then check caller-relative coordinates at the
binding. Cover unresolved identities, helpers, scalar names and each equivalent local copy.
An omitted area base uses first-sheet A1; independent coordinate expectations must cover a first
binding on a later sheet and a quoted first-sheet identity. Check actual converter output against
source membership separately from manually authored native hypotheses.
Schema-valid source/scope, cache, message, binding and duplicate-rule mutations must fail intent.
Pinned Calc `showInvalid()` auditing supplies separate membership evidence: twelve controlled
source/native cases agree across 976 trials, and 36 source edits change membership. Shared
caller-reference generation also retains all 31 authored relative-name recalculation results.
These development checks do not establish interactive entry, dropdown UI or Excel behavior.
Reference export/repeat, exact ZIP/payload/normalized comparisons, schema results and visual
evidence remain separate; the metadata allowlist stays empty.

Calendar qualification also checks the numeric domain consumed by validation. An ODF default
January 1900 date can be serial 2 while its correctly mapped XLSX date is serial 1. A validated
ordinary numeric 2 remains 2; preserving the referenced cell alone cannot preserve membership.
Apply the early-calendar dependency guard to used validation predicates as well as cell
formulas. Check both input orders, the March common-domain control and unbound/prompt-only
rules. Stored source scalar extensions do not repair native criteria and are not an exception
to semantic fidelity.
