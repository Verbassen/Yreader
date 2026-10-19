$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
$taskArtifacts = Join-Path $taskRoot 'artifacts'
$taskPublish = Join-Path $taskArtifacts 'publish\0.1.57\win-x64-zh-Hans'
$taskDirect = Join-Path $taskArtifacts 'Yreader-0.1.57-direct'
$taskPortable = Join-Path $taskArtifacts 'Yreader-0.1.57-win-x64-portable.zip'
$taskInstaller = Join-Path $taskArtifacts 'Yreader-0.1.57-win-x64-setup.exe'
$taskModel = Join-Path $taskArtifacts 'Yreader-0.1.57-font-model.zip'

function Test-Archive([string]$ArchivePath, [string]$ReferenceRoot, [switch]$AllowPortableFlag) {
    $taskArchive = [IO.Compression.ZipFile]::OpenRead($ArchivePath)
    try {
        $taskCount = 0
        foreach ($taskEntry in $taskArchive.Entries) {
            if ($taskEntry.FullName.EndsWith('/')) { continue }
            if ($taskEntry.FullName -match '(^|/)(Data|Books|Library|Settings)(/|$)' -or $taskEntry.FullName -match '\.(db|sqlite|sqlite3)$') {
                throw "Forbidden data in archive: $($taskEntry.FullName)"
            }
            if ($AllowPortableFlag -and $taskEntry.FullName -eq 'portable.flag' -and $taskEntry.Length -eq 0) { continue }
            $taskReference = Join-Path $ReferenceRoot $taskEntry.FullName
            if (-not (Test-Path -LiteralPath $taskReference -PathType Leaf)) { throw "Unexpected archive file: $($taskEntry.FullName)" }
            $taskStream = $taskEntry.Open()
            try { $taskHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($taskStream)) }
            finally { $taskStream.Dispose() }
            if ($taskHash -ne (Get-FileHash -LiteralPath $taskReference).Hash) { throw "Archive content mismatch: $($taskEntry.FullName)" }
            $taskCount++
        }
        return $taskCount
    } finally { $taskArchive.Dispose() }
}

$taskPortableFiles = Test-Archive $taskPortable $taskPublish -AllowPortableFlag
$taskModelFiles = Test-Archive $taskModel $taskDirect
$taskPublishFiles = @(Get-ChildItem -LiteralPath $taskPublish -Recurse -File)
if ($taskPortableFiles -ne $taskPublishFiles.Count) { throw 'Portable package is missing files.' }
foreach ($taskFile in $taskPublishFiles) {
    $taskRelative = [IO.Path]::GetRelativePath($taskPublish, $taskFile.FullName)
    $taskTarget = Join-Path $taskDirect $taskRelative
    if ((Get-FileHash -LiteralPath $taskFile.FullName).Hash -ne (Get-FileHash -LiteralPath $taskTarget).Hash) { throw "Direct mismatch: $taskRelative" }
}
$taskModelSource = Join-Path $taskRoot 'models\font-classify'
$taskModelSources = @(Get-ChildItem -LiteralPath $taskModelSource -File)
if ($taskModelFiles -ne $taskModelSources.Count) { throw 'Model package is missing files.' }
foreach ($taskFile in $taskModelSources) {
    if ((Get-FileHash -LiteralPath $taskFile.FullName).Hash -ne (Get-FileHash -LiteralPath (Join-Path $taskDirect "Models\font-classify\$($taskFile.Name)")).Hash) {
        throw "Model mismatch: $($taskFile.Name)"
    }
}
if (Test-Path -LiteralPath (Join-Path $taskDirect 'Data')) { throw 'Direct app contains user data.' }
if ((Get-ChildItem -LiteralPath $taskDirect -Recurse -File | Where-Object { $_.Name -match 'cuda|tensorrt|torch|python|\.ttf$|\.otf$|\.db$|settings\.json$' }).Count -gt 0) {
    throw 'Unexpected GPU, Python, font fixture, or user data in direct app.'
}
if (-not (Test-Path -LiteralPath (Join-Path $taskDirect 'onnxruntime.dll'))) { throw 'CPU native runtime missing.' }
$taskExe = Join-Path $taskDirect 'Yreader.exe'
$taskVersion = (Get-Item -LiteralPath $taskExe).VersionInfo.ProductVersion
if ($taskVersion -ne '0.1.57') { throw "Version mismatch: $taskVersion" }
if ((Get-Item -LiteralPath $taskPortable).Length -gt 100MB -or (Get-Item -LiteralPath $taskInstaller).Length -gt 100MB) { throw 'Application package exceeds 100 MB.' }

# Explicit diagnostic startup branch runs before any user data or existing-instance activation.
$taskStdout = Join-Path $taskArtifacts 'qa\0.1.57-packaged-exe-smoke.json'
$taskStderr = Join-Path $taskArtifacts 'qa\0.1.57-packaged-exe-smoke.stderr.txt'
$taskProcess = Start-Process -FilePath $taskExe -ArgumentList '--verify-font-model' -WorkingDirectory $taskDirect `
    -WindowStyle Hidden -RedirectStandardOutput $taskStdout -RedirectStandardError $taskStderr -PassThru
if (-not $taskProcess.WaitForExit(30000)) { Stop-Process -Id $taskProcess.Id; throw 'Packaged diagnostic timed out.' }
if ($taskProcess.ExitCode -ne 0) { throw "Packaged model diagnostic failed: $(Get-Content -LiteralPath $taskStderr -Raw)" }
$taskSmoke = Get-Content -LiteralPath $taskStdout -Raw | ConvertFrom-Json
if ($taskSmoke.version -ne '0.1.57' -or @($taskSmoke.candidates).Count -ne 3) { throw 'Packaged diagnostic output invalid.' }
[xml]$taskTests = Get-Content -LiteralPath (Join-Path $taskArtifacts 'qa\0.1.57-tests.xml') -Raw
if ([int]$taskTests.assemblies.assembly.failed -ne 0 -or [int]$taskTests.assemblies.assembly.total -ne 149) { throw 'Test result mismatch.' }
$taskReport = [ordered]@{
    Version = '0.1.57'; DirectVersion = $taskVersion; ReleaseBinariesMatch = $true
    AllArchiveFilesMatchPublish = $true; ModelArchiveMatchesFixedResources = $true
    NoUserDataInArchive = $true; TestsPassed = 149; PackagedExeCpuInference = $true
    PortableBytes = (Get-Item -LiteralPath $taskPortable).Length
    InstallerBytes = (Get-Item -LiteralPath $taskInstaller).Length
    ModelPackBytes = (Get-Item -LiteralPath $taskModel).Length
    DirectBytes = (Get-ChildItem -LiteralPath $taskDirect -Recurse -File | Measure-Object Length -Sum).Sum
    PortableSha256 = (Get-FileHash -LiteralPath $taskPortable).Hash
    InstallerSha256 = (Get-FileHash -LiteralPath $taskInstaller).Hash
    ModelPackSha256 = (Get-FileHash -LiteralPath $taskModel).Hash
    ModelRevision = '86a4e773157cfc4db41844742851385bd5e5d1ca'
    Smoke = $taskSmoke
}
$taskReport | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $taskArtifacts 'Yreader-0.1.57-release-checks.json')
$taskReport | ConvertTo-Json -Depth 5
