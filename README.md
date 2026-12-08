# Lokad.OdsOox

A managed library for **ODS → XLSX** and **ODT → DOCX** on .NET 10 and .NET 11.
It uses only .NET framework libraries. Office and LibreOffice are optional
reference tools for development.

- **ODS → XLSX** uses `SpreadsheetConverter.ConvertAsync`. [Spreadsheet support](docs/spreadsheets.md)
- **ODT → DOCX** uses `TextDocumentConverter.ConvertAsync`. [Document support](docs/documents.md)
- Both preserve [supported properties and theme colors](docs/properties.md).

## Use the library

[Build and pack the library](#build-and-verify), then add the local package from
your consuming project.

```powershell
dotnet add package Lokad.OdsOox --version 0.1.0-dev --source "<checkout>/artifacts/nuget"
```

Pass the source and destination streams, conversion options, your memory budget
and diagnostic sink, and a cancellation token. [Host adapter contract](docs/memory.md#host-adapter-contract)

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
Use distinct streams, an empty destination, and position zero for seekable streams.
Both streams stay open. Discard partial output after a failure or cancellation.
[Stream positioning and buffering](docs/memory.md#streams-and-outcomes)

### Loss handling

`Strict` rejects unsupported content. `AllowLossy` reports permitted fallbacks.
Invalid input and format limits can fail in either mode. Some converted formulas
need Microsoft 365 to recalculate. [Formula support](docs/spreadsheets.md#formulas-and-names)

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

Packages and symbols go to `artifacts/nuget/`. Verification checks the guides and
symbols and runs both converters on both frameworks from an isolated installation.

See [delivery checks](docs/qualification.md), [reference and fidelity policy](docs/conversion-baseline.md),
[benchmarks](docs/benchmarks.md) and [C# conventions](docs/csharp.md).

Licensed under [MIT](LICENSE.txt).
