param(
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [string] $DotNet = 'dotnet'
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false # Several compiler failures are the expected result.
Set-StrictMode -Version Latest
$repo = Split-Path -Parent $PSScriptRoot
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Use a fresh runtime-policy evidence directory.' }
New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
$cases = @(Get-Content -Raw (Join-Path $PSScriptRoot 'runtime-policy-examples.json') | ConvertFrom-Json)
if ($cases.Count -eq 0 -or @($cases.name | Sort-Object -Unique).Count -ne $cases.Count) { throw 'Capability examples must have unique names.' }
if (@($cases | Where-Object { $_.name -notmatch '^[A-Za-z][A-Za-z0-9]*$' }).Count -ne 0) { throw 'Capability example names must be plain file identifiers.' }
$props = [Security.SecurityElement]::Escape((Join-Path $repo 'Directory.Build.props'))
$versions = [Security.SecurityElement]::Escape((Join-Path $repo 'Directory.Packages.props'))
$policy = [Security.SecurityElement]::Escape((Join-Path $repo 'build/RuntimePolicy.props'))
$project = @"
<Project>
  <PropertyGroup>
    <DirectoryBuildPropsPath>$props</DirectoryBuildPropsPath>
    <DirectoryPackagesPropsPath>$versions</DirectoryPackagesPropsPath>
  </PropertyGroup>
  <Import Project="Sdk.props" Sdk="Microsoft.NET.Sdk" />
  <Import Project="$policy" />
  <Import Project="Sdk.targets" Sdk="Microsoft.NET.Sdk" />
</Project>
"@
$safe = @'
public static class ManagedExample
{
    public static string Run()
    {
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("<r/>"));
        using var reader = System.Xml.XmlReader.Create(stream, new() { XmlResolver = null });
        ReadOnlySpan<byte> signature = [1, 2, 3];
        Span<char> cells = stackalloc char[3];
        cells[0] = (char)signature[0];
        return new Uri("https://example.invalid/").Host + System.Net.WebUtility.HtmlDecode("&amp;")
            + System.Xml.Linq.XDocument.Parse("<r/>").Root?.Name + cells.Length;
    }
}
'@
$runs = [Collections.Generic.List[object]]::new()
$complete = $false
$sources = @('build/RuntimePolicy.props', 'build/BannedSymbols.txt', 'Directory.Build.props', 'Directory.Packages.props',
    'src/Lokad.OdsOox/Lokad.OdsOox.csproj', 'src/Lokad.OdsOox/packages.lock.json', 'tools/runtime-policy-examples.json', 'tools/verify-runtime-policy.ps1')
$hashes = [ordered]@{}
foreach ($source in $sources) { $hashes[$source] = (Get-FileHash (Join-Path $repo $source) -Algorithm SHA256).Hash }
function Save-Receipt {
    [ordered]@{ complete = $complete; examples = $cases.Count; sources = $hashes; runs = @($runs.ToArray()) } |
        ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'receipt.json') -Encoding utf8
}
function Build-Example([string] $directory, [string] $framework, [string] $mode, [string[]] $extra) {
    $log = Join-Path $directory "$framework-$mode.log"
    $sarif = Join-Path $directory "$framework-$mode.sarif"
    & $DotNet build (Join-Path $directory 'PolicyExample.csproj') -c Release -f $framework --no-restore --nologo "-p:ErrorLog=$sarif%2Cversion=2.1" @extra *> $log
    $exit = $LASTEXITCODE
    $messages = Get-Content -Raw -LiteralPath $log
    $diagnosed = @()
    switch ($mode) {
        'allowed' { if ($exit -ne 0 -or $messages -notmatch '0 Warning\(s\)') { throw "Managed example failed: $log" } }
        'banned' {
            if ($exit -eq 0 -or -not (Test-Path -LiteralPath $sarif)) { throw "Banned APIs passed or have no compiler evidence: $log" }
            $results = @((Get-Content -Raw -LiteralPath $sarif | ConvertFrom-Json).runs[0].results | Where-Object { $_.ruleId -eq 'RS0030' -and $_.level -eq 'error' })
            foreach ($case in $cases) {
                $found = @($results | Where-Object { $_.locations[0].physicalLocation.artifactLocation.uri -match ('(^|/)' + [regex]::Escape($case.name) + '\.cs$') })
                if ($found.Count -eq 0) { throw "Missing error-level RS0030 for $($case.name) on $framework. See $sarif" }
            }
            $diagnosed = @($cases.name)
        }
        'unsafe' { if ($exit -eq 0 -or $messages -notmatch 'CS0227') { throw "Unsafe source was not rejected: $log" } }
        'override' { if ($exit -eq 0 -or $messages -notmatch 'ODS0001') { throw "Unsafe build override was not rejected: $log" } }
    }
    $runs.Add([ordered]@{ framework = $framework; mode = $mode; exitCode = $exit; diagnosed = $diagnosed; log = $log; sarif = $sarif })
    Save-Receipt
    Write-Output "$framework $mode verified"
}
try {
    Save-Receipt
    foreach ($group in @('allowed', 'banned', 'unsafe')) {
        $directory = Join-Path $OutputDirectory $group
        New-Item -ItemType Directory -Path $directory | Out-Null
        Set-Content -LiteralPath (Join-Path $directory 'PolicyExample.csproj') -Value $project -Encoding utf8
        Copy-Item -LiteralPath (Join-Path $repo 'src/Lokad.OdsOox/packages.lock.json') -Destination (Join-Path $directory 'packages.lock.json')
        switch ($group) {
            'allowed' { Set-Content -LiteralPath (Join-Path $directory 'Managed.cs') -Value $safe -Encoding utf8 }
            'banned' { foreach ($case in $cases) { Set-Content -LiteralPath (Join-Path $directory ($case.name + '.cs')) -Value $case.source -Encoding utf8 } }
            'unsafe' { Set-Content -LiteralPath (Join-Path $directory 'Unsafe.cs') -Value 'public unsafe class PointerExample { public int* Value; }' -Encoding utf8 }
        }
        & $DotNet restore (Join-Path $directory 'PolicyExample.csproj') --locked-mode --nologo *> (Join-Path $directory 'restore.log')
        if ($LASTEXITCODE -ne 0) { throw "Controlled project locked restore failed: $directory" }
        foreach ($framework in @('net11.0', 'net10.0')) {
            Build-Example $directory $framework $group @()
            if ($group -eq 'unsafe') { Build-Example $directory $framework 'override' @('-p:AllowUnsafeBlocks=true') }
        }
    }
    foreach ($source in $sources) {
        if ($hashes[$source] -ne (Get-FileHash (Join-Path $repo $source) -Algorithm SHA256).Hash) { throw "Runtime policy source changed during validation: $source" }
    }
    $complete = $true
    Save-Receipt
}
catch { Save-Receipt; throw }
Write-Output "Runtime capability/build-policy controls passed: $OutputDirectory"
