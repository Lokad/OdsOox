# Delivery checks and coverage

The [spreadsheet](spreadsheets.md) and [document](documents.md) profiles define support and
diagnosed exclusions. Exclusion tests verify strict refusal and permitted loss.

## Delivery checks

Follow the [build and verification commands](../README.md#build-and-verify) on Windows and
Linux for .NET 10 and .NET 11. Record each run's source identity, SDK, runtimes, binaries,
packaged docs and package/symbol hashes. Keep failed and interrupted runs separate.

The installed consumer restores the exact package into a fresh directory and cache outside the
checkout. On both frameworks, `tools/PackageConsumer/fixtures.json` defines the expected input,
output and intent sets. Each fixture checks borrowed ownership in seekable and buffered modes.
Matching output lengths and hashes let both modes share schema and semantic checks. Expected
loss fixtures also verify strict refusal and the exact warning in each successful conversion.
CI uploads inputs, source/intent hashes, outputs and receipts from `artifacts/package-consumers/`.

## Tests with distinct responsibilities

| Checks | What they establish |
| --- | --- |
| Runtime/API tests | Values, grammar, styles, scopes, references, native bounds and loss policy |
| Architecture checks | Runtime dependency/build policy, declared types and banned process/network/interop/unsafe API operations |
| Ownership tests | Borrowed streams/budgets, refusal cleanup, cancellation, held I/O and concurrency |
| Semantic fixtures | Original content and live package bindings, including schema-valid mutations of meaning |
| Schema/OPC checks | Target structure and relationships, with separate source ODF validation |
| Installed consumer | Exact package assets and public API work outside the source checkout |
| Reference/render/editor checks | Separately labeled compatibility and behavior evidence |
| Benchmark preflight | Workload correctness before timing |

Run `pwsh -File tools/verify-runtime-policy.ps1 -OutputDirectory <new-directory>` from the checkout
to compile allowed and forbidden runtime examples on both frameworks. CI retains the diagnostics.
The analyzer applies to the runtime build.

The checkout's `tests/fixtures/features/boundaries/README.md` lists the fixtures and their expected
behavior, including supported protection, password-free sections and tracked insertions. Exclusion
controls verify diagnostics and separately check retained content and target validity.

## Interpreting a pass

Conversion preserves supported stored state, including caches. Formula evaluation, filter refresh,
index regeneration and pagination belong to the editor. See the conversion profiles for editing
limits on flattened styles, bound list ancestors and variable occurrences.

Report raw bytes, payload bytes, normalized packages, semantics and editor/rendered behavior
separately. Use editor evidence for dropdowns, edits and rendering. See the
[reference policy](conversion-baseline.md) and [benchmark measurement scope](benchmarks.md).
