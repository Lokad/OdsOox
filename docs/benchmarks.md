# Conversion benchmarks

`tools/Benchmarks` uses the prerelease SDK in `global.json` and BenchmarkDotNet
0.16.0-preview.2. It targets .NET 10 and .NET 11, with .NET 11 primary.

## Verify before timing

Workloads cover typed cells, rich text, styles, formulas, repeats, paragraphs
and tables at 100 or 10,000 records. Other cases cover notes, lists, images,
navigation and a million-row sheet with six values.

After a locked restore and Release build, run preflight in a fresh directory.

```powershell
pwsh -File tools/verify-benchmarks.ps1 -OutputDirectory artifacts/benchmarks/qualification
```

Preflight checks content, bindings and SDK/OPC validity in both admission modes.
Schema-valid mutations must fail intent checks. Receipts identify inputs, tools
and runtime. Windows and Linux CI cover both frameworks.

## BenchmarkDotNet and memory probes

```powershell
$tool = "tools/Benchmarks/bin/Release/net11.0/Benchmarks.dll"
$workloads = "artifacts/benchmarks/qualification/inputs"
$verified = "artifacts/benchmarks/qualification/net11.0/verified.json"
dotnet $tool benchmark $workloads $verified typed-small --filter "*" --job short --artifacts artifacts/benchmarks/net11-short
dotnet $tool probe $workloads $verified typed-large Cap64MiB artifacts/benchmarks/probe-net11-typed
```

Match the tool and receipt to the framework. Pass `all` or a manifest scenario.
Use `--cli` to select `dotnet` and `--job Dry` to check execution. Run memory probes
in fresh processes. Setup checks intent, exact output and executable identities.
Timing covers opening streams, creating the adapter, conversion, ZIP finalization,
flushing and disposal. Streams use ordinary buffering and OS caches can be warm.

| Measure | Meaning / limit |
| --- | --- |
| Managed allocation | Process-wide GC allocation during the interval, including async continuations |
| Peak admission | Estimated simultaneous library storage, excluding caller streams |
| Heap before/after full GC | Separate retention pass including harness and framework |
| Peak working set | Whole process, including startup and preflight |

Both modes report estimated admission. `Cap64MiB` refuses above 64 MiB.
Keep reports, job identities and failed attempts.

## Reference comparisons

Set `$soffice` to the pinned `soffice.com` and `$distribution` to its Windows MSI.

```powershell
$soffice = "C:\path\to\program\soffice.com"
$distribution = "C:\path\to\LibreOffice.msi"
$workloads = "artifacts/benchmarks/qualification/inputs"
$native = "artifacts/benchmarks/qualification"
$reference = "artifacts/benchmarks/reference-qualification"
pwsh -File tools/qualify-benchmark-reference.ps1 -Soffice $soffice -Distribution $distribution -InputDirectory $workloads -NativeVerification "$native/net11.0/verified.json" -OutputDirectory $reference
pwsh -File tools/measure-conversions.ps1 -Soffice $soffice -Distribution $distribution -InputDirectory $workloads -NativeVerificationDirectory $native -ReferenceQualification "$reference/receipt.json" -OutputDirectory artifacts/benchmarks/observations
```

Follow the [reference policy](conversion-baseline.md). Check SDK validity and live
bindings per repeat and keep warmup records. Cold timing includes startup, JIT,
conversion, reporting and shutdown with OS caches intact. Resident timing starts
after startup, profile and timeout setup, validation and one warmup per scenario
and policy. Native timing covers API conversion and cleanup. Reference timing
covers UNO load, export and close with macros and link updates disabled.

The Windows 10+ resident driver assigns the server tree to a Job Object at creation.
`-ShutdownTimeoutSeconds` defaults to 15 seconds each for graceful shutdown and final cleanup,
outside timing. See `cleanup.json` for termination and `failure.json` for failures.
Run lifecycle controls with Python 3.13 and `python -m unittest discover -s tools/tests -v`.

Report reference import, layout, recalculation and IPC alongside native cache
preservation. Repeat on a quiet machine with equivalent inputs, options and sinks.
