# Frozen reference evidence

This is a Windows development baseline for eight authored documents declaring ODF 1.3, not a declaration
of converter support. LibreOffice 26.8.2.2, build `9dea406ab7695df6325b11b0e19fdca8db4b7276`,
was extracted from the publisher's Windows x86-64 MSI. Distribution and console executable
SHA-256 pins are in [reference-pin.json](reference-pin.json). The distribution is not included.
The reference is development-only; neither it nor the Open XML SDK is a runtime dependency.

A subsequent [source schema audit](SOURCE-SCHEMA.md) found required table structures missing
from the six frozen ODS sources. Only the two ODT sources validate against the published
ODF 1.3 schema. The originals and this historical evidence remain unchanged; schema-valid
supplementary variants are tracked separately. Target schema/intent results below do not
establish source conformance.
Fresh reference evidence for the conforming typed variant retains booleans; the historical
numeric boolean result below belongs to the column-omitting compatibility input.

The exports use `xlsx:Calc Office Open XML` and `docx:Office Open XML Text`, producing
transitional OOXML namespaces. Each run used a separate profile and output directory,
`en-US` document/UI locale, `LANG=en_US.UTF-8` and `TZ=UTC`. The exact Windows version,
OS timezone, font inventory/hashes and raw output hashes are recorded in
[reference/study.json](reference/study.json) and [reference/fonts.json](reference/fonts.json).
The profiles start with only an explicit locale; all other settings use this distribution's
defaults. These defaults and the recorded font environment are part of this local baseline.

Three conversions per input produced 24 raw outputs. The first output per input is frozen
here. All raw repeats, logs, profiles and full ZIP-envelope comparisons are retained locally
under `artifacts/reference/study-2026-11-12/`. [corpus.json](corpus.json) records input/source/
reference hashes and every repeat's output hashes and findings.

| Check | Result | Meaning |
| --- | --- | --- |
| Raw archive repeat equality | 0/16 | ZIP timestamps change |
| Exact uncompressed part repeat equality | 16/16 | Every part name and payload byte agrees |
| Normalized repeat equality | 16/16 | Same gate: version `1-empty-allowlist` removes nothing |
| OPC and Open XML SDK 3.5.1 schema checks | 7/8 | List/table DOCX has 19 SDK findings, adjudicated below |
| Independent source intent checks | 6/8 | Typed booleans and list/table structure differ |
| Exact rendered-page agreement | 1/2 | Paragraphs agree; date-sheet defaults differ |

ZIP entry order, lengths, flags, compression methods, compressed-payload hashes, attributes,
extra fields and comments agree in every repeat comparison. No XML metadata field proved
volatile, so the metadata allowlist remains empty. No representation exception changes any
package equality result. Source metadata is not erased: these authored inputs contain none.

## Findings and expected converter behavior

- `typed.ods`: C1 and F1 are authored boolean values. LibreOffice writes `t="n"` with 1 and 0,
  respectively. This loses the boolean type; identical displayed numbers would not prove type
  fidelity. The independent expectations retain boolean cells and deliberately report two
  failures against the reference. OdsOox must write boolean cells (`t="b"`) and retain the raw
  reference mismatch. ODF 1.3 specifies `office:boolean-value` in section 19.371 of
  [Part 3](https://docs.oasis-open.org/office/OpenDocument/v1.3/os/part3-schema/OpenDocument-v1.3-os-part3-schema.html);
  SpreadsheetML distinguishes [boolean and numeric cell types](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.spreadsheet.cellvalues).
- `list-table.odt`: all four authored text paragraphs, two numbered items and the table's
  cell order survive. The DOCX adds a trailing empty body paragraph, so the exact paragraph
  sequence check fails. This is a recorded structural difference, not metadata or an erased
  authored paragraph. The same output has 19 SDK schema findings for `w:val="start"`: one
  table justification and eighteen list-level justifications. Their complete paths/messages
  are frozen in `reference/list-table.validation.json`. The published
  [ECMA-376 Part 4 transitional schemas](https://ecma-international.org/wp-content/uploads/ECMA-376-4_5th_edition_december_2016.zip)
  allow `start` in both `ST_JcTable` (table justification) and `ST_Jc` (list-level justification).
  This is a validator limitation for this profile, not a confirmed reference schema defect.
  [alignment-adjudication.json](reference/alignment-adjudication.json) records the official
  archive/schema hashes and extracted enumerations. The SDK findings stay reported; no
  package-comparison exception removes them, and the converter must follow the selected schema.
- `date-style.ods`: the date serial, ISO date number format, bold cell font and yellow fill
  meet their independent expectations. The source and exported target render with different
  default header/footer fonts. This is visible in the frozen source/target PNGs, and exact
  page comparison fails. No visual tolerance or package normalization waives it.

Known reference findings are asserted explicitly by the offline tests. Passing those tests
means the findings remain visible; it does not make the 7/8 or 6/8 counts into 8/8. The
independent expectations remain unchanged in [expectations.json](expectations.json).

## Visual scope

The pinned LibreOffice exports each source and reference target to PDF using fresh profiles
and the same locale/settings. Ghostscript 10.06.0 rasterizes them to RGB at 96 DPI. Each
[visual receipt](reference/visual/paragraphs/receipt.json) records renderer version/hash,
source/target hashes and exact PPM page hashes. PNGs retain reviewable page evidence:

- [Paragraph source](reference/visual/paragraphs/source.png) and
  [target](reference/visual/paragraphs/target.png): one page each, exact pixels agree.
- [Date-sheet source](reference/visual/date-style/source.png) and
  [target](reference/visual/date-style/target.png): one page each, exact pixels differ.

Both pairs were inspected. This is source/reference agreement in one renderer and font
environment, not independent Office rendering or evidence about OdsOox output. Raw PDFs and
PPM pages remain under ignored `artifacts/reference/visual-*/`. Fonts and PDF-embedded font
programs are not redistributed here.

## Repeating the study

On Windows, download the exact MSI URL from the pin and verify its SHA-256. Extract an
administrative image with `msiexec /a <msi> /qn TARGETDIR=<absolute-directory>` into ignored
`external/`; do not install it as a library dependency. Verify `program/soffice.com` against
the executable pin. Build the solution in Release with the pinned .NET 11 RC3 SDK, then run:

~~~powershell
./tools/run-reference.ps1 -Soffice <image>/program/soffice.com -Distribution <msi> -OutputDirectory artifacts/reference/new-study -VerifyFrozen
~~~

`-Fixtures typed.ods -Repeats 2` selects a focused study. The default studies the entire corpus
three times. The collection receipt reports schema and semantic failures separately.
`-VerifyFrozen` additionally fails on changed package payloads or changed recorded findings;
it does not reinterpret known findings as faithful conversions. Missing software, wrong hashes,
timeouts, missing outputs and tool failures fail the command. Raw archive differences remain
reported even when uncompressed parts agree. A new output directory is mandatory.

`tools/render-fixture.ps1` takes explicit `-Soffice`, `-Ghostscript`, `-Source`, `-Target` and
`-OutputDirectory` arguments. It records the rasterizer hash, retains source/target PDFs and
pages, and reports exact equality. All child processes have timeouts and captured logs, and
their process trees are finished before the scripts return. Ordinary offline tests need no
reference software. A live CI environment with reproducibly provisioned fonts is still pending.
