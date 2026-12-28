# Builds WindowsDock-Setup-<version>.exe, the normal Windows installer for WindowsDock.
#
# - Version single source of truth: <Version> in WindowsDock.csproj (app repository root) (numeric major.minor.patch).
#   The optional -Version parameter must match it; a mismatch aborts before doing any work.
# - Self-contained publish (target machine needs no .NET, no DOTNET_ROOT).
# - Per-user Inno install (PrivilegesRequired=lowest) into %LOCALAPPDATA%\Programs\WindowsDock;
#   app data lives in %APPDATA%\WindowsDock (no machine-level env vars, no admin rights).
# - Refuses to build from a dirty working tree unless -AllowDirty is passed (local test builds).
# - Compiles the installer into a unique TEMP directory and moves it into place only after signing;
#   refuses to overwrite an existing installer of the same version unless -AllowOverwrite is passed.
# - Writes latest.json next to the installer unless -NoManifest is passed; extra commit/dirty fields
#   are ignored by older in-app update clients.
#
# Prerequisites on the build machine: .NET 10 SDK (D:\dotnet or dotnet on PATH) and Inno Setup 7 (ISCC.exe).
#   ISCC is looked up in the usual install locations; pass -Iscc to override.
param(
    [string]$Version = "",
    [string]$Iscc = "",
    [switch]$KeepStaging,
    [switch]$NoSign,
    [string]$Notes = "",
    [string]$NotesFile = "",
    [string]$DownloadUrl = "",
    [switch]$NoManifest,
    [switch]$AllowOverwrite,
    [switch]$AllowDirty,
    [string]$OutDir = ""
)

$ErrorActionPreference = "Stop"
$app = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot "common.ps1")
$csproj = Join-Path $app "WindowsDock.csproj"
$payload = Join-Path $PSScriptRoot "payload"
$dist = Join-Path $app "dist"
$dotnet = Resolve-DotnetExe ""

# --- Version: single source of truth is app\WindowsDock.csproj <Version> ---
[xml]$project = Get-Content -Raw -Encoding UTF8 -LiteralPath $csproj
$projectVersion = ""
foreach ($group in $project.Project.PropertyGroup) {
    if ($group.Version -and $group.Version.Trim().Length -gt 0) { $projectVersion = $group.Version.Trim(); break }
}
if (-not $projectVersion) { throw "No <Version> found in $csproj" }
if ($projectVersion -notmatch '^\d+\.\d+\.\d+$') {
    throw "Version '$projectVersion' in WindowsDock.csproj must be numeric major.minor.patch (e.g. 1.1.0); pre-release suffixes are not supported by Inno VersionInfoVersion."
}
if ($Version) {
    $requested = $Version.Trim().TrimStart('v', 'V')
    if ($requested -ne $projectVersion) {
        throw "Version mismatch: -Version '$Version' != WindowsDock.csproj <Version> '$projectVersion'. Bump <Version> in WindowsDock.csproj first."
    }
} else {
    $Version = $projectVersion
}

# --- Working tree guard: never bake uncommitted code into a clean-looking release package ---
$appDirty = @(& git -C $app status --porcelain 2>$null)
$dirty = ($appDirty.Count -gt 0)
if ($dirty -and -not $AllowDirty) {
    throw "Working tree is not clean (uncommitted changes in the app repository). Commit first, or pass -AllowDirty -NoManifest -OutDir <dir> for a local test build."
}

# --- Output location and overwrite guard (fail fast before the expensive publish) ---
$targetDir = if ($OutDir) { $OutDir } else { $dist }
New-Item -ItemType Directory -Force -Path $targetDir | Out-Null
$targetSetup = Join-Path $targetDir ("WindowsDock-Setup-" + $Version + ".exe")
if ((Test-Path -LiteralPath $targetSetup) -and -not $AllowOverwrite) {
    throw "Refusing to overwrite existing $targetSetup. Pass -AllowOverwrite explicitly, use a new <Version>, or pass -OutDir <dir>."
}

