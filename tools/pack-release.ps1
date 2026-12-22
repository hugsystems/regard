<#
.SYNOPSIS
  Packs a published Regard folder with Velopack (installer, MSI, portable ZIP, full and delta packages) and writes SHA256SUMS.txt.

.DESCRIPTION
  The one place that holds the pack command. The release workflow (.github/workflows/release.yml) and tools/local-release-test.ps1 both call it,
  so what the local dry run proves is what the release does.

  - -OutDir is the Velopack release folder. Earlier packages must already be in it (the workflow runs "vpk download github" first; the local test
    packs 1.0.0 and then 1.0.1 into the same folder): vpk makes a delta package against the newest earlier full package it finds there.
  - Delta guard: Velopack's delta patch (Update.exe 1.2.161, already on every client) compares file names case-sensitively, so a file that was
    renamed only in case between two versions is overwritten and then deleted as "removed". When the newest earlier package and the new files differ
    only in case, the new version is packed without a delta (clients then download the full, checksummed package).
  - Names for people: Regard.App-win-Setup.exe -> Regard-Setup.exe, ...-Portable.zip -> Regard-Portable.zip, ...-win.msi -> Regard-Setup.msi.
  - SHA256SUMS.txt covers everything a person downloads or the update feed serves for this version.

.PARAMETER PublishDir  Output of tools/publish.ps1.
.PARAMETER Version     Version to pack (x.y.z).
.PARAMETER NotesFile   Release notes (Markdown); Velopack embeds them and the update section in Settings shows them.
.PARAMETER OutDir      Velopack release folder (created).
.PARAMETER Vpk         Path of vpk.exe (default: "vpk" from PATH).
.PARAMETER PackId      Pack id = install folder name (%LOCALAPPDATA%\Regard.App). Never "Regard": that is the data folder.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $PublishDir,
    [Parameter(Mandatory)] [string] $Version,
    [Parameter(Mandatory)] [string] $NotesFile,
    [Parameter(Mandatory)] [string] $OutDir,
    [string] $Vpk = 'vpk',
    [string] $PackId = 'Regard.App'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Bad version '$Version'" }
if ($PackId -eq 'Regard') { throw 'The pack id must not be "Regard" (the data folder).' }
$PublishDir = [IO.Path]::GetFullPath($PublishDir)
$OutDir = [IO.Path]::GetFullPath($OutDir)
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

# ---- delta guard -----------------------------------------------------------------------------------------------------------------
$delta = 'BestSpeed'
$previous = Get-ChildItem -LiteralPath $OutDir -Filter "$PackId-*-full.nupkg" -File -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -match "^$([regex]::Escape($PackId))-(\d+\.\d+\.\d+)-full\.nupkg$" -and [version]$Matches[1] -lt [version]$Version } |
    Sort-Object { [version]($_.Name -replace "^$([regex]::Escape($PackId))-" -replace '-full\.nupkg$') } | Select-Object -Last 1
if ($previous) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($previous.FullName)
    try {
        $oldNames = @($zip.Entries | Where-Object { $_.FullName.StartsWith('lib/app/') -and -not $_.FullName.EndsWith('/') } |
            ForEach-Object { $_.FullName.Substring('lib/app/'.Length) })
    }
    finally { $zip.Dispose() }
    $newNames = @(Get-ChildItem -LiteralPath $PublishDir -Recurse -File | ForEach-Object { $_.FullName.Substring($PublishDir.Length + 1).Replace('\', '/') })
    $onlyOld = @($oldNames | Where-Object { $newNames -cnotcontains $_ })
    $onlyNew = @($newNames | Where-Object { $oldNames -cnotcontains $_ })
    $clash = @($onlyOld | Where-Object { $onlyNew -contains $_ } | Sort-Object -Unique)   # -contains is case-insensitive: the same name in another case
    if ($clash.Count -gt 0) {
        Write-Host "::warning::Files renamed only in case since $($previous.Name): $($clash -join ', '). Packing without a delta."
        $delta = 'None'
    }
    Write-Host "previous package: $($previous.Name); delta mode: $delta"
}
else { Write-Host 'no earlier package in the release folder: no delta' }

# ---- pack ------------------------------------------------------------------------------------------------------------------------
# --msi: machine-wide or per-user MSI for IT departments (--instLocation Either); the Setup.exe stays per user.
& $Vpk pack --packId $PackId --packVersion $Version --packDir $PublishDir --mainExe Regard.exe `
    --packTitle Regard --packAuthors 'Hug Systems' --icon (Join-Path $root 'docs\branding\regard.ico') `
    --runtime win-x64 --shortcuts StartMenuRoot --releaseNotes $NotesFile `
    --msi --instLocation Either --delta $delta -o $OutDir
if ($LASTEXITCODE -ne 0) { throw "vpk pack $Version failed ($LASTEXITCODE)" }

# ---- names for people ------------------------------------------------------------------------------------------------------------
foreach ($pair in @(@("$PackId-win-Setup.exe", 'Regard-Setup.exe'), @("$PackId-win-Portable.zip", 'Regard-Portable.zip'), @("$PackId-win.msi", 'Regard-Setup.msi'))) {
    $from = Join-Path $OutDir $pair[0]
    if (-not (Test-Path -LiteralPath $from)) { throw "vpk did not create $($pair[0])" }
    Move-Item -LiteralPath $from -Destination (Join-Path $OutDir $pair[1]) -Force
}

# ---- checksums -------------------------------------------------------------------------------------------------------------------
$files = @('Regard-Setup.exe', 'Regard-Portable.zip', 'Regard-Setup.msi') + @(Get-ChildItem -LiteralPath $OutDir -Filter "$PackId-$Version-*.nupkg" -File | Sort-Object Name | ForEach-Object Name)
$lines = foreach ($f in $files) { "$((Get-FileHash -LiteralPath (Join-Path $OutDir $f) -Algorithm SHA256).Hash.ToLowerInvariant())  $f" }
[IO.File]::WriteAllText((Join-Path $OutDir 'SHA256SUMS.txt'), (($lines -join "`n") + "`n"), (New-Object Text.UTF8Encoding($false)))
Get-Content (Join-Path $OutDir 'SHA256SUMS.txt') | Write-Host
Get-ChildItem -LiteralPath $OutDir | Sort-Object Name | Format-Table Name, Length -AutoSize | Out-Host
exit 0
