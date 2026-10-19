# Development fixtures only; never called by the reader or included in distribution packages.
$ErrorActionPreference = 'Stop'
$taskRevision = '1d0e46c7933245c8180fe83e47917961c913bbdb'
$taskDirectory = Join-Path $PSScriptRoot 'fonts'
New-Item -ItemType Directory -Path $taskDirectory -Force | Out-Null
$taskFonts = @{
    'abeezee/ABeeZee-Regular.ttf' = 'ABeeZee-Regular.ttf'
    'pacifico/Pacifico-Regular.ttf' = 'Pacifico-Regular.ttf'
    'notosanssc/NotoSansSC[wght].ttf' = 'NotoSansSC.ttf'
    'notoserifsc/NotoSerifSC[wght].ttf' = 'NotoSerifSC.ttf'
    'zcoolxiaowei/ZCOOLXiaoWei-Regular.ttf' = 'ZCOOLXiaoWei-Regular.ttf'
}
foreach ($taskFont in $taskFonts.GetEnumerator()) {
    $taskUri = "https://raw.githubusercontent.com/google/fonts/$taskRevision/ofl/$($taskFont.Key)"
    Invoke-WebRequest -Uri $taskUri -OutFile (Join-Path $taskDirectory $taskFont.Value)
    Invoke-WebRequest -Uri "https://raw.githubusercontent.com/google/fonts/$taskRevision/ofl/$($taskFont.Key.Split('/')[0])/OFL.txt" `
        -OutFile (Join-Path $taskDirectory "$($taskFont.Value).OFL.txt")
}
foreach ($taskRecord in (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'font-fixtures-sha256.json') -Raw | ConvertFrom-Json)) {
    if ($taskRecord.File -eq 'revision.txt') { continue }
    if ((Get-FileHash -LiteralPath (Join-Path $taskDirectory $taskRecord.File)).Hash -ne $taskRecord.Sha256) {
        throw "Fixture hash mismatch: $($taskRecord.File)"
    }
}
$taskRevision | Set-Content -LiteralPath (Join-Path $taskDirectory 'revision.txt')
