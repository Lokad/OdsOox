param(
    [string] $DotNet = 'dotnet'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repoRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $repoRoot 'src/Lokad.OdsOox/Lokad.OdsOox.csproj'
[xml] $project = Get-Content -LiteralPath $projectPath -Raw
$packageVersion = [string] $project.Project.PropertyGroup.Version
$feed = Join-Path $repoRoot 'artifacts/nuget'
$packagePath = Join-Path $feed "Lokad.OdsOox.$packageVersion.nupkg"
if (-not (Test-Path -LiteralPath $packagePath)) { throw "Pack Release first: $packagePath" }
if (-not (Test-Path -LiteralPath (Join-Path $feed "Lokad.OdsOox.$packageVersion.snupkg"))) { throw 'Missing symbol package.' }

$packageHash = (Get-FileHash -LiteralPath $packagePath -Algorithm SHA256).Hash
$archive = [System.IO.Compression.ZipFile]::OpenRead($packagePath)
try {
    foreach ($name in @('README.md', 'LICENSE.txt', 'icon.png', 'docs/memory.md', 'docs/spreadsheets.md', 'docs/documents.md', 'docs/benchmarks.md', 'docs/qualification.md',
        'docs/csharp.md', 'docs/conversion-baseline.md', 'docs/properties.md',
        'lib/net10.0/Lokad.OdsOox.dll', 'lib/net11.0/Lokad.OdsOox.dll',
        'lib/net10.0/Lokad.OdsOox.xml', 'lib/net11.0/Lokad.OdsOox.xml')) {
        if ($null -eq $archive.GetEntry($name)) { throw "Missing package entry: $name" }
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
$consumerRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('Lokad.OdsOox-consumer-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $consumerRoot | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'PackageConsumer/PackageConsumer.csproj') -Destination $consumerRoot
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'PackageConsumer/Program.cs') -Destination $consumerRoot
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'PackageConsumer/ExampleMemoryScope.cs') -Destination $consumerRoot
$fixtureTool = Join-Path $repoRoot 'tools/FixtureTool/bin/Release/net11.0/FixtureTool.dll'
if (-not (Test-Path -LiteralPath $fixtureTool)) { throw 'Build the full solution in Release before package verification.' }
& $DotNet $fixtureTool package-docs $packagePath
if ($LASTEXITCODE -ne 0) { throw 'Packaged documentation links failed verification.' }
foreach ($fixture in @('typed', 'whitespace', 'date-style', 'formula')) {
    & $DotNet $fixtureTool create (Join-Path $repoRoot "tests/fixtures/features/conformant/$fixture.ods.xml") (Join-Path $consumerRoot "$fixture.ods")
    if ($LASTEXITCODE -ne 0) { throw 'Conformant consumer fixture packaging failed.' }
}
foreach ($fixture in @('number-formats', 'formulas', 'hyperlinks', 'print', 'views', 'print-headers', 'pictures', 'comments', 'validation', 'filters', 'conditional', 'list-validation', 'relative-names', 'validation-sources', 'validation-default-base')) {
    & $DotNet $fixtureTool create (Join-Path $repoRoot "tests/fixtures/features/$fixture.ods.xml") (Join-Path $consumerRoot "$fixture.ods")
    if ($LASTEXITCODE -ne 0) { throw 'Feature consumer fixture packaging failed.' }
}
$escapedFeed = [System.Security.SecurityElement]::Escape($feed)
& $DotNet $fixtureTool create (Join-Path $repoRoot 'tests/fixtures/authored/paragraphs.odt.xml') (Join-Path $consumerRoot 'paragraphs.odt')
if ($LASTEXITCODE -ne 0) { throw 'ODT consumer fixture packaging failed.' }
& $DotNet $fixtureTool create (Join-Path $repoRoot 'tests/fixtures/features/lists.odt.xml') (Join-Path $consumerRoot 'lists.odt')
if ($LASTEXITCODE -ne 0) { throw 'ODT list consumer fixture packaging failed.' }
& $DotNet $fixtureTool create (Join-Path $repoRoot 'tests/fixtures/features/tables.odt.xml') (Join-Path $consumerRoot 'tables.odt')
if ($LASTEXITCODE -ne 0) { throw 'ODT table consumer fixture packaging failed.' }
& $DotNet $fixtureTool create (Join-Path $repoRoot 'tests/fixtures/features/table-cascade.odt.xml') (Join-Path $consumerRoot 'table-cascade.odt')
if ($LASTEXITCODE -ne 0) { throw 'ODT table-property consumer fixture packaging failed.' }
Copy-Item -LiteralPath (Join-Path $repoRoot 'tests/fixtures/input/list-table.odt') -Destination $consumerRoot
& $DotNet $fixtureTool create (Join-Path $repoRoot 'tests/fixtures/features/document-links.odt.xml') (Join-Path $consumerRoot 'document-links.odt')
if ($LASTEXITCODE -ne 0) { throw 'ODT link consumer fixture packaging failed.' }
& $DotNet $fixtureTool create (Join-Path $repoRoot 'tests/fixtures/features/images.odt.xml') (Join-Path $consumerRoot 'images.odt')
if ($LASTEXITCODE -ne 0) { throw 'ODT image consumer fixture packaging failed.' }
& $DotNet $fixtureTool create (Join-Path $repoRoot 'tests/fixtures/features/headings.odt.xml') (Join-Path $consumerRoot 'headings.odt')
if ($LASTEXITCODE -ne 0) { throw 'ODT heading consumer fixture packaging failed.' }
& $DotNet $fixtureTool create (Join-Path $repoRoot 'tests/fixtures/features/pages.odt.xml') (Join-Path $consumerRoot 'pages.odt')
if ($LASTEXITCODE -ne 0) { throw 'ODT page consumer fixture packaging failed.' }
& $DotNet $fixtureTool create (Join-Path $repoRoot 'tests/fixtures/features/headers.odt.xml') (Join-Path $consumerRoot 'headers.odt')
if ($LASTEXITCODE -ne 0) { throw 'ODT header/footer consumer fixture packaging failed.' }
& $DotNet $fixtureTool create (Join-Path $repoRoot 'tests/fixtures/features/notes.odt.xml') (Join-Path $consumerRoot 'notes.odt')
if ($LASTEXITCODE -ne 0) { throw 'ODT note consumer fixture packaging failed.' }
& $DotNet $fixtureTool create (Join-Path $repoRoot 'tests/fixtures/features/fields.odt.xml') (Join-Path $consumerRoot 'fields.odt')
if ($LASTEXITCODE -ne 0) { throw 'ODT field consumer fixture packaging failed.' }
& $DotNet $fixtureTool create (Join-Path $repoRoot 'tests/fixtures/features/temporal.odt.xml') (Join-Path $consumerRoot 'temporal.odt')
if ($LASTEXITCODE -ne 0) { throw 'ODT temporal consumer fixture packaging failed.' }
& $DotNet $fixtureTool create (Join-Path $repoRoot 'tests/fixtures/features/metadata.odt.xml') (Join-Path $consumerRoot 'metadata.odt')
if ($LASTEXITCODE -ne 0) { throw 'ODT metadata consumer fixture packaging failed.' }
& $DotNet $fixtureTool create (Join-Path $repoRoot 'tests/fixtures/features/variables.odt.xml') (Join-Path $consumerRoot 'variables.odt')
if ($LASTEXITCODE -ne 0) { throw 'ODT variable consumer fixture packaging failed.' }
& $DotNet $fixtureTool create (Join-Path $repoRoot 'tests/fixtures/features/indexes.odt.xml') (Join-Path $consumerRoot 'indexes.odt')
if ($LASTEXITCODE -ne 0) { throw 'ODT index consumer fixture packaging failed.' }
& $DotNet $fixtureTool create (Join-Path $repoRoot 'tests/fixtures/features/metadata.ods.xml') (Join-Path $consumerRoot 'spreadsheet-metadata.ods')
if ($LASTEXITCODE -ne 0) { throw 'ODS metadata consumer fixture packaging failed.' }
Set-Content -LiteralPath (Join-Path $consumerRoot 'NuGet.Config') -Encoding utf8 -Value (
    '<configuration><packageSources><clear /><add key="local" value="' + $escapedFeed + '" /></packageSources></configuration>')
$consumerProject = Join-Path $consumerRoot 'PackageConsumer.csproj'
$cachePath = Join-Path $consumerRoot 'packages'
$metadataOutputs = @{}
Push-Location $repoRoot
try {
    & $DotNet restore $consumerProject --configfile (Join-Path $consumerRoot 'NuGet.Config') --packages $cachePath "-p:OdsOoxPackageVersion=$packageVersion" --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Isolated package restore failed.' }
    foreach ($framework in @('net11.0', 'net10.0')) {
        & $DotNet run --project $consumerProject -c Release -f $framework --no-restore "-p:OdsOoxPackageVersion=$packageVersion"
        if ($LASTEXITCODE -ne 0) { throw "Package consumer failed on $framework." }
        $installedConsumer = Join-Path $consumerRoot "bin/Release/$framework/PackageConsumer.dll"
        $metadataOutput = Join-Path $consumerRoot "spreadsheet-metadata-$framework.xlsx"
        & $DotNet $installedConsumer convert-ods (Join-Path $consumerRoot 'spreadsheet-metadata.ods') $metadataOutput
        if ($LASTEXITCODE -ne 0) { throw "Installed metadata conversion failed on $framework." }
        & $DotNet $fixtureTool validate $metadataOutput
        if ($LASTEXITCODE -ne 0) { throw "Installed metadata target schema failed on $framework." }
        foreach ($intent in @('spreadsheet-metadata', 'spreadsheet-metadata-other')) {
            & $DotNet $fixtureTool semantic $metadataOutput (Join-Path $repoRoot 'tests/fixtures/features/expectations.json') $intent
            if ($LASTEXITCODE -ne 0) { throw "Installed metadata intent failed on $framework ($intent)." }
        }
        $metadataOutputs[$framework] = @{ path = $metadataOutput; sha256 = (Get-FileHash -LiteralPath $metadataOutput -Algorithm SHA256).Hash }
    }
} finally { Pop-Location }
if ((Get-FileHash -LiteralPath $packagePath -Algorithm SHA256).Hash -ne $packageHash) { throw 'Package changed during qualification.' }
$receipt = @{
    package = $packagePath
    sha256 = $packageHash
    frameworks = @('net11.0', 'net10.0')
    icon = '128x128 PNG'
    runtimeDependencies = 0
    documentationLinks = $true
    odsTypedCellConversion = $true
    odsMultilineConversion = $true
    odsDateAndNumberFormats = $true
    odsFormulasAndScopedNames = $true
    odsHyperlinks = $true
    odsMetadataPropertiesStatisticsTypesAndOriginalCells = $true
    odsMetadataFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'spreadsheet-metadata.ods') -Algorithm SHA256).Hash
    odsMetadataOutputs = $metadataOutputs
    odsPrintLayoutsOptionsAndAreas = $true
    odsWorksheetViewsAndFrozenPanes = $true
    odsPrintedHeaderFooterStories = $true
    odsOriginalImagePayloadsAndAnchors = $true
    odsCellNotesAuthorsRichTextAndVisibility = $true
    odsLiteralValidationRulesMessagesAndBindings = $true
    odsAutoFilterCriteriaControlsNamesAndSavedVisibility = $true
    odsOrderedConditionalRulesTargetsAndDefaultBindings = $true
    odsLiteralListsAndIndependentOriginalBindings = $true
    odsRelativeNamesScopesWholeAxesAndOriginalCaches = $true
    odsLiveValidationSourcesScopesRelativeAreasAndOriginalCaches = $true
    odsValidationDefaultBaseCallerCoordinatesAndFirstSheetLookup = $true
    odsValidationDefaultBaseFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'validation-default-base.ods') -Algorithm SHA256).Hash
    odsValidationSourcesFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'validation-sources.ods') -Algorithm SHA256).Hash
    odsRelativeNamesFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'relative-names.ods') -Algorithm SHA256).Hash
    odsListValidationFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'list-validation.ods') -Algorithm SHA256).Hash
    odsFilterFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'filters.ods') -Algorithm SHA256).Hash
    odsConditionalFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'conditional.ods') -Algorithm SHA256).Hash
    odsValidationFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'validation.ods') -Algorithm SHA256).Hash
    odsCommentFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'comments.ods') -Algorithm SHA256).Hash
    odsPictureFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'pictures.ods') -Algorithm SHA256).Hash
    odsHeaderFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'print-headers.ods') -Algorithm SHA256).Hash
    odsViewFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'views.ods') -Algorithm SHA256).Hash
    odsPrintFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'print.ods') -Algorithm SHA256).Hash
    odtParagraphsWhitespaceAndBold = $true
    odtListsAndCounters = $true
    odtTablesAndMerges = $true
    odtCellRowColumnPropertyFallbackAndResets = $true
    odtTableCascadeFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'table-cascade.odt') -Algorithm SHA256).Hash
    odtHyperlinksAndBookmarks = $true
    odtImagePayloadsAndPlacements = $true
    odtHeadingsOutlineAndCounters = $true
    odtPagesColumnsSectionsAndCounters = $true
    odtHeaderFooterPartsVariantsAndRelationships = $true
    odtNativeFootnotesEndnotesAndRelationships = $true
    odtPageCountAndCrossReferenceFields = $true
    odtTemporalFieldsAndScopedPictures = $true
    odtMetadataPropertiesAndFieldBindings = $true
    odtVariablesAssignmentsAndSequenceBindings = $true
    odtHeadingTocFieldsAndSavedContent = $true
    odtIndexFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'indexes.odt') -Algorithm SHA256).Hash
    odtVariableFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'variables.odt') -Algorithm SHA256).Hash
    odtMetadataFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'metadata.odt') -Algorithm SHA256).Hash
    odtTemporalFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'temporal.odt') -Algorithm SHA256).Hash
    odtFieldFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'fields.odt') -Algorithm SHA256).Hash
    odtNoteFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'notes.odt') -Algorithm SHA256).Hash
    odtHeaderFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'headers.odt') -Algorithm SHA256).Hash
    odtPageFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'pages.odt') -Algorithm SHA256).Hash
    odtHeadingFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'headings.odt') -Algorithm SHA256).Hash
    odtImageFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'images.odt') -Algorithm SHA256).Hash
    odtNavigationFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'document-links.odt') -Algorithm SHA256).Hash
    odtTableFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'tables.odt') -Algorithm SHA256).Hash
    odtFrozenTableFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'list-table.odt') -Algorithm SHA256).Hash
    odtListsFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'lists.odt') -Algorithm SHA256).Hash
    odtFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'paragraphs.odt') -Algorithm SHA256).Hash
    sourceFixtures = 'Schema-valid authored variants; source schema audit recorded separately.'
    odsFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'typed.ods') -Algorithm SHA256).Hash
    odsMultilineFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'whitespace.ods') -Algorithm SHA256).Hash
    odsDateFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'date-style.ods') -Algorithm SHA256).Hash
    odsNumberFormatsFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'number-formats.ods') -Algorithm SHA256).Hash
    odsFormulaFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'formula.ods') -Algorithm SHA256).Hash
    odsFormulaFeaturesFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'formulas.ods') -Algorithm SHA256).Hash
    odsHyperlinksFixtureSha256 = (Get-FileHash -LiteralPath (Join-Path $consumerRoot 'hyperlinks.ods') -Algorithm SHA256).Hash
    consumerDirectory = $consumerRoot
    utc = [DateTime]::UtcNow.ToString('O')
}
$receipt | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $repoRoot 'artifacts/package-consumer.json') -Encoding utf8
Write-Output "Qualified local package and installed ODS/ODT conversion consumers: $packagePath"
Write-Output "Consumer evidence retained at $consumerRoot"
