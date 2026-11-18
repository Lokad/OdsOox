# Lokad.OdsOox

A managed .NET library that converts **ODS spreadsheets to XLSX** and **ODT text documents
to DOCX**. It runs without Office or LibreOffice and uses only .NET framework libraries.

The library targets .NET 10 and .NET 11. It is a development package with an explicit,
limited support profile; it does not promise universal Office compatibility or visual parity.

| Conversion | Supported content | Detailed limits |
| --- | --- | --- |
| ODS → XLSX | Typed cells, styles, formulas and names, merges, print/view settings, protection, pictures, shapes, drawing groups, text boxes, editable charts, notes, validation, filters and properties | [Spreadsheet profile](docs/spreadsheets.md) |
| ODT → DOCX | Styled text, embedded fonts, document structure, pictures, editable shapes, groups and text frames, notes, comments, tracked insertions/deletions, fields, properties and tables of contents | [Document profile](docs/documents.md) |

Both families preserve [document properties and complete theme color palettes](docs/properties.md).

## Use the library

Supply a host implementation of `IMemoryBudget` and an `IConversionDiagnosticSink`.
The [memory contract](docs/memory.md) explains admission, ownership and failure handling.
There is no built-in host governor or default unbounded budget.

```csharp
using Lokad.OdsOox;

await using var input = File.OpenRead("report.ods");
await using var output = File.Create("report.xlsx");

await SpreadsheetConverter.ConvertAsync(
    input, output,
    new SpreadsheetConversionOptions(UnsupportedContentHandling.Strict),
    memoryBudget, diagnostics, cancellationToken);
```

For text documents, call `TextDocumentConverter.ConvertAsync` with
`TextDocumentConversionOptions` and ODT/DOCX streams; the other arguments have the same contracts.

Input must be readable and start at the document beginning; seekable input must be positioned at
zero. To buffer non-seekable input under the borrowed budget, pass `NonSeekableInputHandling.Buffer`
as the options constructor's second argument. The default is `Reject`; seekable input stays direct.
Output must be writable and initially empty; non-seekable output is supported. Both streams remain
open. Completion includes ZIP finalization and flushing. Discard partial output after failure or cancellation.

`Strict` fails on unsupported content. `AllowLossy` permits documented omissions and reports
warnings to the sink. Some unsupported ODT elements lose their entire subtree, including cached
text. Invalid input, unsupported scalar domains and format limits can still fail in lossy mode.
The converter preserves stored values and caches; it does not evaluate formulas, paginate,
fetch external resources or execute macros.
Some translated formulas require newer spreadsheet consumers; active wildcard matching requires
Microsoft 365. See the [formula profile](docs/spreadsheets.md#formulas-and-names).

## Build and verify

Use the SDK pinned in `global.json`: **11.0.100-rc.3.26522.148, a prerelease .NET 11 RC3 SDK**.
Install the .NET 10 SDK too: the isolated package consumer needs its targeting packs as well as
its runtime. .NET 11 is the primary performance target.

```powershell
dotnet restore Lokad.OdsOox.slnx --locked-mode
dotnet build Lokad.OdsOox.slnx -c Release --no-restore
dotnet test Lokad.OdsOox.slnx -c Release --no-build --no-restore
dotnet pack src/Lokad.OdsOox/Lokad.OdsOox.csproj -c Release --no-build --no-restore
pwsh -File tools/verify-package.ps1
```

Only the runtime library produces NuGet packages, under `artifacts/nuget/`. Packages remain local
until publication is explicitly requested. The consumer check restores the exact package outside
the checkout and exercises both converters on both frameworks.

See [delivery checks](docs/qualification.md), [reference and fidelity policy](docs/conversion-baseline.md),
[benchmarks](docs/benchmarks.md) and [C# conventions](docs/csharp.md). Reference converters,
schema validators and benchmark dependencies are development tools only.

Licensed under [MIT](LICENSE.txt).
