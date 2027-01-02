#Requires -Version 5.1
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0' }

# The monthly report and the dashboard are made of the same parts, so their tests are together.
BeforeAll {
    Import-Module -Name (Join-Path $PSScriptRoot 'Plugin.Helpers.psm1') -Force
    . (New-PluginCopy -Plugin 'src\Plugins\Packager.Metrics' -Destination $TestDrive)
    $script:Now = [datetime]'2020-03-10T15:30:00'

    function Get-SampleVersion {
        param([string]$Name, [string]$At, [string]$Version = '1.0', [string]$Status = 'Validated', [switch]$IsPast)
        @{
            type = 'Applications'; name = "Sample.$Name"; app = "Sample $Name"; version = $Version; status = $Status
            id = "$Version-b1"; isLive = -not $IsPast; madeAt = $At; publishedBy = 'samplename'
        }
    }

    function Get-SampleHole {
        param([string]$Name, [string]$Severity, [string]$Cve, [hashtable]$More = @{}, [bool]$IsAttacked)
        @{
            package = "Applications/Sample.$Name"; version = '1.0'; publishedId = '1.0-b1'; result = 'Affected'
            severity = $Severity; cve = $Cve; basis = 'sample list'
            attacked = $IsAttacked
        } + $More
    }

    function Get-SampleQuestion {
        param(
            [string]$LookedUpAt = '2020-03-09T12:00:00Z', [object[]]$Hole = $script:Holes,
            [object[]]$Package = $script:Packages, [hashtable]$Answer, [string]$Format = 'vulnerability'
        )
        @{
            protocol = 1; packages = $Package; choices = $script:Choices; packagesFolder = $script:PackagesFolder
            # Without the else, Windows PowerShell 5.1 writes {} and not null.
            state = if ($Answer) { @{ isShown = $true } } else { $null }; answers = if ($Answer) { $Answer } else { @{} }
            data = @(@{
                    supplier = 'x'; supplierName = 'x'; supplierVersion = '1'; place = 'x'; format = $Format
                    takenAt = $LookedUpAt; rows = $Hole
                })
        } | ConvertTo-Json -Depth 6 | ConvertFrom-Json
    }

    function Get-Text {
        param([string]$Html)
        # What a person reads: no style, no script and no tags.
        $text = $Html -replace '(?s)<(style|script)>.*?</\1>', '' -replace '<[^>]+>', '|'
        [Net.WebUtility]::HtmlDecode($text) -replace '[|\s]*\|[|\s]*', '|'
    }

    $script:PackagesFolder = Join-Path $TestDrive 'Packages'
    New-Item -ItemType Directory -Path $script:PackagesFolder | Out-Null
    $script:Choices = @{
        'day:2020-02-20:holes' = '{"at":"2020-02-20T09:00:00Z","all":5,"bad":4,"unknown":0}'
        'day:2020-02-20:newer' = '{"at":"2020-02-20T09:00:00Z","all":5,"bad":3,"unknown":0}'
        'day:2020-02-21:place:Intune' = '{"at":"2020-02-21T09:00:00Z","all":5,"bad":2,"unknown":0,"missing":0}'
        'day:2020-03-09:holes' = '{"at":"2020-03-09T12:00:00Z","all":6,"bad":3,"unknown":1}'
    }
    $script:Packages = @(
        Get-SampleVersion -Name 'Player' -At '2020-01-05T12:00:00Z'
        Get-SampleVersion -Name 'Reader' -At '2020-01-05T12:00:00Z' -Version '0.9' -IsPast
        Get-SampleVersion -Name 'Reader' -At '2020-02-05T12:00:00Z'
        Get-SampleVersion -Name 'Browser' -At '2020-02-06T12:00:00Z'
        Get-SampleVersion -Name '<b>Fonts & more</b>' -At '2020-03-01T12:00:00Z'
        Get-SampleVersion -Name 'Editor' -At '2020-03-02T12:00:00Z'
        Get-SampleVersion -Name 'Gone' -At '2020-01-02T12:00:00Z' -Status 'Legacy'
    )
    $script:Holes = @(
        Get-SampleHole -Name 'Player' -Severity 'High' -Cve 'CVE-2020-1'
        Get-SampleHole -Name 'Reader' -Severity 'Critical' -Cve 'CVE-2020-2' -More @{ fixedIn = '1.1' }
        Get-SampleHole -Name 'Browser' -Severity 'Medium' -Cve 'CVE-2020-3' -More @{ total = 4 } -IsAttacked $true
        Get-SampleHole -Name 'Gone' -Severity 'Critical' -Cve 'CVE-2020-4'
        @{
            package = 'Applications/Sample.Editor'; version = '1.0'; publishedId = '1.0-b1'; result = 'None found'
        }
    )
}

