#Requires -Version 5.1
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0' }

BeforeAll {
    Import-Module -Name (Join-Path $PSScriptRoot 'Plugin.Helpers.psm1') -Force
    $script:Plugin = New-PluginCopy -Plugin 'src\Plugins\Packager.Metrics' -Destination $TestDrive
    . $script:Plugin
    # Local, because a day belongs to the person who counted.
    $script:Now = [datetime]'2020-01-10T12:00:00'

    function Get-Stamp {
        param([double]$HoursAgo)
        $script:Now.AddHours(-$HoursAgo).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    }

    function Get-SamplePackage {
        param([string]$Name, [string]$Version = '2.0', [string]$Status = 'Validated')
        @{
            type = 'Applications'; name = $Name; version = $Version; status = $Status; id = "$Version-b1"
            isLive = $true
        }
    }

    function Get-SampleSupply {
        param([string]$Format, [object[]]$Row, [string]$Place = 'Sample', [double]$HoursAgo = 1)
        @{
            supplier = 'Sample.Supplier'; supplierName = 'Sample supplier'; supplierVersion = '1.0.0'
            takenAt = Get-Stamp $HoursAgo; format = $Format; place = $Place; rows = $Row
        }
    }

    function Get-SampleQuestion {
        param([object[]]$Package = @(), [object[]]$Data = @(), [hashtable]$Choice = @{}, [object]$State)
        # The same way as the plugin gets it.
        @{
            protocol = 1; action = 'save'; packages = $Package; data = $Data; choices = $Choice; state = $State
            answers = @{}
        } | ConvertTo-Json -Depth 8 | ConvertFrom-Json
    }

    function Get-Saved {
        param([object]$Plan, [string]$Name)
        $Plan.Changes[$Name] | ConvertFrom-Json
    }

    $script:Four = 'A.Secretname', 'B.App', 'C.App', 'D.App' | ForEach-Object { Get-SamplePackage -Name $_ }
    $script:Newer = @(
        @{ package = 'Applications/A.Secretname'; result = 'Found'; version = '2.1' }
        @{ package = 'Applications/B.App'; result = 'Found'; version = '2.0.0' }
        @{ package = 'Applications/C.App'; result = 'Not linked' }
    )
}

AfterAll { Remove-Module -Name Packager.Plugin, Plugin.Helpers }

