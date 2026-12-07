# Properties and theme palettes

Saved `meta.xml` values become linked OOXML core, application and custom properties.
Without metadata, the converter creates no property parts.

Core and application properties retain title, subject, description, language, first creator,
last modifier, creation/modification/print times, revision, keywords and generator.
Editing minutes must be nonnegative integers within the native range. The last printer
maps to `ODF Printed By`.

Custom strings, XML doubles, booleans and dateTimes keep names, precision and zones.
Date-only and duration values become diagnosed strings. Duplicate names fail. Word fields
retain diagnosed cached text for ambiguous case or built-in lookups. Loss permission
covers empty or delimited keywords and repeated singletons, keeping the first singleton.

Application counts for pages, words, paragraphs and characters allow up to 2,147,483,647.
Character counts distinguish whitespace inclusion. Custom `vt:ui8` counts allow
0–18,446,744,073,709,551,615.

| ODF statistic | Custom property name |
| --- | --- |
| table / draw / image / ole-object / object | `ODF Table Count` / `ODF Drawing Count` / `ODF Image Count` / `ODF OLE Object Count` / `ODF Object Count` |
| frame / sentence / syllable / row / cell | `ODF Frame Count` / `ODF Sentence Count` / `ODF Syllable Count` / `ODF Row Count` / `ODF Cell Count` |

Numeric suffixes resolve case-insensitive collisions. Overflowed counts, unknown properties,
templates and reload links need diagnosed omission. Malformed values fail. Editors can use
narrower ranges.

## Editor save settings

Native saves record the editor identity (`ApplyUserData=true`) and omit versions
(`SaveVersionOnClose=false`). Reversing either setting or dropping a version archive needs
loss permission. Authored metadata stays independent.

## Template updates

`UpdateFromTemplate` accepts either Boolean for documents without a template. With loss
permission, saved styles survive and `meta:template` associations and updates are omitted.

## Package thumbnails

A declared `Thumbnails/thumbnail.png` keeps its PNG bytes inside a Word- and
Excel-compatible EMF+ thumbnail. Drawings use a separate PNG part.
`SaveThumbnail=false` uses ordinary native saves. With `true`, regeneration
needs loss permission. Both values retain the saved preview.

## RDF package inventory

Optional `manifest.rdf` with media type `application/rdf+xml` accepts `rdf:RDF` and
`rdf:Description` inventory. `pkg:hasPart` links `pkg:Document` to existing `content.xml`
(`odf:ContentFile`) or `styles.xml` (`odf:StylesFile`). Prefixes, order and repeated triples
do not affect the graph. Empty graphs create no metadata.

Linked custom XML stores `sourcePackage` in `urn:lokad:odsoox:source-package:1`.
Each `statement` keeps `subject`, `predicate` and `resource`. Each `resource`
maps its original `source` to a `binding` role.

| Source identity | Target binding |
| --- | --- |
| Empty document identity | `package` points to the converted package |
| `content.xml` | `officeDocument` follows the package relationship |
| `styles.xml` | `styles` follows the office document's styles relationship |

Standard custom XML properties identify the vocabulary. Calc saves the numbered XLSX
item and properties together. Literal or element metadata, fragments, other resources,
base overrides and other RDF serializations need diagnosed omission. Malformed XML and
malformed known resource properties fail under either policy.

## Theme palettes

A complete `loext:theme` in `styles.xml` named styles supplies the theme names and twelve
RGB roles. Optional colors default to black. Order and hex case are immaterial. Duplicate
identities and malformed colors fail. Incomplete palettes and other theme components need
loss permission.

Explicit fonts and colors survive. Required font and effect sections use empty typefaces
and a placeholder-color style matrix. Theme support covers palette bindings on
existing content.
