# Lokad.OdsOox

A safe managed .NET library for converting OpenDocument spreadsheets to Excel workbooks
(ODS → XLSX) and OpenDocument text documents to Word documents (ODT → DOCX).

**Status: initial ODS → XLSX and ODT → DOCX converters.** The spreadsheet path
converts typed-cell spreadsheets including dates, durations, currency and percentages,
basic number/cell styles and rich strings, physical row/column sizes,
rectangular merges, hidden rows/columns, print titles/areas, paper geometry and scaling,
workbook/worksheet views and frozen panes, printed header/footer regions and page variants,
original PNG/JPEG media with native picture anchors and mirrors, cell notes with authors and rich text,
literal/live-source validation rules and lists, database filters, conditional cell styles, hyperlinks, and a
documented subset of formulas and scoped names, including 2D relative named references,
through a governed stream API. Read the explicit
[spreadsheet support profile and ownership contract](docs/spreadsheets.md) before using it.
The text-document path preserves paragraphs, Unicode text, explicit whitespace and basic
paragraph/character formatting with style inheritance and native numbered/bulleted lists,
including nesting, restarts and continuation, plus tables with rectangular merges, repeats,
nested content and basic cell formatting, native hyperlinks, point/range bookmarks and embedded
PNG/JPEG pictures with native placements, outline headings, heading numbering, explicit page
geometry and master assignments, section columns, page/column breaks, and native headers/footers
with ordinary, left-page and first-page variants, plus native footnotes/endnotes with custom
citation marks and rich note bodies, live/locked page fields and native bookmark/note
cross-references, live/locked date/time fields with scoped pictures and locales, and native
core/custom document properties with bound metadata fields, literal string variables, static
user variables and basic sequences with native references, plus heading-based tables of contents.
Read its
[document support profile](docs/documents.md): broader document layout and semantics remain open;
unimplemented features fail in strict mode. Development tests
include an authored ODF corpus, pinned frozen reference outputs, independent content checks
and fail-sensitive package comparisons. The [reference findings](tests/fixtures/REFERENCE.md)
are reported separately from converter support.
The [qualification and declared limits](docs/qualification.md) connect those profiles to required
delivery checks, explicit exclusion fixtures and the separate byte/content/visual evidence levels.

The runtime uses only .NET framework libraries, with stream-based input/output,
cooperative cancellation, caller-supplied memory admission and explicit conversion-loss
diagnostics. Reference office software is development tooling only.

## Build and local package

Install the SDK pinned in global.json (currently prerelease .NET 11 RC3) and the .NET 10 SDK.
The latter supplies the .NET 10 runtime and targeting packs used by the isolated local-feed
package consumer. A runtime-only installation is insufficient for that development check.
The library targets both net11.0 and net10.0.

~~~powershell
dotnet restore Lokad.OdsOox.slnx --locked-mode
dotnet build Lokad.OdsOox.slnx -c Release --no-restore
dotnet test Lokad.OdsOox.slnx -c Release --no-build --no-restore
dotnet pack src/Lokad.OdsOox/Lokad.OdsOox.csproj -c Release --no-build --no-restore
pwsh -File tools/verify-package.ps1
~~~

Packages and symbols are written to artifacts/nuget/. The consumer check restores the exact
local package into a fresh directory/cache outside the checkout and runs on both frameworks.
It also converts schema-valid typed, multiline, date, numeric, formula, hyperlink, print, view, header/footer, picture, comment and validation ODS inputs
and paragraph/list/table/navigation ODT inputs through the installed package. Packages remain
local development artifacts; the declared profile is limited and reference byte parity is pending.

See [C# conventions](docs/csharp.md), [memory ownership](docs/memory.md) and
[conversion reference policy](docs/conversion-baseline.md). The package embeds a 128×128 PNG
icon with its editable SVG source in the repository. Licensed under MIT.

The development-only [benchmark harness](docs/benchmarks.md) generates and verifies representative
conversion workloads before timing. It reports allocations, live admission estimates and process
memory separately; shared-machine observations do not establish a stable performance comparison.
