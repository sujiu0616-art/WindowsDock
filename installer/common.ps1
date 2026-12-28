# Shared helpers for the WindowsDock tool scripts.
# Dot-source from a script: . (Join-Path $PSScriptRoot "common.ps1")
# ASCII only: PowerShell 5.1 reads BOM-less .ps1 as ANSI/GBK. Never calls `exit`; callers own exit codes.

function Quote-Arg([string]$a) {
    if ($a -match '[\s"]') { return '"' + ($a -replace '"', '\"') + '"' }
    return $a
}

function Invoke-WaitExit([string]$FilePath, [string[]]$Arguments, [int]$TimeoutMs) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $FilePath
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.Arguments = (($Arguments | ForEach-Object { Quote-Arg $_ }) -join ' ')
    $p = [System.Diagnostics.Process]::Start($psi)
    if (-not $p.WaitForExit($TimeoutMs)) { try { $p.Kill() } catch { }; return -1 }
    return $p.ExitCode
}

function Resolve-DotnetExe([string]$Explicit) {
    if ($Explicit) { return $Explicit }
    if (Test-Path "D:\dotnet\dotnet.exe") { return "D:\dotnet\dotnet.exe" }
    return (Get-Command dotnet.exe -ErrorAction Stop).Source
}

function Set-DotnetBuildEnv([string]$DotnetExe) {
    if ($DotnetExe.StartsWith("D:\dotnet\", [System.StringComparison]::OrdinalIgnoreCase)) {
        $env:DOTNET_ROOT = "D:\dotnet"
    }
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
    $env:DOTNET_NOLOGO = "1"
    # Disable compiler server reuse so VBCSCompiler does not stay resident using 130-260 MB.
    $env:MSBUILDDISABLENODEREUSE = "1"
    $env:UseSharedCompilation = "false"
}

function Get-WindowsDockExe([string]$Root, [string]$Configuration = "Debug") {
    return (Join-Path $Root "app\bin\$Configuration\net10.0-windows10.0.19041.0\WindowsDock.exe")
}

function Stop-WindowsDockQuietly([string]$FallbackExe, [int]$TimeoutMs = 15000) {
    # Asks the running instance to quit normally, then force-stops leftovers after the grace attempt.
    $procs = @(Get-Process WindowsDock -ErrorAction SilentlyContinue)
    if ($procs.Count -eq 0) { return }
    $quitExe = $FallbackExe
    if ($procs[0].Path -and (Test-Path -LiteralPath $procs[0].Path)) { $quitExe = $procs[0].Path }
    if (Test-Path -LiteralPath $quitExe) {
        [void](Invoke-WaitExit $quitExe @('--quit') $TimeoutMs)
        Start-Sleep -Milliseconds 500
    }
    Get-Process WindowsDock -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 400
}
