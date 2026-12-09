# Lokad.OdsOox

Convert ODS to XLSX and ODT to DOCX on .NET 10 or .NET 11.
Conversion uses only .NET framework libraries. Office and LibreOffice support development comparisons.

| Conversion | API | Format support |
| --- | --- | --- |
| ODS → XLSX | `SpreadsheetConverter.ConvertAsync` | [Spreadsheets](docs/spreadsheets.md) |
| ODT → DOCX | `TextDocumentConverter.ConvertAsync` | [Documents](docs/documents.md) |

[Properties and theme colors](docs/properties.md) apply to both conversions.

## Use the library

Build the local package, then add it from the project that will use the library.
[Build commands](#build-and-verify)

```powershell
dotnet add package Lokad.OdsOox --version 0.1.0-dev --source "<checkout>/artifacts/nuget"
```

Supply a memory budget and diagnostic sink when calling the converter. [Host adapter contract](docs/memory.md#host-adapter-contract)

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
Start seekable streams at position zero. Use a separate, empty destination and discard it after failure or cancellation. Both streams stay open.
[Stream contract and buffering](docs/memory.md#streams-and-outcomes)

### Loss handling

`Strict` rejects unsupported content. `AllowLossy` accepts documented fallbacks with warnings.
Both enforce input validity and format limits.
Some formulas need Microsoft 365 to recalculate. [Formula support](docs/spreadsheets.md#formulas-and-names)

## Build and verify

Install the prerelease .NET 11 SDK `11.0.100-rc.3.26522.148` pinned in `global.json`
and the .NET 10 SDK. In PowerShell, run from the checkout root. Use the full path
to the `dotnet` executable in both examples if you installed the SDK in a private directory.

```powershell
$dotnet = 'dotnet'
& $dotnet restore Lokad.OdsOox.slnx --locked-mode
& $dotnet build Lokad.OdsOox.slnx -c Release --no-restore
& $dotnet test Lokad.OdsOox.slnx -c Release --no-build --no-restore
& $dotnet pack src/Lokad.OdsOox/Lokad.OdsOox.csproj -c Release --no-build --no-restore
./tools/verify-package.ps1 -DotNet $dotnet
```

Packages and symbols go to `artifacts/nuget/`.

See [delivery checks](docs/qualification.md), [reference and fidelity policy](docs/conversion-baseline.md),
[benchmarks](docs/benchmarks.md) and [C# conventions](docs/csharp.md).

Licensed under [MIT](LICENSE.txt).
