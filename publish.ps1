# Builds the mod, installs it locally and uploads the same files to the Steam Workshop.
# Run: powershell -ExecutionPolicy Bypass -File publish.ps1 -Account <Steam login>
# The change note comes from workshop/changenote.txt, in all languages. Its first line is the version; -Note "What changed" replaces it.
# The titles and descriptions in all languages and workshop/in-game.gif go up through the Steam client: it has to be running, signed in with the same account.
# Only these, without a new version: publish.ps1 -PageOnly
# The first upload creates a hidden item; make it public on its Workshop page. steamcmd itself asks for the password.
[CmdletBinding(DefaultParameterSetName = 'Upload')]
param(
    [Parameter(Mandatory = $true, ParameterSetName = 'Upload')][string]$Account,
    [Parameter(Mandatory = $true, ParameterSetName = 'Page')][switch]$PageOnly,
    [string]$Note,
    [string]$GameDir, [string]$SteamDir, [string]$SteamCmd
)
$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding $false

function Update-Page {
    dotnet run --project (Join-Path $PSScriptRoot 'tools/WorkshopPage') -c Release "--property:GameDir=$($GameDir.TrimEnd('\', '/'))" -- (Join-Path $PSScriptRoot 'workshop')
    if ($LASTEXITCODE -ne 0) { throw 'The Workshop page was not fully updated, see above. Try again with: publish.ps1 -PageOnly' }
}

if ($PageOnly) {
    . (Join-Path $PSScriptRoot 'install.ps1') -GameDir $GameDir -SteamDir $SteamDir -FindOnly
    Update-Page
    return
}

if (-not $Note) {
    # Read from a file, because the console may garble or cut off pasted Chinese text.
    $Note = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'workshop/changenote.txt'), $utf8).Trim()
    $version = [regex]::Match([IO.File]::ReadAllText((Join-Path $PSScriptRoot 'manifest.xml'), $utf8), '<ModVersion>([^<]+)</ModVersion>').Groups[1].Value
    if (($Note -split '\r?\n')[0].Trim() -ne $version) { throw "workshop/changenote.txt is not about version $version. Its first line has to be the version." }
}

# With a dot, so that $GameDir is set here as well.
. (Join-Path $PSScriptRoot 'install.ps1') -GameDir $GameDir -SteamDir $SteamDir

if (-not $SteamCmd) {
    $tools = Join-Path $env:LOCALAPPDATA 'steamcmd'
    $SteamCmd = Join-Path $tools 'steamcmd.exe'
    if (-not (Test-Path -LiteralPath $SteamCmd)) {
        Write-Host 'Downloading steamcmd from Valve...'
        New-Item -ItemType Directory -Force -Path $tools | Out-Null
        $zip = Join-Path $tools 'steamcmd.zip'
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest -UseBasicParsing 'https://steamcdn-a.akamaihd.net/client/installer/steamcmd.zip' -OutFile $zip
        Expand-Archive -LiteralPath $zip -DestinationPath $tools -Force
        Remove-Item -LiteralPath $zip
        & $SteamCmd '+quit'   # updates itself on the first start; its exit code means nothing here
    }
}

$idFile = Join-Path $PSScriptRoot 'workshop/item-id.txt'
$id = '0'
if (Test-Path -LiteralPath $idFile) { $id = [IO.File]::ReadAllText($idFile).Trim() }
if ($id -notmatch '^\d+$') { throw "workshop/item-id.txt does not hold a number: $id" }

function Quote([string]$text) { '"' + $text.Replace('\', '\\').Replace('"', "'") + '"' }
$lines = @('"workshopitem"', '{',
    '    "appid" "4348910"',
    "    `"publishedfileid`" `"$id`"",
    ('    "contentfolder" ' + (Quote (Join-Path $PSScriptRoot 'dist/SnugSort'))),
    ('    "previewfile" ' + (Quote (Join-Path $PSScriptRoot 'workshop/preview.gif'))))
if ($id -eq '0') { $lines += '    "visibility" "2"', '    "title" "Snug Sort"' }   # later uploads keep what is set on the Workshop page
$lines += @(('    "changenote" ' + (Quote $Note)), '}')
$vdf = Join-Path $PSScriptRoot 'dist/workshop.vdf'
[IO.File]::WriteAllText($vdf, ($lines -join "`n") + "`n", $utf8)

& $SteamCmd '+login' $Account '+workshop_build_item' $vdf '+quit'
$code = $LASTEXITCODE

$found = [regex]::Match([IO.File]::ReadAllText($vdf, $utf8), '"publishedfileid"\s+"(\d+)"').Groups[1].Value
if ($found -and $found -ne '0') {
    [IO.File]::WriteAllText($idFile, "$found`n", $utf8)
    Write-Host "Workshop item: https://steamcommunity.com/sharedfiles/filedetails/?id=$found"
}
if ($code -ne 0 -or -not $found -or $found -eq '0') { throw "steamcmd did not finish the upload (exit code $code), see its messages above." }
Write-Host 'Uploaded.'
if ($id -eq '0') { Write-Host 'The item is hidden. Commit workshop/item-id.txt: without it the next upload would create a second item.' }
Update-Page
