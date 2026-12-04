# Lokad.OdsOox

A managed library for **ODS → XLSX** and **ODT → DOCX** on .NET 10 and .NET 11.
It uses only .NET framework libraries and runs without Office or LibreOffice.

## Conversion support

| Conversion | Public API | Support and limits |
| --- | --- | --- |
| ODS → XLSX | `SpreadsheetConverter.ConvertAsync` | [Cells, formulas, filters, validation and charts](docs/spreadsheets.md) |
| ODT → DOCX | `TextDocumentConverter.ConvertAsync` | [Styles, layout, comments, revisions and fields](docs/documents.md) |

Both retain [supported properties and theme colors](docs/properties.md).

## Use the library

After [building and packing](#build-and-verify), run this in the consuming project directory.

```powershell
dotnet add package Lokad.OdsOox --version 0.1.0-dev --source "<checkout>/artifacts/nuget"
```

Pass your `IMemoryBudget`, `IConversionDiagnosticSink` and cancellation token to either converter.
See the [stream and memory contract](docs/memory.md) for adapter requirements.

```csharp
using Lokad.OdsOox;

await using var input = File.OpenRead("report.ods");
await using var output = File.Create("report.xlsx");

await SpreadsheetConverter.ConvertAsync(
    input, output,
    new SpreadsheetConversionOptions(UnsupportedContentHandling.Strict),
    memoryBudget, diagnostics, cancellationToken);
```

For ODT, pass `TextDocumentConversionOptions` to `TextDocumentConverter.ConvertAsync`.
Use separate streams and an empty output. The converter leaves both open. Discard partial output
after failure or cancellation. [Stream positioning and buffering](docs/memory.md#streams-and-outcomes)

`Strict` rejects unsupported content. `AllowLossy` reports fallbacks as warnings. Invalid input
and format limits can fail in either mode. The editor recalculates supported
[formulas](docs/spreadsheets.md#formulas-and-names), some of which require Microsoft 365.

## Build and verify

Install the prerelease .NET 11 SDK **`11.0.100-rc.3.26522.148`** pinned in `global.json` and the
.NET 10 SDK for verification. .NET 11 is the primary performance target.

```powershell
dotnet restore Lokad.OdsOox.slnx --locked-mode
dotnet build Lokad.OdsOox.slnx -c Release --no-restore
dotnet test Lokad.OdsOox.slnx -c Release --no-build --no-restore
dotnet pack src/Lokad.OdsOox/Lokad.OdsOox.csproj -c Release --no-build --no-restore
pwsh -File tools/verify-package.ps1
```

The package goes to `artifacts/nuget/`. Verification installs it outside the checkout and runs
both converters on .NET 10 and .NET 11.

See [delivery checks](docs/qualification.md), [reference and fidelity policy](docs/conversion-baseline.md),
[benchmarks](docs/benchmarks.md) and [C# conventions](docs/csharp.md).

Licensed under [MIT](LICENSE.txt).
