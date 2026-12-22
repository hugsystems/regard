<#
.SYNOPSIS
  Builds the solution and runs every test suite.

.DESCRIPTION
  One entry point for local runs and CI.
  - -ArtifactsPath: separate build output outside the repo (use this on a network share).
  - Warnings are errors (Directory.Build.props). -Locked: restore must match the committed packages.lock.json files.
  - -Filter: passes a test filter to dotnet test.
  - -Perf: includes the benchmark tests (Category=Perf); without it they are skipped.

.EXAMPLE
  pwsh tools/test-all.ps1
  pwsh tools/test-all.ps1 -ArtifactsPath "$env:TEMP\regard-art"
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')] [string] $Configuration = 'Debug',
    [switch] $WarningsAsErrors,   # no longer needed: TreatWarningsAsErrors is on in Directory.Build.props (kept so old calls still work)
    [switch] $Locked,            # restore in locked mode: fails when a package differs from packages.lock.json (CI)
    [switch] $NoBuild,   # skips the solution build; test projects still build incrementally
    [string] $ArtifactsPath,
    [string] $Filter,
    [switch] $Perf               # also runs the benchmarks (tests with Category=Perf, for example 100 duplicate lookups among 5 000 contacts); skipped by default
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    $common = @("-c", $Configuration)
    if ($WarningsAsErrors) { $common += "-warnaserror" }
    if ($Locked) { $common += "-p:RestoreLockedMode=true" }
    if ($ArtifactsPath) { $common += @("-p:UseArtifactsOutput=true", "-p:ArtifactsPath=$ArtifactsPath") }

    if (-not $NoBuild) {
        dotnet build Regard.sln @common
        if ($LASTEXITCODE -ne 0) { throw "Solution build failed" }
    }

    # Core first, then CLI, the app tests (the App project itself is WinUI and needs x64; its tests link UI-free files only) and the update/installer logic.
    $suites = @('Core', 'Cli', 'App', 'Updates')
    $failed = @()
    foreach ($s in $suites) {
        $proj = "tests/Regard.$s.Tests/Regard.$s.Tests.csproj"
        if (-not (Test-Path $proj)) { Write-Host "skip $s (no project)"; continue }
        Write-Host "=== $s ===" -ForegroundColor Cyan
        $args2 = @($proj) + $common
        $effectiveFilter = $Filter
        if (-not $Perf) { $effectiveFilter = if ($Filter) { "($Filter)&Category!=Perf" } else { "Category!=Perf" } }
        if ($effectiveFilter) { $args2 += @("--filter", $effectiveFilter) }
        dotnet test @args2
        if ($LASTEXITCODE -ne 0) { $failed += $s }
    }

    if ($failed.Count -gt 0) {
        Write-Host "FAILED: $($failed -join ', ')" -ForegroundColor Red
        exit 1
    }
    Write-Host "All suites passed: $($suites -join ', ')" -ForegroundColor Green
}
finally {
    Pop-Location
}
