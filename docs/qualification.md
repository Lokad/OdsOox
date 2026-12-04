# Delivery checks and coverage

See the [spreadsheet](spreadsheets.md) and [document](documents.md) support profiles.

## Delivery checks

Use the [build and verification commands](../README.md#build-and-verify) on Windows and Linux
for .NET 10 and .NET 11. Record source, SDK, runtime, binary, documentation and package/symbol
identities. Keep failed and interrupted runs separate.

Package verification compares the README and Markdown guides byte for byte with the checkout
and checks their links. The consumer installs the same package in a fresh directory and cache
outside the checkout. `tools/PackageConsumer/fixtures.json` defines inputs, outputs and intents
for both frameworks.
Each fixture checks borrowed ownership in seekable and buffered modes. Equal sizes and hashes
let both modes share schema and semantic checks. Loss fixtures verify strict refusal and exact
warnings. Successful runs retain inputs, outputs and receipts in `artifacts/package-consumers/`
for CI upload and remove the temporary build and cache. Failed verification leaves its scratch
directory for diagnosis.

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

The runtime build runs the analyzer. From the checkout, `pwsh -File tools/verify-runtime-policy.ps1 -OutputDirectory <new-directory>`
compiles allowed and forbidden examples on both frameworks. CI retains the diagnostics.
See `tests/fixtures/features/boundaries/README.md` for protection, password-free sections,
tracked insertions and controls that check diagnostics, retained content and target validity.

## Interpreting a pass

Conversion preserves supported stored state, including caches. Editors evaluate formulas, refresh
filters and indexes, and paginate. See the profiles for edit limits on flattened styles, bound list
ancestors and variable occurrences. Report dropdowns, edits and rendering using editor evidence.
See the [reference policy](conversion-baseline.md) and [benchmark measurement scope](benchmarks.md).
