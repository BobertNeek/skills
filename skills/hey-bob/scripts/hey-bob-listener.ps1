[CmdletBinding()]
param(
    [double]$MinimumConfidence = 0.85,
    [int]$CooldownSeconds = 30,
    [switch]$TestVoiceButton
)

$ErrorActionPreference = 'Stop'
$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
Import-Module (Join-Path $scriptRoot 'HeyBob.psm1') -Force
Add-Type -AssemblyName System.Speech
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$runtimeRoot = Join-Path $env:LOCALAPPDATA 'HeyBob'
$logPath = Join-Path $runtimeRoot 'listener.log'
$pidPath = Join-Path $runtimeRoot 'listener.pid'
New-Item -ItemType Directory -Force -Path $runtimeRoot | Out-Null
Set-Content -LiteralPath $pidPath -Value $PID -Encoding ascii

function Write-HeyBobLog {
    param([string]$Message)
    Add-Content -LiteralPath $logPath -Value "$(Get-Date -Format o) $Message" -Encoding utf8
}

function Start-HeyBobVoiceMode {
    $process = Get-Process ChatGPT -ErrorAction SilentlyContinue |
        Where-Object { $_.MainWindowHandle -ne 0 } |
        Select-Object -First 1

    if (-not $process) {
        Start-Process explorer.exe 'shell:AppsFolder\OpenAI.Codex_2p2nqsd0c76g0!App'
        $deadline = (Get-Date).AddSeconds(15)
        do {
            Start-Sleep -Milliseconds 400
            $process = Get-Process ChatGPT -ErrorAction SilentlyContinue |
                Where-Object { $_.MainWindowHandle -ne 0 } |
                Select-Object -First 1
        } until ($process -or (Get-Date) -ge $deadline)
    }

    if (-not $process) {
        throw 'ChatGPT/Codex window did not become available.'
    }

    $shell = New-Object -ComObject WScript.Shell
    [void]$shell.AppActivate($process.Id)
    Start-Sleep -Milliseconds 250

    $root = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    $buttonCondition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Button
    )
    $buttonNames = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $buttonCondition) |
        ForEach-Object { $_.Current.Name }
    $voiceState = Get-HeyBobVoiceState -ButtonNames $buttonNames
    if ($voiceState -eq 'Active') {
        Write-HeyBobLog 'Voice mode already active.'
        return
    }
    if ($voiceState -eq 'Unavailable') {
        throw 'Voice controls were not found in ChatGPT/Codex.'
    }

    $nameCondition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty,
        'Start new voice chat'
    )
    $button = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $nameCondition)
    if (-not $button) {
        throw 'The Start new voice chat button was not found.'
    }

    $pattern = $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $pattern.Invoke()
    $deadline = (Get-Date).AddSeconds(8)
    do {
        Start-Sleep -Milliseconds 250
        $root = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
        $stopCondition = New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::NameProperty,
            'Stop voice chat'
        )
        $stopButton = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $stopCondition)
    } until ($stopButton -or (Get-Date) -ge $deadline)
    if (-not $stopButton) {
        throw 'ChatGPT/Codex did not enter voice mode after the voice control was invoked.'
    }
    Write-HeyBobLog 'Started native voice mode and verified the stop control.'
}

if ($TestVoiceButton) {
    Start-HeyBobVoiceMode
    exit 0
}

$recognizerInfo = [System.Speech.Recognition.SpeechRecognitionEngine]::InstalledRecognizers() |
    Where-Object { $_.Culture.Name -eq 'en-US' } |
    Select-Object -First 1
if (-not $recognizerInfo) {
    throw 'No en-US Windows speech recognizer is installed.'
}

$recognizer = New-Object System.Speech.Recognition.SpeechRecognitionEngine($recognizerInfo)
$grammars = @(New-HeyBobRecognitionGrammars -Culture $recognizerInfo.Culture)
foreach ($grammar in $grammars) {
    $recognizer.LoadGrammar($grammar)
}
$recognizer.SetInputToDefaultAudioDevice()

$script:lastWake = [datetime]::MinValue
$eventSource = 'HeyBob.SpeechRecognized'
$subscription = Register-ObjectEvent -InputObject $recognizer -EventName SpeechRecognized -SourceIdentifier $eventSource

try {
    Write-HeyBobLog "Listener started. pid=$PID confidence=$MinimumConfidence"
    $recognizer.RecognizeAsync([System.Speech.Recognition.RecognizeMode]::Multiple)
    while ($true) {
        $speechEvent = Wait-Event -SourceIdentifier $eventSource -Timeout 1
        if (-not $speechEvent) {
            continue
        }

        try {
            $result = $speechEvent.SourceEventArgs.Result
            $text = $result.Text
            $confidence = [double]$result.Confidence
            $grammarName = [string]$result.Grammar.Name
            if ($grammarName -ine 'Hey Bob') {
                continue
            }
            Write-HeyBobLog "Recognized '$text' confidence=$($confidence.ToString('0.00'))."
            if (-not (Test-HeyBobWakePhrase -Text $text -Confidence $confidence -GrammarName $grammarName -MinimumConfidence $MinimumConfidence)) {
                continue
            }
            if (((Get-Date) - $script:lastWake).TotalSeconds -lt $CooldownSeconds) {
                continue
            }

            $disposition = Invoke-HeyBobWakeAction -Action {
                [console]::Beep(880, 120)
                Start-HeyBobVoiceMode
            } -WriteLog {
                param([string]$Message)
                Write-HeyBobLog $Message
            }
            if ($disposition -eq 'Stop') {
                break
            }
            $script:lastWake = Get-Date
        }
        finally {
            Remove-Event -EventIdentifier $speechEvent.EventIdentifier -ErrorAction SilentlyContinue
        }
    }
}
finally {
    $recognizer.RecognizeAsyncCancel()
    Unregister-Event -SourceIdentifier $eventSource -ErrorAction SilentlyContinue
    $recognizer.Dispose()
    Remove-Item -LiteralPath $pidPath -ErrorAction SilentlyContinue
    Write-HeyBobLog 'Listener stopped.'
}