Describe 'Get-TotalPlan' {
    It 'counts newer versions, and what nobody knows' {
        $plan = Get-TotalPlan -Now $script:Now -Question (
            Get-SampleQuestion -Package $script:Four -Data (Get-SampleSupply 'availableVersion' $script:Newer))
        @($plan.Changes.Keys) | Should -Be 'day:2020-01-10:newer'
        $saved = Get-Saved $plan 'day:2020-01-10:newer'
        $saved.all, $saved.bad, $saved.unknown | Should -Be 4, 1, 2
        $plan.Rows[0].value | Should -Be '1 of 4 packages have a newer version out, 2 not known, counted 1 hour ago'
    }

    It 'counts security holes by how severe the worst one is' {
        $hole = @{ version = '2.0'; publishedId = '2.0-b1'; result = 'Affected'; attacked = $false; basis = 'x' }
        $rows = @(
            $hole + @{ package = 'Applications/A.Secretname'; cve = 'CVE-2020-1'; severity = 'Critical' }
            $hole + @{ package = 'Applications/A.Secretname'; cve = 'CVE-2020-2'; severity = 'High' }
            $hole + @{ package = 'Applications/B.App'; cve = 'CVE-2020-3'; severity = 'High' }
            @{ package = 'Applications/C.App'; version = '2.0'; publishedId = '2.0-b1'; result = 'None found' }
        )
        $rows[2].attacked = $true
        $plan = Get-TotalPlan -Now $script:Now -Question (
            Get-SampleQuestion -Package $script:Four -Data (Get-SampleSupply 'vulnerability' $rows))
        $saved = Get-Saved $plan 'day:2020-01-10:holes'
        $saved.all, $saved.bad, $saved.unknown | Should -Be 4, 2, 1
        $saved.critical, $saved.high, $saved.attacked | Should -Be 1, 1, 1
    }

    It 'counts what is behind and missing in each place' {
        $rows = @(
            @{ package = 'Applications/A.Secretname'; externalId = '1'; externalName = 'A'; version = '1.0' }
            @{ package = 'Applications/B.App'; externalId = '2'; externalName = 'B'; version = '2.0' }
            @{ package = 'Applications/C.App'; externalId = '3'; externalName = 'C' }
        )
        $plan = Get-TotalPlan -Now $script:Now -Question (Get-SampleQuestion -Package $script:Four -Data @(
                Get-SampleSupply 'deployment' $rows -Place 'Intune'
                Get-SampleSupply 'deployment' @() -Place 'BMC'))
        $saved = Get-Saved $plan 'day:2020-01-10:place:Intune'
        $saved.all, $saved.bad, $saved.unknown, $saved.missing | Should -Be 4, 1, 1, 1
        (Get-Saved $plan 'day:2020-01-10:place:BMC').missing | Should -Be 4
    }

    It 'leaves out a package that is not in use any more' {
        $packages = @($script:Four) + (Get-SamplePackage -Name 'E.Old' -Status 'Legacy')
        $plan = Get-TotalPlan -Now $script:Now -Question (
            Get-SampleQuestion -Package $packages -Data (Get-SampleSupply 'availableVersion' $script:Newer))
        (Get-Saved $plan 'day:2020-01-10:newer').all | Should -Be 4
    }

    It 'saves no name of an app or a supplier' {
        $question = Get-SampleQuestion -Package $script:Four -Data (Get-SampleSupply 'availableVersion' $script:Newer)
        $text = (Get-TotalPlan -Question $question -Now $script:Now).Changes | ConvertTo-Json
        $text | Should -Match '"day:'
        $text | Should -Not -Match 'Secretname|Sample'
    }

    It 'saves the same count only once, and a newer one of that day again' {
        $data = Get-SampleSupply 'availableVersion' $script:Newer
        $first = Get-TotalPlan -Now $script:Now -Question (Get-SampleQuestion -Package $script:Four -Data $data)
        $saved = @{ 'day:2020-01-10:newer' = $first.Changes['day:2020-01-10:newer'] }
        $again = Get-TotalPlan -Now $script:Now -Question (
            Get-SampleQuestion -Package $script:Four[0] -Data $data -Choice $saved)
        $again.Changes.Count | Should -Be 0 -Because 'the packages changed since, but the count is the old one'
        $again.Rows[0].value | Should -Be 'Saved already, counted 1 hour ago'
        $data.takenAt = Get-Stamp 0.5
        $later = Get-TotalPlan -Now $script:Now -Question (
            Get-SampleQuestion -Package $script:Four[0] -Data $data -Choice $saved)
        (Get-Saved $later 'day:2020-01-10:newer').all | Should -Be 1
    }

    It 'does not save an old count, and says what to start' {
        $plan = Get-TotalPlan -Now $script:Now -Question (Get-SampleQuestion -Package $script:Four -Data (
                Get-SampleSupply 'availableVersion' $script:Newer -HoursAgo 25))
        $plan.Changes.Count | Should -Be 0
        $plan.Skipped | Should -Be 'Newer versions'
        $plan.Rows[0].value | Should -Be 'Too old to save, counted 1 day ago. Start Sample supplier.'
    }

    It 'saves a count of last evening for that day' {
        $plan = Get-TotalPlan -Now $script:Now -Question (Get-SampleQuestion -Package $script:Four -Data (
                Get-SampleSupply 'availableVersion' $script:Newer -HoursAgo 16))
        @($plan.Changes.Keys) | Should -Be 'day:2020-01-09:newer'
    }

    It 'takes only the newest answer about a source' {
        $plan = Get-TotalPlan -Now $script:Now -Question (Get-SampleQuestion -Package $script:Four -Data @(
                Get-SampleSupply 'availableVersion' @() -Place 'Old' -HoursAgo 2
                Get-SampleSupply 'availableVersion' $script:Newer))
        $plan.Rows.Count | Should -Be 1
        (Get-Saved $plan 'day:2020-01-10:newer').bad | Should -Be 1
    }

    It 'adds up the runs of each day, and never makes a saved day smaller' {
        function Get-Run {
            param($Day, $Runs, $Code = 0)
            @{
                package = ''; name = 'x'; action = 'Install'; exitCode = $Code; day = $Day; runs = $Runs
                isFailure = $Code -ne 0
            }
        }
        $rows = @(
            Get-Run -Day '2020-01-08' -Runs 5
            Get-Run -Day '2020-01-08' -Runs 2 -Code 1
            Get-Run -Day '2020-01-09' -Runs 3
            Get-Run -Day '2018-01-09' -Runs 3
        )
        $saved = @{ 'day:2020-01-09:runs' = '{"all":30,"bad":4}'; 'day:2020-01-08:runs' = '{"all":6,"bad":1}' }
        $plan = Get-TotalPlan -Now $script:Now -Question (
            Get-SampleQuestion -Data (Get-SampleSupply 'runResult' $rows -HoursAgo 100) -Choice $saved)
        @($plan.Changes.Keys) | Should -Be 'day:2020-01-08:runs'
        $day = Get-Saved $plan 'day:2020-01-08:runs'
        $day.all, $day.bad | Should -Be 7, 2
    }

    It 'never changes more at once than the tool takes' {
        $choices = @{}
        for ($day = 0; $day -lt 1200; $day++) {
            $name = $script:Now.Date.AddMonths(-20).AddDays(-$day).ToString('yyyy-MM-dd')
            $choices["day:${name}:newer"] = '{"at":"2018-01-01T00:00:00Z","all":1,"bad":0,"unknown":0}'
        }
        $plan = Get-TotalPlan -Question (Get-SampleQuestion -Choice $choices) -Now $script:Now
        $plan.Changes.Count | Should -Be 900
    }
}

