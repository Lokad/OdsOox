# Conversion fixtures

The eight tiny inputs in `input/` are original project-authored documents under the repository's
MIT license. Their complete source markup is in `authored/`; no office software or converter
generated the expected source content. `expectations.json` records independent content and
formatting intent, including blanks versus empty strings and cached formula values.

The roots declare ODF 1.3. The later [source schema findings](SOURCE-SCHEMA.md) identify
omitted required table structures in the six historical ODS inputs and provide schema-valid
supplementary variants. The original frozen inputs and study remain unchanged.
The development reference uses the transitional XLSX and DOCX export
filters documented in [the baseline policy](../../docs/conversion-baseline.md). These inputs
define tests, not a claim that the runtime converter supports their features.

Build `tools/FixtureTool` in Release, then regenerate an input with:

~~~powershell
dotnet run --project tools/FixtureTool -c Release -f net11.0 --no-build -- create tests/fixtures/authored/typed.ods.xml tests/fixtures/input/typed.ods
~~~

The tool writes fixed ZIP timestamps and an ODF manifest. `compare <left> <right>` reports raw
archive equality separately from exact uncompressed parts, including first differing offsets
and hashes. It reports ZIP entry order, timestamps, flags, compression method and payload hash,
extra fields, comments and packaging overhead. The tiny-corpus envelope reader requires ZIP32.
The versioned metadata allowlist is initially empty; there are no representation exceptions.
`validate <xlsx|docx>` checks internal OPC targets and identities plus Open XML SDK schemas.
That SDK is development-only and is never a runtime dependency of Lokad.OdsOox.

The [frozen reference study](REFERENCE.md) records the pinned LibreOffice distribution,
three runs per input, raw outputs/hashes, schema and semantic findings, and two rendered
source/target cases. `corpus.json` distinguishes their coverage counts. Two fixtures retain
explicit reference findings; these are not accepted converter losses. Offline tests run
without LibreOffice. Use `tools/run-reference.ps1` for a separate live study.

[producer/](producer/README.md) contains untouched native Calc/Writer saves with independent
content intent and explicit acceptance failures. These complement the hand-authored inputs;
their tests preserve the original packages rather than removing producer defaults to fit the profile.
