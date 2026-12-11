param([Parameter(Mandatory)][string]$Executable, [int]$Runs = 3)
$ErrorActionPreference = 'Stop'
foreach ($run in 1..$Runs) {
    # Use an isolated empty profile so an existing notebook never affects a sample.
    $profileDir = Join-Path $env:TEMP ("FluentInk-audit-" + [guid]::NewGuid())
    $info = [Diagnostics.ProcessStartInfo]::new((Resolve-Path $Executable).Path)
    $info.UseShellExecute = $false
    $info.EnvironmentVariables['FLUENTINK_DATA_DIR'] = $profileDir
    $process = [Diagnostics.Process]::Start($info)
    try {
        if (!$process.WaitForInputIdle(15000)) { throw 'Window startup timed out' }
        Start-Sleep -Seconds 5
        if ($process.HasExited) { throw "App exited with $($process.ExitCode)" }
        $sample = Get-CimInstance Win32_PerfRawData_PerfProc_Process -Filter "IDProcess=$($process.Id)"
        [pscustomobject]@{
            Run = $run
            PrivateMiB = [math]::Round($sample.WorkingSetPrivate / 1MB, 1)
            TotalMiB = [math]::Round($sample.WorkingSet / 1MB, 1)
            ShareableMiB = [math]::Round(($sample.WorkingSet - $sample.WorkingSetPrivate) / 1MB, 1)
            Modules = $process.Modules.Count
        }
    } finally {
        if (!$process.HasExited) { [void]$process.CloseMainWindow(); [void]$process.WaitForExit(5000) }
        $process.Dispose()
    }
}
