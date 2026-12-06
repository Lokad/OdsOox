# Delivery checks and coverage

See the [spreadsheet](spreadsheets.md) and [document](documents.md) support profiles.

## Delivery checks

Run the [delivery commands](../README.md#build-and-verify) on Windows and Linux for .NET 10 and
.NET 11. Record source, SDK, runtime, binary, documentation and package identities, including
symbols. Retain failed and interrupted runs separately.

Package verification checks guide bytes and links and matches both portable PDBs to their
assembled DLLs. It installs into a fresh directory and cache outside the checkout.
`tools/PackageConsumer/fixtures.json` defines inputs, outputs and
intents for both frameworks. Fixtures check borrowed ownership with seekable and buffered
streams. Matching output sizes and hashes permit shared schema and semantic checks. Loss
fixtures verify strict refusal and exact warnings. Success keeps inputs, outputs and receipts
in `artifacts/package-consumers/` for CI and removes the temporary build and cache. Failed
runs keep scratch.

Run each replay manifest on both frameworks.

```powershell
dotnet run --project tools/FixtureTool -c Release -f net11.0 -- replay-proposal proof-net11/cases.json proof-net11/outputs proof-net11
```

Pair each strict output with a lossy output whose filename ends in `-lossy` before the
extension. Beside the outputs, the command writes `proposed-replay-entry.json` and any
`strict-output-sizes-proposal.json`. Proposal paths are relative to the evidence root.
JSON uses LF on every host. Mirror the layout for `net10.0` and compare the proposals and
physical refusal hashes.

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
checks allowed and forbidden examples on both frameworks and writes CI diagnostics.
`tests/fixtures/features/boundaries/README.md` covers protection, password-free sections and
tracked insertions with diagnostic, content and target-validity checks.

## Interpreting a pass

Conversion preserves supported stored state and caches. Editor checks cover recalculation,
refresh, pagination, dropdowns and edits. The profiles give edit limits for flattened styles,
bound list ancestors and variable occurrences.
See the [reference policy](conversion-baseline.md) and [benchmark measurement scope](benchmarks.md).