if (-not $Iscc) {
    $candidates = @(
        (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 7\ISCC.exe"),
        "C:\Program Files\Inno Setup 7\ISCC.exe",
        "C:\Program Files (x86)\Inno Setup 7\ISCC.exe"
    )
    $Iscc = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}
if (-not $Iscc -or -not (Test-Path -LiteralPath $Iscc)) { throw "ISCC.exe not found; install Inno Setup 7 or pass -Iscc" }

# Staging lives in TEMP and is removed afterwards.
$sc = Join-Path $env:TEMP "windowsdock-selfcontained"
try {
    "== publish (self-contained, win-x64)"
    $publishArgs = @((Join-Path $app "WindowsDock.csproj"), "-c", "Release", "-r", "win-x64", "--self-contained", "true", "-o", $sc)
    if ($env:WINDOWSDOCK_OFFLINE -eq "1") { $publishArgs += "--no-restore" }
    & $dotnet publish @publishArgs
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed: $LASTEXITCODE" }

    "== stage payload"
    # Mirror into staging: /MIR = /E + /PURGE, so stale files are pruned without a bulk
    # recursive Remove-Item of ~240 staged files on every build.
    New-Item -ItemType Directory -Force -Path $payload | Out-Null
    # Drop what the installer never needs: localized satellite dirs, debug symbols and the
    # debugger/dump helpers (about 6 MB and ~100 files).
    robocopy $sc $payload /MIR /NFL /NDL /NJH /NJS /NP /XD it /XF *.pdb createdump.exe mscordbi.dll mscordaccore*.dll | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy failed: $LASTEXITCODE" }

    # Sign the payload executables BEFORE packaging: an unsigned exe inside the installer
    # gets deleted by AV heuristics.
    if (-not $NoSign) {
        $sign = Join-Path $PSScriptRoot "sign.ps1"
        if (Test-Path -LiteralPath $sign) {
            "== sign payload"
            & $sign -Paths @((Join-Path $payload "WindowsDock.exe"), (Join-Path $payload "WindowsDock.dll"))
        } else { "   (sign.ps1 missing, skipping)" }
    }
} finally {
    if (-not $KeepStaging -and (Test-Path -LiteralPath $sc)) {
        $empty = Join-Path $env:TEMP "windowsdock-empty-staging"
        New-Item -ItemType Directory -Force -Path $empty | Out-Null
        robocopy $empty $sc /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
    }
}

# --- Compile installer into a unique temp directory; only signed output is moved into place ---
$isccOut = Join-Path $env:TEMP ("windowsdock-iscc-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force -Path $isccOut | Out-Null
try {
    "== compile installer"
    Push-Location $PSScriptRoot
    try {
        # ISCC writes warnings such as "PrivilegesRequired + HKCU" to stderr; relax EAP and rely on exit code.
        $oldEap = $ErrorActionPreference
        $ErrorActionPreference = "Continue"
        try {
            & $Iscc ("/DAppVersion=" + $Version) ("/O" + $isccOut) "WindowsDock.iss" 2>&1 | ForEach-Object { "$_" }
            $code = $LASTEXITCODE
        } finally {
            $ErrorActionPreference = $oldEap
        }
        if ($code -ne 0) { throw "ISCC failed: $code" }
    } finally {
        Pop-Location
    }

    $builtSetup = Join-Path $isccOut ("WindowsDock-Setup-" + $Version + ".exe")
    if (-not (Test-Path -LiteralPath $builtSetup)) { throw "installer not produced: $builtSetup" }
    if ((Get-Item -LiteralPath $builtSetup).Length -lt 40MB) { throw "installer looks too small: $builtSetup" }

    if (-not $NoSign) {
        $sign = Join-Path $PSScriptRoot "sign.ps1"
        if (Test-Path -LiteralPath $sign) {
            "== sign installer"
            & $sign -Paths @($builtSetup)
        } else { "   (sign.ps1 missing, skipping)" }
    }

    if ((Test-Path -LiteralPath $targetSetup) -and -not $AllowOverwrite) {
        throw "Refusing to overwrite existing $targetSetup."
    }
    "== stage installer to $targetDir"
    Move-Item -LiteralPath $builtSetup -Destination $targetSetup -Force
} finally {
    if (Test-Path -LiteralPath $isccOut) {
        try { [System.IO.Directory]::Delete($isccOut, $true) } catch { }
    }
}

$setup = $targetSetup
if (-not (Test-Path -LiteralPath $setup)) { throw "installer not produced: $setup" }

if (-not $Notes -and $NotesFile -and (Test-Path -LiteralPath $NotesFile)) {
    $Notes = (Get-Content -Raw -Encoding UTF8 -LiteralPath $NotesFile)
}
if (-not $DownloadUrl) {
    $DownloadUrl = "https://github.com/sujiu0616-art/WindowsDock/releases/download/v$Version/WindowsDock-Setup-$Version.exe"
}
$sha = (Get-FileHash -Algorithm SHA256 -LiteralPath $setup).Hash.ToLowerInvariant()

if (-not $NoManifest) {
    $commit = ""
    try { $commit = ((& git -C $app rev-parse --short HEAD 2>$null) | Select-Object -First 1).Trim() } catch { }
    $manifest = [ordered]@{
        version   = $Version
        url       = $DownloadUrl
        sha256    = $sha
        notes     = "$Notes".Trim()
        published = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
        commit    = $commit
        dirty     = [bool]$dirty
    } | ConvertTo-Json -Depth 4
    $manifestPath = Join-Path $targetDir "latest.json"
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    if (Test-Path -LiteralPath $manifestPath) {
        try { [System.IO.File]::WriteAllText((Join-Path $targetDir "latest.json.prev"), (Get-Content -Raw -Encoding UTF8 -LiteralPath $manifestPath), $utf8) } catch { }
    }
    $tmpManifest = $manifestPath + "." + $PID + ".tmp"
    [System.IO.File]::WriteAllText($tmpManifest, $manifest + "`n", $utf8)
    Move-Item -LiteralPath $tmpManifest -Destination $manifestPath -Force
    "manifest: $manifestPath"
}

"built: $setup ({0:N1} MB)" -f ((Get-Item -LiteralPath $setup).Length / 1MB)
"sha256: $sha"
