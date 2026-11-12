# Supplementary feature fixtures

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
