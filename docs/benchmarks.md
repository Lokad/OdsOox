# Conversion benchmarks

`tools/Benchmarks` targets .NET 10 and .NET 11 with prerelease BenchmarkDotNet
0.16.0-preview.2 and the prerelease SDK in `global.json`. .NET 11 is the primary
performance target.

## Verify before timing

Workloads of 100 or 10,000 records cover typed cells, rich text, styles, formulas,
repeats, paragraphs, tables and a document with notes, lists, images and navigation.
The sparse sheet holds six values in a million rows.

After a locked restore and Release build, run preflight in a fresh directory.

```powershell
pwsh -File tools/verify-benchmarks.ps1 -OutputDirectory artifacts/benchmarks/qualification
```

Preflight checks generated content, live bindings, SDK/OPC validity and both admission
modes. Schema-valid mutations must fail their intent checks. Receipts bind inputs,
checker, converter and runtime identities. CI checks both frameworks and operating systems.

## BenchmarkDotNet and memory probes

```powershell
$tool = "tools/Benchmarks/bin/Release/net11.0/Benchmarks.dll"
$workloads = "artifacts/benchmarks/qualification/inputs"
$verified = "artifacts/benchmarks/qualification/net11.0/verified.json"
dotnet $tool benchmark $workloads $verified typed-small --filter "*" --job short --artifacts artifacts/benchmarks/net11-short
dotnet $tool probe $workloads $verified typed-large Cap64MiB artifacts/benchmarks/probe-net11-typed
```

Use the tool and receipt for the job's framework. The scenario is `all` or a manifest name.
`--cli` selects `dotnet`. `--job Dry` checks execution. Run each memory probe in a fresh process.

Global setup verifies intent and exact output against the preflight receipt and records the
job binaries. Time stream opening, host adapter creation, public API conversion, ZIP
finalization, flushing and disposal. Generation, validation, hashing and compilation precede
timing. File streams use ordinary buffering and OS caches may be warm.

| Measure | Meaning / limit |
| --- | --- |
| Managed allocation | Process-wide GC allocation during the interval, including async continuations |
| Peak admission | Estimated simultaneous library storage, excluding caller streams |
| Heap before/after full GC | Separate retention pass including harness and framework |
| Peak working set | Whole process, including startup and preflight |

`Unbounded` and `Cap64MiB` track estimated admission through the example adapter.
`Cap64MiB` refuses admission above 64 MiB. Keep reports, job identities and failed attempts.

## Reference comparisons

Set the first two paths to the pinned Windows MSI and `soffice.com`. Qualify the
reference output before measuring.

```powershell
$soffice = "C:\path\to\program\soffice.com"
$distribution = "C:\path\to\LibreOffice.msi"
$workloads = "artifacts/benchmarks/qualification/inputs"
$native = "artifacts/benchmarks/qualification"
$reference = "artifacts/benchmarks/reference-qualification"
pwsh -File tools/qualify-benchmark-reference.ps1 -Soffice $soffice -Distribution $distribution -InputDirectory $workloads -NativeVerification "$native/net11.0/verified.json" -OutputDirectory $reference
pwsh -File tools/measure-conversions.ps1 -Soffice $soffice -Distribution $distribution -InputDirectory $workloads -NativeVerificationDirectory $native -ReferenceQualification "$reference/receipt.json" -OutputDirectory artifacts/benchmarks/observations
```

Qualification uses fresh profiles and records identities, fonts, settings, logs and raw
outputs. Each required repeat must pass SDK and content checks. Independent readers resolve
live bindings, including styles, currency units and date systems. Keep raw package differences.

Cold runs time startup, JIT, conversion, reporting and shutdown with OS caches intact.
Resident runs reuse a process with one untimed warmup per scenario and policy. Native timings
cover API conversion and cleanup. Reference timings cover UNO load, export and close.
Resident timings exclude profiles, validation, timeout setup and startup. Macros and
link updates are disabled. Keep warmups, outputs and logs. Verify outputs before closing receipts.

The resident driver needs Windows 10+ and assigns the server tree to a Job Object at process
creation. Outside timing, `-ShutdownTimeoutSeconds` defaults to 15 seconds each for graceful
shutdown and final cleanup. See `cleanup.json` for termination and `failure.json` for failures.
Run lifecycle controls with Python 3.13 and `python -m unittest discover -s tools/tests -v`.

Report reference import, layout, recalculation and IPC alongside native cache preservation.
Repeat on a quiet machine with equivalent inputs, options and sinks. Record the environment
and follow the [fidelity policy](conversion-baseline.md).
