# Lokad.OdsOox

A managed .NET 10 and .NET 11 library for converting OpenDocument files to Office Open XML.
It uses only .NET framework libraries. Office and LibreOffice are optional development references.

| Conversion | API | Format support |
| --- | --- | --- |
| ODS → XLSX | `SpreadsheetConverter.ConvertAsync` | [Spreadsheets](docs/spreadsheets.md) |
| ODT → DOCX | `TextDocumentConverter.ConvertAsync` | [Documents](docs/documents.md) |

[Properties and theme colors](docs/properties.md) apply to both conversions.

## Use the library

[Build the local NuGet package](#build-and-verify), then install it in your project.

```powershell
dotnet add package Lokad.OdsOox --version 0.1.0-dev --source "<checkout>/artifacts/nuget"
```

Pass your application's memory budget and diagnostic sink. [Host adapter contract](docs/memory.md#host-adapter-contract)

```csharp
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Lokad.OdsOox;

static async Task ConvertSpreadsheetAsync(
    string sourcePath, string targetPath,
    IMemoryBudget memoryBudget, IConversionDiagnosticSink diagnostics,
    CancellationToken cancellationToken)
{
    await using var input = File.OpenRead(sourcePath);
    await using var output = File.Open(targetPath, FileMode.CreateNew, FileAccess.Write);

    await SpreadsheetConverter.ConvertAsync(
        input, output,
        new SpreadsheetConversionOptions(UnsupportedContentHandling.Strict),
        memoryBudget, diagnostics, cancellationToken);
}
```

For ODT, call `TextDocumentConverter.ConvertAsync` with `TextDocumentConversionOptions`.
Use distinct streams, an empty destination and position zero for seekable streams. Both streams stay open.
Discard partial output after failure or cancellation. [Stream positioning and buffering](docs/memory.md#streams-and-outcomes)

### Loss handling

- `Strict` rejects unsupported content.
- `AllowLossy` permits documented fallbacks and reports warnings.

Both policies still enforce input validity and format limits. Some formulas need Microsoft 365
to recalculate. [Formula support](docs/spreadsheets.md#formulas-and-names)

## Build and verify

Install the prerelease .NET 11 SDK `11.0.100-rc.3.26522.148` pinned in `global.json`
and the .NET 10 SDK. Run from the checkout root.

```powershell
dotnet restore Lokad.OdsOox.slnx --locked-mode
dotnet build Lokad.OdsOox.slnx -c Release --no-restore
dotnet test Lokad.OdsOox.slnx -c Release --no-build --no-restore
dotnet pack src/Lokad.OdsOox/Lokad.OdsOox.csproj -c Release --no-build --no-restore
pwsh -File tools/verify-package.ps1
```

Packages and symbols go to `artifacts/nuget/`.

See [delivery checks](docs/qualification.md), [reference and fidelity policy](docs/conversion-baseline.md),
[benchmarks](docs/benchmarks.md) and [C# conventions](docs/csharp.md).

Licensed under [MIT](LICENSE.txt).
