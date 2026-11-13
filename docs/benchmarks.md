# Conversion benchmarks

The development-only `tools/Benchmarks` project targets .NET 10 and .NET 11 and pins
BenchmarkDotNet 0.16.0-preview.2 through the central package file and a lock file. This is a
prerelease benchmark dependency with .NET 11 support; 0.15.8's SDK validator fails on that runtime.
The tool is not packed and
adds no dependency or alternate execution path to the converter. The current build SDK is
prerelease .NET 11 RC3; each verification/probe records the exact SDK and runtime.
.NET 11 is the primary performance target.

## Inputs and correctness

Fifteen cases cover small/large typed cells, rich strings/reused styles, formulas and caches,
repeated rows/cells, sparse sheets, rich document paragraphs and tables, plus the existing
composed note/list/table/image/navigation document. Generated cases use 100 and 10,000 records;
the large sparse source represents one million rows and 16,384 columns with six actual values.
The repeated source expands to 80,000 cells. Generators and reused fixtures are MIT licensed.
Input XML, deterministic ODS/ODT packages and their hashes remain available beside a manifest.

Build Release, then run the cross-platform correctness entry point from the repository root:

~~~powershell
dotnet restore Lokad.OdsOox.slnx --locked-mode
dotnet build Lokad.OdsOox.slnx -c Release --no-restore
pwsh -File tools/verify-benchmarks.ps1 -OutputDirectory artifacts/benchmarks/qualification
~~~

Use a fresh output directory. Preparation and verification are outside timing. Every generated
cell/formula/cache or document paragraph/cell is checked; this is not a first/last-row sample.
Rich runs and live style bindings are checked separately from characters. The composed document
uses its existing independent fixture intent. SDK/OPC validation checks each distinct output;
the second admission mode must produce identical bytes. Schema-valid mutations of a late cell,
a late paragraph and a cell's style binding must fail content intent. The receipt binds source
manifest, converter, benchmark tool, document oracle and runtime identities. Failed attempts
remain separate from a later fresh qualification.

CI runs these correctness checks on both target frameworks on Windows and Ubuntu. Timing is
not a CI pass/fail gate. A configured workflow is not evidence of an executed Linux run.

## BenchmarkDotNet runs

Start with one qualified case and a short job:

~~~powershell
dotnet tools/Benchmarks/bin/Release/net11.0/Benchmarks.dll benchmark artifacts/benchmarks/qualification/inputs artifacts/benchmarks/qualification/net11.0/verified.json typed-small --filter '*' --job short --artifacts artifacts/benchmarks/net11-short
~~~

Use the corresponding net10.0 tool and receipt for .NET 10. The scenario selector can be `all`
or a manifest case name. Standard BenchmarkDotNet arguments remain available, including
`--cli` for an explicit dotnet executable and `--job Dry` for a launch smoke check.
A dry job proves launch/execution, not a stable timing or allocation estimate.

The parent command requires matching preflight binaries. BenchmarkDotNet may rebuild its job's
references under different artifact paths, producing different binary hashes. Global setup
re-converts the selected input, checks independent content intent and requires exact output-byte
equality with the parent SDK-validated result before timing. It logs actual job and parent binary
identities separately. Each timed invocation opens the input file, creates/truncates a dedicated
output file, creates the host adapter, performs the full public conversion, finalizes and flushes
ZIP output and awaits stream/scope cleanup. It returns the completed byte length. Input generation,
semantic/schema checks, output hashing and benchmark compilation/startup are excluded.
OS file caches may be warm; no forced disk-durability barrier is added. This is a file-stream
workload, not an in-memory-only conversion or a durability benchmark.

Two separately labeled host policies use the same example adapter: `Unbounded` has no enforced
cap, while `Cap64MiB` immediately refuses admission beyond 64 MiB of simultaneous estimates.
Both still execute the library's admission calls and track estimates. Neither is a counterfactual
converter with its memory API removed. The adapter is development scaffolding, not a production
host governor. Refusal is a failure, never a faster benchmark result.

BenchmarkDotNet exports allocation/GC statistics and full JSON results. Its
[pinned counter implementation](https://github.com/dotnet/BenchmarkDotNet/blob/v0.16.0-preview.2/src/BenchmarkDotNet/Engines/GcStats.cs)
uses process-wide GC allocation counters on .NET 6+, including asynchronous continuations. Preserve
the raw reports and generated build/job metadata; do not rename a warm run as startup timing.

## Fresh-process memory observations

The probe command performs one qualified conversion in its own tool process:

~~~powershell
dotnet tools/Benchmarks/bin/Release/net11.0/Benchmarks.dll probe artifacts/benchmarks/qualification/inputs artifacts/benchmarks/qualification/net11.0/verified.json typed-large Cap64MiB artifacts/benchmarks/probe-net11-typed
~~~

Run each probe through a fresh CLI invocation. The report separates elapsed conversion time,
process-wide allocated bytes during that interval, peak admitted library estimate, final output
size/hash and whole-process peak working set. The working-set peak includes process startup,
the harness and preflight; it is not a measured incremental converter heap peak. Admitted bytes
are estimates of simultaneous library-owned storage, not total allocation, actual RAM or
caller/file-system buffers. GC allocations are neither retained memory nor native allocations.

Shared-machine observations are exploratory. Stable throughput/runtime/admission comparisons
require a quiet machine, repeated runs, equivalent inputs/options/output sinks and retained
environment/job metadata. No timing threshold or performance superiority claim follows from a
launch smoke test or a single probe. Reference-converter comparisons must additionally distinguish
fresh-process startup from resident/warm conversion and qualify their output meaning and losses.
The reference timing comparison and stable dedicated-machine baseline remain separate M5 work.
