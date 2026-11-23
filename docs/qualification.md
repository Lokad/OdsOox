# Delivery checks and coverage

The [spreadsheet](spreadsheets.md) and [document](documents.md) profiles define supported
conversion behavior and diagnosed exclusions. A passing exclusion test proves failure/loss
handling, not support for the excluded feature.

## Delivery checks

Run the [locked restore, Release build/test, pack and installed-consumer commands](../README.md#build-and-verify)
on both `net10.0` and `net11.0`. Record Windows and Linux results separately. Only the runtime
project produces packages, under `artifacts/nuget/`; keep them local until publication is requested.
The build SDK is the prerelease .NET 11 RC3 pin in `global.json`.

The installed consumer restores the exact package into a fresh directory/cache outside the
checkout and exercises both converters on both frameworks. Record source revision or file manifest,
SDK/runtimes, binaries, package/symbol hashes, packaged documentation and consumer inputs.
A configured CI workflow is distinct from an executed run. Keep failed/interrupted runs separate.

`tools/PackageConsumer/fixtures.json` in the source checkout selects installed inputs, families and
independent intents. Catalog, prepared, copied, exercised and output sets must agree on both
frameworks. Each input is converted directly and through admitted non-seekable buffering; hashes and
lengths must agree, and both modes verify borrowed ownership. Equal bytes share one schema/semantic
check. A catalog entry with an expected loss also checks strict refusal, then verifies the exact
warning in both successful conversions. The development tool checks exact loaded package
assets, target schemas and shared semantic expectations. Source/intent hashes, inputs, outputs and
receipts remain under `artifacts/package-consumers/`, including failed runs. CI uploads this evidence.

## Tests with distinct responsibilities

| Checks | What they establish |
| --- | --- |
| Runtime/API tests | Values, grammar, styles, scopes, references, native bounds and loss policy |
| Architecture checks | Runtime dependency/build policy, declared types and banned process/network/interop/unsafe API operations |
| Ownership tests | Borrowed streams/budgets, refusal cleanup, cancellation, held I/O and concurrency |
| Semantic fixtures | Original content and live package bindings; schema-valid mutations expose incorrect meaning |
| Schema/OPC checks | Target structure and internal relationships; source ODF validity is checked separately |
| Installed consumer | Exact package assets and public API work outside the source checkout |
| Reference/render/editor checks | Separately labeled compatibility and behavior evidence |
| Benchmark preflight | Workloads are correct before timing; timing is not a CI pass/fail threshold |

In the source checkout, run `pwsh -File tools/verify-runtime-policy.ps1 -OutputDirectory <new-directory>`
to check forbidden compilation examples and accepted managed code on both frameworks. CI retains
the compiler diagnostics. The analyzer is private to the runtime build; development tools are excluded.

The original MIT fixtures in `tests/fixtures/features/boundaries/` include admitted sheet/cell
protection and strict rejection/lossy warnings for unqualified drawing defaults/anchors, charts/objects, external formulas and
early-1900 date-validation bounds, and document protected/linked sections, user/database fields and equations.
The original tracked-insertion input is a positive history control. Boundary cases also check
retained surrounding content and target validity. Loss of an
unsupported subtree’s cached text remains actual content loss.

## Interpreting a pass

Conversion preserves supported stored state. It does not recalculate formulas/filters, fetch
external data, regenerate indexes or paginate. Flattened styles, bound list ancestors and
converted variable occurrences have editing limits described in the profiles.

Report raw bytes, payload bytes, normalized packages, semantics and visual/editor behavior
separately under the [reference policy](conversion-baseline.md). The metadata allowlist is empty.
Native XML and in-memory validity probes do not certify Excel dropdown UI, future editing,
paste/delete behavior or pixel equality. See [benchmarks](benchmarks.md) for measurement scope.
