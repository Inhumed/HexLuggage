#Requires -Version 5.1
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0'; MaximumVersion = '5.99.99' }
<#
.SYNOPSIS
    Tests the script that the plugin "What an installer changes" fills for a package. Nothing outside the test's own
    folder is removed, and the commands for services and tasks are mocked.
#>
BeforeAll {
    Set-StrictMode -Version Latest
    $template = Join-Path $PSScriptRoot '..\src\Plugins\Packager.InstallChanges\Cleaning\Remove-Leftovers.ps1'
    $script:Text = Get-Content -LiteralPath $template -Raw
    $script:Filled = Join-Path $TestDrive 'Remove-Leftovers.ps1'
    $script:Left = Join-Path $TestDrive 'Left'

    function Write-Filled {
        param([string]$Folder = '', [string]$Key = '', [string]$Service = '', [string]$Task = '')
        $text = $script:Text.Replace("'{folder}'", $Folder).Replace("'{key}'", $Key)
        $text = $text.Replace("'{service}'", $Service).Replace("'{task}'", $Task)
        Set-Content -LiteralPath $script:Filled -Value $text -Encoding UTF8
    }

    # Linux and a PC without these commands need something to mock.
    foreach ($name in 'Get-Service', 'Stop-Service', 'Get-ScheduledTask', 'Unregister-ScheduledTask') {
        if (-not (Get-Command -Name $name -ErrorAction SilentlyContinue)) {
            Set-Item -Path "function:global:$name" -Value {
                [CmdletBinding(SupportsShouldProcess)]
                param($Name, $TaskName, $TaskPath, [switch]$Force)
                $null = $Name, $TaskName, $TaskPath, $Force
            }
        }
    }
}

Describe 'Remove-Leftovers.ps1' {
    BeforeEach {
        $null = New-Item -Path (Join-Path $script:Left 'Inner') -ItemType Directory -Force
        Mock -CommandName Get-Service
        Mock -CommandName Get-ScheduledTask
        Mock -CommandName Unregister-ScheduledTask
    }

    It 'removes a folder with everything in it, and nothing beside it' {
        $null = New-Item -Path "$script:Left more" -ItemType Directory -Force
        Write-Filled -Folder "'$script:Left'"
        & $script:Filled
        $LASTEXITCODE | Should -Be 0
        $script:Left | Should -Not -Exist
        "$script:Left more" | Should -Exist
    }

    It 'only says what it would do with -WhatIf' {
        Mock -CommandName Get-ScheduledTask -MockWith { 'there' }
        Write-Filled -Folder "'$script:Left'" -Task "'\Sample'"
        & $script:Filled -WhatIf
        $script:Left | Should -Exist
        Should -Invoke -CommandName Unregister-ScheduledTask -Times 0
    }

    It 'is fine when nothing is there' {
        Write-Filled -Folder "'$script:Left none'" -Service "'SampleSvc'" -Task "'\Maker\Sample'"
        & $script:Filled
        $LASTEXITCODE | Should -Be 0
    }

    It 'finds the task <Path>' -ForEach @(
        @{ Path = '\Sample'; Folder = '\' }, @{ Path = '\Maker\Sample'; Folder = '\Maker\' }
    ) {
        Mock -CommandName Get-ScheduledTask -MockWith { 'there' }
        Write-Filled -Task "'$Path'"
        & $script:Filled
        Should -Invoke -CommandName Unregister-ScheduledTask -Times 1 -Exactly -ParameterFilter {
            $TaskName -eq 'Sample' -and $TaskPath -eq $Folder
        }
    }

    It 'goes on after a failure, and returns 1' {
        Mock -CommandName Get-ScheduledTask -MockWith { 'there' }
        Mock -CommandName Unregister-ScheduledTask -MockWith { throw 'refused' }
        Write-Filled -Folder "'$script:Left'" -Task "'\Sample'"
        & $script:Filled 3> $null
        $LASTEXITCODE | Should -Be 1
        $script:Left | Should -Not -Exist
    }
}
