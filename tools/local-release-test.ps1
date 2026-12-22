<#
.SYNOPSIS
  Tests the release locally: builds a Velopack package, optionally installs it, checks PATH, finds an update from a local feed, applies it, uninstalls.

.DESCRIPTION
  Without -Install (safe, touches nothing outside the work folder):
    1. publishes Regard (tools\publish.ps1, with smoke test) as <FirstVersion>, packs it with vpk (local tool, version of the Velopack package)
       into a local feed folder with tools\pack-release.ps1 (the script the release workflow runs: MSI, names, SHA256SUMS.txt), checks the package
       contents (Regard.exe, Regard.com, Velopack.dll, icon, releases.win.json), then packs <SecondVersion> and checks the delta package.
  With -Install, in addition:
    2. installs the package for the current user into a scratch install root (Setup.exe --installto), NOT into %LOCALAPPDATA%\Regard.App,
       and checks: files, the PATH entry written by the install hook, "regard --version" from a new process whose PATH is read from the registry,
       "update check" against the local feed (up to date), packs <SecondVersion> into the feed, "update check" (found), "update apply",
       and that the installed version is now <SecondVersion>.
    3. uninstalls (Update.exe uninstall) and proves that everything except data is gone: install root, Start-menu shortcut, Uninstall registry
       entry, PATH entry, "regard" not found; the data folder and a marker file in it are still there; the real data folder %LOCALAPPDATA%\Regard
       is untouched (metadata compared before/after).

  What an -Install run touches outside the scratch folder (and removes again, verified):
    - the Start-menu shortcut "Regard" (%APPDATA%\Microsoft\Windows\Start Menu\Programs\Regard.lnk),
    - the Uninstall entry HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\Regard.App,
    - the user PATH: by default NOT. The hooks run isolated (REGARD_DATA_DIR + REGARD_TEST_REGISTRY_ROOT are set for the installer), so the PATH
      entry goes to a test key HKCU\Software\RegardTest_<guid>, which is deleted at the end. With -RealPath (REGARD_TEST_REGISTRY_ROOT=HKCU) the
      real HKCU\Environment\Path is changed and restored; the script compares it with a snapshot after the uninstall and, if different, writes the snapshot back.
  The app is never started with your data: the scratch data folder is set for every process the script starts.

.PARAMETER Install        Also run the installer (see above).
.PARAMETER RealPath       With -Install: let the install hook write the real user PATH (restored and verified at the end).
.PARAMETER KeepInstalled  With -Install: do not uninstall at the end (print how to do it instead).
.PARAMETER WorkDir        Scratch folder (default %TEMP%\regard-release-test).
.PARAMETER ArtifactsPath  Build output folder outside the repo (default <WorkDir>\art).

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\local-release-test.ps1
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\local-release-test.ps1 -Install
#>
[CmdletBinding()]
param(
    [switch] $Install,
    [switch] $RealPath,
    [switch] $KeepInstalled,
    [string] $WorkDir = (Join-Path ([System.IO.Path]::GetTempPath()) 'regard-release-test'),
    [string] $ArtifactsPath,
    [string] $SecondVersion = '1.0.1'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$PackId = 'Regard.App'    # install folder name; NOT "Regard" (that is the data folder and the uninstaller deletes the install folder)
if (-not $ArtifactsPath) { $ArtifactsPath = Join-Path $WorkDir 'art' }

function Step($text) { Write-Host "`n== $text" -ForegroundColor Cyan }
function Ok($text) { Write-Host "   ok: $text" -ForegroundColor Green }
function Check([bool] $condition, [string] $what) { if (-not $condition) { throw "CHECK FAILED: $what" }; Ok $what }

# ---- versions -------------------------------------------------------------------------------------------------------------------
$props = [xml](Get-Content (Join-Path $root 'Directory.Build.props'))
$FirstVersion = ($props.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1)
$packages = [xml](Get-Content (Join-Path $root 'Directory.Packages.props'))
$VpkVersion = ($packages.Project.ItemGroup.PackageVersion | Where-Object { $_.Include -eq 'Velopack' }).Version
if (-not $FirstVersion -or -not $VpkVersion) { throw 'Could not read the versions from Directory.Build.props / Directory.Packages.props' }
if ([version]$SecondVersion -le [version]$FirstVersion) { throw "SecondVersion $SecondVersion must be higher than $FirstVersion" }
Write-Host "Regard $FirstVersion -> $SecondVersion, Velopack/vpk $VpkVersion, work folder $WorkDir"

New-Item -ItemType Directory -Force -Path $WorkDir | Out-Null
$feed = Join-Path $WorkDir 'feed'
$vpkDir = Join-Path $WorkDir 'vpk'
$data = Join-Path $WorkDir 'data'
$installRoot = Join-Path $WorkDir 'install\Regard.App'

# ---- 1. tools -------------------------------------------------------------------------------------------------------------------
Step "vpk $VpkVersion (local tool, not global)"
$vpk = Join-Path $vpkDir 'vpk.exe'
if (-not (Test-Path $vpk)) { dotnet tool install vpk --version $VpkVersion --tool-path $vpkDir | Out-Null; if ($LASTEXITCODE -ne 0) { throw 'vpk install failed' } }
$found = (dotnet tool list --tool-path $vpkDir) -join ' '
Check ($found -match "vpk\s+$([regex]::Escape($VpkVersion))\b") "vpk $VpkVersion is installed in $vpkDir"

function Publish-Version([string] $version) {
    $out = Join-Path $WorkDir "publish-$version"
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'tools\publish.ps1') -OutDir $out -Version $version -ArtifactsPath $ArtifactsPath | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "publish $version failed" }
    return $out   # the function returns only this: all other output goes to the host
}

