# Producer corpus

Four untouched Calc/Writer saves from pinned [LibreOffice 26.8.2.2](../reference-pin.json).
The [authoring recipe](../../../tools/create-producer-corpus.py) uses the ordinary save-as API;
default saves declare ODF 1.4, and a separate pair selects ODF 1.3 Extended. The original document
content is [MIT licensed](../../../LICENSE.txt); LibreOffice itself is not redistributed.

[corpus.json](corpus.json) pins the ZIP and entry hashes, producer identity, save options and
read-only readback. No settings, RDF, extensions, thumbnails or unused styles are removed.
[expectations.json](expectations.json) independently checks all 13 cells, three formulas/caches,
Writer paragraphs, automatic text color, fonts/languages, mapped settings and authored properties.

## Current acceptance

Strict conversion stops at an unmapped setting for all four inputs. Lossy conversion passes
the declared target schema and content checks. The generated `report.json` lists omitted
settings, style and layout properties, and Writer’s unsupported outline definition. Each
skipped settings key or outer registry receives its own diagnostic.

The [spreadsheet](../../../docs/spreadsheets.md) and [document](../../../docs/documents.md)
profiles describe supported features and fidelity limits.

For each ODF version, published RNG validation accepts five of eight document XML parts and both
manifests. The other three parts retain producer extensions outside the schema; see the
[source-schema audit](../SOURCE-SCHEMA.md). Source and target validity are separate evidence.

## Run the checks

After a Release build, use a new output directory:

```powershell
dotnet tools/FixtureTool/bin/Release/net11.0/FixtureTool.dll producer tests/fixtures/producer/corpus.json artifacts/producer-study
```

`report.json` separates conversion, diagnostics, target validation and content checks. The command
exits 1 while any attempt is unqualified; failed outputs are partial. Offline tests run on both
frameworks. Regeneration requires the pinned Windows producer's Python, console executable and MSI.
Regenerated timestamps/ZIP hashes can differ; preserve originals and review replacements explicitly.
