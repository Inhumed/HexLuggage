#Requires -Version 5.1
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0' }

BeforeAll {
    Import-Module -Name (Join-Path $PSScriptRoot 'Plugin.Helpers.psm1') -Force
    $script:Plugin = New-PluginCopy -Plugin 'src\Plugins\Packager.Metrics' -Destination $TestDrive
    . $script:Plugin
    $script:Now = [datetime]::SpecifyKind([datetime]'2020-01-10T12:00:00', 'Utc')

    function Get-SamplePackage {
        param([string]$Name, [string]$Version = '2.0', [string]$Status = 'Validated', [switch]$IsBuild, [switch]$IsPast)
        [PSCustomObject]@{
            type = 'Applications'; name = $Name; version = $Version; status = $Status
            id = if ($IsBuild) { '' } else { "$Version-b1" }; isLive = -not ($IsBuild -or $IsPast)
        }
    }

    function Get-SampleApp {
        param([string]$Name, [hashtable]$More = @{})
        [PSCustomObject](@{ package = "Applications/$Name"; externalId = '1'; externalName = $Name } + $More)
    }

    function Get-SampleHole {
        param([string]$Name, [string]$Result = 'Affected', [hashtable]$More = @{})
        $row = @{
            package = "Applications/$Name"; version = '2.0'; publishedId = '2.0-b1'; result = $Result
        }
        if ($Result -eq 'Affected') {
            $row += @{ cve = 'CVE-2020-1000'; severity = 'Medium'; attacked = $false; basis = 'sample list' }
        }
        foreach ($key in $More.Keys) { $row[$key] = $More[$key] }
        [PSCustomObject]$row
    }

    function Get-SampleSupply {
        param(
            [object[]]$Row = @(), [string]$Place = 'Intune', [string]$Format = 'deployment',
            [string]$At = '2020-01-10T09:00:00Z'
        )
        [PSCustomObject]@{
            supplier = 'Sample.Supplier'; supplierName = 'Sample supplier'; supplierVersion = '1.0.0'
            takenAt = $At; format = $Format; place = $Place; rows = $Row
        }
    }

    function Get-SamplePage {
        param([object[]]$Package = @(), [object[]]$Data = @(), [string[]]$Hidden)
        $question = [PSCustomObject]@{ packages = $Package; data = $Data }
        # A tool before this entry doesn't send it.
        if ($Hidden) { $question | Add-Member -NotePropertyName hiddenSystems -NotePropertyValue $Hidden }
        $page = Get-MetricPage -Question $question -Now $script:Now
        # The same way as the tool gets it.
        $page | ConvertTo-Json -Depth 8 | ConvertFrom-Json
    }

    function Get-Number {
        param([object]$Page, [string]$Title)
        $Page.numbers | Where-Object { $_.title -eq $Title }
    }
}

AfterAll { Remove-Module -Name Packager.Plugin, Plugin.Helpers }

Describe 'Compare-AppVersion' {
    It 'finds <Version> <Expected> against <Our>' -ForEach @(
        @{ Version = '8.9.7'; Our = '8.9.10'; Expected = 'Older' }
        @{ Version = '1.2'; Our = '1.2.0.0'; Expected = 'Same' }
        @{ Version = '10.0'; Our = '9.9'; Expected = 'Newer' }
    ) { Compare-AppVersion -Version $Version -Our $Our | Should -Be $Expected }

    It 'says nothing about <_>' -ForEach @('', 'latest', '1.0 beta', '1.2.3.4.5') {
        Compare-AppVersion -Version $_ -Our '1.0' | Should -BeNullOrEmpty
    }
}

Describe 'Get-AgeText' {
    It 'says <Expected>' -ForEach @(
        @{ Time = '2020-01-08T11:00:00Z'; Expected = '2 days ago' }
        @{ Time = '2020-01-10T11:00:00Z'; Expected = '1 hour ago' }
        @{ Time = '2020-01-10T11:59:50Z'; Expected = '0 minutes ago' }
    ) { Get-AgeText -Time $Time -Now $script:Now | Should -Be $Expected }
}

