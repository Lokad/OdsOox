# Source schema findings

The original eight frozen inputs declare ODF 1.3. Validation against the published OASIS
ODF 1.3 Relax NG schema passes for the two ODT inputs and fails for the six ODS inputs:
their tables omit required column declarations, and the empty table also lacks a row.
The original authored XML, packaged inputs, reference outputs and historical study remain
unchanged. A declared version is not proof of source schema conformance.

[source-schema-findings.json](source-schema-findings.json) records source hashes, individual
findings and the validator/schema identities. The schema is the
[published OASIS ODF 1.3 schema](https://docs.oasis-open.org/office/OpenDocument/v1.3/os/schemas/OpenDocument-v1.3-schema.rng),
SHA-256 `40bad03efdbb02825230d357da0aa6ac679934c5bf56c6281752c0c24d58e4e6`.
Validation used development-only lxml 5.3.2; the schema and validator are not runtime dependencies.

The six XML variants under [features/conformant/](features/conformant/) validate against that
schema. They add neutral explicit column declarations; the empty input also gains one blank
row/cell. Their scalar values, formulas, styles and paragraph content are unchanged. The
manifest records the exact edits and hashes. These variants supplement the frozen study;
they do not replace its inputs or retroactively turn its source validation into a pass.

The converter accepts the historical column-omitting inputs as a compatibility case. Target
schema checks, source schema conformance, source intent, package equality and rendered-page
evidence remain separate. Reference imports can repair missing structures, so historical
reference output alone cannot establish source conformance.

A fresh conversion of the schema-valid typed variant with the same pinned LibreOffice build
retains native XLSX booleans (`C1`/`F1`, `t="b"`, values 1/0). The frozen column-omitting input
produced numeric cells instead. That historical loss is a compatibility-import finding, not
evidence that conforming typed inputs generally lose booleans. Original intent expectations
and original reference files remain unchanged.

The authored page/section feature's `pages.odt.xml` and styles.xml sidecar both pass the same
ODF 1.3 schema. That audit is separate from native target validation and the source/native
rendering comparison; part hashes and findings are retained in the ignored page qualification
receipt under `artifacts/conversion/m4-pages/qualified/source-schema.json`.

The authored header/footer content and styles, including deliberately colliding automatic-style
names in their separate declaring parts, also pass the ODF 1.3 schema. The final source audit is
recorded under `artifacts/conversion/m4-headers/final/source-schema.json`. Scope, layout, reference
rendering and exact-byte comparisons remain separate checks.

The authored note content and styles also pass the ODF 1.3 schema; the qualified audit is under
`artifacts/conversion/m4-notes/final/source-schema.json`. The initial source missed required
hyperlink attributes and failed validation. Corrected source conformance does not waive the
reference's changed note starts, lost endnote table or the remaining rendered-page differences.

The page/cross-reference field fixture's content and styles pass ODF 1.3. Cached field character
data, including LOCK, is part of the authored intent, not disposable display metadata. Rendering
and export changes to fixed values or alphabetic overflow remain separate fidelity findings;
the source audit is retained under `artifacts/conversion/m4-fields/final/source-schema.json`.

The temporal field fixture's content and styles pass ODF 1.3; the audit is retained under
`artifacts/conversion/m4-temporal/final/source-schema.json`. Its first probe placed data-style
text properties after picture components and failed RNG validation. The corrected source puts
those properties first. Original failed evidence remains separate. Source conformance does not
waive renderer changes to locked dates, style scope or picture literals.

The metadata feature's content, styles and meta.xml pass ODF 1.3. Its first source lacked the
required hyperlink `xlink:type` and failed; the original audit is retained under
`artifacts/conversion/m4-metadata/probe/source-audit-initial.json`. The corrected audit is under
`artifacts/conversion/m4-metadata/final/source-schema.json`. Property binding, native schemas,
cached values and renderer behavior are independent of that source conformance result.

The variable/sequence feature's content and styles pass ODF 1.3; the audit is retained under
`artifacts/conversion/m4-variables/final/source-schema.json`. This validates declarations,
literal assignments, sequence expressions and cross-story getters/reference markup separately
from the native state graph, cached displays and renderer behavior.

The spreadsheet print feature's content and styles pass ODF 1.3, including table-style
inheritance, automatic page-layout name collisions, default/side margins, scaling, first-page
overrides and quoted print-area lists. The independent audit is under
`artifacts/conversion/m3-print/final/source-schema.json`. Source conformance, native setup/value
intent, target schemas, reference import/export and rendered geometry remain separate checks.

The worksheet view feature's content/settings parts pass ODF 1.3. The settings name uses a
different namespace prefix for the Calc view-settings QName, and its indexed views contain
named per-sheet settings with declared scalar types. Source conformance does not establish
equivalent application behavior or prove that the reference preserves every stored view.
The independent source audit is under `artifacts/conversion/m3-views/final/source-schema.json`.

The spreadsheet printed-header/footer feature's content and styles pass ODF 1.3. It includes
two master-page assignments, six first/even/ordinary variants, left/center/right regions,
named paragraph/text styles, page/sheet fields and fixed header/footer areas with inward gaps.
Its 150 repeated body rows plus a second-sheet cell remain independently checked data.
The audit is under `artifacts/conversion/m3-headers/final/source-schema.json`. Source conformance
does not establish equivalent pagination or correct reference rendering of every native command.

The spreadsheet picture fixture's content and styles pass ODF 1.3. It defines absolute,
cell-moving and cell-resizing frames, repeated picture cells, a mirrored JPEG, explicit
physical grid/page dimensions and alternative text. Three original PNG/JPEG members include
an unused image and a percent-escaped-space IRI. The separate reference-compatible source
substitutes an added plain member with identical PNG bytes; both sources remain distinct.
The audit is under `artifacts/conversion/m3-images/final/source-schema.json`. Native image
meaning, reference behavior, retained media bytes and rendered appearance are separate gates.

The spreadsheet annotation fixture's content and styles pass ODF 1.3. Ten cell/inline notes
include author metadata, paragraph/text styles, explicit whitespace, visibility and physical
boxes, empty/repeated note cells and a second sheet. Typed/formula values and hyperlinks remain
independent cell data. Annotation dates/initials and richer behavior have separate diagnostic
controls; the positive source does not claim their native preservation. The source audit is
under `artifacts/conversion/m3-comments/final/source-schema.json`. Reference export/import
findings and rendered pages are separate evidence.

The password-free spreadsheet protection feature content, common styles and manifest pass ODF
1.3 RNG (Jing -i). Its row-default protection on blank cells follows ODF §19.619; the reference
import/export precedence disagreement remains a separate semantic finding.

The workbook file-sharing feature and four independent recommendation/password controls pass
ODF 1.3 RNG (content, settings and manifest; Jing -i). Stored verifier values and stale caches are
authored data; schema conformance does not waive reference re-export losses or replace editing checks.

The embedded viewport feature and six controls pass ODF 1.3 RNG (content, styles, settings and
manifest; Jing -i). The blank-window control declares its geometry explicitly. Native range
bindings, source snapping and actual embedded-object observations remain separate evidence.
