param(
    [string] $DotNet = 'dotnet',
    [string] $FixtureCatalog = (Join-Path $PSScriptRoot 'PackageConsumer/fixtures.json')
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repoRoot = Split-Path -Parent $PSScriptRoot
$FixtureCatalog = [IO.Path]::GetFullPath($FixtureCatalog)
$projectPath = Join-Path $repoRoot 'src/Lokad.OdsOox/Lokad.OdsOox.csproj'
[xml] $project = Get-Content -LiteralPath $projectPath -Raw
$packageVersion = [string] $project.Project.PropertyGroup.Version
$feed = Join-Path $repoRoot 'artifacts/nuget'
$packagePath = Join-Path $feed "Lokad.OdsOox.$packageVersion.nupkg"
$symbolsPath = Join-Path $feed "Lokad.OdsOox.$packageVersion.snupkg"
if (-not (Test-Path -LiteralPath $packagePath)) { throw "Pack Release first: $packagePath" }
if (-not (Test-Path -LiteralPath $symbolsPath)) { throw 'Missing symbol package.' }

$packageHash = (Get-FileHash -LiteralPath $packagePath -Algorithm SHA256).Hash
$symbolsHash = (Get-FileHash -LiteralPath $symbolsPath -Algorithm SHA256).Hash
$documentation = @('README.md') + @(
    Get-ChildItem -LiteralPath (Join-Path $repoRoot 'docs') -File -Filter '*.md' |
        ForEach-Object { 'docs/' + $_.Name })
$archive = [System.IO.Compression.ZipFile]::OpenRead($packagePath)
try {
    foreach ($name in @('LICENSE.txt', 'icon.png',
        'lib/net10.0/Lokad.OdsOox.dll', 'lib/net11.0/Lokad.OdsOox.dll',
        'lib/net10.0/Lokad.OdsOox.xml', 'lib/net11.0/Lokad.OdsOox.xml')) {
        if ($null -eq $archive.GetEntry($name)) { throw "Missing package entry: $name" }
    }
    $packagedDocumentation = @($archive.Entries | Where-Object {
        $_.FullName -ceq 'README.md' -or $_.FullName -cmatch '^docs/[^/]+\.md$'
    })
    if ($packagedDocumentation.Count -ne $documentation.Count) {
        throw 'Packaged documentation inventory differs from the checkout.'
    }
    foreach ($name in $documentation) {
        $entry = $archive.GetEntry($name)
        if ($null -eq $entry) { throw "Missing package entry: $name" }
        $expectedHash = (Get-FileHash -LiteralPath (Join-Path $repoRoot $name) -Algorithm SHA256).Hash
        $stream = $entry.Open()
        try {
            $actualHash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash
        } finally { $stream.Dispose() }
        if ($actualHash -ne $expectedHash) { throw "Packaged documentation differs from the checkout: $name" }
    }
    $nuspecEntry = @($archive.Entries | Where-Object FullName -Like '*.nuspec')
    if ($nuspecEntry.Count -ne 1) { throw 'Expected one package manifest.' }
    $reader = [System.IO.StreamReader]::new($nuspecEntry[0].Open())
    try { [xml] $manifest = $reader.ReadToEnd() } finally { $reader.Dispose() }
    if ($manifest.SelectNodes("//*[local-name()='dependency']").Count -ne 0) {
        throw 'Runtime NuGet dependencies are not permitted.'
    }
    $iconStream = $archive.GetEntry('icon.png').Open()
    try {
        $header = [byte[]]::new(24)
        $iconStream.ReadExactly($header)
        if ([Convert]::ToHexString($header[0..7]) -ne '89504E470D0A1A0A' -or
            [Convert]::ToHexString($header[12..23]) -ne '494844520000008000000080') {
            throw 'Package icon must be a 128 by 128 PNG.'
        }
    } finally { $iconStream.Dispose() }
} finally { $archive.Dispose() }

# A fresh directory outside the checkout prevents inherited build props and project references.
$runId = [guid]::NewGuid().ToString('N')
$tempRoot = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).ProviderPath
$consumerRoot = Join-Path $tempRoot ('Lokad.OdsOox-consumer-' + $runId)
$evidenceRoot = Join-Path $repoRoot "artifacts/package-consumers/$runId"
New-Item -ItemType Directory -Path $consumerRoot | Out-Null
$qualifiedRuns = @{}
$qualified = $false
$failure = $null
$catalogHash = $null
$documentationLinks = $false
$symbolsVerified = $false
Push-Location $repoRoot
try {
    foreach ($file in @('PackageConsumer.csproj', 'Program.cs', 'ExampleMemoryScope.cs', 'FixtureCatalog.cs', 'CatalogConsumer.cs')) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot "PackageConsumer/$file") -Destination $consumerRoot
    }
    $fixtureTool = Join-Path $repoRoot 'tools/FixtureTool/bin/Release/net11.0/FixtureTool.dll'
    if (-not (Test-Path -LiteralPath $fixtureTool)) { throw 'Build the full solution in Release before package verification.' }
    & $DotNet $fixtureTool package-docs $packagePath
    if ($LASTEXITCODE -ne 0) { throw 'Packaged documentation links failed verification.' }
    $documentationLinks = $true
    & $DotNet $fixtureTool package-symbols $packagePath $symbolsPath
    if ($LASTEXITCODE -ne 0) { throw 'Packaged symbols failed verification.' }
    $symbolsVerified = $true
    $catalogHash = (Get-FileHash -LiteralPath $FixtureCatalog -Algorithm SHA256).Hash
    & $DotNet $fixtureTool installed-prepare $FixtureCatalog $repoRoot $consumerRoot
    if ($LASTEXITCODE -ne 0) { throw 'Installed-fixture catalog preparation failed.' }
    $escapedFeed = [System.Security.SecurityElement]::Escape($feed)
    Set-Content -LiteralPath (Join-Path $consumerRoot 'NuGet.Config') -Encoding utf8 -Value (
        '<configuration><packageSources><clear /><add key="local" value="' + $escapedFeed + '" /></packageSources></configuration>')
    $consumerProject = Join-Path $consumerRoot 'PackageConsumer.csproj'
    & $DotNet restore $consumerProject --configfile (Join-Path $consumerRoot 'NuGet.Config') --packages (Join-Path $consumerRoot 'packages') "-p:OdsOoxPackageVersion=$packageVersion" --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Isolated package restore failed.' }
    foreach ($framework in @('net11.0', 'net10.0')) {
        & $DotNet build $consumerProject -c Release -f $framework --no-restore "-p:OdsOoxPackageVersion=$packageVersion" --nologo
        if ($LASTEXITCODE -ne 0) { throw "Package consumer build failed on $framework." }
        $installedConsumer = Join-Path $consumerRoot "bin/Release/$framework/PackageConsumer.dll"
        $results = Join-Path $consumerRoot "results/$framework"
        & $DotNet $installedConsumer verify $results
        if ($LASTEXITCODE -ne 0) { throw "Package consumer failed on $framework." }
        & $DotNet $fixtureTool installed-verify $FixtureCatalog $repoRoot $consumerRoot $results $framework $packagePath
        if ($LASTEXITCODE -ne 0) { throw "Independent installed-package checks failed on $framework." }
        $qualifiedRuns[$framework] = Get-Content -LiteralPath (Join-Path $results 'qualified.json') -Raw | ConvertFrom-Json
    }
    if ((Get-FileHash -LiteralPath $packagePath -Algorithm SHA256).Hash -ne $packageHash) { throw 'Package changed during qualification.' }
    if ((Get-FileHash -LiteralPath $symbolsPath -Algorithm SHA256).Hash -ne $symbolsHash) { throw 'Symbol package changed during qualification.' }
    $qualified = $true
} catch {
    $failure = $_
    throw
} finally {
    Pop-Location
    try {
        New-Item -ItemType Directory -Path $evidenceRoot | Out-Null
        if (Test-Path -LiteralPath $FixtureCatalog) { Copy-Item -LiteralPath $FixtureCatalog -Destination (Join-Path $evidenceRoot 'catalog-request.json') }
        foreach ($item in @('fixtures.json', 'prepared.json', 'fixtures', 'results')) {
            $path = Join-Path $consumerRoot $item
            if (Test-Path -LiteralPath $path) { Copy-Item -LiteralPath $path -Destination $evidenceRoot -Recurse }
        }
        $receipt = @{
            qualified = $qualified
            package = $packagePath
            sha256 = $packageHash
            symbolsSha256 = $symbolsHash
            symbolsVerified = $symbolsVerified
            catalog = [IO.Path]::GetFullPath($FixtureCatalog)
            catalogSha256 = $catalogHash
            frameworks = @($qualifiedRuns.Keys | Sort-Object)
            runs = $qualifiedRuns
            icon = '128x128 PNG'
            runtimeDependencies = 0
            documentationLinks = $documentationLinks
            consumerDirectory = $consumerRoot
            evidenceDirectory = $evidenceRoot
            failure = $(if ($null -eq $failure) { $null } else { $failure.Exception.Message })
            utc = [DateTime]::UtcNow.ToString('O')
        }
        $json = $receipt | ConvertTo-Json -Depth 12
        Set-Content -LiteralPath (Join-Path $evidenceRoot 'summary.json') -Value $json -Encoding utf8
        Set-Content -LiteralPath (Join-Path $repoRoot 'artifacts/package-consumer.json') -Value $json -Encoding utf8
    } catch {
        if ($null -eq $failure) { throw }
        Write-Warning "Evidence retention failed: $($_.Exception.Message)"
    }
}

# Both evidence receipts are written before a successful run releases its build and cache.
$consumerDirectory = Get-Item -LiteralPath $consumerRoot -Force
if ($consumerDirectory.FullName -cne $consumerRoot -or -not $consumerDirectory.PSIsContainer -or
    ($consumerDirectory.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
    (Get-ChildItem -LiteralPath $consumerRoot -Force -Recurse -Attributes ReparsePoint | Select-Object -First 1)) {
    throw "Unexpected package consumer directory: $consumerRoot"
}
Remove-Item -LiteralPath $consumerRoot -Recurse -Force

Write-Output "Qualified exact local package assets and all catalog inputs on both frameworks: $packagePath"
Write-Output "Consumer inputs, outputs and receipts retained at $evidenceRoot"
