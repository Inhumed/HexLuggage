#Requires -Version 5.1
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0' }
<#
    The tests of the starter plugin. Each Describe is one line of the table "Tests" in docs\plugin-standard.md, so a
    new plugin can start from a copy. The whole run through the real tool is in PluginStandardTests.cs.
#>

BeforeAll {
    Import-Module -Name (Join-Path $PSScriptRoot 'Plugin.Helpers.psm1') -Force
    $script:Plugin = New-PluginCopy -Plugin 'samples\plugins\Sample.Starter' -Destination $TestDrive
    . $script:Plugin

    function Get-SamplePackage {
        param([string]$Status = 'Published', [bool]$IsLive = $true)
        [PSCustomObject]@{ type = 'Applications'; name = 'Sample.App'; status = $Status; isLive = $IsLive }
    }

    function Get-SampleQuestion {
        param([object[]]$Package = @(Get-SamplePackage), [int]$Step = 1, [string]$Folder = '', [object]$State = $null)
        [PSCustomObject]@{
            protocol = 1; action = 'count'; step = $Step; packages = $Package; state = $State
            answers = [PSCustomObject]@{ folder = $Folder }; settings = [PSCustomObject]@{ folder = '' }
        }
    }

    function Write-SampleFolder {
        $path = Join-Path $TestDrive ([guid]::NewGuid())
        (New-Item -Path $path -ItemType Directory).FullName
    }
}

AfterAll { Remove-Module -Name Packager.Plugin, Plugin.Helpers }

Describe 'Each function' {
    It 'counts only live packages, one row for each status' {
        $packages = @(
            Get-SamplePackage; Get-SamplePackage; Get-SamplePackage -Status 'Deployed'
            Get-SamplePackage -Status 'Archived' -IsLive $false
        )
        $counts = @(Get-StatusCount -Package $packages)
        $counts.Status | Should -Be @('Deployed', 'Published')
        $counts.Packages | Should -Be @(1, 2)
    }

    It 'fills in the folder from the settings' {
        $question = Get-SampleQuestion
        $question.settings.folder = 'Reports'
        (Get-Answer -Question $question).fields[0].value | Should -Be 'Reports'
    }
}

Describe 'The steps' {
    It 'shows what it will write, and writes exactly that' {
        $folder = Write-SampleFolder
        $page = Get-Answer -Question (Get-SampleQuestion -Step 2 -Folder $folder)
        $page.type | Should -Be 'page'
        $page.button | Should -Be '_Write 1 file'
        Get-ChildItem -LiteralPath $folder | Should -BeNullOrEmpty -Because 'nobody agreed yet'

        $run = Invoke-PluginScript -Path $script:Plugin -Question (Get-SampleQuestion -Step 3 -State $page.state)
        $run.Answers[-1].result | Should -Be 'success'
        $run.Log.Trim() | Should -Be 'Wrote a file with 1 rows'
        $file = Get-ChildItem -LiteralPath $folder
        $file.Name | Should -Be $page.rows[0].value
        (Import-Csv -LiteralPath $file.FullName).Packages | Should -Be '1'
    }
}

Describe 'Each way to fail' {
    It 'asks again for a folder that is not there' {
        $question = Get-SampleQuestion -Step 2 -Folder (Join-Path $TestDrive 'missing')
        (Get-Answer -Question $question).problems.folder | Should -Match 'not there'
    }

    It 'writes nothing when there is nothing to count' {
        $folder = Write-SampleFolder
        $question = Get-SampleQuestion -Step 2 -Folder $folder -Package (Get-SamplePackage -IsLive $false)
        (Get-Answer -Question $question).result | Should -Be 'info'
        Get-ChildItem -LiteralPath $folder | Should -BeNullOrEmpty
    }

    It 'says what to do when the folder went away after the review' {
        $state = @{ folder = (Join-Path $TestDrive 'gone'); name = 'Sample.csv' }
        $run = Invoke-PluginScript -Path $script:Plugin -Question (Get-SampleQuestion -Step 3 -State $state)
        $run.Answers[-1].result | Should -Be 'error'
        $run.Answers[-1].next | Should -Match 'try again'
        $run.Log | Should -Match '^Error: '
        $run.ExitCode | Should -Be 0
    }
}

Describe 'Stop in the middle, then run again' {
    It 'never makes the same file twice' {
        $folder = Write-SampleFolder
        $question = Get-SampleQuestion -Step 3 -State @{ folder = $folder; name = 'Sample.csv' }
        $null = Invoke-PluginScript -Path $script:Plugin -Question $question
        $before = Get-Content -LiteralPath (Join-Path $folder 'Sample.csv') -Raw
        (Invoke-PluginScript -Path $script:Plugin -Question $question).Answers[-1].result | Should -Be 'error'
        Get-Content -LiteralPath (Join-Path $folder 'Sample.csv') -Raw | Should -Be $before
        @(Get-ChildItem -LiteralPath $folder).Count | Should -Be 1
    }
}

Describe 'Hostile text' {
    It 'is only written down' {
        $folder = Write-SampleFolder
        $question = Get-SampleQuestion -Step 3 -Package (Get-SamplePackage -Status '=cmd|calc') -State @{
            folder = $folder; name = 'Sample.csv'
        }
        $null = Invoke-PluginScript -Path $script:Plugin -Question $question
        (Import-Csv -LiteralPath (Join-Path $folder 'Sample.csv')).Status | Should -Be "'=cmd|calc"
    }
}
