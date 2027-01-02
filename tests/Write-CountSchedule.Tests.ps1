#Requires -Version 5.1
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0' }

BeforeAll {
    Import-Module -Name (Join-Path $PSScriptRoot 'Plugin.Helpers.psm1') -Force
    . (New-PluginCopy -Plugin 'src\Plugins\Packager.Metrics' -Destination $TestDrive)
}

AfterAll { Remove-Module -Name Packager.Plugin, Plugin.Helpers }

Describe 'Get-ScheduleAnswer' {
    BeforeEach {
        $script:Folder = New-Item -ItemType Directory -Path (Join-Path $TestDrive ([guid]::NewGuid()))
        $script:Tool = Join-Path $script:Folder "it's\packager.exe"
        New-Item -ItemType File -Path $script:Tool -Force | Out-Null
        $script:Answers = @{
            tool = $script:Tool; time = '7:30'; newer = 'yes'; holes = 'no'; intune = 'yes'; runs = 'no'; dashboard = ''
            folder = $script:Folder.FullName
        }
        $script:Question = @{ action = 'schedule'; state = @{ isShown = $true }; answers = $script:Answers }
    }

    It 'asks first' {
        (Get-ScheduleAnswer -Question ([PSCustomObject]@{ action = 'schedule' })).type | Should -Be 'page'
    }

    It 'does not ask about Intune when the person hides it, and still writes the script' {
        $page = Get-ScheduleAnswer -Question ([PSCustomObject]@{ action = 'schedule'; hiddenSystems = @('Intune') })
        $page.fields.key | Should -Not -Contain 'intune'
        $page.fields.key | Should -Contain 'runs'
        $script:Question.answers.Remove('intune')
        $answer = Get-ScheduleAnswer -Question ($script:Question | ConvertTo-Json -Depth 5 | ConvertFrom-Json)
        $answer.result | Should -Be 'success'
        Get-Content -Raw (Join-Path $script:Folder 'Register-PackageCount.ps1') | Should -Not -Match 'HexHerald'
    }

    It 'writes a script that runs, with only the chosen steps' {
        $answer = Get-ScheduleAnswer -Question ($script:Question | ConvertTo-Json -Depth 5 | ConvertFrom-Json)
        $answer.result | Should -Be 'success'
        $made = Join-Path $script:Folder 'Register-PackageCount.ps1'
        $problems = $null
        $tree = [Management.Automation.Language.Parser]::ParseFile($made, [ref]$null, [ref]$problems)
        $problems | Should -BeNullOrEmpty
        $values = $tree.ParamBlock.Parameters.DefaultValue |
            ForEach-Object { & ([scriptblock]::Create($_.Extent.Text)) }
        $values | Should -Be @($script:Tool, '07:30', 'plugin run Packager.VersionCheck check --yes',
            'plugin run Packager.HexHerald read --answer signIn=Stop --yes')
    }

    It 'refuses <Field> <Value>' -ForEach @(
        @{ Field = 'tool'; Value = 'packager.exe' }
        @{ Field = 'time'; Value = '24:00' }
        @{ Field = 'time'; Value = "7:30'" }
        @{ Field = 'folder'; Value = 'gone' }
        @{ Field = 'dashboard'; Value = 'gone' }
    ) {
        $script:Answers[$Field] = $Value
        $answer = Get-ScheduleAnswer -Question ($script:Question | ConvertTo-Json -Depth 5 | ConvertFrom-Json)
        $answer.type | Should -Be 'problems'
        @($answer.problems.Keys) | Should -Be $Field
    }

    It 'publishes the dashboard last, also in a folder with a quote and a backslash at its end' {
        $script:Answers.dashboard = (Split-Path $script:Tool) + '\'
        # Linux has no folder with that name, so only the text counts here.
        Mock Test-Path { $true } -ParameterFilter { $LiteralPath -eq $script:Answers.dashboard }
        $null = Get-ScheduleAnswer -Question ($script:Question | ConvertTo-Json -Depth 5 | ConvertFrom-Json)
        $text = Get-Content -LiteralPath (Join-Path $script:Folder 'Register-PackageCount.ps1') -Raw
        $tree = [Management.Automation.Language.Parser]::ParseInput($text, [ref]$null, [ref]$null)
        & ([scriptblock]::Create($tree.ParamBlock.Parameters[-1].DefaultValue.Extent.Text)) | Should -Be (
            "plugin run Packager.Metrics dashboard --answer ""folder=$(Split-Path $script:Tool)\."" --yes")
    }

    It 'refuses another program' {
        $script:Answers.tool = Join-Path $script:Folder 'other.exe'
        Set-Content -LiteralPath $script:Answers.tool -Value 'x'
        $answer = Get-ScheduleAnswer -Question ($script:Question | ConvertTo-Json -Depth 5 | ConvertFrom-Json)
        $answer.problems.tool | Should -BeLike 'Choose packager.exe*'
    }

    It 'never replaces a script that is there' {
        $question = $script:Question | ConvertTo-Json -Depth 5 | ConvertFrom-Json
        $null = Get-ScheduleAnswer -Question $question
        (Get-ScheduleAnswer -Question $question).problems.folder | Should -BeLike 'It already has a file*'
    }
}
