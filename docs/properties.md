# Properties and theme palettes

Both converters map saved `meta.xml` values to linked OOXML core, application and custom
properties. Absent metadata creates no property parts.

Core and application properties include title, subject, description, language, initial creator,
last modifier, creation/modification/print timestamps, revision, keywords and source generator.
Editing minutes must be nonnegative whole numbers in the native integer range. The last printer
becomes the custom string `ODF Printed By`.

Custom names and values retain strings, XML doubles, booleans and dateTimes, including
precision and zones. Date-only and duration values use a diagnosed string fallback.
Duplicate names fail. Ambiguous case or built-in property lookup in Word fields uses
diagnosed cached text. Empty or delimited keywords and repeated singletons require loss
permission. The first singleton survives.

Page, word, paragraph and character counts use application properties, up to 2,147,483,647.
Character counts distinguish whether whitespace is included. Other counts use custom
`vt:ui8` properties ranging from zero through 18,446,744,073,709,551,615.

| ODF statistic | Custom property name |
| --- | --- |
| table / draw / image / ole-object / object | `ODF Table Count` / `ODF Drawing Count` / `ODF Image Count` / `ODF OLE Object Count` / `ODF Object Count` |
| frame / sentence / syllable / row / cell | `ODF Frame Count` / `ODF Sentence Count` / `ODF Syllable Count` / `ODF Row Count` / `ODF Cell Count` |

Numeric suffixes avoid case-insensitive name collisions. Overflowed counts, unknown properties,
templates and reload links require diagnosed omission. Malformed values fail. Editors can
impose their own property ranges.

## Editor save settings

`ApplyUserData=true` records the editor's identity on save by native default.
`SaveVersionOnClose=false` uses unversioned native saves. Reversing either setting or omitting
an existing version archive requires loss permission. Authored metadata stays independent.

## Template updates

`UpdateFromTemplate` accepts either Boolean when the source has no template.
With loss permission, conversion retains saved styles and omits a `meta:template`
association and its future updates.

## Package thumbnails

A declared `Thumbnails/thumbnail.png` keeps its original PNG bytes in the native EMF+
thumbnail accepted by Word and Excel. A drawing bound to the preview keeps a separate
PNG part. `SaveThumbnail=false` uses ordinary native saves. `true` requires loss
permission for preview regeneration. Either value retains the saved preview.

## RDF package inventory

Optional `manifest.rdf` with media type `application/rdf+xml` supports
`rdf:RDF`/`rdf:Description` inventory statements. The document may have type
`pkg:Document`, `content.xml` and `styles.xml` may have types `odf:ContentFile`
and `odf:StylesFile`, and the document may link to them with `pkg:hasPart`.
All referenced parts must exist. Prefixes, order and repeated triples leave the graph
unchanged. Empty graphs create no metadata.

The linked OOXML custom XML part has root `sourcePackage` in
`urn:lokad:odsoox:source-package:1`. Its `statement` elements preserve the original
`subject`, `predicate` and `resource` attributes. Its `resource` elements pair
original `source` identities with the following `binding` roles.

| Source identity | Target binding |
| --- | --- |
| Empty document identity | `package` points to the converted package |
| `content.xml` | `officeDocument` follows the package relationship |
| `styles.xml` | `styles` follows the office document's styles relationship |

Standard custom XML properties identify the vocabulary. XLSX uses the numbered item and
properties pair that Calc retains when saving. Literal or element metadata, fragments,
other resources, base overrides and other RDF serializations require diagnosed omission.
Malformed XML and malformed known resource properties fail under either policy. The inventory
profile excludes RDFa and general RDF interpretation.

## Theme palettes

Both converters map the names and twelve RGB roles from a complete `loext:theme` palette in
`styles.xml` named styles to the live theme part. Omitted optional colors use black.
Order and hexadecimal case leave colors unchanged. Duplicate identities and malformed colors
fail. Incomplete palettes and richer theme components require loss permission.

Explicit source fonts and colors stay explicit. The required font and effect sections use
empty typefaces and a placeholder-color style matrix. New-object styling and general theme
editing remain outside the profile.
