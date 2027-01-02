#Requires -Version 5.1
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0' }

BeforeAll {
    $folder = Join-Path $PSScriptRoot '..\src\Plugins\Packager.Notifications\Schedule'
    $script:Script = Join-Path $folder 'Register-PackageNews.ps1'

    # Stand-ins, so that no test makes a real task, and so that the tests also run without Windows' module.
    function New-ScheduledTaskAction { param($Execute, $Argument) @{ Execute = $Execute; Argument = $Argument } }
    function New-ScheduledTaskTrigger {
        param([switch]$Weekly, $DaysOfWeek, $At)
        @{ Weekly = $Weekly; Days = $DaysOfWeek; At = $At }
    }
    function New-ScheduledTaskPrincipal { param($UserId, $LogonType) @{ UserId = $UserId; LogonType = $LogonType } }
    function New-ScheduledTaskSettingsSet {
        param([switch]$StartWhenAvailable, $ExecutionTimeLimit)
        @{ Late = $StartWhenAvailable; Limit = $ExecutionTimeLimit }
    }
    function Register-ScheduledTask {
        param($TaskName, $Description, $Action, $Trigger, $Principal, $Settings, [switch]$Force)
        $null = $TaskName, $Description, $Action, $Trigger, $Principal, $Settings, $Force
    }
}

Describe 'Register-PackageNews' {
    BeforeEach {
        Mock Register-ScheduledTask { [PSCustomObject]@{ TaskName = $TaskName; State = 'Ready' } }
        $script:Tool = Join-Path $TestDrive 'packager.exe'
        Set-Content -LiteralPath $script:Tool -Value 'x'
    }

    It 'makes one task that looks first, then sends, and never asks' {
        $first = 'plugin run A a --yes', 'plugin run B b --yes'
        $result = & $script:Script -Tool $script:Tool -Time '07:30' -First $first
        $result.Steps | Should -Be 3
        Should -Invoke Register-ScheduledTask -Times 1 -Exactly -ParameterFilter {
            $TaskName -eq 'Package news' -and $Principal.LogonType -eq 'Interactive' -and $Trigger.At -eq '07:30' -and
            -not ($Action.Execute -ne $script:Tool) -and ($Action.Argument -join '|') -eq (
                'plugin run A a --yes|plugin run B b --yes|' +
                'plugin run Packager.Notifications send --answer signIn=Stop --yes')
        }
    }

    It 'makes nothing with -WhatIf' {
        & $script:Script -Tool $script:Tool -Time '07:30' -First @() -WhatIf
        Should -Invoke Register-ScheduledTask -Times 0 -Exactly
    }

    It 'says that the tool is not there' {
        { & $script:Script -Tool (Join-Path $TestDrive 'gone.exe') -Time '07:30' -First @() } |
            Should -Throw 'packager.exe is not there*'
        Should -Invoke Register-ScheduledTask -Times 0 -Exactly
    }
}
