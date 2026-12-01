# Conversion benchmarks

The development tool `tools/Benchmarks` targets .NET 10 and .NET 11. It pins prerelease
BenchmarkDotNet 0.16.0-preview.2 and uses the prerelease SDK in `global.json`.
.NET 11 is the primary performance target.

## Verify before timing

Workloads cover typed cells, rich text, styles, formulas, repeats, sparse sheets,
paragraphs, tables and a document with notes, lists, images and navigation.
Generated sizes are 100 and 10,000 records. The sparse sheet holds six values in a million rows.

Run preflight after a locked restore and Release build. Use a fresh output directory.

```powershell
pwsh -File tools/verify-benchmarks.ps1 -OutputDirectory artifacts/benchmarks/qualification
```

Preflight checks generated content, live bindings, SDK/OPC validity and both admission modes.
Schema-valid mutants must fail the relevant intent. Receipts bind inputs, checker, converter
and runtime identities. CI checks correctness on both frameworks and operating systems.

## BenchmarkDotNet and memory probes

```powershell
$tool = "tools/Benchmarks/bin/Release/net11.0/Benchmarks.dll"
$workloads = "artifacts/benchmarks/qualification/inputs"
$verified = "artifacts/benchmarks/qualification/net11.0/verified.json"
dotnet $tool benchmark $workloads $verified typed-small --filter "*" --job short --artifacts artifacts/benchmarks/net11-short
dotnet $tool probe $workloads $verified typed-large Cap64MiB artifacts/benchmarks/probe-net11-typed
```

Use the matching tool and receipt for .NET 10. The scenario can be `all` or a manifest name.
`--cli` selects the job's `dotnet`. `--job Dry` checks execution. Run each memory probe in a fresh process.

Global setup verifies intent and exact output against the preflight receipt and records actual job
binaries. Timing covers opening streams, creating the host adapter, public API conversion,
ZIP finalization, flushing and disposal. Generation, validation, hashing and compilation happen
before timing. File streams use ordinary buffering and OS caches may be warm.

| Measure | Meaning / limit |
| --- | --- |
| Managed allocation | Process-wide GC allocation during the interval, including async continuations |
| Peak admission | Estimated simultaneous library storage, excluding caller streams |
| Heap before/after full GC | Separate retention pass including harness and framework |
| Peak working set | Whole process, including startup and preflight |

`Unbounded` and `Cap64MiB` both track admission through the example adapter. `Cap64MiB` fails
on refusal above 64 MiB of estimates. Keep reports, job identities and failed attempts.

## Reference comparisons

The Windows reference runner requires the pinned MSI and `soffice.com`. Qualify its output
before measurement. Set the first two paths to the pinned files on your machine.

```powershell
$soffice = "C:\path\to\program\soffice.com"
$distribution = "C:\path\to\LibreOffice.msi"
$workloads = "artifacts/benchmarks/qualification/inputs"
$native = "artifacts/benchmarks/qualification"
$reference = "artifacts/benchmarks/reference-qualification"
pwsh -File tools/qualify-benchmark-reference.ps1 -Soffice $soffice -Distribution $distribution -InputDirectory $workloads -NativeVerification "$native/net11.0/verified.json" -OutputDirectory $reference
pwsh -File tools/measure-conversions.ps1 -Soffice $soffice -Distribution $distribution -InputDirectory $workloads -NativeVerificationDirectory $native -ReferenceQualification "$reference/receipt.json" -OutputDirectory artifacts/benchmarks/observations
```

Qualification records fresh profiles, identities, fonts, settings, logs and raw outputs. Every
required repeat must pass SDK and content checks to enter comparisons. Independent readers resolve
live bindings, including styles, currency units and date systems. Retain raw package differences.

Cold measurements cover process startup, JIT, conversion, reporting and shutdown with OS caches
intact. Resident measurements reuse a process with one untimed warmup per scenario and policy.
Native intervals cover API conversion and cleanup. Reference intervals cover UNO load, export
and close. Resident timings exclude profiles, validation, timeout setup and startup. Macros and
link updates are disabled. Keep warmups, outputs and logs and verify outputs before closing receipts.

The resident driver needs Windows 10+ and assigns its server tree to a Job Object at process creation.
`-ShutdownTimeoutSeconds` defaults to 15 seconds for each of graceful shutdown and final cleanup,
outside timing. See `cleanup.json` for termination and `failure.json` for failed runs.
Run lifecycle controls with Python 3.13 using `python -m unittest discover -s tools/tests -v`.

Report office import, layout, recalculation and IPC alongside the native cache-preserving scope.
Use repeated runs on a quiet machine with equivalent inputs, options and sinks. Record the
environment and follow the [fidelity policy](conversion-baseline.md).
