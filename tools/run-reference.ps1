param(
    [Parameter(Mandatory)] [string] $Soffice,
    [Parameter(Mandatory)] [string] $Distribution,
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [int] $Repeats = 3,
    [int] $TimeoutSeconds = 90,
    [string] $DotNet = 'dotnet',
    [string[]] $Fixtures = @(),
    [switch] $VerifyFrozen
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'ReferenceProcess.ps1')
if ($Repeats -lt 2 -or $TimeoutSeconds -lt 1) { throw 'At least two repeats and a positive timeout are required.' }
$repoRoot = Split-Path -Parent $PSScriptRoot
$pin = [System.Text.Json.JsonSerializer]::Deserialize[Collections.Generic.Dictionary[string,string]](
    [IO.File]::ReadAllText((Join-Path $repoRoot 'tests/fixtures/reference-pin.json')))
$jsonOptions = [System.Text.Json.JsonSerializerOptions]::new()
$jsonOptions.WriteIndented = $true
function Write-JsonFile([object] $Value, [string] $Path) {
    [IO.File]::WriteAllText($Path, [System.Text.Json.JsonSerializer]::Serialize($Value, $jsonOptions))
}
$Soffice = (Resolve-Path -LiteralPath $Soffice).Path
$Distribution = (Resolve-Path -LiteralPath $Distribution).Path
if ((Get-FileHash -LiteralPath $Distribution -Algorithm SHA256).Hash -ne $pin['distributionSha256']) {
    throw 'Reference distribution hash differs from the pin.'
}
if ((Get-FileHash -LiteralPath $Soffice -Algorithm SHA256).Hash -ne $pin['executableSha256']) {
    throw 'Reference executable hash differs from the pin.'
}
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Use a fresh output directory; raw evidence must not be overwritten.' }
New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
$tool = Join-Path $repoRoot 'tools/FixtureTool/bin/Release/net11.0/FixtureTool.dll'
if (-not (Test-Path -LiteralPath $tool)) { throw 'Build FixtureTool in Release first.' }

