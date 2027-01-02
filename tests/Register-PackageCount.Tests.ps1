#Requires -Version 5.1
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0' }

Describe 'Register-PackageCount' {
    BeforeAll {
        $folder = Join-Path $PSScriptRoot '..\src\Plugins\Packager.Metrics\Schedule'
        $script:Script = Join-Path $folder 'Register-PackageCount.ps1'
        # Stand-ins, so that no test makes a real task, and so that the tests also run without Windows' module.
        function New-ScheduledTaskAction { param($Execute, $Argument) @{ Execute = $Execute; Argument = $Argument } }
        function New-ScheduledTaskTrigger { param([switch]$Daily, $At) @{ Daily = [bool]$Daily; At = $At } }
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

    BeforeEach {
        Mock Register-ScheduledTask { [PSCustomObject]@{ TaskName = $TaskName; State = 'Ready' } }
        $script:Tool = Join-Path $TestDrive 'packager.exe'
        Set-Content -LiteralPath $script:Tool -Value 'x'
    }

    It 'makes one daily task that gets new numbers first, and then saves' {
        $result = & $script:Script -Tool $script:Tool -Time '07:30' -First 'plugin run A a --yes' -Last 'plugin run B b --yes'
        $result.Steps | Should -Be 3
        Should -Invoke Register-ScheduledTask -Times 1 -Exactly -ParameterFilter {
            $TaskName -eq 'Package totals' -and $Principal.LogonType -eq 'Interactive' -and $Trigger.Daily -and
            $Trigger.At -eq '07:30' -and
            ($Action.Argument -join '|') -eq 'plugin run A a --yes|plugin run Packager.Metrics save --yes|plugin run B b --yes'
        }
    }

    It 'makes nothing with -WhatIf' {
        & $script:Script -Tool $script:Tool -Time '07:30' -First @() -Last @() -WhatIf
        Should -Invoke Register-ScheduledTask -Times 0 -Exactly
    }

    It 'says that the tool is not there' {
        { & $script:Script -Tool (Join-Path $TestDrive 'gone.exe') -Time '07:30' -First @() -Last @() } |
            Should -Throw 'packager.exe is not there*'
    }
}
