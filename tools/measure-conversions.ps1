param(
    [Parameter(Mandatory)] [string] $Soffice,
    [Parameter(Mandatory)] [string] $Distribution,
    [Parameter(Mandatory)] [string] $InputDirectory,
    [Parameter(Mandatory)] [string] $NativeVerificationDirectory,
    [Parameter(Mandatory)] [string] $ReferenceQualification,
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [int] $Repeats = 3,
    [int] $TimeoutSeconds = 240,
    [int] $ShutdownTimeoutSeconds = 15,
    [string] $DotNet = 'dotnet'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'ReferenceProcess.ps1')
function Test-ReferenceOutput([string] $Scenario, [string] $Target, [string] $Report) {
    & $DotNet $tool11 compare-output $InputDirectory $Scenario $Target $Report
    if ($LASTEXITCODE -ne 0) { throw 'Measured reference output failed declared content/SDK intent.' }
}
if (-not $IsWindows) { throw 'The current LibreOffice distribution pin and UNO driver are Windows-specific.' }
if ($Repeats -lt 3 -or $TimeoutSeconds -lt 1 -or $ShutdownTimeoutSeconds -lt 1) { throw 'Use at least three observations and positive operation/shutdown timeouts.' }
$repo = Split-Path -Parent $PSScriptRoot
foreach ($name in @('Soffice', 'Distribution', 'InputDirectory', 'NativeVerificationDirectory', 'ReferenceQualification')) {
    Set-Variable -Name $name -Value (Resolve-Path -LiteralPath (Get-Variable -Name $name -ValueOnly)).Path
}
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Use a fresh measurement directory.' }
New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
$pin = Get-Content -LiteralPath (Join-Path $repo 'tests/fixtures/reference-pin.json') -Raw | ConvertFrom-Json
if ((Get-FileHash -LiteralPath $Soffice).Hash -ne $pin.executableSha256 -or (Get-FileHash -LiteralPath $Distribution).Hash -ne $pin.distributionSha256) { throw 'Reference pin mismatch.' }
$version = Invoke-ReferenceProcess $Soffice @('--version') (Join-Path $OutputDirectory 'version.log') $TimeoutSeconds
if (-not $version.Contains($pin.version) -or -not $version.Contains($pin.buildId)) { throw 'Reference version/build mismatch.' }
$oldReference = Get-Content -LiteralPath $ReferenceQualification -Raw | ConvertFrom-Json
if ($oldReference.reference.distributionSha256 -ne $pin.distributionSha256 -or $oldReference.reference.executableSha256 -ne $pin.executableSha256) { throw 'Reference qualification uses another build.' }

