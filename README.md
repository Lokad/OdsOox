# Lokad.OdsOox

A .NET 10 and .NET 11 library for converting **ODS to XLSX** and **ODT to DOCX**.
Conversion uses .NET framework libraries and runs without Office or LibreOffice.

## Conversion support

- **Spreadsheets** retain typed cells, formulas, formatting, filters, validation, print settings,
  drawings and editable charts within the [spreadsheet profile](docs/spreadsheets.md).
- **Documents** retain styled text, page layout, drawings, tracked changes, comments, fields and
  tables of contents within the [document profile](docs/documents.md).

Both conversions support [document properties and theme colors](docs/properties.md).

## Use the library

Build the package as shown below, then add it from the checkout's local NuGet feed in your project.

```powershell
dotnet add package Lokad.OdsOox --version 0.1.0-dev --source "<checkout>/artifacts/nuget"
```

Both converters borrow your `IMemoryBudget` and `IConversionDiagnosticSink` and accept a
cancellation token. See the [stream and memory contract](docs/memory.md) for adapter requirements.

```csharp
using Lokad.OdsOox;

await using var input = File.OpenRead("report.ods");
await using var output = File.Create("report.xlsx");

await SpreadsheetConverter.ConvertAsync(
    input, output,
    new SpreadsheetConversionOptions(UnsupportedContentHandling.Strict),
    memoryBudget, diagnostics, cancellationToken);
```

For ODT to DOCX, use `TextDocumentConverter.ConvertAsync` with `TextDocumentConversionOptions`.

Use separate streams and an empty output. Both stay open. Discard partial output after failure or
cancellation. See [stream positioning and buffering](docs/memory.md#streams-and-outcomes).

`Strict` rejects unsupported content. `AllowLossy` permits documented fallbacks with warnings.
Invalid input and format limits can still fail. Supported [formulas](docs/spreadsheets.md#formulas-and-names)
recalculate in the editor. Some translations require Microsoft 365 functions.

## Build and verify

Install the **prerelease .NET 11 RC3 SDK `11.0.100-rc.3.26522.148`** pinned in `global.json`
and the .NET 10 SDK for package verification. .NET 11 is the primary performance target.

```powershell
dotnet restore Lokad.OdsOox.slnx --locked-mode
dotnet build Lokad.OdsOox.slnx -c Release --no-restore
dotnet test Lokad.OdsOox.slnx -c Release --no-build --no-restore
dotnet pack src/Lokad.OdsOox/Lokad.OdsOox.csproj -c Release --no-build --no-restore
pwsh -File tools/verify-package.ps1
```

`dotnet pack` writes to `artifacts/nuget/`. Package verification installs the local NuGet package
outside the checkout and exercises both converters on .NET 10 and .NET 11.

See [delivery checks](docs/qualification.md), [reference and fidelity policy](docs/conversion-baseline.md),
[benchmarks](docs/benchmarks.md) and [C# conventions](docs/csharp.md).

Licensed under [MIT](LICENSE.txt).
