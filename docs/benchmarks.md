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

## Reference output qualification

Qualify meaning before comparing speed with the pinned development reference:

~~~powershell
pwsh -File tools/qualify-benchmark-reference.ps1 -Soffice <pinned-soffice.com> -Distribution <pinned-msi> -InputDirectory artifacts/benchmarks/qualification/inputs -NativeVerification artifacts/benchmarks/qualification/net11.0/verified.json -OutputDirectory artifacts/benchmarks/reference-qualification
~~~

The current reference pin is Windows-specific. The runner checks executable/distribution and
version/build identities, captures fonts and environment settings, uses a fresh profile for
each conversion, retains raw outputs/logs and performs at least two repeats. It reuses the
existing reference process runner and empty normalization allowlist. This command measures no
performance. A completed receipt can contain failed content/schema findings; it is not an
all-cases fidelity pass. Each output explicitly states whether it meets the declared content
scope and target SDK/OPC checks. Package equality and reference repeat stability remain separate.

The comparison reader follows live workbook, worksheet, shared-string and style relationships.
Shared versus inline strings, numeric lexical spellings, rich-run segmentation and inherited
document bold can express the same intent without changing any package bytes. Native-specific
source records remain checked when present; a conflicting currency record cannot be hidden by
a correct display format, and the CAD display unit must remain attached to the value.
Every generated cell/formula/cache and document paragraph/cell is inspected; table widths and
cell attachment and the workbook date system are also checked.

The mixed-script paragraph authors `fo:font-weight`, which applies to Latin script under
[ODF 1.3 sections 20.193 and 20.294](https://docs.oasis-open.org/office/OpenDocument/v1.3/os/part3-schema/OpenDocument-v1.3-os-part3-schema.html).
Its Asian font weight is unspecified. The common check preserves all CJK characters and checks
the authored Latin bold independent of run boundaries; it does not certify equal script-specific
font defaults or rendered appearance. The native profile additionally checks its chosen run
representation. Document style inheritance uses the
[WordprocessingML bold toggle rule](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.bold).

Offline controls accept shared-string packages, split document runs and inherited bold while
retaining raw package differences. Schema-valid changes to late shared strings, live string
targets with the old part left intact, escaped literals, currency units/formats, date systems,
rich/fill bindings, late formulas/caches, table widths or late paragraph bold must fail.
Both frameworks run these controls through `verify-benchmarks.ps1`; LibreOffice is not needed
for those checks or normal CI. No lost text, unit, formula, style or cache is a metadata exception.

## Cold and resident reference observations

After native and reference qualification, collect separately labeled observations:

~~~powershell
pwsh -File tools/measure-conversions.ps1 -Soffice <pinned-soffice.com> -Distribution <pinned-msi> -InputDirectory artifacts/benchmarks/qualification/inputs -NativeVerificationDirectory artifacts/benchmarks/qualification -ReferenceQualification artifacts/benchmarks/reference-qualification/receipt.json -OutputDirectory artifacts/benchmarks/observations
~~~

The Windows-only reference pin supplies its own Python/UNO bridge; no Python package install
is needed. The runner verifies reference identity/fonts and current native binaries, rechecks
the retained reference outputs with the current checker, and excludes every case with a content
or SDK finding in any repeat. Excluded findings remain in `plan.json`. This is a declared
content scope, with all package and visual differences still separate.

Cold measurements run a fresh CLI process per file. The interval includes process startup/JIT,
conversion, CLI reporting and shutdown/stdout drain; profile preparation, hashing, validation
and log persistence are outside it. Native CLI reporting includes a small JSON file. Engine
order rotates across rounds, and OS caches may be warm. This is process-cold, not disk-cold.

Resident measurements keep one native process per runtime or one office server alive. Each
scenario/policy has one qualified warmup before samples. Native intervals cover the complete
public API conversion and awaited stream/scope cleanup. Reference intervals cover synchronous
UNO [load, export and close](https://api.libreoffice.org/docs/idl/ref/interfacecom_1_1sun_1_1star_1_1frame_1_1XStorable.html)
through a unique local named pipe; startup, validation and timeout setup are outside timing.
Reference macros and document-link updates are disabled. Each conversion has a timeout, with
an overall parent timeout and cleanup restricted to the newly created process tree. Profiles,
logs, warmups and measured outputs remain available. All measured outputs must pass intent/SDK
or exact native preflight bytes before a completed receipt is written.

Native reports separate process-wide managed allocation during conversion, peak simultaneous
admission estimate and managed heap before/after forced full GCs in a separate retention pass.
The timed series performs no explicit GC. Heap totals
include the harness/framework; their delta is not isolated converter RAM or a retained-memory
coverage percentage. The office allocator/retained heap is not measured by those counters.
Office import, layout and recalculation and UNO IPC remain intrinsic reference work; native
conversion preserves formula caches without evaluation. The observed file-to-file scopes are
comparable at the declared output level, not identical internal operations. Shared-machine
observations and three repeats do not establish stable speed/runtime/admission superiority.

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
The cold/resident runner supplies exploratory reference observations; controlled repeated
measurements and the stable dedicated-machine baseline remain separate M5 work.