AfterAll { Remove-Module -Name Packager.Plugin, Plugin.Helpers }

Describe 'Get-HoleHtml' {
    It 'lists the attacked one first, then the most severe, and leaves out what is not in use' {
        $text = Get-Text (Get-HoleHtml -Question (Get-SampleQuestion))
        $text | Should -BeLike ('*Fixed in|Sample Browser|1.0|Medium, attacked|CVE-2020-3 and 3 more|Not known|' +
            'Sample Reader|1.0|Critical|CVE-2020-2|1.1|Sample Player|1.0|High|CVE-2020-1|Not known|')
        $text | Should -BeLike '*Looked up on March 9, 2020. Packages not known: 1.*'
    }

    It 'counts the ones that do not fit' {
        $text = Get-Text (Get-HoleHtml -Question (Get-SampleQuestion) -Most 1)
        $text | Should -BeLike '*And 2 more apps.*'
        $text | Should -Not -BeLike '*Sample Player*'
    }

    It 'never says that there are none when nobody looked' {
        Get-Text (Get-HoleHtml -Question (Get-SampleQuestion -Format 'availableVersion' -Hole @())) |
            Should -BeLike '*Not known. Nobody looked them up*'
    }

    It 'says that none were found' {
        Get-Text (Get-HoleHtml -Question (Get-SampleQuestion -Hole $script:Holes[4])) | Should -BeLike '*None found.|'
    }
}

Describe 'Get-ChartHtml' {
    It 'draws no bar for a month that is not known, and a bar of 0 for 0' {
        $html = Get-ChartHtml -Chart @{
            title = 'A'; text = 'B'; bars = @(
                @{ title = 'Jan'; value = $null }, @{ title = 'Feb'; value = 0 }, @{ title = 'Mar'; value = 4 })
        }
        ([regex]::Matches($html, '<rect')).Count | Should -Be 2
        [regex]::Matches($html, ' height="(\d+)"').ForEach({ $_.Groups[1].Value }) | Should -Be '0', '90'
        Get-Text $html | Should -Be '|A|B|Not|known|Jan|0|Feb|4|Mar|'
        $html | Should -BeLike '*aria-label="Jan not known, Feb 0, Mar 4"*'
    }
}

