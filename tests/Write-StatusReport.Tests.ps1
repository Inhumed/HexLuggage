#Requires -Version 5.1
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0' }

BeforeAll {
    Import-Module -Name (Join-Path $PSScriptRoot 'Plugin.Helpers.psm1') -Force
    $script:Plugin = New-PluginCopy -Plugin 'src\Plugins\Packager.StatusReport' -Destination $TestDrive
    . $script:Plugin

    function Get-SamplePackage {
        param(
            [string]$Name, [string]$Id = '1.0-b1', [bool]$IsLive = $true, [string[]]$Attention = @(), [string]$Note = ''
        )
        [PSCustomObject]@{
            type = 'Applications'; name = $Name; app = "$Name app"; version = '1.0'; id = $Id
            status = 'Published'; isLive = $IsLive; madeAt = '2020-01-02T03:04:05Z'; publishedBy = 'sample'
            note = $Note; folder = ''; intuneFolder = ''; attention = $Attention
        }
    }

    function Get-SampleQuestion {
        param(
            [object[]]$Package = @(), [string]$Folder = '', [string]$Format = 'CSV, for Excel', [string]$Action = 'all'
        )
        $answers = [PSCustomObject]@{ folder = $Folder; format = $Format; past = 'no' }
        if ($Action -ne 'all') { $answers = [PSCustomObject]@{ folder = $Folder; format = $Format; past = $null } }
        [PSCustomObject]@{
            protocol = 1; action = $Action; step = 2; packages = $Package; answers = $answers
            settings = [PSCustomObject]@{ title = 'Status: "all"'; folder = '' }
        }
    }
}

AfterAll { Remove-Module -Name Packager.Plugin, Plugin.Helpers }

Describe 'Get-ReportRow' {
    It 'leaves out past versions, and keeps builds that nobody published' {
        $packages = @(
            Get-SamplePackage -Name 'B.Live'
            Get-SamplePackage -Name 'A.Build' -Id '' -IsLive $false
            Get-SamplePackage -Name 'C.Past' -IsLive $false
        )
        (Get-ReportRow -Package $packages).Package | Should -Be @('A.Build', 'B.Live')
        @(Get-ReportRow -Package $packages -IncludePast).Count | Should -Be 3
    }
}

Describe 'Get-ReportPage' {
    It 'asks about past versions only for all packages' {
        (Get-ReportPage -Question (Get-SampleQuestion)).fields.key | Should -Be @('folder', 'format', 'past')
        (Get-ReportPage -Question (Get-SampleQuestion -Action 'selected')).fields.key | Should -Be @('folder', 'format')
    }

    It 'starts with the folder from the settings' {
        Get-DefaultFolder -Settings ([PSCustomObject]@{ folder = 'Reports' }) | Should -Be 'Reports'
    }
}

Describe 'Invoke-Report' {
    BeforeEach {
        Mock Write-PluginAnswer { }
        Mock Write-PluginLog { }
        $script:Folder = Join-Path $TestDrive ([guid]::NewGuid())
        $null = New-Item -Path $script:Folder -ItemType Directory
    }

    It 'writes a CSV file that Excel does not run' {
        $package = Get-SamplePackage -Name 'Sample.App' -Note '=cmd' -Attention 'One.', 'Two.'
        $answer = Invoke-Report -Question (Get-SampleQuestion -Package $package -Folder $script:Folder)
        $answer.result | Should -Be 'success'
        $answer.text | Should -BeLike '*has 1 rows. 1 of them*'
        $row = Import-Csv -LiteralPath (Get-ChildItem -LiteralPath $script:Folder).FullName
        $row.Note | Should -Be "'=cmd"
        $row.Attention | Should -Be 'One. Two.'
    }

    It 'says in the file and on the screen that warnings of a hidden system are left out' -ForEach @(
        @{ Format = 'CSV, for Excel' }, @{ Format = 'HTML, to read' }
    ) {
        $packages = @(Get-SamplePackage -Name 'A.App' -Attention 'One.'; Get-SamplePackage -Name 'B.App')
        $question = Get-SampleQuestion -Package $packages -Folder $script:Folder -Format $Format
        $question | Add-Member -NotePropertyName hiddenSystems -NotePropertyValue @('BMC')
        $answer = Invoke-Report -Question $question
        $answer.text | Should -BeLike '*1 of them need attention. Warnings about BMC are left out, as you chose*'
        $file = (Get-ChildItem -LiteralPath $script:Folder).FullName
        Get-Content -Raw -LiteralPath $file | Should -BeLike '*Attention, without BMC*One.*'
    }

    It 'lists <Rows> rows for <Action> packages, with the answer "<Past>" about past versions' -ForEach @(
        @{ Action = 'all'; Past = 'no'; Rows = 1 }, @{ Action = 'all'; Past = 'yes'; Rows = 2 }
        @{ Action = 'selected'; Past = $null; Rows = 2 }
    ) {
        $packages = @(Get-SamplePackage -Name 'A.Live'; Get-SamplePackage -Name 'A.Past' -IsLive $false)
        $question = Get-SampleQuestion -Package $packages -Folder $script:Folder -Action $Action
        $question.answers.past = $Past
        (Invoke-Report -Question $question).text | Should -BeLike "*has $Rows rows*"
    }

    It 'writes a web page without letting a name add anything to it' {
        $package = Get-SamplePackage -Name '<script>'
        $choices = @{ Folder = $script:Folder; Format = 'HTML, to read'; Action = 'selected' }
        $question = Get-SampleQuestion -Package $package @choices
        (Invoke-Report -Question $question).result | Should -Be 'success'
        $file = Get-ChildItem -LiteralPath $script:Folder
        $file.Extension | Should -Be '.html'
        $text = Get-Content -LiteralPath $file.FullName -Raw
        $text | Should -Not -Match '<script>'
        $text | Should -Match '&lt;script&gt;'
    }

    It 'says that the folder is not there' {
        $question = Get-SampleQuestion -Folder (Join-Path $script:Folder 'missing')
        (Invoke-Report -Question $question).problems.folder | Should -Match 'not there'
    }

    It 'writes nothing without packages' {
        (Invoke-Report -Question (Get-SampleQuestion -Folder $script:Folder)).result | Should -Be 'info'
        Get-ChildItem -LiteralPath $script:Folder | Should -BeNullOrEmpty
    }

    It 'writes to the log what it made, and says what to do when it can not write' {
        $package = Get-SamplePackage -Name 'Sample.App'
        $question = Get-SampleQuestion -Package $package -Folder $script:Folder
        $good = Invoke-PluginScript -Path $script:Plugin -Question $question
        $good.Answers[-1].result | Should -Be 'success'
        $good.Log | Should -Match '^Wrote Status.* with 1 rows in '

        # The title is part of the file's name, and no name can be this long.
        $question.settings.title = 'x' * 300
        $bad = Invoke-PluginScript -Path $script:Plugin -Question $question
        $bad.Answers[-1].result | Should -Be 'error'
        $bad.Answers[-1].next | Should -Match 'choose another folder'
        $bad.Log | Should -Match '^Error: .* At: '
        @(Get-ChildItem -LiteralPath $script:Folder).Count | Should -Be 1 -Because 'nothing half done stays'
    }
}
