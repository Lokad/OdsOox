# Properties and theme palettes

`meta.xml` supplies linked OOXML properties. Core and application properties retain title,
subject, description, language, first creator, last modifier, creation/modification/print
times, revision, keywords and generator. Editing minutes are nonnegative native integers.
The last printer maps to `ODF Printed By`.

Custom strings, XML doubles, booleans and dateTimes keep names, precision and zones.
Date-only and duration values become diagnosed strings. Duplicate names fail. Word fields
retain diagnosed cached text for ambiguous case or built-in lookups. Loss permission
covers empty or delimited keywords and repeated singletons, keeping the first singleton.

Application page, word, paragraph and character counts allow up to 2,147,483,647.
Character counts distinguish whitespace. Custom `vt:ui8` counts allow 0–18,446,744,073,709,551,615.

| ODF statistic | Custom property name |
| --- | --- |
| table / draw / image / ole-object / object | `ODF Table Count` / `ODF Drawing Count` / `ODF Image Count` / `ODF OLE Object Count` / `ODF Object Count` |
| frame / sentence / syllable / row / cell | `ODF Frame Count` / `ODF Sentence Count` / `ODF Syllable Count` / `ODF Row Count` / `ODF Cell Count` |

Numeric suffixes resolve case-insensitive collisions. Overflowed counts, unknown properties
and reload links need diagnosed omission. Malformed values fail. Editors can use narrower ranges.

## Editor save settings

Native saves record editor identity (`ApplyUserData=true`) and omit versions
(`SaveVersionOnClose=false`). Opposite settings and omitted version archives need loss
permission. Authored metadata stays independent.

## Template updates

Without a template, `UpdateFromTemplate` accepts either Boolean. With loss permission, the
converter keeps saved styles and omits `meta:template` associations and updates.

## Package thumbnails

A declared `Thumbnails/thumbnail.png` keeps its PNG bytes inside a Word- and
Excel-compatible EMF+ thumbnail. Drawings use a separate PNG part.
`SaveThumbnail=false` uses ordinary native saves. With `true`, regeneration
needs loss permission. Both values retain the saved preview.

## RDF package inventory

Optional `manifest.rdf` (`application/rdf+xml`) accepts `rdf:RDF`/`rdf:Description` inventory.
`pkg:hasPart` links `pkg:Document` to `content.xml` (`odf:ContentFile`) or `styles.xml`
(`odf:StylesFile`). Equivalent prefixes, reordering and repeated triples preserve the graph.
Empty graphs create no metadata.

Linked `sourcePackage` custom XML in `urn:lokad:odsoox:source-package:1` records `statement`
triples (`subject`, `predicate`, `resource`) and maps each original `source` to its `binding`.

| Source identity | Target binding |
| --- | --- |
| Empty document identity | `package` points to the converted package |
| `content.xml` | `officeDocument` follows the package relationship |
| `styles.xml` | `styles` follows the office document's styles relationship |

Standard custom XML properties identify the vocabulary. Calc saves the numbered XLSX item
with its properties. Literal/element metadata, fragments, other resources, base overrides and
other RDF serializations need loss permission. Malformed XML or known resource properties fail.

## Theme palettes

Complete `loext:theme` in `styles.xml` named styles supplies theme names and twelve RGB roles.
Optional colors default to black. Order and hex case are immaterial. Duplicate identities and
malformed colors fail. Incomplete palettes and other theme components need loss permission.
Existing palette bindings and explicit fonts and colors survive.