Describe 'Get-OldTotal' {
    It 'keeps each day for 13 months, then the last one of a month, and nothing after 5 years' {
        $days = '2020-01-09', '2018-12-01', '2018-11-30', '2018-11-29', '2018-11-02', '2018-10-04', '2014-12-31'
        $choices = New-Object -TypeName psobject
        foreach ($day in $days) { $choices | Add-Member -NotePropertyName "day:${day}:newer" -NotePropertyValue '{}' }
        $choices | Add-Member -NotePropertyName 'day:2018-11-28:holes' -NotePropertyValue '{}'
        $choices | Add-Member -NotePropertyName 'seen:something' -NotePropertyValue 'else'
        $old = Get-OldTotal -Total @(Read-DayTotal -Choice $choices) -Now $script:Now
        $old | Sort-Object | Should -Be 'day:2014-12-31:newer', 'day:2018-11-02:newer', 'day:2018-11-29:newer'
    }
}

Describe 'Get-SaveAnswer' {
    BeforeAll { $script:Data = Get-SampleSupply 'availableVersion' $script:Newer }

    It 'shows the totals first, and saves them after the button' {
        $page = Get-SaveAnswer -Question (Get-SampleQuestion -Package $script:Four -Data $script:Data) -Now $script:Now
        $page.type | Should -Be 'page'
        $page.Keys | Should -Not -Contain 'choices'
        $page.rows[0].value | Should -BeLike '1 of 4 packages*'
        $done = Get-SaveAnswer -Now $script:Now -Question (
            Get-SampleQuestion -Package $script:Four -Data $script:Data -State $page.state)
        $done.type, $done.result, $done.heading | Should -Be 'done', 'success', 'The totals are saved'
        @($done.choices.Keys) | Should -Be 'day:2020-01-10:newer'
    }

    It 'says that there is nothing to save without a source' {
        $answer = Get-SaveAnswer -Question (Get-SampleQuestion -Package $script:Four) -Now $script:Now
        $answer.result, $answer.heading | Should -Be 'warning', 'There is nothing to save'
    }

    It 'warns when a source was too old' {
        $old = Get-SampleSupply 'availableVersion' $script:Newer -HoursAgo 30
        $answer = Get-SaveAnswer -Question (Get-SampleQuestion -Package $script:Four -Data $old) -Now $script:Now
        $answer.result, $answer.heading | Should -Be 'warning', 'Nothing was saved'
        $answer.Keys | Should -Not -Contain 'choices'
    }
}

Describe 'The script itself' {
    It 'answers each action' {
        $question = @{ protocol = 1; packages = @(); data = @(); choices = @{}; answers = @{}; state = $null }
        foreach ($pair in @('show', 'Metrics'), @('schedule', 'Save the totals every day')) {
            $question.action = $pair[0]
            (Invoke-PluginScript -Path $script:Plugin -Question $question).Answers[0].title | Should -Be $pair[1]
        }
        $question.action = 'save'
        (Invoke-PluginScript -Path $script:Plugin -Question $question).Answers[0].heading |
            Should -Be 'There is nothing to save'
    }
}
