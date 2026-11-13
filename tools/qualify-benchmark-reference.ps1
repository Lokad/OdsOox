param(
    [Parameter(Mandatory)] [string] $Soffice,
    [Parameter(Mandatory)] [string] $Distribution,
    [Parameter(Mandatory)] [string] $InputDirectory,
    [Parameter(Mandatory)] [string] $NativeVerification,
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [int] $Repeats = 2,
    [int] $TimeoutSeconds = 240,
    [string] $DotNet = 'dotnet'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'ReferenceProcess.ps1')
if ($Repeats -lt 2 -or $TimeoutSeconds -lt 1) { throw 'At least two repeats and a positive timeout are required.' }
if (-not $IsWindows) { throw 'The current reference distribution pin is Windows-specific.' }
$repo = Split-Path -Parent $PSScriptRoot
$pin = Get-Content -LiteralPath (Join-Path $repo 'tests/fixtures/reference-pin.json') -Raw | ConvertFrom-Json
$Soffice = (Resolve-Path -LiteralPath $Soffice).Path
$Distribution = (Resolve-Path -LiteralPath $Distribution).Path
$InputDirectory = (Resolve-Path -LiteralPath $InputDirectory).Path
$NativeVerification = (Resolve-Path -LiteralPath $NativeVerification).Path
if ((Get-FileHash -LiteralPath $Soffice).Hash -ne $pin.executableSha256 -or
    (Get-FileHash -LiteralPath $Distribution).Hash -ne $pin.distributionSha256) { throw 'Reference identity differs from the pinned distribution/executable.' }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Use a fresh qualification directory; prior findings must remain intact.' }
