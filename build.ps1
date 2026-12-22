param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [string]$Version = '1.7.0',
    [switch]$SkipInstaller,
    [switch]$Offline
)
& (Join-Path $PSScriptRoot 'build-match.ps1') @PSBoundParameters
