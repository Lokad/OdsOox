# Producer corpus

Four untouched Calc/Writer saves from pinned [LibreOffice 26.8.2.2](../reference-pin.json).
The document content is original project-authored material under the [MIT license](../../../LICENSE.txt).
LibreOffice itself is not redistributed. The [authoring recipe](../../../tools/create-producer-corpus.py)
uses the ordinary [save-as API](https://api.libreoffice.org/docs/idl/ref/interfacecom_1_1sun_1_1star_1_1frame_1_1XStorable.html).
Default saves declare ODF 1.4; a separate pair selects ODF 1.3 Extended in the producer.

[corpus.json](corpus.json) pins original ZIP hashes, every entry, producer identity, save options
and read-only producer readback. No metadata, settings, RDF, extensions, thumbnail or default
style is removed. [expectations.json](expectations.json) independently specifies all 13 cells,
three formulas/caches, paragraph text, bold title and authored properties.

## Current acceptance

| Input | Strict | Lossy | Lossy warnings |
| --- | --- | --- | ---: |
| calc-default.ods | Unsupported ODF 1.4 | Unsupported ODF 1.4 | 0 |
| writer-default.odt | Unsupported ODF 1.4 | Unsupported ODF 1.4 | 0 |
| calc-odf13.ods | Unmapped manifest.rdf | Invalid empty-page-properties assumption | 81 |
| writer-odf13.odt | Unmapped manifest.rdf | Outline level 10 exceeds profile | 101 |

**No complete target exists: target schema and content retention are unavailable.** Passing corpus
tests verify these observed rejections and original inputs; they do not establish producer support.
The ODF 1.3 RNG accepts five of eight checked XML parts; the other three retain producer extensions
outside that schema. ODF 1.4 source-schema and editor/visual equality are unqualified.

After a Release build, record both policies without Office installed:

```powershell
dotnet tools/FixtureTool/bin/Release/net11.0/FixtureTool.dll producer tests/fixtures/producer/corpus.json artifacts/producer-study
```

Use a new output directory. `report.json` separates conversion, diagnostics, target validation and
content checks. The command exits 1 while any case is unqualified; failed output files are partial.
Offline tests run on both target frameworks. Regeneration requires the pinned Windows producer's
Python, console executable and MSI; pass their paths and a new output directory to the recipe.
Regenerated timestamps/ZIP hashes may differ. Preserve originals and review replacements explicitly.
