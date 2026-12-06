# Producer corpus

Four untouched Calc and Writer saves from pinned [LibreOffice 26.8.2.2](../reference-pin.json).
The [authoring recipe](../../../tools/create-producer-corpus.py) uses the ordinary save-as API
for one ODF 1.4 pair and one ODF 1.3 Extended pair. The [MIT license](../../../LICENSE.txt)
covers the documents. The pinned producer is an external prerequisite.

[corpus.json](corpus.json) pins ZIP and entry hashes, producer identity, save options and read-only readback
for sources retaining settings, RDF, extensions, thumbnails and unused styles.
[expectations.json](expectations.json) independently checks all 13 cells, three formulas/caches,
Writer paragraphs, automatic text color, fonts/languages, mapped settings and authored properties.

## Current acceptance

All four inputs stop at an unmapped setting in strict mode and pass target schema and content
checks in lossy mode. Each skipped settings key or outer registry has its own diagnostic.

The [spreadsheet](../../../docs/spreadsheets.md) and [document](../../../docs/documents.md)
profiles describe supported features and fidelity limits.

Published RNG validation accepts five of eight source XML parts and both manifests for each
ODF version. Three parts retain producer extensions outside the schema.
[Source-schema audit](../SOURCE-SCHEMA.md)

## Run the checks

Run after a Release build with a new output directory.

```powershell
dotnet tools/FixtureTool/bin/Release/net11.0/FixtureTool.dll producer tests/fixtures/producer/corpus.json artifacts/producer-study
```

`report.json` records conversion, target validation, content checks and diagnostics for omitted
settings, style and layout properties and Writer’s unsupported outline. Exit 1 means an attempt
is unqualified. Failed outputs are partial. Offline tests cover both .NET targets.

Regenerate with the pinned Windows producer's Python, console executable and MSI. Timestamps
and ZIP hashes can differ. Preserve originals and review replacements explicitly.
