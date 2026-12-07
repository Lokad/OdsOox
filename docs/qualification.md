# Delivery checks and coverage

See the [spreadsheet](spreadsheets.md) and [document](documents.md) support profiles.

## Delivery checks

Run the [delivery commands](../README.md#build-and-verify) on Windows and Linux for
.NET 10 and .NET 11. Record source, SDK, runtime, binary, document, package and
symbol identities. Retain failed or interrupted runs separately.

Verification checks guide bytes and links, matches both DLLs to their portable
PDBs, and installs outside the checkout with a fresh cache.
`tools/PackageConsumer/fixtures.json` defines inputs, outputs and intents for both
frameworks, including seekable and buffered stream ownership, strict refusals
and exact warnings.
Outputs with matching sizes and hashes share schema and semantic checks.
Successful runs retain inputs, outputs and receipts in `artifacts/package-consumers/`
and remove temporary builds and caches. Failed runs keep scratch.

Run each replay manifest on both frameworks.

```powershell
dotnet run --project tools/FixtureTool -c Release -f net11.0 -- replay-proposal proof-net11/cases.json proof-net11/outputs proof-net11
```

For each strict output, add `-lossy` before the extension of its lossy counterpart.
The command writes `proposed-replay-entry.json` and any `strict-output-sizes-proposal.json`
beside the outputs. Paths are relative to the evidence root and JSON uses LF.
Mirror the layout for `net10.0` and compare proposals and refusal hashes.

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
tests allowed and forbidden examples on both frameworks and writes CI diagnostics.
`tests/fixtures/features/boundaries/README.md` describes the protection, password-free section and tracked insertion fixtures.

## Interpreting a pass

Use the support profiles for editing limits and the
[reference policy](conversion-baseline.md) to interpret converter, editor and
rendering evidence. See [benchmark measurement scope](benchmarks.md) for timing.
