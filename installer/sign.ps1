# Signs WindowsDock's binaries and installer with the local code-signing certificate.
#
# Why: a self-contained installer plus an unsigned exe is exactly what AV heuristics delete
# (2026-11-30: Kaspersky removed WindowsDock.exe from the install dir while WindowsDock.dll survived).
#
# This uses a LOCAL SELF-SIGNED certificate (no OV/EV purchase). It makes Windows show a publisher
# name and stops the "unsigned binary" heuristic from firing, but it does NOT buy reputation with
# a vendor cloud - that needs a real certificate plus a false-positive submission. Keep the two
# things apart.
#
# ASCII only: PowerShell 5.1 reads a BOM-less .ps1 as ANSI/GBK, and non-ASCII bytes in comments
# have already eaten following lines twice (2026-11-29 build-setup, 2026-11-30 here).
#
# Usage:
#   .\tools\sign.ps1 -Paths <files...>
#   .\tools\sign.ps1 -InstallCert                 # trust the cert for the current user (UAC for Root)
#   .\tools\sign.ps1 -Thumbprint <sha1> -Paths ... # pick a specific certificate
param(
    [string[]]$Paths = @(),
    [string]$Thumbprint = "",
    [switch]$InstallCert
)

$ErrorActionPreference = "Stop"

function Find-SignTool {
    # $env:ProgramFiles(x86) would parse as "$env:ProgramFiles" + "(x86)", so go through the API.
    $candidates = @(
        (Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Windows Kits\10\bin'),
        (Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'Windows Kits\10\bin')
    ) | Where-Object { Test-Path $_ }
    foreach ($base in $candidates) {
        $exe = Get-ChildItem $base -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\' } |
            Sort-Object FullName -Descending | Select-Object -First 1
        if ($exe) { return $exe.FullName }
    }
    throw "signtool.exe not found (install the Windows SDK signing tools)"
}

function Get-CodeSignCert([string]$Thumbprint) {
    $certs = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert
    if ($Thumbprint) { $certs = $certs | Where-Object Thumbprint -eq $Thumbprint }
    $cert = $certs | Sort-Object NotAfter -Descending | Select-Object -First 1
    if (-not $cert) { throw "no code-signing certificate in Cert:\CurrentUser\My" }
    return $cert
}

function Sign-One([string]$SignTool, [string]$Thumbprint, [string]$File) {
    $full = (Resolve-Path -LiteralPath $File).Path
    # Invoke signtool directly with & instead of Start-Process: Start-Process builds a case-insensitive
    # environment dictionary and crashes when the parent block has both HTTPS_PROXY and https_proxy.
    # Per-process temp file names avoid collisions between concurrent builds.
    $outFile = Join-Path $env:TEMP ("windowsdock-signtool-" + $PID + ".out")
    $errFile = Join-Path $env:TEMP ("windowsdock-signtool-" + $PID + ".err")
    $oldEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & $SignTool sign /sha1 $Thumbprint /fd sha256 /tr "http://timestamp.digicert.com" /td sha256 $full > $outFile 2> $errFile
        $code = $LASTEXITCODE
        if ($code -ne 0) {
            # Offline / TSA unreachable: fall back to an untimestamped signature so local builds still work.
            & $SignTool sign /sha1 $Thumbprint /fd sha256 $full > $outFile 2> $errFile
            $code = $LASTEXITCODE
            if ($code -eq 0) { "  (timestamp unavailable; signed without RFC3161 timestamp)" }
        }
    } finally {
        $ErrorActionPreference = $oldEap
    }
    $err = Get-Content $errFile -Raw -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $outFile, $errFile -Force -ErrorAction SilentlyContinue
    if ($code -ne 0) { throw "signtool failed on $File (exit ${code}): $err" }
    $sig = Get-AuthenticodeSignature $full
    if ($sig.Status -ne 'Valid') { throw "$File is still $($sig.Status) after signing" }
    if (-not $sig.SignerCertificate -or $sig.SignerCertificate.Thumbprint -ne $Thumbprint) {
        throw "$File was signed by an unexpected certificate ($($sig.SignerCertificate.Thumbprint))"
    }
    "  " + (Split-Path $File -Leaf) + ": " + $sig.Status + " / " + $sig.SignerCertificate.Subject
}

$cert = Get-CodeSignCert $Thumbprint
"certificate: $($cert.Subject) [$($cert.Thumbprint)] valid to $($cert.NotAfter.ToString('yyyy-MM-dd'))"

if ($InstallCert) {
    $cer = Join-Path $env:TEMP ("WindowsDock-codesign-" + $cert.Thumbprint + ".cer")
    Export-Certificate -Cert $cert -FilePath $cer -Type CERT | Out-Null
    Import-Certificate -FilePath $cer -CertStoreLocation Cert:\CurrentUser\TrustedPublisher | Out-Null
    "TrustedPublisher: ok"
    # Root needs elevation: Import-Certificate fails with "UI is not allowed".
    $p = Start-Process cmd.exe -ArgumentList '/c', ('certutil -user -addstore -f Root "' + $cer + '"') `
        -Verb RunAs -PassThru -Wait -WindowStyle Hidden
    if ($p.ExitCode -eq 0) { "Root: ok" } else { "Root: exit " + $p.ExitCode }
}

if ($Paths.Count -eq 0) { "nothing to sign"; return }

$signtool = Find-SignTool
foreach ($file in $Paths) {
    if (-not (Test-Path $file)) { "  !! missing: $file"; continue }
    Sign-One $signtool $cert.Thumbprint $file
}
