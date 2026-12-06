# Properties and theme palettes

Saved `meta.xml` values map to linked OOXML core, application and custom properties.
Absent metadata creates no parts.

Core and application properties retain the title, subject, description, language, initial
creator, last modifier, creation, modification and print times, revision, keywords and
source generator. Editing minutes must be nonnegative integers within the native range.
The last printer maps to `ODF Printed By`.

Custom strings, XML doubles, booleans and dateTimes keep their names, precision and zones.
Date-only and duration values become strings with a diagnostic. Duplicate names fail.
Word fields with case-ambiguous or built-in lookup keep cached text with a diagnostic.
Empty or delimited keywords and repeated singletons require loss permission. The first
singleton survives.

Page, word, paragraph and character counts use application properties, up to 2,147,483,647.
Character counts distinguish whether whitespace is included. Other counts use custom
`vt:ui8` properties ranging from zero through 18,446,744,073,709,551,615.

| ODF statistic | Custom property name |
| --- | --- |
| table / draw / image / ole-object / object | `ODF Table Count` / `ODF Drawing Count` / `ODF Image Count` / `ODF OLE Object Count` / `ODF Object Count` |
| frame / sentence / syllable / row / cell | `ODF Frame Count` / `ODF Sentence Count` / `ODF Syllable Count` / `ODF Row Count` / `ODF Cell Count` |

Numeric suffixes resolve case-insensitive collisions. Overflowed counts, unknown properties,
templates and reload links require diagnosed omission. Malformed values fail. Editors may
impose narrower ranges.

## Editor save settings

Native saves record the editor's identity (`ApplyUserData=true`) and write no versions
(`SaveVersionOnClose=false`). Reversing either setting or dropping a version archive
requires loss permission. Authored metadata stays independent.

## Template updates

`UpdateFromTemplate` accepts either Boolean for documents without a template. With loss
permission, saved styles survive and `meta:template` associations and updates are omitted.

## Package thumbnails

A declared `Thumbnails/thumbnail.png` keeps its original PNG bytes in a Word- and
Excel-compatible EMF+ thumbnail. A drawing bound to it keeps a separate PNG part.
`SaveThumbnail=false` uses ordinary native saves. `true` requires loss permission
for regeneration. Either value retains the saved preview.

## RDF package inventory

An optional `manifest.rdf` of type `application/rdf+xml` supports `rdf:RDF` and
`rdf:Description` inventory statements. `pkg:Document` may link to `content.xml`
(`odf:ContentFile`) and `styles.xml` (`odf:StylesFile`) with `pkg:hasPart`. Referenced
parts must exist. The graph ignores prefixes, order and repeated triples. Empty graphs
create no metadata.

The linked custom XML part uses `sourcePackage` in `urn:lokad:odsoox:source-package:1`.
Its `statement` elements retain the original `subject`, `predicate` and `resource`.
Each `resource` element maps its original `source` to a `binding` role.

| Source identity | Target binding |
| --- | --- |
| Empty document identity | `package` points to the converted package |
| `content.xml` | `officeDocument` follows the package relationship |
| `styles.xml` | `styles` follows the office document's styles relationship |

Standard custom XML properties identify the vocabulary. Calc retains the numbered
XLSX item and properties pair on save. Literal or element metadata, fragments, other
resources, base overrides and other RDF serializations require diagnosed omission.
Malformed XML and malformed known resource properties fail under either policy.
Support covers package inventory only.

## Theme palettes

A complete `loext:theme` palette in `styles.xml` named styles supplies the names and
twelve RGB roles of the live theme. Omitted optional colors use black. Order and hex
case are immaterial. Duplicate identities and malformed colors fail. Incomplete palettes
and richer theme components require loss permission.

Explicit source fonts and colors stay explicit. The required font and effect sections use
empty typefaces and a placeholder-color style matrix. New-object styling and general theme
editing remain outside the profile.
