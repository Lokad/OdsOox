# Conversion fixtures

Add small original or redistributable ODS/ODT inputs with expected reference XLSX/DOCX outputs.
Each fixture needs its origin/license, hashes, feature intent, expected loss diagnostics and
reference identity. Keep raw reference output separate from normalized comparisons.

Start with orthogonal cases: typed cells, formulas, dates, whitespace, styles, repeated rows,
merges, and relationships; then a few composed workbooks. Add ODT cases when that milestone
starts. Larger downloaded/private documents and generated evidence belong in ignored artifacts.
No conversion fixtures have been qualified yet.
