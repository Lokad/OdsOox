# Producer corpus

Four untouched Calc/Writer saves from pinned [LibreOffice 26.8.2.2](../reference-pin.json).
The document content is original project-authored material under the [MIT license](../../../LICENSE.txt).
LibreOffice itself is not redistributed. The [authoring recipe](../../../tools/create-producer-corpus.py)
uses the ordinary [save-as API](https://api.libreoffice.org/docs/idl/ref/interfacecom_1_1sun_1_1star_1_1frame_1_1XStorable.html).
Default saves declare ODF 1.4; a separate pair selects ODF 1.3 Extended in the producer.

[corpus.json](corpus.json) pins original ZIP hashes, every entry, producer identity, save options
and read-only producer readback. No metadata, settings, RDF, extensions, thumbnail or default
style is removed. [expectations.json](expectations.json) independently specifies all 13 cells,
three formulas/caches, calculation/display policies, paragraph text, bold title, three language slots, six Writer settings
and authored properties.

## Current acceptance

| Input | Strict | Lossy | Lossy warnings |
| --- | --- | --- | ---: |
| calc-default.ods | Unmapped settings | Complete; target/declared content checks pass | 97 |
| writer-default.odt | Unmapped settings | Complete; target/declared content checks pass | 67 |
| calc-odf13.ods | Unmapped settings | Complete; target/declared content checks pass | 97 |
| writer-odf13.odt | Unmapped settings | Complete; target/declared content checks pass | 67 |

All four lossy targets retain the declared cells/formulas, paragraphs, bold title and authored
properties and pass target validation. Their warnings report omitted settings, style/layout
properties and the unsupported outline definition; this is bounded content retention, not full fidelity.
Calc's automatic calculation and five document display defaults have native mappings. Writer retains
its print view, read-only recommendation and four mapped compatibility flags; other settings remain
diagnosed exclusions. Native fonts also retain supported family hints and DOCX pitch; system-family
selection and spreadsheet pitch remain diagnosed exclusions. Writer text retains Latin `en-US`,
East Asian `zh-CN` and complex-script `hi-IN` language metadata.
Its font selections retain Times New Roman, NSimSun and Lucida Sans in those respective slots,
with the declared 12 pt complex-script size and 10.5 pt East Asian text. Other unmapped text effects
still require diagnosed loss; native script segmentation does not preserve future typing behavior.
The declared paired two-line widow/orphan limits map to native paragraph widow control.
Explicit contextual-spacing resets retain ordinary paragraph margins.
The declared 115% paragraph style retains a proportional native rule.
Horizontal paragraph direction retains an explicit native LTR flag.
The five original RDF inventory statements survive in linked source metadata with live native
document/styles bindings. Broader RDF remains outside the [supported profile](../../../docs/properties.md#rdf-package-inventory).
Strict acceptance remains zero. Each version's published RNG accepts five of eight document XML
parts and both manifests; the other three parts retain producer extensions outside the schema.
ODF 1.4 uses the existing conversion profile, including explicit schema error scalars. Ambiguous
error encodings and richer layout/list features remain exclusions. Editor/visual equality is unqualified.

After a Release build, record both policies without Office installed:

```powershell
dotnet tools/FixtureTool/bin/Release/net11.0/FixtureTool.dll producer tests/fixtures/producer/corpus.json artifacts/producer-study
```

Use a new output directory. `report.json` separates conversion, diagnostics, target validation and
content checks. The command exits 1 while any case is unqualified; failed output files are partial.
Offline tests run on both target frameworks. Regeneration requires the pinned Windows producer's
Python, console executable and MSI; pass their paths and a new output directory to the recipe.
Regenerated timestamps/ZIP hashes may differ. Preserve originals and review replacements explicitly.
