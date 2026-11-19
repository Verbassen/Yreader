param(
    [Parameter(Mandatory)][string]$ExecutableDirectory,
    [string]$DataDirectory,
    [string]$BackupDirectory,
    [switch]$SkipShortcut
)
$ErrorActionPreference = 'Stop'
$workspaceRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..')).TrimEnd('\', '/')
function Resolve-WorkspacePath([string]$Path) {
    $resolved = [IO.Path]::GetFullPath($Path).TrimEnd('\', '/')
    if (-not $resolved.StartsWith($workspaceRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Path must stay inside the workspace: $resolved"
    }
    return $resolved
}
if (-not $DataDirectory) { $DataDirectory = Join-Path $workspaceRoot 'UserData\Match' }
if (-not $BackupDirectory) { $BackupDirectory = Join-Path $workspaceRoot 'UserDataBackups\DevelopmentData' }
$executableRoot = Resolve-WorkspacePath $ExecutableDirectory
$sharedRoot = Resolve-WorkspacePath $DataDirectory
$backupRoot = Resolve-WorkspacePath $BackupDirectory
$localData = Resolve-WorkspacePath (Join-Path $executableRoot 'Data')
if ($backupRoot.Equals($localData, [StringComparison]::OrdinalIgnoreCase) -or
    $backupRoot.StartsWith($localData + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Backup directory must be outside the local data directory.' }
$executable = Join-Path $executableRoot 'Yreader.exe'
if (-not (Test-Path -LiteralPath $executable)) { throw "Development executable not found: $executable" }
if ($sharedRoot.StartsWith($executableRoot + '\', [StringComparison]::OrdinalIgnoreCase) -or
    $executableRoot.StartsWith($sharedRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Development data must be outside the version directory.'
}
if ((Get-Item -LiteralPath $executableRoot).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Executable directory must not itself be a link.' }
if ((Test-Path -LiteralPath $sharedRoot) -and ((Get-Item -LiteralPath $sharedRoot).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'The shared data directory must be a real directory.'
}
$alreadyConnected = $false
if (Test-Path -LiteralPath $localData) {
    $localItem = Get-Item -LiteralPath $localData
    if ($localItem.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        $target = [IO.DirectoryInfo]::new($localData).ResolveLinkTarget($true).FullName.TrimEnd('\')
        if (-not $target.Equals($sharedRoot, [StringComparison]::OrdinalIgnoreCase)) { throw "Data already links to a different directory: $target" }
        $alreadyConnected = $true
    }
}
if (-not $alreadyConnected) {
    if (@(Get-Process Yreader -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $executable }).Count) {
        throw 'Close this development version before connecting its data directory.'
    }
    if ((Test-Path -LiteralPath $sharedRoot) -and (Test-Path -LiteralPath $localData)) {
        throw 'Both local and shared data already exist. Preserve both and choose the source explicitly; no automatic merge or overwrite.'
    }
    $snapshot = $null
    if (-not (Test-Path -LiteralPath $sharedRoot)) {
        if (Test-Path -LiteralPath $localData) {
            foreach ($name in @('yreader.db', 'yreader.db-wal', 'yreader.db-shm', 'settings.json')) {
                $file = Join-Path $localData $name
                if (Test-Path -LiteralPath $file) {
                    $probe = [IO.File]::Open($file, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None)
                    $probe.Dispose()
                }
            }
            $staging = Resolve-WorkspacePath ($sharedRoot + '-initializing-' + [Guid]::NewGuid().ToString('N'))
            New-Item -ItemType Directory -Path ([IO.Path]::GetDirectoryName($sharedRoot)) -Force | Out-Null
            $snapshot = & python (Join-Path $PSScriptRoot 'seed-development-data.py') --source $localData --destination $staging
            if ($LASTEXITCODE -ne 0) { throw "Data snapshot failed. Original files remain in $localData; partial snapshot remains in $staging" }
            # Both resolved endpoints were checked to stay in this workspace. Move only this explicit snapshot.
            Move-Item -LiteralPath $staging -Destination $sharedRoot
        } else { New-Item -ItemType Directory -Path $sharedRoot -Force | Out-Null }
    }
    $archivedData = $null
    if (Test-Path -LiteralPath $localData) {
        New-Item -ItemType Directory -Path $backupRoot -Force | Out-Null
        $archivedData = Resolve-WorkspacePath (Join-Path $backupRoot ((Split-Path $executableRoot -Leaf) + '-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff')))
        if (@(Get-Process Yreader -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $executable }).Count) { throw 'The app started during migration; no local directory was moved.' }
        # Preserve the original directory, including WAL/SHM and settings; never delete or merge it.
        Move-Item -LiteralPath $localData -Destination $archivedData
    }
    try { New-Item -ItemType Junction -Path $localData -Target $sharedRoot | Out-Null }
    catch {
        if ($archivedData -and -not (Test-Path -LiteralPath $localData)) { Move-Item -LiteralPath $archivedData -Destination $localData }
        throw
    }
    if ($archivedData) {
        [pscustomobject]@{ versionDirectory = $executableRoot; sharedData = $sharedRoot; originalDataBackup = $archivedData;
            snapshot = $snapshot; connectedAt = (Get-Date -Format 'o') } | ConvertTo-Json -Depth 4 |
            Set-Content -LiteralPath ($archivedData + '-migration.json') -Encoding utf8
        Write-Host "Original data preserved: $archivedData"
    }
}
$actualTarget = [IO.DirectoryInfo]::new($localData).ResolveLinkTarget($true).FullName.TrimEnd('\')
if (-not $actualTarget.Equals($sharedRoot, [StringComparison]::OrdinalIgnoreCase)) { throw 'Development data link verification failed.' }
if (-not $SkipShortcut) {
    $launchers = Join-Path $workspaceRoot 'artifacts\版本入口'
    New-Item -ItemType Directory -Path $launchers -Force | Out-Null
    $shell = New-Object -ComObject WScript.Shell
    $link = $shell.CreateShortcut((Join-Path $launchers 'Yreader Match 开发版.lnk'))
    $link.TargetPath = $executable
    $link.WorkingDirectory = $executableRoot
    $link.IconLocation = "$executable,0"
    $link.Description = '使用固定的 UserData/Match 数据目录，更新开发版本后继续保留书库、进度和设置。'
    $link.Save()
}
Write-Host "Development data: $localData -> $sharedRoot"
