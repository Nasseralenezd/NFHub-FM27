# Installs bin\FM27CAPA.dll into FM27's BepInEx plugins folder.
# If FM27 is running, waits for it to close first (plugins load only at game start).
param(
    [string]$GameDir = 'C:\Program Files (x86)\Steam\steamapps\common\Football Manager 27'
)
$src = Join-Path $PSScriptRoot 'bin\FM27CAPA.dll'
$dst = Join-Path $GameDir 'BepInEx\plugins\FM27CAPA'
if (-not (Test-Path $src)) { throw "Build first: $src not found" }

$fm = Get-Process fm -ErrorAction SilentlyContinue
if ($fm) {
    Write-Host "FM27 is running - waiting for it to close..."
    $fm | Wait-Process
}
New-Item -ItemType Directory -Force $dst | Out-Null
Copy-Item $src $dst -Force
$a = Get-FileHash $src; $b = Get-FileHash (Join-Path $dst 'FM27CAPA.dll')
if ($a.Hash -eq $b.Hash) { Write-Host "Installed FM27CAPA.dll ($((Get-Item $src).Length) bytes) -> $dst" }
else { throw "Copy verification failed" }