function Pack-Version([string] $version, [string] $publishDir) {
    $notes = Join-Path $WorkDir "notes-$version.md"
    "## Regard $version`n`nLocal release test build.`n" | Set-Content -Encoding UTF8 $notes
    # The same script the release workflow runs (MSI, delta against the packages already in the feed folder, names, SHA256SUMS.txt).
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'tools\pack-release.ps1') `
        -PublishDir $publishDir -Version $version -NotesFile $notes -OutDir $feed -Vpk $vpk -PackId $PackId | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "pack-release.ps1 $version failed" }
}

# ---- 2. package the first version -------------------------------------------------------------------------------------------------
Step "publish and pack $FirstVersion"
if (Test-Path $feed) { Remove-Item $feed -Recurse -Force }
$pub1 = Publish-Version $FirstVersion
Pack-Version $FirstVersion $pub1
$setup = Join-Path $feed 'Regard-Setup.exe'
$setupKept = Join-Path $WorkDir "Setup-$FirstVersion.exe"
Copy-Item $setup $setupKept -Force
foreach ($f in 'Regard-Setup.exe', 'Regard-Portable.zip', 'Regard-Setup.msi', "$PackId-$FirstVersion-full.nupkg", 'releases.win.json', 'SHA256SUMS.txt') {
    Check (Test-Path (Join-Path $feed $f)) "feed contains $f"
}
Check (-not (Test-Path (Join-Path $feed "$PackId-$FirstVersion-delta.nupkg"))) 'the first version has no delta package'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead((Join-Path $feed "$PackId-$FirstVersion-full.nupkg"))
try {
    $names = $zip.Entries | ForEach-Object { $_.FullName }
    foreach ($n in 'Regard.exe', 'Regard.com', 'Velopack.dll', 'Regard.dll') { Check ($names -contains "lib/app/$n") "package contains $n" }
}
finally { $zip.Dispose() }
Write-Host "   SHA-256 Setup: $((Get-FileHash $setup -Algorithm SHA256).Hash)"

function Check-DeltaPackage {
    $delta = Get-Item (Join-Path $feed "$PackId-$SecondVersion-delta.nupkg") -ErrorAction SilentlyContinue
    $full = Get-Item (Join-Path $feed "$PackId-$SecondVersion-full.nupkg")
    Check ($null -ne $delta) "the feed has a delta package for $SecondVersion"
    Write-Host "   delta $([math]::Round($delta.Length / 1KB)) KB, full $([math]::Round($full.Length / 1KB)) KB"
}

if (-not $Install) {
    # Pack-only run (touches nothing outside the work folder): the second version too, to prove the delta package and the asset set.
    Step "publish and pack $SecondVersion into the same feed (delta against $FirstVersion)"
    $pub2 = Publish-Version $SecondVersion
    Pack-Version $SecondVersion $pub2
    Check (Test-Path (Join-Path $feed "$PackId-$SecondVersion-full.nupkg")) "feed contains the full package of $SecondVersion"
    $sums = @(Get-Content (Join-Path $feed 'SHA256SUMS.txt'))
    Check (@($sums | Where-Object { $_ -match "$PackId-$SecondVersion-delta.nupkg" }).Count -eq 1) 'SHA256SUMS.txt lists the delta package'
    Check (@($sums | Where-Object { $_ -match "$PackId-$FirstVersion-" }).Count -eq 0) 'SHA256SUMS.txt lists only this version'
    Check-DeltaPackage
    Write-Host "`nPackages built in $feed. Run again with -Install to test installer, PATH, update and uninstall in a scratch root." -ForegroundColor Green
    return
}

