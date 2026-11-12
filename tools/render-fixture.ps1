param(
    [Parameter(Mandatory)] [string] $Soffice,
    [Parameter(Mandatory)] [string] $Ghostscript,
    [Parameter(Mandatory)] [string] $Source,
    [Parameter(Mandatory)] [string] $Target,
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [int] $TimeoutSeconds = 90
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'ReferenceProcess.ps1')
$repoRoot = Split-Path -Parent $PSScriptRoot
$pin = [System.Text.Json.JsonSerializer]::Deserialize[Collections.Generic.Dictionary[string,string]](
    [IO.File]::ReadAllText((Join-Path $repoRoot 'tests/fixtures/reference-pin.json')))
$Soffice = (Resolve-Path -LiteralPath $Soffice).Path
$Ghostscript = (Resolve-Path -LiteralPath $Ghostscript).Path
if ((Get-FileHash -LiteralPath $Soffice).Hash -ne $pin['executableSha256']) { throw 'Reference executable differs from the pin.' }
$Source = (Resolve-Path -LiteralPath $Source).Path
$Target = (Resolve-Path -LiteralPath $Target).Path
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Use a fresh rendering output directory.' }
New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
$filter = switch ([IO.Path]::GetExtension($Source)) {
    '.ods' { 'pdf:calc_pdf_Export' }
    '.odt' { 'pdf:writer_pdf_Export' }
    default { throw 'Expected an ODS or ODT source.' }
}
$rendererVersion = Invoke-ReferenceProcess $Ghostscript @('--version') (Join-Path $OutputDirectory 'renderer-version.log') $TimeoutSeconds
$pages = @{}
foreach ($side in @('source', 'target')) {
    $directory = Join-Path $OutputDirectory $side
    $profile = Join-Path $directory 'profile'
    New-Item -ItemType Directory -Path (Join-Path $profile 'user') -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $profile 'user/registrymodifications.xcu') -Encoding utf8 -Value @'
<?xml version="1.0" encoding="UTF-8"?>
<oor:items xmlns:oor="http://openoffice.org/2001/registry"><item oor:path="/org.openoffice.Setup/L10N"><prop oor:name="ooLocale" oor:op="fuse"><value>en-US</value></prop></item></oor:items>
'@
    $file = if ($side -eq 'source') { $Source } else { $Target }
    $profileUri = [Uri]::new($profile + [IO.Path]::DirectorySeparatorChar).AbsoluteUri
    $null = Invoke-ReferenceProcess $Soffice @("-env:UserInstallation=$profileUri", '-env:UILocale=en-US',
        '--headless', '--nologo', '--nodefault', '--norestore', '--convert-to', $filter,
        '--outdir', $directory, $file) (Join-Path $directory 'conversion.log') $TimeoutSeconds
    $pdf = Join-Path $directory ([IO.Path]::GetFileNameWithoutExtension($file) + '.pdf')
    if (-not (Test-Path -LiteralPath $pdf)) { throw 'PDF export did not produce a file.' }
    foreach ($device in @('ppmraw', 'png16m')) {
        $extension = if ($device -eq 'ppmraw') { 'ppm' } else { 'png' }
        $null = Invoke-ReferenceProcess $Ghostscript @('-dBATCH', '-dNOPAUSE', '-dSAFER', "-sDEVICE=$device", '-r96',
            ('-sOutputFile=' + (Join-Path $directory "page-%03d.$extension")), $pdf) (Join-Path $directory "$device.log") $TimeoutSeconds
    }
    $pages[$side] = @(Get-ChildItem -LiteralPath $directory -Filter '*.ppm' | Sort-Object Name | ForEach-Object {
        @{ page = $_.Name; sha256 = (Get-FileHash -LiteralPath $_.FullName).Hash }
    })
    if ($pages[$side].Count -eq 0) { throw 'Rasterizer did not produce pages.' }
}
$sourceHashes = @($pages['source'] | ForEach-Object { $_.sha256 })
$targetHashes = @($pages['target'] | ForEach-Object { $_.sha256 })
$pixelsEqual = $sourceHashes.Count -eq $targetHashes.Count -and
    [Linq.Enumerable]::SequenceEqual([string[]]$sourceHashes, [string[]]$targetHashes)
$receipt = @{
    sourceSha256 = (Get-FileHash -LiteralPath $Source).Hash
    targetSha256 = (Get-FileHash -LiteralPath $Target).Hash
    reference = $pin; renderer = $rendererVersion
    rendererSha256 = (Get-FileHash -LiteralPath $Ghostscript).Hash
    dpi = 96; rasterFormat = 'PPM RGB, exact page bytes'; pixelsEqual = $pixelsEqual; pages = $pages
    note = 'This compares source and supplied target with the pinned reference renderer. Editable content, package equality and renderer/OS coverage require separate evidence.'
}
$options = [System.Text.Json.JsonSerializerOptions]::new()
$options.WriteIndented = $true
[IO.File]::WriteAllText((Join-Path $OutputDirectory 'receipt.json'), [System.Text.Json.JsonSerializer]::Serialize($receipt, $options))
Write-Output "Rendered page equality: $pixelsEqual; evidence in $OutputDirectory"
