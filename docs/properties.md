# Properties and theme palettes

Both converters read optional `meta.xml` and write linked OOXML core, application and custom
property parts. Absent metadata creates no property parts. Conversion preserves saved values;
it does not recompute statistics or invent authors, timestamps or application names.

Core/application mappings include title, subject, description, language, initial creator,
last modifier, creation/modification/print timestamps, revision, keywords, source generator and
whole editing minutes. Character counts with/without whitespace stay distinct. Last-printer
metadata becomes a visible `ODF Printed By` custom string property.

Custom properties preserve names and values as native strings, XML doubles, booleans or
dateTimes, including lexical precision and zones. Date-only/duration values require diagnosed
string fallback. Duplicate names fail; ambiguous case/built-in lookup in Word fields uses
diagnosed cached text. Empty/delimited keywords and repeated singletons need loss permission;
the first singleton survives. Editing duration must fit nonnegative whole native integer minutes.

Saved page, word, paragraph and character counts use application properties, up to 2,147,483,647.
Other ODF counts become visible custom `vt:ui8` integers, from zero through 18,446,744,073,709,551,615:

| ODF statistic | Custom property name |
| --- | --- |
| table / draw / image / ole-object / object | `ODF Table Count` / `ODF Drawing Count` / `ODF Image Count` / `ODF OLE Object Count` / `ODF Object Count` |
| frame / sentence / syllable / row / cell | `ODF Frame Count` / `ODF Sentence Count` / `ODF Syllable Count` / `ODF Row Count` / `ODF Cell Count` |

Generated names receive numeric suffixes to avoid case-insensitive collisions with authored
custom properties. Overflow needs loss permission and omits the affected count without clamping.
Malformed values fail. Unknown properties, templates and reload links have no mapping;
strict conversion fails and lossy conversion warns about omissions. Package preservation does
not certify every editor's timestamp or numeric-property domain.

## Editor save settings

`ApplyUserData=true` uses the native default of recording the editor's identity on save.
`SaveVersionOnClose=false` uses the native default of saving without creating an automatic
in-file version. The opposite values require loss permission. Authored metadata is preserved
independently. Existing version archives require diagnosed omission.

## Template updates

`UpdateFromTemplate` accepts either Boolean for a document with no source template.
A `meta:template` association requires loss permission. The converter retains the saved
styles and omits the association and its future update behavior.

## Package thumbnails

A manifest-declared `Thumbnails/thumbnail.png` keeps its original PNG bytes in the EMF+
bitmap of the native package thumbnail. Word and Excel accept this preview format. A drawing
that uses the preview as an image keeps its own PNG part and binding. In both formats,
`SaveThumbnail=false` uses the native default save behavior. `true` requests preview
regeneration on editor saves and requires loss permission. Either value preserves the
preview already stored in the source package.

## RDF package inventory

Optional `manifest.rdf`, declared as `application/rdf+xml`, supports `rdf:RDF`/`rdf:Description`
inventory statements: the document's `rdf:type pkg:Document`, `content.xml`/`styles.xml` types
`odf:ContentFile`/`odf:StylesFile`, and the document's `pkg:hasPart` references to those files.
Namespace prefixes, statement order and repeated triples do not change the graph. Referenced
source parts must exist. Empty graphs create no target metadata.

Original subjects, predicates and resource values survive as `statement` elements in a linked
OOXML custom XML data part, namespace `urn:lokad:odsoox:source-package:1`, root `sourcePackage`.
Each statement has `subject`, `predicate` and `resource` attributes. `resource` elements pair
original `source` identities with these `binding` roles:

| Source identity | Target binding |
| --- | --- |
| Empty document identity | `package`: the converted package |
| `content.xml` | `officeDocument`: the package's live office-document relationship |
| `styles.xml` | `styles`: the live styles relationship from that office document |

The data store has standard custom-XML properties advertising this vocabulary. These records
preserve source RDF terms and identify their target counterparts; the ODF classes retain their
source meaning. Literal/element metadata, fragments, other resources, base overrides and other
RDF serializations require diagnosed omission. Malformed XML/known resource-property structure
fails in either policy. RDFa and general RDF interpretation remain outside the profile.

## Theme palettes

Both converters preserve a complete `loext:theme` color palette from `styles.xml` named styles.
The theme and palette names and twelve RGB roles map to the live native theme part. An omitted
optional color value means black, matching the producer's default. Color order
and hexadecimal case do not change meaning. Duplicate identities and malformed colors fail;
incomplete palettes and richer theme components require diagnosed loss permission.

This maps the palette, not theme-linked formatting. Explicit source fonts/colors stay explicit.
Native themes require font/effect sections: typefaces remain empty and the unused style matrix
uses simple placeholder-color paint. These sections introduce no source font/effect definitions.
New-object styling and general theme editing/rendering equivalence remain unqualified.