$version = Invoke-ReferenceProcess $Soffice @('--version') (Join-Path $OutputDirectory 'version.log') $TimeoutSeconds
$fontRecords = @()
$fontDirectories = @(
    @{ label = 'system'; path = (Join-Path $env:WINDIR 'Fonts') },
    @{ label = 'user'; path = (Join-Path $env:LOCALAPPDATA 'Microsoft/Windows/Fonts') },
    @{ label = 'reference'; path = (Join-Path (Split-Path (Split-Path $Soffice)) 'share/fonts') }
)
foreach ($fontDirectory in $fontDirectories) {
    if (Test-Path -LiteralPath $fontDirectory.path) {
        foreach ($font in Get-ChildItem -LiteralPath $fontDirectory.path -Recurse -File | Sort-Object FullName) {
            $fontRecords += [ordered]@{ source = $fontDirectory.label; name = $font.Name; sha256 = (Get-FileHash -LiteralPath $font.FullName).Hash }
        }
    }
}
$fontPath = Join-Path $OutputDirectory 'fonts.json'
Write-JsonFile $fontRecords $fontPath
$runs = @()
$inputs = @(Get-ChildItem (Join-Path $repoRoot 'tests/fixtures/input') -File | Sort-Object Name)
foreach ($fixtureName in $Fixtures) {
    if ($fixtureName -notin $inputs.Name) { throw "Unknown corpus fixture: $fixtureName" }
}
if ($Fixtures.Count -gt 0) { $inputs = @($inputs | Where-Object { $_.Name -in $Fixtures }) }
$verificationFailed = $false
foreach ($fixtureInput in $inputs) {
    $isSpreadsheet = $fixtureInput.Extension -eq '.ods'
    $filter = if ($isSpreadsheet) { 'xlsx:Calc Office Open XML' } else { 'docx:Office Open XML Text' }
    $extension = if ($isSpreadsheet) { '.xlsx' } else { '.docx' }
    for ($repeat = 1; $repeat -le $Repeats; $repeat++) {
        $runName = $fixtureInput.BaseName + '-' + $repeat
        $runDirectory = Join-Path $OutputDirectory $runName
        $profile = Join-Path $runDirectory 'profile'
        New-Item -ItemType Directory -Path (Join-Path $profile 'user') -Force | Out-Null
        # Set the document locale as well as the UI/process locale in each isolated profile.
        Set-Content -LiteralPath (Join-Path $profile 'user/registrymodifications.xcu') -Encoding utf8 -Value @'
<?xml version="1.0" encoding="UTF-8"?>
<oor:items xmlns:oor="http://openoffice.org/2001/registry"><item oor:path="/org.openoffice.Setup/L10N"><prop oor:name="ooLocale" oor:op="fuse"><value>en-US</value></prop></item></oor:items>
'@
        $profileUri = [Uri]::new($profile + [IO.Path]::DirectorySeparatorChar).AbsoluteUri
        $log = Invoke-ReferenceProcess $Soffice @("-env:UserInstallation=$profileUri", '-env:UILocale=en-US',
            '--headless', '--nologo', '--nodefault', '--norestore', '--convert-to', $filter,
            '--outdir', $runDirectory, $fixtureInput.FullName) (Join-Path $runDirectory 'conversion.log') $TimeoutSeconds
        $output = Join-Path $runDirectory ($fixtureInput.BaseName + $extension)
        if (-not (Test-Path -LiteralPath $output) -or (Get-Item -LiteralPath $output).Length -eq 0) {
            throw "Reference did not produce $output. $log"
        }
        $validation = & $DotNet $tool validate $output
        $validationExit = $LASTEXITCODE
        if ($validationExit -notin @(0, 1)) { throw 'Validation tool failed.' }
        $validation | Set-Content -LiteralPath (Join-Path $runDirectory 'validation.json') -Encoding utf8
        $semantics = & $DotNet $tool semantic $output (Join-Path $repoRoot 'tests/fixtures/expectations.json') $fixtureInput.BaseName
        $semanticsExit = $LASTEXITCODE
        if ($semanticsExit -notin @(0, 1)) { throw 'Semantic tool failed.' }
        $semantics | Set-Content -LiteralPath (Join-Path $runDirectory 'semantics.json') -Encoding utf8
        $comparisonPath = $null
        $snapshotMatches = $null
        if ($VerifyFrozen -and $repeat -eq 1) {
            $frozen = Join-Path $repoRoot ('tests/fixtures/reference/' + $fixtureInput.BaseName + $extension)
            if (-not (Test-Path -LiteralPath $frozen)) { throw 'Frozen reference is missing.' }
            $snapshot = & $DotNet $tool compare $frozen $output
            if ($LASTEXITCODE -notin @(0, 1)) { throw 'Snapshot comparison tool failed.' }
            $snapshotMatches = $LASTEXITCODE -eq 0
            $snapshot | Set-Content -LiteralPath (Join-Path $runDirectory 'frozen-comparison.json') -Encoding utf8
            foreach ($gate in @('validation', 'semantics')) {
                $recorded = [System.Text.Json.JsonSerializer]::Deserialize[string[]]([IO.File]::ReadAllText(
                    (Join-Path $repoRoot ('tests/fixtures/reference/' + $fixtureInput.BaseName + '.' + $gate + '.json'))))
                $actual = [System.Text.Json.JsonSerializer]::Deserialize[string[]]([IO.File]::ReadAllText((Join-Path $runDirectory ($gate + '.json'))))
                if (-not [Linq.Enumerable]::SequenceEqual([string[]]$recorded, [string[]]$actual)) { $snapshotMatches = $false }
            }
            if (-not $snapshotMatches) { $verificationFailed = $true }
        }
        if ($repeat -gt 1) {
            $first = Join-Path (Join-Path $OutputDirectory ($fixtureInput.BaseName + '-1')) ($fixtureInput.BaseName + $extension)
            $comparison = & $DotNet $tool compare $first $output
            if ($LASTEXITCODE -notin @(0, 1)) { throw 'Comparison tool failed.' }
            $comparisonPath = $runName + '/comparison.json'
            $comparison | Set-Content -LiteralPath (Join-Path $OutputDirectory $comparisonPath) -Encoding utf8
        }
        $runs += @{
            input = $fixtureInput.Name; inputSha256 = (Get-FileHash -LiteralPath $fixtureInput.FullName).Hash
            repeat = $repeat; filter = $filter; output = $runName + '/' + $fixtureInput.BaseName + $extension
            outputSha256 = (Get-FileHash -LiteralPath $output).Hash
            schemaAndOpcValid = $validationExit -eq 0; semanticExpectationsMet = $semanticsExit -eq 0; comparison = $comparisonPath
            frozenPayloadAndFindingsMatch = $snapshotMatches
        }
    }
}
$receipt = @{
    reference = $pin; version = $version; utc = [DateTime]::UtcNow.ToString('O')
    os = [Runtime.InteropServices.RuntimeInformation]::OSDescription
    processLocale = 'en_US.UTF-8'; documentLocale = 'en-US'; processTimezone = 'UTC'
    osTimezone = [TimeZoneInfo]::Local.Id; fontsSha256 = (Get-FileHash -LiteralPath $fontPath).Hash
    normalizer = '1-empty-allowlist'; runs = $runs
}
Write-JsonFile $receipt (Join-Path $OutputDirectory 'receipt.json')
Write-Output "Reference evidence retained in $OutputDirectory (see receipt.json; mismatches are reported, not waived)."
if ($VerifyFrozen -and $verificationFailed) { throw 'Live reference differs from the frozen payload or recorded findings.' }
