<#
.SYNOPSIS
  Builds the ARIA Windows installer (Inno Setup) on Windows:
  aria_shim.dll (mingw-w64) -> dotnet publish win-x64 (self-contained)
  -> ARIA.App.exe --selftest -> ISCC installer\ARIA.iss
  Output: publish\win-x64\installer\ARIA-Setup-win-x64-<Version>.exe
.PARAMETER Version
  App version without leading "v", e.g. 0.5.0 (default: 0.5.0).
.PARAMETER ISCC
  Path to ISCC.exe. Auto-detected from PATH and the default Inno Setup 7
  (preferred) / 6 install locations when omitted.
.PARAMETER SkipPublish
  Reuse the existing publish\win-x64\ARIA stage instead of publishing.
.PARAMETER SkipShim
  Do not build aria_shim.dll; requires runtimes\win-x64\native\aria_shim.dll
  to already exist (e.g. copied from a CI artifact).
.PARAMETER SkipSelfTest
  Do not run ARIA.App.exe --selftest after publishing.
#>
[CmdletBinding()]
param(
    [string]$Version = "0.5.1",
    [string]$Configuration = "Release",
    [string]$Rid = "win-x64",
    [string]$ISCC,
    [switch]$SkipPublish,
    [switch]$SkipShim,
    [switch]$SkipSelfTest
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $repoRoot

if ($Rid -ne "win-x64") {
    throw "Only -Rid win-x64 is supported by installer\ARIA.iss (got '$Rid')."
}
if ($Version -notmatch '^\d+\.\d+\.\d+(\.\d+)?$') {
    throw "-Version must be numeric X.Y.Z or X.Y.Z.W without a leading 'v' (got '$Version')."
}

function Invoke-Checked([string]$FilePath, [string[]]$ArgumentList) {
    & $FilePath @ArgumentList
    if ($LASTEXITCODE -ne 0) {
        throw "$FilePath $($ArgumentList -join ' ') failed with exit code $LASTEXITCODE."
    }
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw "dotnet (.NET 10 SDK) not found in PATH. Install: https://dotnet.microsoft.com/download"
}

if (-not $ISCC) {
    $fromPath = Get-Command iscc.exe, iscc -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($fromPath) { $ISCC = $fromPath.Source }
}
if (-not $ISCC) {
    $candidates = @(
        "${env:ProgramFiles}\Inno Setup 7\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe",
        "${env:LOCALAPPDATA}\Programs\Inno Setup 7\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles}\Inno Setup 6\ISCC.exe",
        "${env:LOCALAPPDATA}\Programs\Inno Setup 6\ISCC.exe"
    )
    $ISCC = $candidates | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
}
if (-not $ISCC -or -not (Test-Path -LiteralPath $ISCC)) {
    throw "ISCC.exe (Inno Setup 7) not found. Install: winget install --id JRSoftware.InnoSetup.7 -e  (Inno Setup 6 also compiles this script: JRSoftware.InnoSetup; or pass -ISCC <path>)."
}

$shimDll = "runtimes\$Rid\native\aria_shim.dll"
if (-not $SkipShim) {
    $sh = Get-Command sh -ErrorAction SilentlyContinue
    $mingw = Get-Command x86_64-w64-mingw32-gcc -ErrorAction SilentlyContinue
    if ($sh) {
        Invoke-Checked $sh.Source @("native/aria-shim/build.sh", $Rid)
    } elseif ($mingw) {
        New-Item -ItemType Directory -Force -Path "runtimes\$Rid\native" | Out-Null
        Invoke-Checked $mingw.Source @(
            "-O2", "-shared",
            "-o", $shimDll,
            "native/aria-shim/aria_shim.c", "native/aria-shim/stb_vorbis.c",
            "-lole32", "-lwinmm", "-luuid", "-lversion", "-ladvapi32"
        )
    } elseif (Test-Path -LiteralPath $shimDll) {
        Write-Warning "No sh/mingw-w64 gcc found; reusing existing $shimDll."
    } else {
        throw "Cannot build aria_shim.dll: install MSYS2 mingw-w64 (https://www.msys2.org, package mingw-w64-x86_64-gcc) or MinGW-w64 gcc, put x86_64-w64-mingw32-gcc in PATH, or pass -SkipShim with a prebuilt $shimDll."
    }
}
if (-not (Test-Path -LiteralPath $shimDll)) {
    throw "aria_shim.dll missing at $shimDll (build the shim or pass -SkipShim with a prebuilt dll)."
}

$stageDir = "publish\$Rid\stage"
$finalDir = "publish\$Rid\ARIA"
if (-not $SkipPublish) {
    Invoke-Checked "dotnet" @(
        "publish", "src/ARIA.App", "-c", $Configuration, "-r", $Rid,
        "--self-contained", "-o", $stageDir, "/p:PublishTrimmed=false"
    )
    Get-ChildItem -LiteralPath "$stageDir\runtimes" -Directory |
        Where-Object { $_.Name -ne $Rid } |
        Remove-Item -Recurse -Force
    if (Test-Path -LiteralPath $finalDir) {
        Remove-Item -Recurse -Force -LiteralPath $finalDir
    }
    New-Item -ItemType Directory -Force -Path $finalDir | Out-Null
    Copy-Item -Recurse -Force -Path "$stageDir\*" -Destination $finalDir
    Remove-Item -Recurse -Force -LiteralPath $stageDir
}

$exe = Join-Path $repoRoot "$finalDir\ARIA.App.exe"
if (-not (Test-Path -LiteralPath $exe)) {
    throw "Staged ARIA.App.exe not found at $exe (publish first, without -SkipPublish)."
}
if (-not (Test-Path -LiteralPath "$finalDir\runtimes\$Rid\native\aria_shim.dll")) {
    throw "aria_shim.dll not found inside the stage ($finalDir\runtimes\$Rid\native\)."
}

if (-not $SkipSelfTest) {
    $selfTest = Start-Process -FilePath $exe -ArgumentList "--selftest" -NoNewWindow -Wait -PassThru
    if ($selfTest.ExitCode -ne 0) {
        throw "$exe --selftest failed with exit code $($selfTest.ExitCode)."
    }
}

Invoke-Checked $ISCC @("/DAppVersion=$Version", "installer\ARIA.iss")

$setupExe = "publish\$Rid\installer\ARIA-Setup-$Rid-$Version.exe"
if (-not (Test-Path -LiteralPath $setupExe)) {
    throw "Installer not produced at $setupExe."
}
$hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $setupExe).Hash
Write-Host "Installer: $(Resolve-Path $setupExe)"
Write-Host "SHA256:    $hash"
