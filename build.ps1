param([switch]$Zip)
$ErrorActionPreference = 'Stop'

$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { $csc = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe" }
$out  = Join-Path $PSScriptRoot 'dist\SignalPortable'
$icon = Join-Path $PSScriptRoot 'assets\SignalPortable.ico'
New-Item -ItemType Directory -Force $out | Out-Null

if (-not (Test-Path $icon)) { & (Join-Path $PSScriptRoot 'assets\make-icon.ps1') -Path $icon }

& $csc /nologo /target:winexe /optimize+ /platform:anycpu /win32icon:"$icon" `
    /out:"$out\SignalPortable.exe" `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll `
    (Join-Path $PSScriptRoot 'src\SignalPortable.cs')
if ($LASTEXITCODE -ne 0) { throw "Echec de la compilation" }

Copy-Item (Join-Path $PSScriptRoot 'README.md'), (Join-Path $PSScriptRoot 'LICENSE') $out -Force
Write-Host "OK -> $out\SignalPortable.exe"

if ($Zip) {
    $zipPath = Join-Path $PSScriptRoot 'dist\SignalPortable.zip'
    if (Test-Path $zipPath) { Remove-Item $zipPath }
    Compress-Archive -Path "$out\SignalPortable.exe", "$out\README.md", "$out\LICENSE" -DestinationPath $zipPath
    Write-Host "OK -> $zipPath"
}
