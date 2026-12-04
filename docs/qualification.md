# Delivery checks and coverage

See the [spreadsheet](spreadsheets.md) and [document](documents.md) support profiles.

## Delivery checks

Run the [delivery commands](../README.md#build-and-verify) on Windows and Linux for .NET 10 and
.NET 11. Record source, SDK, runtime, binary, documentation and package identities, including
symbols. Retain failed and interrupted runs separately.

Package verification checks the packaged guides' bytes and links, then installs the package in
a fresh directory and cache outside the checkout. `tools/PackageConsumer/fixtures.json` defines
inputs, outputs and intents for both frameworks. Fixtures check borrowed ownership with seekable
and buffered streams. Equal output sizes and hashes let the modes share schema and semantic
checks. Loss fixtures verify strict refusal and exact warnings. Success keeps inputs, outputs and
receipts for CI in `artifacts/package-consumers/` and removes the temporary build and cache.
Failure keeps scratch for diagnosis.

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

The runtime build runs the analyzer. `pwsh -File tools/verify-runtime-policy.ps1 -OutputDirectory <new-directory>`
compiles allowed and forbidden examples on both frameworks and produces diagnostics for CI.
`tests/fixtures/features/boundaries/README.md` covers protection, password-free sections and
tracked insertions with diagnostic, content and target-validity checks.

## Interpreting a pass

Conversion preserves supported stored state and caches. Editor evidence covers recalculation,
refresh, pagination, dropdowns and edits. The profiles document the edit limits for flattened
styles, bound list ancestors and variable occurrences.
See the [reference policy](conversion-baseline.md) and [benchmark measurement scope](benchmarks.md).
