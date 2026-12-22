param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [string]$Version = '1.7.0',
    [switch]$SkipInstaller,
    [switch]$Offline
)
$ErrorActionPreference = 'Stop'
$projectRoot = $PSScriptRoot
$workspaceRoot = $projectRoot
$localDotnet = Join-Path $workspaceRoot '.tools\dotnet\dotnet.exe'
$dotnet = if (Test-Path -LiteralPath $localDotnet) { $localDotnet } else { 'dotnet' }
$env:DOTNET_CLI_HOME = Join-Path $workspaceRoot '.dotnet-home'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:NUGET_PACKAGES = Join-Path $workspaceRoot '.packages'
$artifacts = Join-Path $workspaceRoot 'artifacts'
$releaseName = "Yreader-Match-$Version"
$publishDir = Join-Path $artifacts "$releaseName-direct"
$portableZip = Join-Path $artifacts "$releaseName-win-x64-portable.zip"
$qa = Join-Path $artifacts "qa\Match-$Version"
if (Test-Path -LiteralPath $publishDir) { throw 'Release directory already exists. Use a new version; existing releases and user data are preserved.' }
New-Item -ItemType Directory -Path $qa -Force | Out-Null
$restoreArgs = @('restore', (Join-Path $projectRoot 'Yreader.slnx'), '-m:1', '--configfile', (Join-Path $workspaceRoot 'NuGet.config'))
if ($Offline) { $restoreArgs += @('--source', $env:NUGET_PACKAGES, '-p:NuGetAudit=false') }
& $dotnet @restoreArgs
if ($LASTEXITCODE -ne 0) { throw 'Restore failed.' }
& $dotnet build (Join-Path $projectRoot 'Yreader.slnx') -c $Configuration --no-restore -m:1 -p:UseSharedCompilation=false "-p:Version=$Version"
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
$testTemp = Join-Path $artifacts "test-temp\Match-$Version"
New-Item -ItemType Directory -Path $testTemp -Force | Out-Null
$previousTemp = $env:TEMP
$previousTmp = $env:TMP
$previousQa = $env:YREADER_QA_OUTPUT
try {
    $env:TEMP = $testTemp; $env:TMP = $testTemp; $env:YREADER_QA_OUTPUT = $qa
    & $dotnet (Join-Path $projectRoot "tests\Yreader.Tests\bin\$Configuration\net10.0-windows10.0.19041.0\Yreader.Tests.dll") -noLogo -result-xml (Join-Path $qa 'tests.xml')
    $testExit = $LASTEXITCODE
} finally { $env:TEMP = $previousTemp; $env:TMP = $previousTmp; $env:YREADER_QA_OUTPUT = $previousQa }
if ($testExit -ne 0) { throw 'Tests failed.' }
& $dotnet publish (Join-Path $projectRoot 'src\Yreader.App\Yreader.App.csproj') -c $Configuration -r win-x64 --self-contained true --no-restore -m:1 -p:UseSharedCompilation=false -p:PublishSingleFile=false -p:PublishTrimmed=false "-p:Version=$Version" -o $publishDir
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
foreach ($privateFolder in 'Data', 'UserData', 'UserDataBackups') {
    if (Test-Path -LiteralPath (Join-Path $publishDir $privateFolder)) { throw 'Release unexpectedly contains personal data.' }
}
if ((Get-Content -LiteralPath (Join-Path $publishDir 'Yreader.deps.json') -Raw) -match 'OnnxRuntime|FontIdClassifier') { throw 'Model dependency found in Match edition.' }
New-Item -ItemType File -Path (Join-Path $publishDir 'portable.flag') | Out-Null
Copy-Item -LiteralPath (Join-Path $projectRoot "docs\release-$Version.md") -Destination (Join-Path $publishDir 'README-Match.md')
Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $portableZip -CompressionLevel Optimal
if ((Get-Item -LiteralPath $portableZip).Length -gt 100MB) { throw 'Portable package exceeds 100 MB.' }
$archive = [IO.Compression.ZipFile]::OpenRead($portableZip)
try {
    if (-not $archive.GetEntry('Yreader.exe') -or -not $archive.GetEntry('portable.flag')) {
        throw 'Portable package is missing its launcher or portable mode flag.'
    }
    if ($archive.Entries.FullName -match '(^|[\\/])(Data|UserData|UserDataBackups)([\\/]|$)') {
        throw 'Private data directory found in portable package.'
    }
} finally { $archive.Dispose() }
if (-not $SkipInstaller) {
    $iscc = Join-Path $workspaceRoot '.tools\innosetup\ISCC.exe'
    if (-not (Test-Path -LiteralPath $iscc)) { throw 'Inno Setup is unavailable; rerun with -SkipInstaller to make only a portable build.' }
    & $iscc /Qp "/DMyAppVersion=$Version" "/DMyPublishDir=$publishDir" "/DMyOutputDir=$artifacts" (Join-Path $projectRoot 'installer\Yreader.iss')
    if ($LASTEXITCODE -ne 0) { throw 'Installer build failed.' }
    $installer = Join-Path $artifacts "$releaseName-win-x64-setup.exe"
    if ((Get-Item -LiteralPath $installer).Length -gt 100MB) { throw 'Installer exceeds 100 MB.' }
}
$packages = @($portableZip)
if (-not $SkipInstaller) { $packages += $installer }
$packages | ForEach-Object { $hash = Get-FileHash -LiteralPath $_ -Algorithm SHA256; "$($hash.Hash.ToLowerInvariant())  $([IO.Path]::GetFileName($_))" } | Set-Content -LiteralPath (Join-Path $qa 'SHA256SUMS.txt') -Encoding utf8
# Connect the local development copy only after distribution packages have been completed and hashed.
& (Join-Path $workspaceRoot 'tools\connect-match-development-data.ps1') -ExecutableDirectory $publishDir
Write-Host "Yreader Match $Version ready: $publishDir"
Write-Host "Portable: $portableZip"
Write-Host "QA: $qa"
