# Conversion boundary fixtures

MIT project-authored ODF 1.3 controls. Every source XML passes the published ODF grammar.
For the exclusions below, `DeclaredBoundaryFixtureTests` checks strict failure, explicit lossy warnings, native
SDK/OPC validity, borrowed streams and budget reuse, independently of the omitted feature.

| Fixture | Diagnosed exclusion | Independently retained content |
| --- | --- | --- |
| `ods-vector-shape` | Unspecified rectangle paint defaults | Original cell text and declared geometry; lossy fallback is unpainted |
| `ods-vector-media` | Inline character anchor in a worksheet | Original cell text and SVG bytes; lossy mode retains a physical cell anchor |
| `ods-inline-chart` | Inline two-value bar chart | Surrounding worksheet cell text |
| `ods-external-object` | External embedded-object target | Original cell text; no target is fetched |
| `ods-external-function` | External-data formula | Original cell text and the formula's stored string cache |
| `ods-date-validation` | Date bound below the common serial interval | Original cell text and the validated stored numeric value |
| `odt-linked-section` | External section source | Surrounding paragraphs and cached section text; no source is fetched |
| `odt-author-field` | Live current-user author initials | Surrounding paragraphs and literal cache `AV` |
| `odt-database-field` | Live database field | Surrounding paragraphs and literal cache `Paris` |
| `odt-equation` | Embedded MathML equation | Surrounding paragraphs |

Sheet/cell protection, password-free document sections and tracked insertions are supported controls,
checked by [SpreadsheetProtectionTests](../../../Lokad.OdsOox.Tests/SpreadsheetProtectionTests.cs),
[DeclaredBoundaryFixtureTests](../../../Lokad.OdsOox.Tests/DeclaredBoundaryFixtureTests.cs) and
[DocumentInsertionTests](../../../Lokad.OdsOox.Tests/DocumentInsertionTests.cs).

The SVG is a primitive project-authored rectangle. SVG images are supported; this input retains
its original `as-char` worksheet anchor to exercise that separate layout exclusion.
The chart's two values belong to the omitted chart object, not to the surrounding worksheet grid.

The exclusions fail strict mode with `UnsupportedContent`. Lossy mode permits the diagnosed behavior/object to
be omitted. Unknown inline fields and equation subtrees can lose their cached text; recognized
author/database fields retain literal caches. The warnings and retained surrounding
content are separate checks. No source or native metadata normalization, reference conversion,
editor interaction, rendering or external-data access is required by the offline tests.