Describe 'The monthly report' {
    It 'compares the month with the one before, and lists what was published in it' {
        $html = Get-MonthHtml -Question (Get-SampleQuestion) -Month '2020-02-01' -Now $script:Now
        $text = Get-Text $html
        $text | Should -BeLike '*Software packages, February 2020|Internal:|*Made on March 10, 2020.*'
        $text | Should -BeLike '*Known security holes|4|Of 5 packages, counted February 20.*'
        $text | Should -BeLike '*Intune has an older one|2|*'
        $text | Should -BeLike '*Published|2|New apps: 1. Updates: 1. The month before: 3.*'
        $text | Should -BeLike ('*Published in February 2020|App|Version|What|When|Sample Browser|1.0|New app|' +
            'February 6, 2020|Sample Reader|1.0|Update|February 5, 2020|*')
        $text | Should -BeLike ('*Last counts of the month: Security holes February 20, 2020; Newer versions ' +
            'February 20, 2020; Intune February 21, 2020.*')
        $html | Should -Not -BeLike '*samplename*' -Because 'it names no person'
        $html | Should -Not -BeLike '*<script*'
    }

    It 'lists security holes only from a lookup in the month or in the week after it' -ForEach @(
        @{ At = '2020-02-15T12:00:00Z'; IsThere = $true }
        @{ At = '2020-03-07T12:00:00Z'; IsThere = $true }
        @{ At = '2020-03-09T12:00:00Z'; IsThere = $false }
        @{ At = '2020-01-20T12:00:00Z'; IsThere = $false }
    ) {
        $question = Get-SampleQuestion -LookedUpAt $At
        $html = Get-MonthHtml -Question $question -Month '2020-02-01' -Now $script:Now
        $html -like '*CVE-2020-1*' | Should -Be $IsThere
        $html -like '*Not listed. The last lookup is from*' | Should -Be (-not $IsThere)
    }

    It 'leaves out a deployment system that its maker hides, and says so when there are counts' {
        $question = Get-SampleQuestion
        $question | Add-Member -NotePropertyName hiddenSystems -NotePropertyValue @('Intune')
        $text = Get-Text (Get-MonthHtml -Question $question -Month '2020-02-01' -Now $script:Now)
        $text | Should -Not -BeLike '*has an older one*'
        $text | Should -BeLike '*Counted but not shown, because the maker of this report hides it: Intune.*'
        $text = Get-Text (Get-MonthHtml -Question $question -Month '2019-12-01' -Now $script:Now)
        $text | Should -Not -BeLike '*Intune*'
    }

    It 'says what nobody counted' {
        $text = Get-Text (Get-MonthHtml -Question (Get-SampleQuestion) -Month '2019-12-01' -Now $script:Now)
        $text | Should -BeLike '*Known security holes|Not known|*Intune has an older one|Not known|*'
        $text | Should -BeLike '*The month before: not known.*Published in December 2019|Nothing.*'
        $text | Should -BeLike '*Nobody saved a count in this month.*'
    }

    It 'suggests the month that just ended in its first week' {
        $value = { param($Day) (Get-MonthPage -Question (Get-SampleQuestion) -Now $Day).fields[0].value }
        & $value ([datetime]'2020-03-07') | Should -Be '2020-02'
        & $value ([datetime]'2020-03-08') | Should -Be '2020-03'
    }

    It 'writes one file in the folder' {
        $folder = (New-Item -ItemType Directory -Path (Join-Path $TestDrive ([guid]::NewGuid()))).FullName
        $question = Get-SampleQuestion -Answer @{ month = '2020-02'; folder = $folder }
        (Get-MonthAnswer -Question $question -Now $script:Now).result | Should -Be 'success'
        (Get-ChildItem -LiteralPath $folder).Name | Should -Be 'Packages 2020-02, made 20200310-153000.html'
        $question.answers.folder = Join-Path $folder 'gone'
        (Get-MonthAnswer -Question $question -Now $script:Now).type | Should -Be 'problems'
    }
}

