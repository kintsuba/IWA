[CmdletBinding()]
param([Parameter(Mandatory)][string]$Executable)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$exe = (Resolve-Path -LiteralPath $Executable).Path
$folder = New-Item -ItemType Directory -Path (Join-Path $root "out/gamepad-modal-$([guid]::NewGuid().ToString('N'))")
$oldLog = $env:IWA_GAMEPAD_DIAGNOSTIC_LOG
$oldTest = $env:IWA_GAMEPAD_DIAGNOSTIC_SELFTEST
$p = $null
try {
    $env:IWA_GAMEPAD_DIAGNOSTIC_LOG = Join-Path $folder.FullName 'input.log'
    $env:IWA_GAMEPAD_DIAGNOSTIC_SELFTEST = '1'
    $p = Start-Process -FilePath $exe -WindowStyle Normal -PassThru
    $deadline = (Get-Date).AddSeconds(40)
    do {
        Start-Sleep -Milliseconds 300
        $log = @(Get-Content $env:IWA_GAMEPAD_DIAGNOSTIC_LOG -ErrorAction SilentlyContinue)
        if ($log -match 'SELFTEST (PASS ALL|FAIL)') { break }
    } while ((Get-Date) -lt $deadline -and !$p.HasExited)
    $log
    if (!($log -match 'SELFTEST PASS ALL') -or ($log -match 'SELFTEST FAIL')) {
        throw "Gamepad modal test did not pass. $($folder.FullName)"
    }
} finally {
    $env:IWA_GAMEPAD_DIAGNOSTIC_LOG = $oldLog
    $env:IWA_GAMEPAD_DIAGNOSTIC_SELFTEST = $oldTest
    if ($p -and !$p.HasExited) {
        '{"command":"force-quit"}' | powershell.exe -NoProfile -File "$root/Inspect-IWA.ps1" -ProcessId $p.Id -AllowForceQuit
    }
}
