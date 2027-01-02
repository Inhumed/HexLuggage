#Requires -Version 5.1
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0' }
<#
    That the tool accepts these rows, and what Metrics makes of them, is in PluginDataTests.cs.
#>

BeforeAll {
    Import-Module -Name (Join-Path $PSScriptRoot 'Plugin.Helpers.psm1') -Force
    $script:Plugin = New-PluginCopy -Plugin 'samples\plugins\Sample.Numbers' -Destination $TestDrive
    $script:Packages = 1..5 | ForEach-Object {
        @{
            type = 'Applications'; name = "Sample.App$_"; app = "App $_"; version = '1.0'; id = '1.0-b1'
            isLive = $_ -lt 5
        }
    }
}

AfterAll { Remove-Module -Name Plugin.Helpers }

Describe 'Get-SampleNumber' {
    It 'makes up numbers for Intune, and leaves one package out' {
        $run = Invoke-PluginScript -Path $script:Plugin -Question @{
            protocol = 1; action = 'intune'; packages = $script:Packages
        }
        $data = $run.Answers[0].data
        $data.format | Should -Be 'deployment'
        $data.rows.package | Should -Be (1..3 | ForEach-Object { "Applications/Sample.App$_" })
        $data.rows[1].version | Should -Be '0.1'
        $data.rows[2].failed | Should -BeGreaterThan 0
    }

    It 'makes up security holes with CVE numbers that nobody uses' {
        $run = Invoke-PluginScript -Path $script:Plugin -Question @{
            protocol = 1; action = 'holes'; packages = $script:Packages
        }
        $rows = $run.Answers[0].data.rows
        $rows.package | Should -Not -Contain 'Applications/Sample.App5' -Because 'it is not live'
        $rows | Where-Object { $_.result -eq 'Affected' } | ForEach-Object { $_.cve | Should -Match '^CVE-2020-000\d$' }
        $run.Answers[0].text | Should -Match 'Nothing in them is true'
    }
}
