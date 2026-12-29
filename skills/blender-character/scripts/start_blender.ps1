#requires -Version 7.0
param(
    [string]$BlendFile,
    [switch]$Visible,
    [switch]$Wait
)
$ErrorActionPreference = 'Stop'
$exe = $env:BLENDER_EXE
if (-not $exe) { $exe = (Get-Command blender.exe -CommandType Application -ErrorAction Stop).Source }
$exe = (Resolve-Path -LiteralPath $exe).Path
$interactiveBlender = Get-CimInstance Win32_Process -Filter "name = 'blender.exe'" |
    Where-Object { -not $_.CommandLine -or $_.CommandLine -notmatch '(?:^|\s)(?:--background|-b)(?=\s|$)' }
if ($interactiveBlender) {
    throw 'An interactive Blender is already running. Inspect and connect to the intended instance instead of starting another.'
}
if (Get-NetTCPConnection -LocalPort 9876 -State Listen -ErrorAction SilentlyContinue) {
    throw 'Port 9876 already has a listener. Inspect its owner before proceeding.'
}
$arguments = [System.Collections.Generic.List[string]]::new()
$arguments.Add('--factory-startup')
if ($BlendFile) {
    $resolvedBlend = (Resolve-Path -LiteralPath $BlendFile).Path
    if ([IO.Path]::GetExtension($resolvedBlend) -ne '.blend') { throw 'BlendFile must be a .blend file.' }
    $arguments.Add($resolvedBlend)
}
$arguments.Add('--python-exit-code')
$arguments.Add('1')
$arguments.Add('--python')
$arguments.Add((Join-Path $PSScriptRoot 'start_bridge.py'))
$info = [System.Diagnostics.ProcessStartInfo]::new()
$info.FileName = $exe
$info.UseShellExecute = $false
$info.WorkingDirectory = Split-Path -Parent $exe
$info.Environment['DISABLE_TELEMETRY'] = 'true'
$info.Environment['PYTHONUTF8'] = '1'
$info.WindowStyle = if ($Visible) { [Diagnostics.ProcessWindowStyle]::Normal } else { [Diagnostics.ProcessWindowStyle]::Hidden }
foreach ($argument in $arguments) { $info.ArgumentList.Add($argument) }
$process = [Diagnostics.Process]::Start($info)
[PSCustomObject]@{ ProcessId = $process.Id; Blender = $info.FileName; BlendFile = $BlendFile; Port = 9876 }
if ($Wait) {
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) { throw "Blender exited with code $($process.ExitCode)." }
}
