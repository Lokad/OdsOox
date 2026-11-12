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
