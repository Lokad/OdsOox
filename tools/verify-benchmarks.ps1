param(
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [string] $DotNet = 'dotnet'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repoRoot = Split-Path -Parent $PSScriptRoot
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Use a fresh benchmark qualification directory.' }
New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
$inputs = Join-Path $OutputDirectory 'inputs'
$tool = Join-Path $repoRoot 'tools/Benchmarks/bin/Release/net11.0/Benchmarks.dll'
& $DotNet $tool prepare $inputs
if ($LASTEXITCODE -ne 0) { throw 'Benchmark workload preparation failed.' }
foreach ($framework in @('net11.0', 'net10.0')) {
    $tool = Join-Path $repoRoot "tools/Benchmarks/bin/Release/$framework/Benchmarks.dll"
    & $DotNet $tool verify $inputs (Join-Path $OutputDirectory $framework)
    if ($LASTEXITCODE -ne 0) { throw "Benchmark correctness failed on $framework." }
    & $DotNet $tool comparison-controls $inputs (Join-Path $OutputDirectory "$framework/verified.json") (Join-Path $OutputDirectory "$framework/comparison-controls")
    if ($LASTEXITCODE -ne 0) { throw "Benchmark comparison controls failed on $framework." }
}
Write-Output "Benchmark inputs, schema/content checks, admission equivalence and negative controls verified: $OutputDirectory"
