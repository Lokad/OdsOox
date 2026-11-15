# Diagnosed conversion boundaries

Original MIT project-authored ODF 1.3 exclusion fixtures. Every source XML passes the published
ODF grammar. `DeclaredBoundaryFixtureTests` checks strict failure, explicit lossy warnings, native
SDK/OPC validity, borrowed streams and budget reuse, independently of the omitted feature.

| Fixture | Diagnosed exclusion | Independently retained content |
| --- | --- | --- |
| `ods-sheet-protection` | Sheet protection | Original cell text |
| `ods-cell-protection` | Cell protection style | Both original cell strings |
| `ods-vector-shape` | Rectangle drawing | Original cell text |
| `ods-vector-media` | SVG image | Original cell text |
| `ods-inline-chart` | Inline two-value bar chart | Surrounding worksheet cell text |
| `ods-external-object` | External embedded-object target | Original cell text; no target is fetched |
| `ods-external-function` | External-data formula | Original cell text and the formula's stored string cache |
| `ods-date-validation` | Date bound below the common serial interval | Original cell text and the validated stored numeric value |
| `odt-protected-section` | Section protection | Surrounding paragraphs and cached section text |
| `odt-linked-section` | External section source | Surrounding paragraphs and cached section text; no source is fetched |
| `odt-author-field` | Current-user author initials | Surrounding paragraphs |
| `odt-database-field` | Database field | Surrounding paragraphs |
| `odt-equation` | Embedded MathML equation | Surrounding paragraphs |
| `odt-tracked-changes` | Change history and markers | Surrounding paragraphs and active inserted text |

The SVG is a primitive project-authored rectangle. Its `.ods.parts/` directory is used only by
the development fixture packager. Adding SVG packaging here does not add production image support.
The chart's two values belong to the omitted chart object, not to the surrounding worksheet grid.

Strict mode fails with `UnsupportedContent`. Lossy mode permits the diagnosed behavior/object to
be omitted. In particular, unimplemented inline fields and equation subtrees can lose their cached
text; these fixtures do not call that semantic fidelity. The warnings and retained surrounding
content are separate checks. No source or native metadata normalization, reference conversion,
editor interaction, rendering or external-data access is required by the offline tests.
