# Lokad.OdsOox

A .NET 10 and .NET 11 library for converting **ODS to XLSX** and **ODT to DOCX**.
Conversion uses only .NET framework libraries. Office and LibreOffice are optional
development reference tools.

## Conversion support

| Conversion | Public API | Support and limits |
| --- | --- | --- |
| ODS → XLSX | `SpreadsheetConverter.ConvertAsync` | [Cells, formulas, filters, validation and charts](docs/spreadsheets.md) |
| ODT → DOCX | `TextDocumentConverter.ConvertAsync` | [Styles, layout, comments, revisions and fields](docs/documents.md) |

Both retain [supported properties and theme colors](docs/properties.md).

## Use the library

### Install from a local checkout

Build and pack the library using the [commands below](#build-and-verify). Then run
this command in the project that will use it, substituting your checkout path.

```powershell
dotnet add package Lokad.OdsOox --version 0.1.0-dev --source "<checkout>/artifacts/nuget"
```

### Convert a file

Pass the input and output streams, conversion options, an `IMemoryBudget`, and an
`IConversionDiagnosticSink`.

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
    await using var output = File.Create(targetPath);

    await SpreadsheetConverter.ConvertAsync(
        input, output,
        new SpreadsheetConversionOptions(UnsupportedContentHandling.Strict),
        memoryBudget, diagnostics, cancellationToken);
}
```

For ODT, pass `TextDocumentConversionOptions` to `TextDocumentConverter.ConvertAsync`.
Use distinct streams and an empty output. Seekable streams must start at position
zero. The converter leaves both streams open. Discard partial output after
failure or cancellation.
[Stream positioning and buffering](docs/memory.md#streams-and-outcomes)

`Strict` rejects unsupported content. `AllowLossy` warns for permitted fallbacks.
Invalid input and format limits can fail in either mode. Formula recalculation
depends on editor support. Some mappings use Microsoft 365 functions in Excel.
[Formula support](docs/spreadsheets.md#formulas-and-names)

## Build and verify

Install the prerelease .NET 11 SDK **`11.0.100-rc.3.26522.148`** pinned in `global.json` and the
.NET 10 SDK for verification. .NET 11 is the primary performance target.
Run these commands from the checkout root.

```powershell
dotnet restore Lokad.OdsOox.slnx --locked-mode
dotnet build Lokad.OdsOox.slnx -c Release --no-restore
dotnet test Lokad.OdsOox.slnx -c Release --no-build --no-restore
dotnet pack src/Lokad.OdsOox/Lokad.OdsOox.csproj -c Release --no-build --no-restore
pwsh -File tools/verify-package.ps1
```

The package and symbols go to `artifacts/nuget/`. Verification checks the packaged
guides, links and matching symbols, then exercises both converters on both frameworks
from an isolated installation.

See [delivery checks](docs/qualification.md), [reference and fidelity policy](docs/conversion-baseline.md),
[benchmarks](docs/benchmarks.md) and [C# conventions](docs/csharp.md).

Licensed under [MIT](LICENSE.txt).