Describe 'The dashboard' {
    BeforeEach {
        $script:Folder = (New-Item -ItemType Directory -Path (Join-Path $TestDrive ([guid]::NewGuid()))).FullName
        $script:File = Join-Path $script:Folder 'packages.html'
        $script:Question = Get-SampleQuestion -Answer @{ folder = $script:Folder }
    }

    It 'shows the newest numbers, the security holes and the last 30 days' {
        $html = Get-DashboardHtml -Question $script:Question -Now $script:Now
        $text = Get-Text $html
        $text | Should -BeLike '*Made on March 10, 2020 at 3:30 PM.*Packages in use|5|*'
        $text | Should -BeLike '*Newer version out|3|Of 5 packages, counted February 20, 2020.*'
        $text | Should -BeLike '*Known security holes|3|Of 6 packages, counted March 9, 2020. Not known: 1.*'
        $text | Should -BeLike '*Published|2|*CVE-2020-3 and 3 more*'
        $text | Should -BeLike '*|Published lately|*|Sample Editor|*|Sample <b>Fonts & more</b>|*'
        $html | Should -Not -BeLike '*<b>Fonts*' -Because 'a name must not become a part of the page'
        $html | Should -Not -BeLike '*samplename*' -Because 'it names no person'
        $made = [long]($script:Now.ToUniversalTime() - [datetime]'1970-01-01').TotalMilliseconds
        $html | Should -BeLike "*data-made=""$made"" hidden*"
    }

    It 'loads nothing from anywhere' {
        $html = Get-DashboardHtml -Question $script:Question -Now $script:Now
        $html | Should -Not -Match '(src|href|action)\s*=|url\(|@import|https?:'
        $html | Should -BeLike "*Content-Security-Policy"" content=""default-src 'none';*"
    }

    It 'asks first, and says who can read it' {
        $page = Get-DashboardAnswer -Question (Get-SampleQuestion) -Now $script:Now
        $page.type | Should -Be 'page'
        $page.intro | Should -BeLike '*set the rights of the folder first*'
    }

    It 'replaces its own page and leaves nothing else behind' {
        (Get-DashboardAnswer -Question $script:Question -Now $script:Now).result | Should -Be 'success'
        (Get-DashboardAnswer -Question $script:Question -Now $script:Now.AddDays(1)).result | Should -Be 'success'
        (Get-ChildItem -LiteralPath $script:Folder).Name | Should -Be 'packages.html'
        Get-Content -LiteralPath $script:File -Raw | Should -BeLike '*Made on March 11, 2020*'
    }

    It 'keeps the old page when the new one can not take its place, and says so' {
        Get-DashboardAnswer -Question $script:Question -Now $script:Now | Out-Null
        # Then there is nothing to put in the place.
        Mock Write-PluginFile { }
        $answer = Get-DashboardAnswer -Question $script:Question -Now $script:Now.AddDays(1)
        $answer.result | Should -Be 'error'
        $answer.heading | Should -Be 'The dashboard was not published'
        (Get-ChildItem -LiteralPath $script:Folder).Name | Should -Be 'packages.html'
        Get-Content -LiteralPath $script:File -Raw | Should -BeLike '*Made on March 10, 2020*'
    }

    It 'removes its own old pages later, and no other file' {
        Get-DashboardAnswer -Question $script:Question -Now $script:Now | Out-Null
        'packages-0123456789abcdef0123456789abcdef.old', 'packages-mine.old' | ForEach-Object {
            Set-Content -LiteralPath (Join-Path $script:Folder $_) -Value 'old'
        }
        Get-DashboardAnswer -Question $script:Question -Now $script:Now.AddDays(1) | Out-Null
        # No order, because Windows PowerShell 5.1 sorts these two names the other way round.
        $left = @((Get-ChildItem -LiteralPath $script:Folder).Name)
        $left | Should -HaveCount 2
        $left | Should -Contain 'packages-mine.old'
        $left | Should -Contain 'packages.html'
    }

    It 'never replaces a page that it did not make' {
        Set-Content -LiteralPath $script:File -Value 'mine'
        $answer = Get-DashboardAnswer -Question $script:Question -Now $script:Now
        $answer.problems.folder | Should -BeLike '*did not make*'
        Get-Content -LiteralPath $script:File | Should -Be 'mine'
    }

    It 'refuses a folder in the Packages folder, and one that is not there' {
        $inside = (New-Item -ItemType Directory -Path (Join-Path $script:PackagesFolder 'Page') -Force).FullName
        $beside = (New-Item -ItemType Directory -Path "$($script:PackagesFolder)Page" -Force).FullName
        $check = { param($Folder) Get-DashboardProblem -Folder $Folder -PackagesFolder $script:PackagesFolder }
        & $check $inside | Should -BeLike 'This is in the Packages folder*'
        & $check $script:PackagesFolder | Should -BeLike 'This is in the Packages folder*'
        & $check $beside | Should -Be ''
        & $check (Join-Path $beside 'gone') | Should -BeLike 'This folder is not there*'
    }
}
