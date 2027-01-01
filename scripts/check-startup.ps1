# Starts the Debug build three times over and checks that every copy is still running ten seconds
# later. Prints one PASS or FAIL line per check, and exits 1 if anything failed.
#
#   dotnet build
#   scripts\check-startup.ps1
#
# The tests cover BingoHud.Core and never open a window, so a build that crashes before the HUD
# appears passes all of them. This catches that. It does not check where the HUD lands or what it
# shows.
#
# Debug only: a Release build ignores BINGO_CREDENTIALS_PATH and would use the real Claude sign-in.
# Here that points at a file that does not exist, so Bingo makes no request, and CODEX_HOME points
# at an empty folder, so the real Codex logs are not read and no alert is recorded as shown.
#
# The settings are the real ones. Starting Bingo must not change them, and that is checked too, so
# do not drag a HUD while this runs. An installed Bingo can stay open.

$ErrorActionPreference = 'Stop'

$exe = Join-Path $PSScriptRoot '..\src\BingoHud.App\bin\Debug\net9.0-windows\BingoHud.App.exe'
$settings = Join-Path $env:LOCALAPPDATA 'Bingo\settings.json'
$copies = 3
$seconds = 10

if (-not (Test-Path $exe)) {
    throw "No Debug build at $exe. Run 'dotnet build' first."
}

# With no products chosen, Bingo waits on its first-start question and never reaches the HUD. That
# would look like a pass.
if (-not (Test-Path $settings) -or -not (Get-Content $settings -Raw | ConvertFrom-Json).products) {
    throw 'Bingo has no products chosen on this machine. Start it once and answer the question first.'
}

$script:failures = 0

function Report([bool]$passed, [string]$what) {
    if ($passed) {
        Write-Host "PASS  $what"
    } else {
        Write-Host "FAIL  $what" -ForegroundColor Red
        $script:failures++
    }
}

$standIn = Join-Path ([IO.Path]::GetTempPath()) "bingo-startup-$PID"
$credentialsBefore = $env:BINGO_CREDENTIALS_PATH
$endpointBefore = $env:BINGO_USAGE_ENDPOINT
$codexBefore = $env:CODEX_HOME
$settingsBefore = (Get-FileHash $settings).Hash
$started = @()

try {
    New-Item -ItemType Directory $standIn | Out-Null
    $env:BINGO_CREDENTIALS_PATH = Join-Path $standIn 'no-credentials.json'
    $env:BINGO_USAGE_ENDPOINT = $null
    $env:CODEX_HOME = $standIn

    foreach ($n in 1..$copies) {
        $process = Start-Process $exe -PassThru
        # Read now, because Windows PowerShell cannot report the exit code later without it.
        $null = $process.Handle
        $started += $process
    }

    Start-Sleep -Seconds $seconds

    foreach ($n in 1..$copies) {
        $process = $started[$n - 1]
        $ended = $process.HasExited
        $detail = if ($ended) { " (it ended with exit code $($process.ExitCode))" } else { '' }
        Report (-not $ended) "Copy $n is still running after $seconds seconds$detail"
    }

    Report ((Get-FileHash $settings).Hash -eq $settingsBefore) 'Starting Bingo left the settings file unchanged'
} finally {
    # Only the copies started here, never an installed Bingo.
    $started | Where-Object { -not $_.HasExited } | ForEach-Object { $_.Kill(); $_.WaitForExit() }
    $env:BINGO_CREDENTIALS_PATH = $credentialsBefore
    $env:BINGO_USAGE_ENDPOINT = $endpointBefore
    $env:CODEX_HOME = $codexBefore
    Remove-Item $standIn -Recurse -Force -ErrorAction SilentlyContinue
}

if ($script:failures -gt 0) {
    Write-Host "`n$($script:failures) check(s) failed. The Windows Application event log has the error." -ForegroundColor Red
    exit 1
}

Write-Host "`nAll checks passed."
exit 0
