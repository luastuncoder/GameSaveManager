#requires -Version 5.1
<#
.SYNOPSIS
    Builds publish/GameSaveManager.exe on Windows (single-file, self-contained, win-x64)
    and runs the quick binary gate checks from HANDOFF.md.

.DESCRIPTION
    Why this script exists: the 2026-12-01 sandbox session lost ALL outbound access to
    dot.net / nuget.org / GitHub release assets (egress allowlist tightened), so the
    artifact can no longer be produced in-sandbox. This script reproduces the exact
    publish toolchain from HANDOFF.md on a normal Windows machine with internet access.

    Order matters (see HANDOFF.md): publish BEFORE `dotnet test`, because
    PublishedExecutableVerificationTests asserts publish/GameSaveManager.exe exists.
    On a fresh clone WITHOUT this publish step, the suite is 95/96 - that single
    failure is EXPECTED, not a bug.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts\publish-windows.ps1
#>
[CmdletBinding()]
param(
    [string]$Configuration = "Release",
    [string]$OutputDir = "publish"
)

$ErrorActionPreference = "Stop"
$RepoRoot = (Get-Item $PSScriptRoot).Parent.FullName
Set-Location $RepoRoot

Write-Host "=== GameSaveManager Windows publish (repo: $RepoRoot) ===" -ForegroundColor Cyan

# ---- 0. SDK check -----------------------------------------------------------
$sdks = $null
try { $sdks = & dotnet --list-sdks 2>$null } catch { $sdks = $null }
if ($LASTEXITCODE -ne 0 -or -not $sdks) {
    Write-Host "ERROR: dotnet CLI not found or no SDKs installed." -ForegroundColor Red
    Write-Host "Install the .NET 8 SDK first, then re-run:"
    Write-Host "    winget install Microsoft.DotNet.SDK.8"
    Write-Host "  (or: https://dotnet.microsoft.com/download/dotnet/8.0)"
    exit 1
}
$sdk8 = @($sdks | Where-Object { $_ -match '^8\.0' })
if ($sdk8.Count -gt 0) {
    Write-Host ("SDK 8.x found: {0}" -f ($sdk8 -join ', '))
} else {
    Write-Warning ("No 8.x SDK found (found: {0}). A newer SDK may still build net8.0-windows," -f ($sdks -join ', '))
    Write-Warning "but the tested toolchain per HANDOFF.md is .NET 8. Proceeding anyway."
}

# ---- 1. Build with warnings as errors (matches HANDOFF toolchain) ------------
Write-Host ""
Write-Host "=== dotnet build (Release, -warnaserror) ===" -ForegroundColor Cyan
& dotnet build src/GameSaveManager.App/GameSaveManager.App.csproj -c $Configuration -warnaserror
if ($LASTEXITCODE -ne 0) { exit 1 }

# ---- 2. Publish single-file self-contained win-x64 (verbatim from HANDOFF) ---
Write-Host ""
Write-Host "=== dotnet publish (win-x64, self-contained, single-file) ===" -ForegroundColor Cyan
& dotnet publish src/GameSaveManager.App/GameSaveManager.App.csproj -c $Configuration `
    -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:DebugSymbols=false `
    -o $OutputDir
if ($LASTEXITCODE -ne 0) { exit 1 }

# ---- 3. Binary gate checks (same assertions as PublishedExecutableVerificationTests) ----
$exePath = Join-Path (Join-Path $RepoRoot $OutputDir) "GameSaveManager.exe"
if (-not (Test-Path $exePath)) {
    Write-Host "FAIL: publish output missing: $exePath" -ForegroundColor Red
    exit 1
}
$exe = Get-Item $exePath
Write-Host ""
Write-Host ("Artifact : {0}" -f $exe.FullName)
Write-Host ("Size     : {0:N1} MB" -f ($exe.Length / 1MB))
Write-Host ("SHA256   : {0}" -f (Get-FileHash $exePath -Algorithm SHA256).Hash)

$bytes = [System.IO.File]::ReadAllBytes($exePath)

# PE machine must be 0x8664 (x64): 'MZ' -> e_lfanew @0x3C -> 'PE\0\0' -> machine @+4
$peOff = [BitConverter]::ToInt32($bytes, 0x3C)
$peSig = [System.Text.Encoding]::ASCII.GetString($bytes, $peOff, 4)
if ($peSig -ne "PE`0`0") { throw "PE signature not found at offset $peOff" }
$machine = [BitConverter]::ToUInt16($bytes, $peOff + 4)
if ($machine -ne 0x8664) { throw ("PE machine is 0x{0:X4}, expected 0x8664 (x64)" -f $machine) }
Write-Host "PE machine: 0x8664 (x64) OK" -ForegroundColor Green

# asInvoker must be somewhere in the WHOLE file (compressed layout puts it past ~9 MB;
# a 400 KB prefix probe gives a false negative). requireAdministrator/highestAvailable banned.
$latin1 = [System.Text.Encoding]::GetEncoding("ISO-8859-1").GetString($bytes)
if ($latin1.IndexOf("asInvoker", [System.StringComparison]::Ordinal) -lt 0) {
    throw "asInvoker not found anywhere in the binary"
}
foreach ($bad in @("requireAdministrator", "highestAvailable")) {
    if ($latin1.IndexOf($bad, [System.StringComparison]::Ordinal) -ge 0) {
        throw "forbidden execution level token found: $bad"
    }
}
Write-Host "asInvoker embedded (whole-file scan), no requireAdministrator/highestAvailable: OK" -ForegroundColor Green

# ICO payload: ICONDIR signature 00 00 01 00 + plausible count byte, within first 200 KB
$icoFound = $false
$limit = [Math]::Min(200000, $bytes.Length) - 4
for ($i = 0; $i -lt $limit; $i++) {
    if ($bytes[$i] -eq 0 -and $bytes[$i + 1] -eq 0 -and $bytes[$i + 2] -eq 1 -and $bytes[$i + 3] -eq 0 -and
        $bytes[$i + 4] -ge 1 -and $bytes[$i + 4] -le 32) { $icoFound = $true; break }
}
if (-not $icoFound) { throw "ICO payload not found in first 200 KB" }
Write-Host "ICO payload present in first 200 KB: OK" -ForegroundColor Green

# ---- 4. Next steps -----------------------------------------------------------
Write-Host ""
Write-Host "=== NEXT STEPS ===" -ForegroundColor Cyan
Write-Host "1. dotnet test GameSaveManager.sln          (expect 96/96 now that the exe exists)"
Write-Host "2. Follow SMOKE-TEST-WINDOWS.md             (runtime evidence + 5 screenshots)"
Write-Host "3. Baseline GameSaveManager-crash.log lines BEFORE the smoke test;"
Write-Host "   zero new lines afterwards is the final gate."
Write-Host "PUBLISH + BINARY GATE: ALL OK" -ForegroundColor Green
