# Conversion benchmarks

`tools/Benchmarks` is development-only and targets .NET 10/11. It pins prerelease
BenchmarkDotNet 0.16.0-preview.2; the build SDK is prerelease .NET 11 RC3.
.NET 11 is the primary performance target. No benchmark dependency enters the runtime package.

## Verify before timing

The workload manifest covers typed cells, rich strings/styles, formulas/caches, repeats,
sparse sheets, document paragraphs/tables and a composed note/list/table/image/navigation document.
Generated sizes are 100/10,000 records; sparse input represents a million rows with six values.

After a locked restore and Release build, use a fresh output directory:

```powershell
pwsh -File tools/verify-benchmarks.ps1 -OutputDirectory artifacts/benchmarks/qualification
```

Preflight checks every generated value/formula/cache/paragraph/cell, rich/style bindings,
target SDK/OPC validity and both admission modes. Schema-valid mutations must fail intent.
Receipts bind inputs, checker, converter and runtime identities. CI runs correctness on both
frameworks and operating systems; timing has no CI threshold.

## BenchmarkDotNet and memory probes

```powershell
$tool = "tools/Benchmarks/bin/Release/net11.0/Benchmarks.dll"
$workloads = "artifacts/benchmarks/qualification/inputs"
$verified = "artifacts/benchmarks/qualification/net11.0/verified.json"
dotnet $tool benchmark $workloads $verified typed-small --filter "*" --job short --artifacts artifacts/benchmarks/net11-short
dotnet $tool probe $workloads $verified typed-large Cap64MiB artifacts/benchmarks/probe-net11-typed
```

For .NET 10, use its tool and matching verified receipt. The scenario can be `all` or a manifest
name. Standard BenchmarkDotNet options include `--cli` and `--job Dry`; Dry proves execution,
not stable performance. Run each memory probe in a fresh process.

Global setup checks independent intent and exact bytes against the parent’s validated result,
recording actual job binaries separately if BenchmarkDotNet rebuilds them. Each timed invocation
opens input, creates/truncates output, creates the host adapter, converts through the public API,
finalizes and flushes ZIP output and awaits cleanup. Generation, validation, hashing and job compilation
are outside timing. This is a file-stream workload with possibly warm OS caches and no durability
barrier.

| Measure | Meaning / limit |
| --- | --- |
| Managed allocation | Process-wide GC allocation during the interval, including async continuations; not retained/native memory |
| Peak admission | Estimated simultaneous library-owned storage; excludes caller streams and is not measured RAM |
| Heap before/after full GC | Separate retention pass including harness/framework; no explicit GC in timed samples |
| Peak working set | Whole tool process including startup/preflight, not incremental converter heap |

`Unbounded` and `Cap64MiB` use the same example adapter and admission calls. The latter refuses
beyond 64 MiB of estimates. Neither represents removing the memory API; refusal is a failure,
never a faster sample. Preserve full reports, job/environment metadata and failed attempts.

## Reference comparisons

The pinned reference runner is Windows-specific and requires the pinned distribution/executable.
Qualify its output before comparing speed:

```powershell
$workloads = "artifacts/benchmarks/qualification/inputs"
$native = "artifacts/benchmarks/qualification"
$reference = "artifacts/benchmarks/reference-qualification"
pwsh -File tools/qualify-benchmark-reference.ps1 -Soffice <pinned-soffice.com> -Distribution <pinned-msi> -InputDirectory $workloads -NativeVerification "$native/net11.0/verified.json" -OutputDirectory $reference
pwsh -File tools/measure-conversions.ps1 -Soffice <pinned-soffice.com> -Distribution <pinned-msi> -InputDirectory $workloads -NativeVerificationDirectory $native -ReferenceQualification "$reference/receipt.json" -OutputDirectory artifacts/benchmarks/observations
```

Qualification captures identities/fonts/settings, fresh profiles, raw outputs/logs and repeats;
it measures no performance. A completed receipt can contain failed schema/content findings.
Only cases passing all required reference repeats enter comparisons. Independent readers resolve
live relationships and permit equivalent representations while retaining raw package differences.
Source records, currency units, date systems, text and style bindings remain substantive checks.

Cold observations include process startup/JIT, conversion, reporting and shutdown/stdout drain.
They are process-cold, not disk-cold. Resident observations keep a native process or office server
alive, with one untimed warmup per scenario/policy. Native intervals cover full API conversion/
cleanup; reference intervals cover synchronous UNO load/export/close. Profiles, validation, timeout
setup and startup are outside resident timing. Macros/link updates are disabled. Retain every
warmup/output/log and verify measured outputs before completing a receipt.

The resident driver requires Windows 10+ and owns the server tree through an anonymous Job
Object assigned at process creation. `-ShutdownTimeoutSeconds` (default 15) bounds graceful
shutdown and final cleanup separately; their elapsed times are outside conversion samples.
`cleanup.json` records termination and secondary errors; driver failures retain `failure.json` and
never produce a completed `series.json`. Python lifecycle controls run in CI; locally use
`python -m unittest discover -s tools/tests -v` with Python 3.13.

Office import/layout/recalculation and IPC are intrinsic reference work; the native converter
preserves caches without evaluation. Follow the [fidelity policy](conversion-baseline.md) and
report these scopes separately. Shared-machine observations and a few repeats do not establish
speed, runtime or memory superiority. Stable comparisons require a quiet machine, repeated runs,
equivalent inputs/options/sinks and retained environment data.
