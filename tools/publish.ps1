<#
.SYNOPSIS
  Publishes Regard (Regard.exe + Regard.com, self-contained win-x64) into a folder and smoke-tests the result.

.DESCRIPTION
  - -OutDir: the target folder (created; an existing, non-empty one is refused unless -Force).
  - A "dotnet publish -r win-x64" may rewrite the committed packages.lock.json files. They are copied away before and put back
    afterwards (byte for byte, also when the publish fails), so a publish never shows up as a change in the working tree.
  - Smoke test (skip with -SkipSmokeTest): Regard.com --version equals <Version> of Directory.Build.props, and a new data folder in
    %TEMP% can be created, filled and checked through the command line. Never touches a real data folder.
  - -ArtifactsPath: separate build output outside the repo (use this on a network share).
  - -Version: build as this version instead of <Version> of Directory.Build.props (tools\local-release-test.ps1 builds a 1.0.1 to test the update).

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\publish.ps1 -OutDir "$env:TEMP\regard-publish"
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $OutDir,
    [ValidateSet('Debug', 'Release')] [string] $Configuration = 'Release',
    [string] $ArtifactsPath,
    [string] $Version,
    [switch] $SkipSmokeTest,
    [switch] $Force
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$out = [System.IO.Path]::GetFullPath($OutDir)

if ((Test-Path -LiteralPath $out) -and (Get-ChildItem -LiteralPath $out -Force | Select-Object -First 1)) {
    if (-not $Force) { throw "The folder $out is not empty. Use an empty folder or -Force." }
}

# --- 1. keep the lock files as they are -------------------------------------------------------------------------------------------
$locks = Get-ChildItem -Path $root -Recurse -Filter packages.lock.json -File |
    Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' }
$saved = @{}
$hashes = @{}
foreach ($f in $locks) {
    $saved[$f.FullName] = [System.IO.File]::ReadAllBytes($f.FullName)
    $hashes[$f.FullName] = (Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash
}

function Restore-LockFiles {
    $restored = 0
    foreach ($path in $saved.Keys) {
        if (-not (Test-Path -LiteralPath $path) -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $hashes[$path]) {
            [System.IO.File]::WriteAllBytes($path, $saved[$path])
            $restored++
            Write-Host "restored $($path.Substring($root.Length + 1))"
        }
    }
    Write-Host "lock files: $($saved.Count) checked, $restored restored"
}

try {
    New-Item -ItemType Directory -Force -Path $out | Out-Null
    $args2 = @('publish', (Join-Path $root 'src\Regard.App\Regard.App.csproj'), '-c', $Configuration, '-r', 'win-x64', '-p:Platform=x64', '-o', $out)
    if ($ArtifactsPath) { $args2 += @('-p:UseArtifactsOutput=true', "-p:ArtifactsPath=$ArtifactsPath") }
    if ($Version) { $args2 += "-p:Version=$Version" }
    Write-Host "dotnet $($args2 -join ' ')" -ForegroundColor Cyan
    & dotnet @args2
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }
}
finally {
    Restore-LockFiles
}

foreach ($name in 'Regard.exe', 'Regard.com') {
    if (-not (Test-Path -LiteralPath (Join-Path $out $name))) { throw "$name is missing in $out" }
}

# --- 2. smoke test ---------------------------------------------------------------------------------------------------------------
if (-not $SkipSmokeTest) {
    $com = Join-Path $out 'Regard.com'
    $expected = if ($Version) { $Version } else { ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version }
    $version = (& $com --version) -join ''
    if ($LASTEXITCODE -ne 0 -or $version -ne "Regard $expected") { throw "Smoke test: --version printed '$version', expected 'Regard $expected'" }
    Write-Host "smoke: $version"

    $data = Join-Path ([System.IO.Path]::GetTempPath()) ("regard-smoke-" + [guid]::NewGuid().ToString('N'))
    try {
        & $com --data-dir $data --create contact add --last-name Rauchtest --company 'Rauchtest GmbH' | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Smoke test: contact add failed' }
        $json = (& $com --data-dir $data contact search rauchtest --json) -join "`n"
        if ($LASTEXITCODE -ne 0 -or -not (ConvertFrom-Json $json)) { throw 'Smoke test: contact search failed' }
        & $com --data-dir $data check --json | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Smoke test: check failed' }
        # a typo in the data folder must be refused, not turned into an empty database
        & $com --data-dir (Join-Path $data 'tippfehler') stats | Out-Null
        if ($LASTEXITCODE -ne 1) { throw "Smoke test: a missing data folder gave exit $LASTEXITCODE, expected 1" }
        Write-Host 'smoke: contact add/search, check and the data folder guard work'
    }
    finally {
        if (Test-Path -LiteralPath $data) { Remove-Item -LiteralPath $data -Recurse -Force -ErrorAction SilentlyContinue }
    }
}
Write-Host "Published to $out" -ForegroundColor Green
# The smoke test ends with a deliberate exit 1 from the data folder guard; the script itself succeeded.
exit 0