New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
$tool = Join-Path $repo 'tools/Benchmarks/bin/Release/net11.0/Benchmarks.dll'
$fixtureTool = Join-Path $repo 'tools/FixtureTool/bin/Release/net11.0/FixtureTool.dll'
$fixtureToolHash = (Get-FileHash -LiteralPath $fixtureTool).Hash
& $DotNet $tool comparison-controls $InputDirectory $NativeVerification (Join-Path $OutputDirectory 'controls')
if ($LASTEXITCODE -ne 0) { throw 'Native identities or comparison controls failed.' }
Copy-Item -LiteralPath $NativeVerification -Destination (Join-Path $OutputDirectory 'native-verification.json')
$version = Invoke-ReferenceProcess $Soffice @('--version') (Join-Path $OutputDirectory 'version.log') $TimeoutSeconds
if (-not $version.Contains($pin.version) -or -not $version.Contains($pin.buildId)) { throw 'Reference version/build identity differs from the pin.' }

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
$fonts | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'fonts.json') -Encoding utf8
$manifestPath = Join-Path $InputDirectory 'workloads.json'
$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
$runs = @()
foreach ($case in $manifest.Cases) {
    $sourcePath = Join-Path $InputDirectory $case.Source
    if ((Get-FileHash -LiteralPath $sourcePath).Hash -ne $case.Sha256) { throw 'Source package identity changed.' }
    $spreadsheet = $case.Source.EndsWith('.ods', [StringComparison]::Ordinal)
    $filter = if ($spreadsheet) { 'xlsx:Calc Office Open XML' } else { 'docx:Office Open XML Text' }
    $extension = if ($spreadsheet) { '.xlsx' } else { '.docx' }
    for ($repeat = 1; $repeat -le $Repeats; $repeat++) {
        $runName = $case.Name + '-' + $repeat
        $run = Join-Path $OutputDirectory $runName
        $profilePath = Join-Path $run 'profile'
        New-Item -ItemType Directory -Path (Join-Path $profilePath 'user') -Force | Out-Null
        [IO.File]::WriteAllText((Join-Path $profilePath 'user/registrymodifications.xcu'), @'
<?xml version="1.0" encoding="UTF-8"?>
<oor:items xmlns:oor="http://openoffice.org/2001/registry"><item oor:path="/org.openoffice.Setup/L10N"><prop oor:name="ooLocale" oor:op="fuse"><value>en-US</value></prop></item></oor:items>
'@)
        $profileUri = [Uri]::new($profilePath + [IO.Path]::DirectorySeparatorChar).AbsoluteUri
        $null = Invoke-ReferenceProcess $Soffice @("-env:UserInstallation=$profileUri", '-env:UILocale=en-US',
            '--headless', '--nologo', '--nodefault', '--norestore', '--convert-to', $filter, '--outdir', $run, $sourcePath) (Join-Path $run 'conversion.log') $TimeoutSeconds
        $target = Join-Path $run ($case.Name + $extension)
        if (-not (Test-Path -LiteralPath $target) -or (Get-Item -LiteralPath $target).Length -eq 0) { throw 'Reference produced no completed output.' }
        & $DotNet $tool compare-output $InputDirectory $case.Name $target (Join-Path $run 'intent.json')
        if ($LASTEXITCODE -notin @(0, 1)) { throw 'Comparison checker failed.' }
        $intent = Get-Content -LiteralPath (Join-Path $run 'intent.json') -Raw | ConvertFrom-Json
        $native = Join-Path (Split-Path $NativeVerification) ($case.Name + '-Unbounded' + $extension)
        & $DotNet $fixtureTool compare $native $target > (Join-Path $run 'native-package-comparison.json')
        if ($LASTEXITCODE -notin @(0, 1)) { throw 'Native/reference package comparison failed.' }
        if ($repeat -gt 1) {
            $first = Join-Path (Join-Path $OutputDirectory ($case.Name + '-1')) ($case.Name + $extension)
            & $DotNet $fixtureTool compare $first $target > (Join-Path $run 'reference-repeat-comparison.json')
            if ($LASTEXITCODE -notin @(0, 1)) { throw 'Reference-repeat package comparison failed.' }
        }
        if ((Get-FileHash -LiteralPath $sourcePath).Hash -ne $case.Sha256) { throw 'Source changed during reference conversion.' }
        $runs += @{
            scenario = $case.Name; repeat = $repeat; inputSha256 = $case.Sha256; filter = $filter
            target = $runName + '/' + $case.Name + $extension; outputSha256 = (Get-FileHash -LiteralPath $target).Hash
            outputBytes = (Get-Item -LiteralPath $target).Length
            benchmarkIntentMet = $intent.benchmarkIntentMet; schemaAndOpcValid = $intent.schemaAndOpcValid
            eligibleForDeclaredContentScope = $intent.benchmarkIntentMet -and $intent.schemaAndOpcValid
        }
        $runs | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'progress.json') -Encoding utf8
        Write-Output "$runName`: content=$($intent.benchmarkIntentMet), schema/OPC=$($intent.schemaAndOpcValid)."
    }
}
if ((Get-FileHash -LiteralPath $fixtureTool).Hash -ne $fixtureToolHash) { throw 'Fixture checker binary changed during reference qualification.' }
@{
    reference = $pin; version = $version; runs = $runs; repeats = $Repeats
    inputManifestSha256 = (Get-FileHash -LiteralPath $manifestPath).Hash
    nativeVerificationSha256 = (Get-FileHash -LiteralPath $NativeVerification).Hash
    checkerSha256 = (Get-FileHash -LiteralPath $tool).Hash
    fixtureToolSha256 = $fixtureToolHash
    fontsSha256 = (Get-FileHash -LiteralPath (Join-Path $OutputDirectory 'fonts.json')).Hash
    os = [Runtime.InteropServices.RuntimeInformation]::OSDescription
    requestedProcessLocale = 'en_US.UTF-8'; documentLocale = 'en-US'; requestedProcessTimezone = 'UTC'; osTimezone = [TimeZoneInfo]::Local.Id
    normalizer = '1-empty-allowlist'; timing = 'No performance measurement or speed comparison; qualify output meaning first.'
    scope = 'Content/OPC/SDK, raw packages, uncompressed payloads and exact normalized packages are separate results. Visual equivalence is not claimed.'
} | ConvertTo-Json -Depth 15 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'receipt.json') -Encoding utf8
Write-Output "Reference qualification retained in $OutputDirectory. Findings remain explicit; excluded cases are not equivalent-output performance results."
