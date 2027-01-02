#Requires -Version 5.1
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0'; MaximumVersion = '5.99.99' }
<#
.SYNOPSIS
    Pester 5 tests for the guide for AI assistants: New-AssistantGuide.ps1, and that the guide says what the code does.
#>

BeforeAll {
    $script:Root = Split-Path -Path $PSScriptRoot -Parent
    $script:Tool = Join-Path $script:Root 'tools\New-AssistantGuide.ps1'
    $script:GuideFolder = Join-Path $script:Root 'docs\assistant'

    function Read-Text {
        param([string]$Path)
        (Get-Content -LiteralPath (Join-Path $script:Root $Path) -Raw -Encoding UTF8) -replace "`r", ''
    }

    function Add-Guide {
        param([string]$Text)
        $folder = Join-Path (Get-Item -Path 'TestDrive:\').FullName ([guid]::NewGuid().ToString())
        $null = New-Item -Path $folder -ItemType Directory
        Set-Content -LiteralPath (Join-Path $folder 'guide.md') -Value $Text -Encoding UTF8
        $folder
    }

    function Find-Name {
        param([string]$Pattern)
        [regex]::Matches($script:Written, $Pattern) | ForEach-Object { $_.Value } | Sort-Object -Unique
    }

    $script:Written = @('guide.md', 'example-msi.md', 'example-exe.md', 'example-script.md' | ForEach-Object {
            Read-Text -Path "docs\assistant\$_"
        }) -join "`n"
}

Describe 'New-AssistantGuide' {
    It 'made the one file that is in the repository. Run tools\New-AssistantGuide.ps1 after a change' {
        $path = Join-Path (Get-Item -Path 'TestDrive:\').FullName 'guide.md'
        $null = & $script:Tool -OutputPath $path
        $made = (Get-Content -LiteralPath $path -Raw -Encoding UTF8) -replace "`r", ''
        $made -ceq (Read-Text -Path 'docs\assistant\guide-one-file.md') | Should -BeTrue
    }

    It 'puts in the help, the exit codes, the examples and the script' {
        $text = Read-Text -Path 'docs\assistant\guide-one-file.md'
        $text | Should -Not -Match 'put in:'
        $text | Should -Match '(?m)^  --set <name=value>           change one setting, such as --set owner="IT"'
        $text | Should -Match '(?m)^\| 70099 \|'
        $text | Should -Match '(?m)^  Product code     \{23170F69'
        $text | Should -Match '(?m)^Set-StrictMode -Version Latest$'
    }

    It 'stops when a file is missing' {
        $folder = Add-Guide -Text '[Gone](gone.md) <!-- put in: gone.md -->'
        { & $script:Tool -GuideFolder $folder } | Should -Throw '*a file that is not there*gone.md*'
    }

    It 'stops at a link that only works in the repository' {
        $folder = Add-Guide -Text 'See [the wizard](../wizard.md) and [a page](https://example.com).'
        { & $script:Tool -GuideFolder $folder } | Should -Throw '*only work in the repository: ](../wizard.md)'
    }

    It 'writes nothing with -WhatIf' {
        $folder = Add-Guide -Text 'Text'
        & $script:Tool -GuideFolder $folder -WhatIf
        Test-Path -LiteralPath (Join-Path $folder 'guide-one-file.md') | Should -BeFalse
    }
}

Describe 'The guide for AI assistants' {
    It 'only names options that packager.exe has' {
        $help = Read-Text -Path 'src\Packaging.Cli\Help.cs'
        $known = @([regex]::Matches($help, '--[a-z][a-z-]+') | ForEach-Object { $_.Value })
        $named = @(Find-Name -Pattern '(?<![\w-])--[a-z][a-z-]+')
        $named.Count | Should -BeGreaterThan 15
        $named | Where-Object { $_ -notin $known } | Should -BeNullOrEmpty
    }

    It 'only names commands that packager.exe has' {
        $help = Read-Text -Path 'src\Packaging.Cli\Help.cs'
        $named = @(Find-Name -Pattern '(?<=packager\.exe )[a-z-]+' | Where-Object { $_ -ne 'help' })
        $named.Count | Should -BeGreaterThan 7
        $named | Where-Object { $help -notmatch "(?m)^  packager $_ " } | Should -BeNullOrEmpty
    }

    It 'only names exit codes that a package has' {
        $codes = Read-Text -Path 'docs\exit-codes.md'
        $named = @(Find-Name -Pattern '\b700\d\d\b')
        $named.Count | Should -BeGreaterThan 4
        $named | Where-Object { $codes -notmatch "(?m)^\| $_ \|" } | Should -BeNullOrEmpty
    }

    It 'only names variables that the wrapper sets for a script' {
        $wrapper = Read-Text -Path 'src\Package\Invoke-Package.ps1'
        $modules = @(Get-ChildItem -Path (Join-Path $script:Root 'src\Package\Modules') -Filter '*.psm1' |
                ForEach-Object { Get-Content -LiteralPath $_.FullName -Raw }) -join "`n"
        $named = @(Find-Name -Pattern 'PACKAGING_[A-Z_]+')
        $named.Count | Should -Be 6
        $named | Where-Object { "$wrapper$modules" -cnotmatch "\b$_\b" } | Should -BeNullOrEmpty
    }

    It 'says the silent switches that the tool uses' -ForEach @(
        @{ Switches = '/SP- /VERYSILENT /SUPPRESSMSGBOXES /NORESTART' }, @{ Switches = '/quiet /norestart' },
        @{ Switches = '/qn /norestart' }
    ) {
        $script:Written | Should -Match ([regex]::Escape($Switches))
        $code = @(Get-ChildItem -Path (Join-Path $script:Root 'src\Packaging.Core') -Filter '*.cs' -Recurse |
                ForEach-Object { Get-Content -LiteralPath $_.FullName -Raw }) -join "`n"
        $code | Should -Match ([regex]::Escape($Switches))
    }

    It 'names buttons and tabs of the wizard as they are: <_>' -ForEach @(
        'With the wrapper', 'Help me write this', 'Copy lines for a script', 'Secret files', 'Extra steps',
        'Limits and checks', 'Open app and repair', 'Updates', 'Detection', 'Desktop shortcut'
    ) {
        $window = (Read-Text -Path 'src\Packaging.Wizard\Wizard.xaml') -replace '_'
        $script:Written | Should -Match ([regex]::Escape($_))
        $window | Should -Match ('"' + [regex]::Escape($_) + '"')
    }
}

Describe 'Set-AppSetting, the script of the third example' {
    BeforeAll {
        $script:Script = Join-Path $script:GuideFolder 'Set-AppSetting.ps1'
    }

    BeforeEach {
        $root = Join-Path (Get-Item -Path 'TestDrive:\').FullName ([guid]::NewGuid().ToString())
        $script:Files = (New-Item -Path (Join-Path $root 'Files') -ItemType Directory).FullName
        Set-Content -LiteralPath (Join-Path $script:Files 'app-settings.json') -Value '{}'
        $script:Target = Join-Path $root 'Sample App'
        $script:Run = @{ FilesFolder = $script:Files; SettingFolder = $script:Target }
        $arguments = $script:Run
    }

    It 'copies the file with the install, also a second time, and removes it with the uninstall' {
        $null = & $script:Script -Action Install @arguments
        $null = & $script:Script -Action Install @arguments
        $LASTEXITCODE | Should -Be 0
        Join-Path $script:Target 'app-settings.json' | Should -Exist
        $null = & $script:Script -Action Uninstall @arguments
        $LASTEXITCODE | Should -Be 0
        Join-Path $script:Target 'app-settings.json' | Should -Not -Exist
    }

    It 'changes nothing with -WhatIf' {
        $null = & $script:Script -Action Install @arguments -WhatIf
        $LASTEXITCODE | Should -Be 0
        $script:Target | Should -Not -Exist
    }

    It 'returns 1 when the package has no settings file' {
        Remove-Item -LiteralPath (Join-Path $script:Files 'app-settings.json')
        & $script:Script -Action Install @arguments | Should -BeLike 'Failed: The package has no file*'
        $LASTEXITCODE | Should -Be 1
    }

    It 'returns 1 for an action that it does not know' {
        & $script:Script -Action Repair @arguments | Should -BeLike 'Failed: This script only knows*'
        $LASTEXITCODE | Should -Be 1
    }
}
