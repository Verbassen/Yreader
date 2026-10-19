param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [string]$Version = '0.1.59',
    [switch]$SkipInstaller
)

$ErrorActionPreference = 'Stop'
$projectRoot = $PSScriptRoot
$localDotnet = Join-Path $projectRoot '.tools\dotnet\dotnet.exe'
$dotnet = if (Test-Path -LiteralPath $localDotnet) { $localDotnet } else { 'dotnet' }
$env:DOTNET_CLI_HOME = Join-Path $projectRoot '.dotnet-home'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:NUGET_PACKAGES = Join-Path $projectRoot '.packages'
$artifacts = Join-Path $projectRoot 'artifacts'
$publishDir = Join-Path $artifacts "publish\$Version\win-x64-zh-Hans"
$portableZip = Join-Path $artifacts "Yreader-$Version-win-x64-portable.zip"
New-Item -ItemType Directory -Path (Join-Path $artifacts 'qa') -Force | Out-Null
if (Test-Path -LiteralPath (Join-Path $publishDir 'Data')) { throw 'Publish directory contains user data; use a fresh version directory.' }

& $dotnet restore (Join-Path $projectRoot 'Yreader.slnx') --configfile (Join-Path $projectRoot 'NuGet.config') -m:1
if ($LASTEXITCODE -ne 0) { throw 'NuGet restore failed.' }

& $dotnet build (Join-Path $projectRoot 'Yreader.slnx') -c $Configuration --no-restore -m:1
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
$testTemp = Join-Path $artifacts "test-temp\$Version"
New-Item -ItemType Directory -Path $testTemp -Force | Out-Null
$previousTemp = $env:TEMP
$previousTmp = $env:TMP
try {
    $env:TEMP = $testTemp
    $env:TMP = $testTemp
    # Native xUnit v3 runner: the existing MTP dotnet-test bridge discovers zero tests.
    & $dotnet (Join-Path $projectRoot "tests\Yreader.Tests\bin\$Configuration\net10.0-windows10.0.19041.0\Yreader.Tests.dll") `
        -noLogo -result-xml (Join-Path $artifacts "qa\$Version-tests.xml")
} finally {
    $env:TEMP = $previousTemp
    $env:TMP = $previousTmp
}
if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }

& $dotnet publish (Join-Path $projectRoot 'src\Yreader.App\Yreader.App.csproj') `
    -c $Configuration -r win-x64 --self-contained true --no-restore -m:1 `
    -p:PublishSingleFile=false -p:PublishTrimmed=false -p:Version=$Version `
    -o $publishDir
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }

$portableFlag = Join-Path $publishDir 'portable.flag'
if (Test-Path -LiteralPath (Join-Path $publishDir 'Data')) { throw 'Publish directory contains user data; use a fresh version directory.' }
New-Item -ItemType File -Path $portableFlag -Force | Out-Null
try {
    Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $portableZip -CompressionLevel Optimal -Force
}
finally {
    if (Test-Path -LiteralPath $portableFlag) {
        Remove-Item -LiteralPath $portableFlag
    }
}

$portableSize = (Get-Item -LiteralPath $portableZip).Length
if ($portableSize -gt 100MB) {
    throw "Portable package is larger than 100 MB: $([Math]::Round($portableSize / 1MB, 2)) MB"
}

Write-Host "Portable package: $portableZip ($([Math]::Round($portableSize / 1MB, 2)) MB)"

# Keep the existing <100 MB app packages. Model resources are a separate offline pack.
$modelRoot = Join-Path $projectRoot 'models\fontid'
$modelStage = Join-Path $artifacts "modelpack\$Version\Models\fontid"
New-Item -ItemType Directory -Path $modelStage -Force | Out-Null
Copy-Item -Path (Join-Path $modelRoot '*') -Destination $modelStage -Force
$modelZip = Join-Path $artifacts "Yreader-$Version-font-model.zip"
Compress-Archive -Path (Join-Path $artifacts "modelpack\$Version\Models") -DestinationPath $modelZip -CompressionLevel Optimal -Force
$directDir = Join-Path $artifacts "Yreader-$Version-direct"
if (Test-Path -LiteralPath (Join-Path $directDir 'Data')) { throw 'Direct directory contains user data; do not overwrite it.' }
New-Item -ItemType Directory -Path $directDir -Force | Out-Null
Copy-Item -Path (Join-Path $publishDir '*') -Destination $directDir -Recurse -Force
Copy-Item -LiteralPath (Join-Path $artifacts "modelpack\$Version\Models") -Destination $directDir -Recurse -Force
Write-Host "Direct app with model: $directDir"
Write-Host "Offline model pack: $modelZip"

if (-not $SkipInstaller) {
    $isccCandidates = @(
        (Join-Path $projectRoot '.tools\innosetup\ISCC.exe'),
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe')
    )
    $iscc = $isccCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if ($iscc) {
        & $iscc "/DMyAppVersion=$Version" "/DMyPublishDir=$publishDir" (Join-Path $projectRoot 'installer\Yreader.iss')
        if ($LASTEXITCODE -ne 0) { throw 'Installer build failed.' }

        $installerPath = Join-Path $artifacts "Yreader-$Version-win-x64-setup.exe"
        $installerSize = (Get-Item -LiteralPath $installerPath).Length
        if ($installerSize -gt 100MB) {
            throw "Installer package is larger than 100 MB: $([Math]::Round($installerSize / 1MB, 2)) MB"
        }

        Write-Host "Installer package: $installerPath ($([Math]::Round($installerSize / 1MB, 2)) MB)"
    } else {
        Write-Warning 'Inno Setup 6 was not found; portable package was created, installer was skipped.'
    }
}