# ---- 3. install test ---------------------------------------------------------------------------------------------------------------
$startMenu = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'
$uninstallKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$PackId"
$realData = Join-Path $env:LOCALAPPDATA 'Regard'

function Get-RawUserPath { (Get-Item 'HKCU:\Environment').GetValue('Path', '', 'DoNotExpandEnvironmentNames') }
function Get-DataSignature {
    # Metadata only (names, sizes, write times): the real data folder is never opened or changed.
    if (-not (Test-Path $realData)) { return 'absent' }
    $items = Get-ChildItem $realData -Recurse -Force -ErrorAction SilentlyContinue | Sort-Object FullName |
        ForEach-Object { "$($_.FullName)|$($_.Length)|$($_.LastWriteTimeUtc.Ticks)" }
    $sha = [Security.Cryptography.SHA256]::Create()
    ($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes(($items -join "`n"))) | ForEach-Object { $_.ToString('x2') }) -join ''
}
function Get-NewTerminalPath([string] $userPathRaw) {
    # What a new terminal sees: machine PATH + user PATH from the registry (expanded)
    $machine = (Get-Item 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Environment').GetValue('Path', '', 'DoNotExpandEnvironmentNames')
    [Environment]::ExpandEnvironmentVariables($machine + ';' + $userPathRaw)
}
function Invoke-Regard([string] $exe, [string[]] $arguments, [hashtable] $extraEnv = @{}) {
    $psi = New-Object Diagnostics.ProcessStartInfo $exe
    $psi.Arguments = ($arguments | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }) -join ' '
    $psi.UseShellExecute = $false; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    $psi.EnvironmentVariables['REGARD_DATA_DIR'] = $data
    foreach ($k in $extraEnv.Keys) { $psi.EnvironmentVariables[$k] = $extraEnv[$k] }
    $p = [Diagnostics.Process]::Start($psi)
    $out = $p.StandardOutput.ReadToEnd(); $err = $p.StandardError.ReadToEnd()
    if (-not $p.WaitForExit(120000)) { $p.Kill(); throw "$exe timed out" }
    [pscustomobject]@{ Exit = $p.ExitCode; Out = $out.Trim(); Err = $err.Trim() }
}
function Stop-UnderRoot {
    # only processes whose exe is below our scratch install root
    foreach ($p in Get-Process -ErrorAction SilentlyContinue) {
        try { if ($p.Path -and $p.Path.StartsWith($installRoot, [StringComparison]::OrdinalIgnoreCase)) { $p.Kill(); $p.WaitForExit(5000) | Out-Null } } catch { }
    }
}

if (Test-Path $installRoot) { throw "$installRoot exists already; remove it (or uninstall) first." }
if (Test-Path (Join-Path $env:LOCALAPPDATA $PackId)) { throw "%LOCALAPPDATA%\$PackId exists: a real Regard install. This test does not touch it." }

Step 'snapshot before install'
$pathBefore = Get-RawUserPath
$dataSigBefore = Get-DataSignature
$lnkBefore = @(Get-ChildItem $startMenu -Filter 'Regard*.lnk' -ErrorAction SilentlyContinue | ForEach-Object Name)
Check (-not (Test-Path $uninstallKey)) 'no Uninstall entry for Regard.App yet'
Check ($lnkBefore.Count -eq 0) 'no Regard shortcut in the Start menu yet'
if (Test-Path $data) { Remove-Item $data -Recurse -Force }
New-Item -ItemType Directory -Force -Path $data | Out-Null
'user data that must survive the uninstall' | Set-Content (Join-Path $data 'marker.txt')
$testKey = $null
if ($RealPath) { $testKey = 'HKCU'; Write-Host '   -RealPath: the install hook will change the real user PATH (restored below).' -ForegroundColor Yellow }
else { $testKey = 'Software\RegardTest_' + [guid]::NewGuid().ToString('N') }

