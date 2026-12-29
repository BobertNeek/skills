$modulePath = Join-Path $PSScriptRoot 'HeyBob.psm1'
Import-Module $modulePath -Force

Describe 'Hey Bob wake phrase' {
    It 'starts native voice mode for the exact wake phrase' {
        Test-HeyBobWakePhrase -Text 'Hey Bob' -Confidence 0.90 | Should Be $true
    }

    It 'matches the wake phrase without case sensitivity' {
        Test-HeyBobWakePhrase -Text 'hey bob' -Confidence 0.90 | Should Be $true
    }

    It 'ignores recognition below the confidence threshold' {
        Test-HeyBobWakePhrase -Text 'Hey Bob' -Confidence 0.40 -MinimumConfidence 0.60 | Should Be $false
    }

    It 'uses a conservative confidence threshold by default' {
        Test-HeyBobWakePhrase -Text 'Hey Bob' -Confidence 0.80 | Should Be $false
    }

    It 'ignores the wake phrase text when background speech produced it' {
        Test-HeyBobWakePhrase -Text 'Hey Bob' -Confidence 0.99 -GrammarName 'Background speech' | Should Be $false
    }

    It 'does not trigger on an ordinary mention of Bob' {
        Test-HeyBobWakePhrase -Text 'Bob should turn the TV on' -Confidence 0.95 | Should Be $false
    }

    It 'does not swallow a command spoken in the same utterance' {
        Test-HeyBobWakePhrase -Text 'Hey Bob turn the TV on' -Confidence 0.95 | Should Be $false
    }
}

Describe 'Hey Bob recognition grammars' {
    It 'loads separate wake and background speech grammars' {
        $grammars = @(New-HeyBobRecognitionGrammars -Culture ([cultureinfo]'en-US'))

        $grammars.Count | Should Be 2
        (@($grammars | ForEach-Object Name) -contains 'Hey Bob') | Should Be $true
        (@($grammars | ForEach-Object Name) -contains 'Background speech') | Should Be $true
    }
}

Describe 'Hey Bob wake action safety' {
    It 'stops the listener after one failed voice launch' {
        $messages = [System.Collections.Generic.List[string]]::new()

        $disposition = Invoke-HeyBobWakeAction -Action { throw 'voice launch failed' } -WriteLog {
            param([string]$Message)
            $messages.Add($Message)
        }

        $disposition | Should Be 'Stop'
        $messages.Count | Should Be 1
        $messages[0] | Should Match 'voice launch failed'
    }
}

Describe 'Hey Bob voice state' {
    It 'reports active when the stop voice control exists' {
        Get-HeyBobVoiceState -ButtonNames @('Start new voice chat', 'Stop voice chat') | Should Be 'Active'
    }

    It 'reports ready when only the start voice control exists' {
        Get-HeyBobVoiceState -ButtonNames @('Start new voice chat') | Should Be 'Ready'
    }

    It 'reports unavailable when neither voice control exists' {
        Get-HeyBobVoiceState -ButtonNames @('Send', 'Attach files') | Should Be 'Unavailable'
    }
}

Describe 'Hey Bob speech event hosting' {
    It 'queues recognition events onto the PowerShell runspace' {
        $listenerPath = Join-Path $PSScriptRoot 'hey-bob-listener.ps1'
        $listener = Get-Content -LiteralPath $listenerPath -Raw

        $listener | Should Match 'Register-ObjectEvent'
        $listener | Should Match 'Wait-Event'
        $listener | Should Not Match '\.add_SpeechRecognized'
    }
}