$fonts = @()
foreach ($directory in @(
    @{ source = 'system'; path = (Join-Path $env:WINDIR 'Fonts') },
    @{ source = 'user'; path = (Join-Path $env:LOCALAPPDATA 'Microsoft/Windows/Fonts') },
    @{ source = 'reference'; path = (Join-Path (Split-Path (Split-Path $Soffice)) 'share/fonts') }
)) {
    if (Test-Path -LiteralPath $directory.path) {
        foreach ($font in Get-ChildItem -LiteralPath $directory.path -Recurse -File | Sort-Object FullName) {
            $fonts += @{ source = $directory.source; name = $font.Name; sha256 = (Get-FileHash -LiteralPath $font.FullName).Hash }
        }
    }
}
$oldFonts = Get-Content -LiteralPath (Join-Path (Split-Path $ReferenceQualification) 'fonts.json') -Raw | ConvertFrom-Json
$beforeFonts = @($oldFonts | ForEach-Object { $_.source + '|' + $_.name + '|' + $_.sha256 } | Sort-Object)
$nowFonts = @($fonts | ForEach-Object { $_.source + '|' + $_.name + '|' + $_.sha256 } | Sort-Object)
if (-not [Linq.Enumerable]::SequenceEqual([string[]] $beforeFonts, [string[]] $nowFonts)) { throw 'Reference font inventory changed; requalify it first.' }
$fonts | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'fonts.json') -Encoding utf8
$tool11 = Join-Path $repo 'tools/Benchmarks/bin/Release/net11.0/Benchmarks.dll'
$tool10 = Join-Path $repo 'tools/Benchmarks/bin/Release/net10.0/Benchmarks.dll'
$native11 = Join-Path $NativeVerificationDirectory 'net11.0/verified.json'
$native10 = Join-Path $NativeVerificationDirectory 'net10.0/verified.json'
$planPath = Join-Path $OutputDirectory 'plan.json'
& $DotNet $tool11 measurement-plan $InputDirectory $native11 $ReferenceQualification $planPath
if ($LASTEXITCODE -ne 0) { throw 'Current reference/native content qualification failed.' }
& $DotNet $tool10 check-profile $InputDirectory $native10
if ($LASTEXITCODE -ne 0) { throw 'The .NET 10 native profile is stale.' }
$plan = Get-Content -LiteralPath $planPath -Raw | ConvertFrom-Json
$selection = Join-Path $OutputDirectory 'scenarios.json'
ConvertTo-Json -InputObject @($plan.scenarios) | Set-Content -LiteralPath $selection -Encoding utf8
$manifestPath = Join-Path $InputDirectory 'workloads.json'
$manifestHash = (Get-FileHash -LiteralPath $manifestPath).Hash
$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
$identities = @{}
foreach ($tfm in @('net11.0', 'net10.0')) {
    foreach ($name in @('Benchmarks.dll', 'FixtureTool.dll', 'Lokad.OdsOox.dll')) {
        $path = Join-Path $repo "tools/Benchmarks/bin/Release/$tfm/$name"
        $identities[$path] = (Get-FileHash -LiteralPath $path).Hash
    }
}
$cold = @()
$engines = @(
    @{ name = 'native-net11-Unbounded'; tfm = 'net11.0'; admission = 'Unbounded'; tool = $tool11; verification = $native11 },
    @{ name = 'native-net11-Cap64MiB'; tfm = 'net11.0'; admission = 'Cap64MiB'; tool = $tool11; verification = $native11 },
    @{ name = 'native-net10-Unbounded'; tfm = 'net10.0'; admission = 'Unbounded'; tool = $tool10; verification = $native10 },
    @{ name = 'native-net10-Cap64MiB'; tfm = 'net10.0'; admission = 'Cap64MiB'; tool = $tool10; verification = $native10 },
    @{ name = 'reference' }
)
$progressStream = [IO.FileStream]::new((Join-Path $OutputDirectory 'cold-progress.jsonl'), [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
$progressWriter = [IO.StreamWriter]::new($progressStream, [Text.UTF8Encoding]::new($false))
try {
foreach ($scenario in $plan.scenarios) {
    $case = $manifest.Cases | Where-Object Name -EQ $scenario
    $sourcePath = Join-Path $InputDirectory $case.Source
    $spreadsheet = $case.Source.EndsWith('.ods', [StringComparison]::Ordinal)
    $extension = if ($spreadsheet) { '.xlsx' } else { '.docx' }
    $filter = if ($spreadsheet) { 'xlsx:Calc Office Open XML' } else { 'docx:Office Open XML Text' }
    for ($repeat = 1; $repeat -le $Repeats; $repeat++) {
        # Rotate the fresh-process engine order; preserve actual order in the report.
        for ($offset = 0; $offset -lt $engines.Count; $offset++) {
            $engine = $engines[($offset + $repeat - 1) % $engines.Count]
            $runName = "$scenario-$repeat-$($engine.name)"
            $run = Join-Path $OutputDirectory "cold/$runName"
            New-Item -ItemType Directory -Path $run -Force | Out-Null
            if ($engine.name -eq 'reference') {
                $profilePath = Join-Path $run 'profile'
                New-Item -ItemType Directory -Path (Join-Path $profilePath 'user') -Force | Out-Null
                [IO.File]::WriteAllText((Join-Path $profilePath 'user/registrymodifications.xcu'), '<?xml version="1.0" encoding="UTF-8"?><oor:items xmlns:oor="http://openoffice.org/2001/registry"><item oor:path="/org.openoffice.Setup/L10N"><prop oor:name="ooLocale" oor:op="fuse"><value>en-US</value></prop></item></oor:items>')
                $uri = [Uri]::new($profilePath + [IO.Path]::DirectorySeparatorChar).AbsoluteUri
                $measurement = Measure-ReferenceProcess $Soffice @("-env:UserInstallation=$uri", '-env:UILocale=en-US', '--headless', '--nologo', '--nodefault', '--norestore', '--convert-to', $filter, '--outdir', $run, $sourcePath) (Join-Path $run 'process.log') $TimeoutSeconds
                $target = Join-Path $run ($scenario + $extension)
                Test-ReferenceOutput $scenario $target (Join-Path $run 'intent.json')
                $metrics = $null
            } else {
                $target = Join-Path $run ($scenario + $extension)
                $reportPath = Join-Path $run 'native.json'
                $measurement = Measure-ReferenceProcess $DotNet @($engine.tool, 'measure-once', $sourcePath, $target, $engine.admission, $reportPath) (Join-Path $run 'process.log') $TimeoutSeconds
                $metrics = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json
                $qualified = Get-Content -LiteralPath $engine.verification -Raw | ConvertFrom-Json
                $expected = $qualified.Cases | Where-Object { $_.Name -eq $scenario -and $_.Admission -eq $engine.admission }
                if ((Get-FileHash -LiteralPath $target).Hash -ne $expected.OutputSha256 -or $metrics.librarySha256 -ne $qualified.LibrarySha256) { throw 'Fresh native output/library changed.' }
            }
            $observation = @{ scenario = $scenario; repeat = $repeat; order = $offset; engine = $engine.name; elapsedMilliseconds = $measurement.ElapsedMilliseconds; target = "cold/$runName/$scenario$extension"; outputSha256 = (Get-FileHash -LiteralPath $target).Hash; outputBytes = (Get-Item -LiteralPath $target).Length; nativeConversionInterval = $metrics }
            $cold += $observation
            $progressWriter.WriteLine((ConvertTo-Json -InputObject $observation -Depth 12 -Compress))
            $progressWriter.Flush()
        }
        Write-Output "$scenario cold round $repeat completed and outputs verified."
    }
}
} finally { $progressWriter.Dispose() }
foreach ($tfm in @('net11.0', 'net10.0')) {
    $tool = if ($tfm -eq 'net11.0') { $tool11 } else { $tool10 }
    $verification = if ($tfm -eq 'net11.0') { $native11 } else { $native10 }
    $null = Invoke-ReferenceProcess $DotNet @($tool, 'measure-series', $InputDirectory, $verification, $selection, "$Repeats", (Join-Path $OutputDirectory "resident-$tfm")) (Join-Path $OutputDirectory "resident-$tfm.log") ($TimeoutSeconds * ($plan.scenarios.Count * 2 * ($Repeats + 1) + 1))
}
$python = Join-Path (Split-Path $Soffice) 'python.exe'
$residentPath = Join-Path $OutputDirectory 'resident-reference'
$residentCases = @($plan.scenarios | ForEach-Object {
    $scenarioName = [string] $_
    $case = $manifest.Cases | Where-Object Name -EQ $scenarioName
    $spreadsheet = $case.Source.EndsWith('.ods', [StringComparison]::Ordinal)
    @{ name = $scenarioName; source = (Join-Path $InputDirectory $case.Source); extension = $(if ($spreadsheet) { '.xlsx' } else { '.docx' }); filter = $(if ($spreadsheet) { 'Calc Office Open XML' } else { 'Office Open XML Text' }) }
})
$specification = Join-Path $OutputDirectory 'resident-specification.json'
@{ soffice = $Soffice; output = $residentPath; cases = $residentCases; repeats = $Repeats; timeoutSeconds = $TimeoutSeconds; shutdownTimeoutSeconds = $ShutdownTimeoutSeconds; dotnet = $DotNet; checker = $tool11; inputs = $InputDirectory } | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $specification -Encoding utf8
$driver = Join-Path $PSScriptRoot 'reference-resident.py'
$residentSources = @{}
foreach ($name in @('reference-resident.py', 'reference_lifecycle.py', 'windows_reference_process.py')) {
    $path = Join-Path $PSScriptRoot $name
    $residentSources[$name] = (Get-FileHash -LiteralPath $path).Hash
}
# Startup, each conversion/check, setup/report I/O, then graceful and forced cleanup windows.
$residentTimeout = $TimeoutSeconds * ($plan.scenarios.Count * ($Repeats + 2) + 2) + 2 * $ShutdownTimeoutSeconds
$null = Invoke-ReferenceProcess $python @($driver, $specification) (Join-Path $OutputDirectory 'resident-reference.log') $residentTimeout
foreach ($name in $residentSources.Keys) {
    if ((Get-FileHash -LiteralPath (Join-Path $PSScriptRoot $name)).Hash -ne $residentSources[$name]) { throw 'Resident reference source changed during measurement.' }
}
$resident = Get-Content -LiteralPath (Join-Path $residentPath 'series.json') -Raw | ConvertFrom-Json
foreach ($observation in $resident.observations) {
    $target = Join-Path $residentPath $observation.target
    $report = Join-Path $residentPath ($observation.target + '.intent.json')
    if ($observation.warmup) {
        $intent = Get-Content -LiteralPath $report -Raw | ConvertFrom-Json
        if (-not $intent.benchmarkIntentMet -or -not $intent.schemaAndOpcValid -or $intent.outputSha256 -ne (Get-FileHash -LiteralPath $target).Hash) { throw 'Resident reference warmup changed or failed qualification.' }
    } else { Test-ReferenceOutput $observation.scenario $target $report }
}
foreach ($case in $manifest.Cases) { if ((Get-FileHash -LiteralPath (Join-Path $InputDirectory $case.Source)).Hash -ne $case.Sha256) { throw 'Input changed during measurement.' } }
foreach ($path in $identities.Keys) { if ((Get-FileHash -LiteralPath $path).Hash -ne $identities[$path]) { throw 'Native binary changed during measurement.' } }
@{
    classification = 'Shared-machine exploratory observations; no stable speed/runtime/admission superiority claim.'
    reference = $pin; version = $version; scenarios = $plan.scenarios; repeats = $Repeats; cold = $cold
    inputManifestSha256 = $manifestHash; planSha256 = (Get-FileHash -LiteralPath $planPath).Hash; binaries = $identities
    pythonSha256 = (Get-FileHash -LiteralPath $python).Hash; residentSources = $residentSources
    residentShutdown = $resident.shutdown; residentCleanup = $resident.cleanup; residentTimeoutSeconds = $residentTimeout
    fontsSha256 = (Get-FileHash -LiteralPath (Join-Path $OutputDirectory 'fonts.json')).Hash
    os = [Runtime.InteropServices.RuntimeInformation]::OSDescription; architecture = [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString(); processors = [Environment]::ProcessorCount
    requestedLocale = 'en_US.UTF-8'; documentLocale = 'en-US'; requestedTimezone = 'UTC'; osTimezone = [TimeZoneInfo]::Local.Id
    coldScope = 'CLI launch through process exit and stdout/stderr drain; includes startup/JIT, CLI reporting and shutdown. Profile preparation, validation, hashing and log persistence excluded. Native includes a small JSON report.'
    residentScope = 'Warm server/process; complete file load/conversion/export/close or awaited stream disposal. One warmup per scenario/policy; setup, validation and full-GC observations excluded.'
    interpretation = 'Both file-to-file output scopes meet declared content/SDK intent. Office import/layout/recalculation and UNO IPC are intrinsic reference work; native preserves formula caches without evaluation. OS caches may be warm; no disk-durability barrier. Neither universal nor visual output equivalence is claimed.'
    memory = 'Managed allocation/admission/retained-heap counters are native-only. No reference allocator or retained-heap comparison is claimed.'
} | ConvertTo-Json -Depth 18 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'receipt.json') -Encoding utf8
Write-Output "Exploratory cold/resident observations and qualified outputs retained in $OutputDirectory."
