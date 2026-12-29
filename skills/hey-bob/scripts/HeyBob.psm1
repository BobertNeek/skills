function Test-HeyBobWakePhrase {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string]$Text,

        [Parameter(Mandatory)]
        [double]$Confidence,

        [string]$GrammarName = 'Hey Bob',

        [double]$MinimumConfidence = 0.85
    )

    if ($GrammarName -ine 'Hey Bob') {
        return $false
    }

    if ($Confidence -lt $MinimumConfidence) {
        return $false
    }

    return $Text.Trim() -ieq 'Hey Bob'
}

function New-HeyBobRecognitionGrammars {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [cultureinfo]$Culture
    )

    Add-Type -AssemblyName System.Speech

    $builder = New-Object System.Speech.Recognition.GrammarBuilder
    $builder.Culture = $Culture
    $builder.Append('Hey Bob')

    $wakeGrammar = New-Object System.Speech.Recognition.Grammar($builder)
    $wakeGrammar.Name = 'Hey Bob'

    $backgroundGrammar = New-Object System.Speech.Recognition.DictationGrammar
    $backgroundGrammar.Name = 'Background speech'

    $wakeGrammar
    $backgroundGrammar
}

function Invoke-HeyBobWakeAction {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [scriptblock]$Action,

        [Parameter(Mandatory)]
        [scriptblock]$WriteLog
    )

    try {
        & $Action
        return 'Continue'
    }
    catch {
        & $WriteLog "Wake action failed: $($_.Exception.Message) Listener stopped to prevent repeated task creation."
        return 'Stop'
    }
}

function Get-HeyBobVoiceState {
    [CmdletBinding()]
    param(
        [string[]]$ButtonNames
    )

    if ($ButtonNames -contains 'Stop voice chat') {
        return 'Active'
    }
    if ($ButtonNames -contains 'Start new voice chat') {
        return 'Ready'
    }
    return 'Unavailable'
}

Export-ModuleMember -Function Test-HeyBobWakePhrase, New-HeyBobRecognitionGrammars, Invoke-HeyBobWakeAction, Get-HeyBobVoiceState
