#Requires -Version 5.1
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0' }

BeforeAll {
    Import-Module -Name (Join-Path $PSScriptRoot 'Plugin.Helpers.psm1') -Force
    . (New-PluginCopy -Plugin 'src\Plugins\Packager.Metrics' -Destination $TestDrive)
    $script:Now = [datetime]'2020-03-10T12:00:00'

    function Get-SampleVersion {
        param([string]$Name, [string]$At, [string]$Id = '1.0-b1')
        @{
            type = 'Applications'; name = $Name; version = '1.0'; status = 'Published'; id = $Id; isLive = $true
            madeAt = $At
        }
    }

    function Get-SampleQuestion {
        param([object[]]$Package = @(), [hashtable]$Choice = @{})
        @{ action = 'trends'; packages = $Package; choices = $Choice; data = @() } |
            ConvertTo-Json -Depth 5 | ConvertFrom-Json
    }

    function Get-Bar {
        param([hashtable]$Page, [string]$Title)
        @(($Page.charts | Where-Object { $_.title -eq $Title }).bars | ForEach-Object { "$($_.title) $($_.value)" })
    }

    $script:Choices = @{
        'day:2020-01-05:holes' = '{"at":"2020-01-05T09:00:00Z","all":20,"bad":9,"unknown":0}'
        'day:2020-01-31:holes' = '{"at":"2020-01-31T09:00:00Z","all":21,"bad":7,"unknown":0}'
        'day:2020-03-01:holes' = '{"at":"2020-03-01T09:00:00Z","all":23,"bad":0,"unknown":2}'
        'day:2020-02-29:newer' = '{"at":"2020-02-29T09:00:00Z","all":22,"bad":5,"unknown":0}'
        'day:2020-03-09:newer' = '{"at":"2020-03-09T09:00:00Z","all":23,"bad":6,"unknown":0}'
        'day:2020-03-09:place:Intune' = '{"at":"2020-03-09T09:00:00Z","all":23,"bad":4,"unknown":0,"missing":1}'
        'day:2019-03-31:holes' = '{"at":"2019-03-31T09:00:00Z","all":9,"bad":9,"unknown":0}'
        'seen:something' = 'else'
    }
    $script:Packages = @(
        Get-SampleVersion -Name 'A.App' -At '2020-01-15T12:00:00Z'
        Get-SampleVersion -Name 'A.App' -At '2020-03-02T12:00:00Z' -Id '1.1-b1'
        Get-SampleVersion -Name 'B.App' -At '2020-03-03T12:00:00Z'
        Get-SampleVersion -Name 'C.App' -At '2020-03-03T12:00:00Z' -Id ''
    )
}

AfterAll { Remove-Module -Name Packager.Plugin, Plugin.Helpers }

Describe 'Get-TrendPage' {
    BeforeAll {
        $question = Get-SampleQuestion -Package $script:Packages -Choice $script:Choices
        $script:Page = Get-TrendPage -Question $question -Now $script:Now
    }

    It 'shows the last count of each of 12 months, and a gap without a number' {
        $bars = Get-Bar -Page $script:Page -Title 'Known security holes'
        $bars.Count | Should -Be 12
        $bars[0] | Should -Be 'Apr '
        $bars[-3..-1] | Should -Be 'Jan 7', 'Feb ', 'Mar 0'
        $gap = $script:Page.charts[0].bars[-2]
        $gap.Keys | Should -Contain 'value' -Because 'an older tool refuses null, and would draw 0 without the entry'
        $gap.value | Should -BeNullOrEmpty
    }

    It 'writes a month without a number as null, also in Windows PowerShell 5.1' {
        Get-LostValue -Answer $script:Page | Should -BeNullOrEmpty
        Get-LostValue -Answer (Get-TrendPage -Question (Get-SampleQuestion) -Now $script:Now) | Should -BeNullOrEmpty
        $json = $script:Page | ConvertTo-Json -Compress -Depth 8
        $json | Should -Not -Match '"value":\{'
        $json | Should -Match '"value":null'
    }

    It 'counts published versions from the first one on, and not builds' {
        (Get-Bar -Page $script:Page -Title 'Published versions')[-4..-1] | Should -Be 'Dec ', 'Jan 1', 'Feb 0', 'Mar 2'
    }

    It 'says how many packages there were' {
        $script:Page.charts[0].text | Should -BeLike '*There were 21 packages in January and 23 in March.'
        $march, $february = $script:Page.table.rows[0, 1].cells
        $march.month | Should -Be '2020-03'
        $march.source0, $march.source1, $march.source2 | Should -Be '0 of 23', '6 of 23', '4 of 23'
        $february.source0, $february.source1, $february.published | Should -Be 'Not known', '5 of 22', '0'
        $script:Page.table.columns.title | Should -Be 'Month', 'Known security holes', 'Newer version out',
        'Behind in Intune', 'Published'
    }

    It 'leaves out a deployment system that the person hides' {
        $question = Get-SampleQuestion -Choice $script:Choices
        $question | Add-Member -NotePropertyName hiddenSystems -NotePropertyValue @('Intune')
        (Get-TrendPage -Question $question -Now $script:Now).table.columns.title |
            Should -Be 'Month', 'Known security holes', 'Newer version out', 'Published'
    }

    It 'compares with the month before, when that was counted' {
        $holes, $newer = $script:Page.numbers
        $holes.value, $holes.text | Should -Be '0', 'Of 23 packages, counted March 1. Not known: 2.'
        $newer.value | Should -Be '6'
        $newer.text | Should -Be 'Of 23 packages, counted March 9. 1 more than on February 29.'
    }

    It 'says what to do when nobody saved a count' {
        $page = Get-TrendPage -Question (Get-SampleQuestion) -Now $script:Now
        $page.numbers.value | Should -Be 'Not known', 'Not known'
        $page.charts.title | Should -Be 'Published versions'
        @($page.charts[0].bars | Where-Object { $null -ne $_.value }).Count | Should -Be 0
        $page.intro | Should -BeLike '*Save today''s totals*'
    }
}
