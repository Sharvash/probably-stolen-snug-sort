# Finds the game, builds the mod against its DLLs and puts it into the game's Mods folder.
# Run: powershell -ExecutionPolicy Bypass -File install.ps1 [-GameDir "D:\Games\Probably Stolen"]
# publish.ps1 runs it too and then uses $GameDir; -FindOnly stops before the build.
param([string]$GameDir, [string]$SteamDir, [switch]$FindOnly)
$ErrorActionPreference = 'Stop'

function Find-Game {
    if (-not $SteamDir) { $SteamDir = (Get-ItemProperty 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath }
    if (-not $SteamDir) { return }
    $libraries = @($SteamDir)
    $list = Join-Path $SteamDir 'steamapps/libraryfolders.vdf'
    if (Test-Path -LiteralPath $list) {
        foreach ($m in [regex]::Matches((Get-Content -LiteralPath $list -Raw), '"path"\s+"([^"]+)"')) { $libraries += $m.Groups[1].Value.Replace('\\', '\') }
    }
    foreach ($library in $libraries) {
        $dir = Join-Path $library 'steamapps/common/Probably Stolen'
        if (Test-Path -LiteralPath (Join-Path $dir 'Probably Stolen_Data/Managed/Assembly-CSharp.dll')) { return $dir }
    }
}

if (-not $GameDir) { $GameDir = Find-Game }
if (-not $GameDir) { throw 'The game was not found. Run again with -GameDir "path to the Probably Stolen folder".' }
$managed = Join-Path $GameDir 'Probably Stolen_Data/Managed'
if (-not (Test-Path -LiteralPath (Join-Path $managed 'Assembly-CSharp.dll'))) { throw "No game DLLs in $managed" }
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw '.NET SDK 8 is missing. Install it: winget install Microsoft.DotNet.SDK.8, then open a new window.' }
if (Get-Process -Name 'Probably Stolen' -ErrorAction SilentlyContinue) { throw 'Close the game first.' }
Write-Host "Game: $GameDir"
if ($FindOnly) { return }

$built = Join-Path $PSScriptRoot 'dist/SnugSort'
if (Test-Path -LiteralPath $built) { Remove-Item -LiteralPath $built -Recurse -Force }
dotnet build (Join-Path $PSScriptRoot 'SnugSort.csproj') -c Release "-p:ManagedDir=$managed"
if ($LASTEXITCODE -ne 0) { throw 'The build failed, see the errors above. The Mods folder was not changed.' }

$mods = Join-Path $GameDir 'Mods'
$target = Join-Path $mods 'SnugSort'
New-Item -ItemType Directory -Force -Path $mods | Out-Null
if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Recurse -Force }
Copy-Item -LiteralPath $built -Destination $target -Recurse
Write-Host "Installed: $target"