Describe 'Get-MetricPage' {
    It 'opens without any other plugin, and says what is not known' {
        $page = Get-SamplePage -Package (Get-SamplePackage -Name 'A.App')
        $page.type | Should -Be 'page'
        (Get-Number $page 'Waiting in the wizard').value | Should -Be '0'
        foreach ($title in 'Behind', 'Not there yet', 'Failing', 'Known security holes') {
            (Get-Number $page $title).value | Should -Be 'Not known'
        }
        $row = $page.table.rows[0]
        $row.cells.place0, $row.cells.place1, $row.cells.failed, $row.cells.hole | Select-Object -Unique |
            Should -Be 'Not known'
        $row.state | Should -Be 'info'
        @($page.rows | Where-Object { $_.value -like 'Not known*' }).Count | Should -Be 4
    }

    Context 'when a person hides a deployment system' {
        BeforeAll {
            $script:Supplies = @(
                Get-SampleSupply -Row (Get-SampleApp -Name 'A.App' -More @{ version = '2.0' })
                Get-SampleSupply -Place 'BMC' -Row (Get-SampleApp -Name 'A.App' -More @{
                        version = '1.0'; installed = 1; failed = 9; pending = 0
                    })
            )
        }

        It 'leaves out everything about it' {
            $page = Get-SamplePage -Package (Get-SamplePackage -Name 'A.App') -Data $script:Supplies -Hidden 'BMC'
            $page.table.columns.title | Should -Contain 'In Intune'
            $page | ConvertTo-Json -Depth 8 | Should -Not -Match 'BMC'
            (Get-Number $page 'Behind').value | Should -Be '0'
            (Get-Number $page 'Failing').value | Should -Be '0'
            $page.table.rows[0].tags | Should -BeNullOrEmpty
        }

        It 'says nothing about it when no plugin supplies it' {
            $page = Get-SamplePage -Package (Get-SamplePackage -Name 'A.App') -Hidden 'BMC'
            $page.rows.name | Should -Be 'Intune', 'Security holes', 'Package results'
        }

        It 'has no number and no column about systems when all are hidden' {
            $package = Get-SamplePackage -Name 'A.App'
            $page = Get-SamplePage -Package $package -Data $script:Supplies -Hidden 'BMC', 'Intune'
            $page.numbers.title | Should -Be 'Known security holes', 'Waiting in the wizard'
            $page.table.columns.title | Should -Be 'Package', 'Our version', 'Worst security hole', 'Fixed in',
            'Waiting in the wizard'
        }
    }

    It 'opens without a package' { @((Get-SamplePage).table.rows).Count | Should -Be 0 }

    It 'counts what is behind, missing and failing, and names the source that is not known' {
        $packages = 'A.Behind', 'B.Missing', 'C.Failing', 'D.Fine', 'E.Unclear' | ForEach-Object {
            Get-SamplePackage -Name $_
        }
        $rows = @(
            Get-SampleApp -Name 'A.Behind' -More @{ version = '1.9' }
            Get-SampleApp -Name 'C.Failing' -More @{ version = '2.0'; installed = 90; failed = 10; pending = 0 }
            Get-SampleApp -Name 'D.Fine' -More @{ version = '2.0.0'; installed = 5; failed = 0; pending = 1 }
            Get-SampleApp -Name 'E.Unclear'
        )
        $page = Get-SamplePage -Package $packages -Data (Get-SampleSupply -Row $rows)
        (Get-Number $page 'Behind').value | Should -Be '1'
        (Get-Number $page 'Behind').text | Should -Be 'An older version than ours is there. 1 not known. BMC not known.'
        (Get-Number $page 'Not there yet').value | Should -Be '1'
        (Get-Number $page 'Failing').value | Should -Be '1'
        $found = @{}
        foreach ($row in $page.table.rows) { $found[$row.cells.package] = $row }
        $found['A.Behind'].tags | Should -Be 'behind'
        $found['B.Missing'].cells.place0 | Should -Be 'Not there'
        $found['C.Failing'].cells.failed | Should -Be '10'
        $found['C.Failing'].detail | Should -Match '10 failed of 100 PCs'
        $found['D.Fine'].state | Should -Be 'info' -Because 'BMC and security holes are not known'
        $found['E.Unclear'].cells.failed | Should -Be 'Not known' -Because 'a missing number is not 0'
        $page.rows[0].value | Should -Be '3 hours ago, from Sample supplier 1.0.0'
    }

    It 'takes one current app beside an older one, and adds up only complete numbers' {
        $rows = @(
            Get-SampleApp -Name 'A.App' -More @{ version = '1.0'; installed = 3; failed = 1; pending = 0 }
            Get-SampleApp -Name 'A.App' -More @{ version = '2.0'; installed = 4 }
        )
        $page = Get-SamplePage -Package (Get-SamplePackage -Name 'A.App') -Data (Get-SampleSupply -Row $rows)
        $row = $page.table.rows[0]
        $row.tags | Should -Not -Contain 'behind'
        $row.cells.installed | Should -Be '7'
        $row.cells.failed | Should -Be 'Not known'
    }

    It 'gives no share of failures when it is not known how many PCs there are' {
        $rows = @(
            Get-SampleApp -Name 'A.App' -More @{ version = '2.0'; failed = 3; installed = 97 }
            Get-SampleApp -Name 'B.App' -More @{ version = '2.0'; failed = 1; installed = 1; pending = 0 }
        )
        $packages = 'A.App', 'B.App' | ForEach-Object { Get-SamplePackage -Name $_ }
        $page = Get-SamplePage -Package $packages -Data (Get-SampleSupply -Row $rows)
        $page.table.rows[0].cells.package | Should -Be 'B.App' -Because 'half of its PCs failed'
        $page.table.rows[1].detail | Should -Match '3 failed\. Of how many PCs is not known'
        $page.table.rows[1].tags | Should -Contain 'failing'
    }

    It 'shows the worst hole of the live version, and the attacked one first' {
        $rows = @(
            Get-SampleHole -Name 'A.App' -More @{ cve = 'CVE-2020-1001'; severity = 'Critical' }
            Get-SampleHole -Name 'A.App' -More @{ cve = 'CVE-2020-1002'; attacked = $true; fixedIn = '2.1'; total = 7 }
            Get-SampleHole -Name 'B.Other' -More @{ publishedId = '1.0-b1'; version = '1.0' }
            Get-SampleHole -Name 'C.None' -Result 'None found'
        )
        $packages = 'D.Nothing', 'C.None', 'B.Other', 'A.App' | ForEach-Object { Get-SamplePackage -Name $_ }
        $supply = Get-SampleSupply -Row $rows -Format 'vulnerability' -Place 'List'
        $page = Get-SamplePage -Package $packages -Data $supply
        $first = $page.table.rows[0]
        $first.cells.hole | Should -Be 'Medium, attacked, CVE-2020-1002'
        $first.cells.fixedIn | Should -Be '2.1'
        $first.state | Should -Be 'error'
        $first.detail | Should -Match 'Known for this version: 7'
        (Get-Number $page 'Known security holes').value | Should -Be '1'
        (Get-Number $page 'Known security holes').text | Should -Match ' 2 not known'
        $other = $page.table.rows | Where-Object { $_.cells.package -eq 'B.Other' }
        $other.cells.hole | Should -Be 'Not known' -Because 'another version was looked up'
    }

    It 'is green only when everything is known and fine' {
        $app = Get-SampleApp -Name 'A.App' -More @{ version = '2.0'; installed = 1; failed = 0; pending = 0 }
        $data = @(
            Get-SampleSupply -Row $app
            Get-SampleSupply -Row $app -Place 'BMC'
            Get-SampleSupply -Row (Get-SampleHole -Name 'A.App' -Result 'None found') -Format 'vulnerability'
        )
        $package = Get-SamplePackage -Name 'A.App'
        (Get-SamplePage -Package $package -Data $data).table.rows[0].state | Should -Be 'success'
        (Get-SamplePage -Package $package -Data $data[0, 1]).table.rows[0].state | Should -Be 'info'
        (Get-SamplePage -Package $package -Data $data[0, 2]).table.rows[0].state | Should -Be 'info'
    }

    It 'uses the newer of two answers about one place' {
        $old = Get-SampleApp -Name 'A.App' -More @{ version = '1.0' }
        $new = Get-SampleApp -Name 'A.App' -More @{ version = '2.0' }
        $data = @(
            Get-SampleSupply -Row $new
            Get-SampleSupply -Row $old -At '2020-01-01T00:00:00Z'
        )
        $package = Get-SamplePackage -Name 'A.App'
        (Get-SamplePage -Package $package -Data $data).table.rows[0].cells.place0 | Should -Be '2.0'
        (Get-SamplePage -Package $package -Data $data[1, 0]).table.rows[0].cells.place0 | Should -Be '2.0'
    }

    It 'counts what waits, and leaves out past and retired versions' {
        $packages = @(
            Get-SamplePackage -Name 'A.Build' -IsBuild
            Get-SamplePackage -Name 'B.Published' -Status 'Published'
            Get-SamplePackage -Name 'C.Past' -IsPast
            Get-SamplePackage -Name 'D.Legacy' -Status 'Legacy'
        )
        $page = Get-SamplePage -Package $packages -Data (Get-SampleSupply)
        (Get-Number $page 'Waiting in the wizard').value | Should -Be '2'
        (Get-Number $page 'Not there yet').value | Should -Be '1' -Because 'only B.Published is in use'
        $page.table.rows.cells.package | Should -Not -Contain 'C.Past'
    }

    Context 'with the results of packages' {
        BeforeAll {
            function Get-SampleResult {
                param([string]$Name, [int]$Code, [int]$Runs, [string]$Day = '2020-01-09', [switch]$IsFailure)
                [PSCustomObject]@{
                    package = if ($Name) { "Applications/$Name" } else { '' }; name = 'x'; version = '2.0'
                    action = 'Install'; exitCode = $Code; day = $Day; runs = $Runs; isFailure = [bool]$IsFailure
                }
            }
            $script:Both = (Get-SamplePackage -Name 'A.Bad'), (Get-SamplePackage -Name 'B.Good')
            $script:Rows = @(
                Get-SampleResult -Name 'A.Bad' -Code 1603 -Runs 2 -IsFailure
                Get-SampleResult -Name 'A.Bad' -Code 1603 -Runs 3 -Day '2020-01-10' -IsFailure
                Get-SampleResult -Name 'A.Bad' -Code 5 -Runs 1 -IsFailure
                Get-SampleResult -Name 'A.Bad' -Code 0 -Runs 14
                Get-SampleResult -Name '' -Code 7 -Runs 4 -Day '2020-01-10' -IsFailure
            )
            $script:Supply = @{ Format = 'runResult'; Place = 'Package results' }
        }

        It 'counts failed runs for each package and each day' {
            $page = Get-SamplePage -Package $script:Both -Data (Get-SampleSupply -Row $script:Rows @script:Supply)
            $number = Get-Number $page 'Failed runs'
            $number.value | Should -Be '10'
            $number.text | Should -BeLike '* 4 are of packages not in this list.'
            $bad = $page.table.rows | Where-Object { $_.cells.package -eq 'A.Bad' }
            $bad.cells.runs | Should -Be '6 of 20'
            $bad.detail | Should -BeLike '*6 of 20 runs failed: code 1603 5 times, code 5 1 times.*'
            $bad.tags | Should -Contain 'runs'
            $bad.state | Should -Be 'warning'
            $good = $page.table.rows | Where-Object { $_.cells.package -eq 'B.Good' }
            $good.cells.runs | Should -Be 'No runs'
            $good.tags | Should -Not -Contain 'runs'
            $page.charts[0].bars.Count | Should -Be 14
            $page.charts[0].bars[-2..-1].value | Should -Be 3, 7
            $page.charts[0].bars[-1].title | Should -Be '10'
            ($page.rows | Where-Object { $_.name -eq 'Package results' }).value | Should -BeLike '3 hours ago*'
            (Get-Number $page 'Known security holes').value | Should -Be 'Not known'
        }

        It 'takes only the newer of two counts' {
            $old = Get-SampleSupply -Row $script:Rows -At '2020-01-08T09:00:00Z' @script:Supply
            $new = Get-SampleSupply -Row $script:Rows[0] @script:Supply
            foreach ($data in @($old, $new), @($new, $old)) {
                (Get-Number (Get-SamplePage -Package $script:Both -Data $data) 'Failed runs').value | Should -Be '2'
            }
        }

        It 'has no column and no number without them' {
            $page = Get-SamplePage -Package $script:Both
            $page.table.columns.key | Should -Not -Contain 'runs'
            Get-Number $page 'Failed runs' | Should -BeNullOrEmpty
            ($page.rows | Where-Object { $_.name -eq 'Package results' }).value | Should -BeLike 'Not known*'
        }
    }
}

Describe 'The script itself' {
    It 'answers with the page, and with a next step when it gets something that it can not count' {
        $good = Invoke-PluginScript -Path $script:Plugin -Question @{ protocol = 1; packages = @(); data = @() }
        $good.Answers[0].title | Should -Be 'Metrics'
        $broken = @{ protocol = 1; packages = @(@{ type = 'Applications' }); data = @() }
        $bad = Invoke-PluginScript -Path $script:Plugin -Question $broken
        $bad.Answers[0].result | Should -Be 'error'
        $bad.Answers[0].next | Should -Match 'again'
        $bad.Log | Should -Match '^Error: .* At: '
        $bad.ExitCode | Should -Be 0
    }
}
