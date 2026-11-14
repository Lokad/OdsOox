# Document properties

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
Malformed values fail. Unknown properties, templates, reload links and RDF have no mapping;
strict conversion fails and lossy conversion warns about omissions. Package preservation does
not certify every editor's timestamp or numeric-property domain.
