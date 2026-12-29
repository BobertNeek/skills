[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('install', 'start', 'stop', 'status', 'uninstall')]
    [string]$Action
)

$ErrorActionPreference = 'Stop'
$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$listenerPath = Join-Path $scriptRoot 'hey-bob-listener.ps1'
$runtimeRoot = Join-Path $env:LOCALAPPDATA 'HeyBob'
$pidPath = Join-Path $runtimeRoot 'listener.pid'
$taskName = 'Hey Bob Wake Listener'
$powershellPath = "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe"
$taskArguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$listenerPath`""

function Get-HeyBobTask {
    Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
}

function Get-HeyBobProcess {
    if (-not (Test-Path -LiteralPath $pidPath)) { return $null }
    $listenerPid = [int](Get-Content -LiteralPath $pidPath -Raw)
    $process = Get-CimInstance Win32_Process -Filter "ProcessId=$listenerPid" -ErrorAction SilentlyContinue
    if ($process -and $process.CommandLine -like '*hey-bob-listener.ps1*') { return $process }
    return $null
}

function Start-HeyBobListener {
    if (Get-HeyBobProcess) { return }
    $task = Get-HeyBobTask
    if (-not $task) { throw 'Hey Bob is not installed. Run the install action first.' }
    $shell = New-Object -ComObject Shell.Application
    $shell.ShellExecute($powershellPath, $taskArguments, $scriptRoot, 'open', 0)
    $deadline = (Get-Date).AddSeconds(10)
    do { Start-Sleep -Milliseconds 250 } until ((Get-HeyBobProcess) -or (Get-Date) -ge $deadline)
    if (-not (Get-HeyBobProcess)) { throw 'Hey Bob listener did not start from Task Scheduler.' }
}

function Stop-HeyBobListener {
    if (Get-HeyBobTask) {
        Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
    }
    $process = Get-HeyBobProcess
    if ($process) { Stop-Process -Id $process.ProcessId -Force }
    Remove-Item -LiteralPath $pidPath -ErrorAction SilentlyContinue
}

switch ($Action) {
    'install' {
        $scheduledAction = New-ScheduledTaskAction -Execute $powershellPath -Argument $taskArguments -WorkingDirectory $scriptRoot
        $trigger = New-ScheduledTaskTrigger -AtLogOn -User "$env:USERDOMAIN\$env:USERNAME"
        $principal = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive -RunLevel Limited
        $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([timespan]::Zero) -MultipleInstances IgnoreNew
        Register-ScheduledTask -TaskName $taskName -Action $scheduledAction -Trigger $trigger -Principal $principal -Settings $settings -Description 'Listen locally for Hey Bob and open native ChatGPT/Codex Voice mode.' -Force | Out-Null
        Start-HeyBobListener
    }
    'start' { Start-HeyBobListener }
    'stop' { Stop-HeyBobListener }
    'uninstall' {
        Stop-HeyBobListener
        if (Get-HeyBobTask) { Unregister-ScheduledTask -TaskName $taskName -Confirm:$false }
    }
    'status' { }
}

$process = Get-HeyBobProcess
$task = Get-HeyBobTask
[pscustomobject]@{
    installed = $null -ne $task
    running = $null -ne $process
    pid = if ($process) { $process.ProcessId } else { $null }
    task_state = if ($task) { [string]$task.State } else { 'Missing' }
    listener = $listenerPath
    log = Join-Path $runtimeRoot 'listener.log'
} | ConvertTo-Json