$installed = $false
try {
    Step "install $FirstVersion into $installRoot"
    $env:REGARD_DATA_DIR = $data
    if ($testKey) { $env:REGARD_TEST_REGISTRY_ROOT = $testKey }
    New-Item -ItemType Directory -Force -Path (Split-Path $installRoot) | Out-Null
    $p = Start-Process $setupKept -ArgumentList '--silent', '--installto', "`"$installRoot`"", '--log', "`"$(Join-Path $WorkDir 'setup.log')`"" -PassThru -Wait
    $installed = $true
    Check ($p.ExitCode -eq 0) "Setup.exe exit code $($p.ExitCode)"
    Remove-Item Env:REGARD_DATA_DIR, Env:REGARD_TEST_REGISTRY_ROOT -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 3
    Stop-UnderRoot   # Setup starts the app after the install (with the scratch data folder); this window is not part of the test

    $cur = Join-Path $installRoot 'current'
    foreach ($f in 'Regard.exe', 'Regard.com', 'Velopack.dll') { Check (Test-Path (Join-Path $cur $f)) "current\$f exists" }
    Check (Test-Path (Join-Path $installRoot 'Update.exe')) 'Update.exe exists'
    Check (Test-Path $uninstallKey) 'Uninstall entry written'
    Check ((Get-ChildItem $startMenu -Filter 'Regard*.lnk' -ErrorAction SilentlyContinue | Measure-Object).Count -ge 1) 'Start-menu shortcut created'
    $hookLog = Join-Path $installRoot 'install-hooks.log'
    Check (Test-Path $hookLog) 'install hook ran (install-hooks.log)'
    Write-Host ((Get-Content $hookLog) -join "`n   ")

    # PATH
    if ($RealPath) { $userPath = Get-RawUserPath }
    else { $userPath = (Get-Item "HKCU:\$testKey\Environment").GetValue('Path', '', 'DoNotExpandEnvironmentNames') }
    Check ($userPath.Split(';') -contains $cur) "user PATH contains $cur"
    if (-not $RealPath) { Check ((Get-RawUserPath) -eq $pathBefore) 'the real user PATH is unchanged (isolated run)' }
    $terminalPath = Get-NewTerminalPath $userPath
    $r = Invoke-Regard 'cmd.exe' @('/c', 'regard --version') @{ PATH = $terminalPath }
    Check ($r.Exit -eq 0 -and $r.Out -eq "Regard $FirstVersion") "'regard --version' from a new process through PATH prints '$($r.Out)'"
    $r = Invoke-Regard 'cmd.exe' @('/c', 'where regard') @{ PATH = $terminalPath }
    Write-Host "   where regard: $($r.Out -replace "`r?`n", ' | ')"

    # update from the local feed
    $com = Join-Path $cur 'Regard.com'
    $feedEnv = @{ REGARD_UPDATE_SOURCE = $feed; REGARD_TEST_REGISTRY_ROOT = $testKey }   # the update hook must act on the same registry key
    Step 'update check: same version in the feed -> up to date'
    $r = Invoke-Regard $com @('update', 'check', '--json') $feedEnv
    Write-Host "   $($r.Out)"
    $j = $r.Out | ConvertFrom-Json
    Check ($r.Exit -eq 0 -and $j.supported -eq $true -and $j.updateAvailable -eq $false -and $j.currentVersion -eq $FirstVersion) 'installed copy is supported and up to date'

    Step "publish and pack $SecondVersion into the same feed"
    $pub2 = Publish-Version $SecondVersion
    Pack-Version $SecondVersion $pub2
    Check-DeltaPackage
    $r = Invoke-Regard $com @('update', 'check', '--json') $feedEnv
    Write-Host "   $($r.Out)"
    $j = $r.Out | ConvertFrom-Json
    Check ($r.Exit -eq 0 -and $j.updateAvailable -eq $true -and $j.latestVersion -eq $SecondVersion) "update $SecondVersion found in the local feed"

    Step 'update apply'
    $r = Invoke-Regard $com @('update', 'apply', '--yes') $feedEnv
    Write-Host "   exit=$($r.Exit) $($r.Out) $($r.Err)"
    Check ($r.Exit -eq 0) 'update apply exit code 0'
    $deadline = (Get-Date).AddSeconds(90); $now = ''
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Seconds 2
        try { $now = (Invoke-Regard $com @('--version')).Out } catch { $now = '' }
        if ($now -eq "Regard $SecondVersion") { break }
    }
    Check ($now -eq "Regard $SecondVersion") "installed version is now '$now'"
    Stop-UnderRoot
    if ($RealPath) { $userPath = Get-RawUserPath } else { $userPath = (Get-Item "HKCU:\$testKey\Environment").GetValue('Path', '', 'DoNotExpandEnvironmentNames') }
    Check ($userPath.Split(';') -contains $cur) 'PATH entry still there after the update'
    Write-Host ((Get-Content $hookLog) -join "`n   ")

    if ($KeepInstalled) {
        Write-Host "`nLeft installed in $installRoot (isolated data: $data)." -ForegroundColor Yellow
        Write-Host "Uninstall with: & '$installRoot\Update.exe' uninstall --silent   (then remove HKCU:\$testKey if set)" -ForegroundColor Yellow
        return
    }
}
finally {
    if ($installed -and -not $KeepInstalled) {
        Step 'uninstall'
        Remove-Item Env:REGARD_DATA_DIR, Env:REGARD_TEST_REGISTRY_ROOT -ErrorAction SilentlyContinue
        Stop-UnderRoot
        $updater = Join-Path $installRoot 'Update.exe'
        if (Test-Path $updater) {
            # the same isolation as for the install: the before-uninstall hook must act on the same registry key
            $env:REGARD_DATA_DIR = $data
            if ($testKey) { $env:REGARD_TEST_REGISTRY_ROOT = $testKey }
            $u = Start-Process $updater -ArgumentList 'uninstall', '--silent' -PassThru -Wait
            Remove-Item Env:REGARD_DATA_DIR, Env:REGARD_TEST_REGISTRY_ROOT -ErrorAction SilentlyContinue
            Write-Host "   Update.exe uninstall exit code $($u.ExitCode)"
        }
        $deadline = (Get-Date).AddSeconds(30)
        while ((Test-Path $installRoot) -and (Get-Date) -lt $deadline) { Start-Sleep -Seconds 1 }

        Step 'verify: everything except data is gone'
        $problems = @()
        if (Test-Path $installRoot) { $problems += "install root still exists: $installRoot" }
        if (Test-Path $uninstallKey) { $problems += 'Uninstall registry entry still exists' }
        if (Get-ChildItem $startMenu -Filter 'Regard*.lnk' -ErrorAction SilentlyContinue) { $problems += 'Start-menu shortcut still exists' }
        if ($testKey -and -not $RealPath) {
            $left = $null
            try { $left = (Get-Item "HKCU:\$testKey\Environment" -ErrorAction Stop).GetValue('Path', '', 'DoNotExpandEnvironmentNames') } catch { }
            if ($left -and ($left.Split(';') | Where-Object { $_ -like "*$installRoot*" })) { $problems += "PATH entry still in the test key: $left" }
            Remove-Item "HKCU:\$testKey" -Recurse -Force -ErrorAction SilentlyContinue
        }
        if ($RealPath -and ((Get-RawUserPath).Split(';') | Where-Object { $_ -like "*$installRoot*" })) { $problems += 'PATH entry still in the real user PATH' }
        $pathNow = Get-RawUserPath
        if ($pathNow -ne $pathBefore) {
            $problems += "user PATH differs from the snapshot (now: $pathNow)"
            Set-ItemProperty 'HKCU:\Environment' -Name Path -Value $pathBefore -Type ExpandString   # put the snapshot back
            $problems += 'user PATH was restored from the snapshot'
        }
        if (-not (Test-Path (Join-Path $data 'marker.txt'))) { $problems += 'the scratch data folder lost its marker file' }
        if ((Get-DataSignature) -ne $dataSigBefore) {
            # A Regard that is already running from somewhere else (a preview) writes to the real data folder all the time (database, logs, backups),
            # so a difference proves nothing then. Every process of this test runs with REGARD_DATA_DIR set to the scratch folder.
            $others = @(Get-Process Regard -ErrorAction SilentlyContinue | Where-Object { $_.Path -and -not $_.Path.StartsWith($installRoot, [StringComparison]::OrdinalIgnoreCase) })
            if ($others.Count -gt 0) { Write-Host "   note: the real data folder changed, but another Regard is running ($($others[0].Path)); not counted" -ForegroundColor Yellow }
            else { $problems += 'the real data folder changed' }
        }
        if ($problems.Count -gt 0) { $problems | ForEach-Object { Write-Host "   PROBLEM: $_" -ForegroundColor Red }; throw 'uninstall left something behind (see above)' }
        Ok 'install root, Start-menu shortcut, Uninstall entry and PATH entry are gone'
        Ok 'user PATH equals the snapshot from before the install'
        Ok 'data folder and marker file are still there; no process of this test used the real data folder'
    }
}
Write-Host "`nLocal release test passed." -ForegroundColor Green
