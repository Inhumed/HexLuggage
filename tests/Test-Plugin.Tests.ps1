#Requires -Version 5.1
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0' }

BeforeAll {
    . (Join-Path $PSScriptRoot '..\tools\Test-Plugin.ps1') -Path 'x'
    $script:Root = Split-Path -Path $PSScriptRoot

    function Copy-BrokenPlugin {
        param([string]$File, [string]$From, [string]$To)
        $parent = Join-Path $TestDrive ([guid]::NewGuid())
        $null = New-Item -Path $parent -ItemType Directory
        Copy-Item -Path (Join-Path $script:Root 'samples\plugins\Sample.Starter') -Destination $parent -Recurse
        $folder = Join-Path $parent 'Sample.Starter'
        if ($File) {
            $path = Join-Path $folder $File
            $text = if (Test-Path -LiteralPath $path) { [IO.File]::ReadAllText($path) } else { '' }
            if ($From) { $text.Contains($From) | Should -BeTrue -Because 'the sample must have what this breaks' }
            $broken = if ($From) { $text.Replace($From, $To) } else { $text + $To }
            [IO.File]::WriteAllText($path, $broken)
        }
        $folder
    }
}

Describe 'Test-Plugin' {
    It 'finds nothing wrong with <_>' -ForEach @(
        'samples\plugins\Sample.Starter', 'samples\plugins\Sample.Numbers', 'src\Plugins\Packager.StatusReport'
        'src\Plugins\Packager.Metrics', 'src\Plugins\Packager.PrepareInstaller'
        'src\Plugins\Packager.CveLookup', 'src\Plugins\Packager.AppDiscovery'
        'src\Plugins\Packager.VersionCheck'
        'src\Plugins\Packager.LogCollector', 'src\Plugins\Packager.Notifications'
        'src\Plugins\Packager.JiraTickets', 'src\Plugins\Packager.InstallChanges'
        'src\Plugins\Packager.HexHerald'
        'src\Plugins\Packager.ImportPackages'
    ) {
        $found = Test-Plugin -Path (Join-Path $script:Root $_) -TestFolder $PSScriptRoot -WarningAction SilentlyContinue
        ($found | ForEach-Object { "$($_.Place): $($_.Problem)" }) -join "`n" | Should -BeNullOrEmpty
    }

    It 'finds <Problem>' -ForEach @(
        @{ File = 'Plugin.json'; From = '"Sample.Starter"'; To = '"Sample.Other"'; Problem = 'The id must be' }
        @{ File = 'Plugin.json'; From = '"Starter"'; To = '"starter"'; Problem = 'The name must have' }
        @{
            File = 'Plugin.json'; From = '"Starter"'; To = '"One two three four five"'
            Problem = 'one to four words'
        }
        @{ File = 'Plugin.json'; From = '"1.0.0"'; To = '"1.0"'; Problem = 'version must have three' }
        @{ File = 'Plugin.json'; From = 'minimumToolVersion'; To = 'other'; Problem = 'minimumToolVersion must' }
        @{ File = 'Plugin.json'; From = 'connectsTo'; To = 'other'; Problem = 'connectsTo is missing' }
        @{
            File = 'Plugin.json'; From = '"connectsTo": []'; To = '"connectsTo": ["https://example.com"]'
            Problem = "It doesn't name the address"
        }
        @{ File = 'Plugin.json'; From = 'Count the'; To = 'count the'; Problem = 'must start with a capital' }
        @{ File = 'README.md'; From = '## Who helps'; To = '## Help'; Problem = "'Who helps' is missing" }
        @{ File = 'CHANGELOG.md'; From = '1.0.0'; To = '0.9.0'; Problem = 'The first heading must be' }
        @{ File = 'CHANGELOG.md'; From = ', 2027-01-01'; To = ''; Problem = 'The first heading must be' }
        @{ File = 'Old.log'; From = ''; To = 'x'; Problem = "doesn't belong" }
        @{ File = 'Make-Thing.ps1'; From = ''; To = '# x'; Problem = 'The name must be Verb-Noun' }
        @{ File = 'Get-SampleResult.ps1'; From = ''; To = "`n# https://a.example/a"; Problem = "doesn't name a" }
        @{ File = 'Get-SampleResult.ps1'; From = ''; To = "`n# http://example.com/a"; Problem = 'not encrypted' }
        @{ File = 'Get-SampleResult.ps1'; From = ''; To = "`n# " + 'x' * 120; Problem = 'more than 120' }
        @{ File = 'Get-SampleResult.ps1'; From = ''; To = "`nfunction Get-Thing { 1 }"; Problem = 'has no help' }
        @{
            File = 'Get-SampleResult.ps1'; From = 'function Get-Answer'; To = 'function Write-PluginLog'
            Problem = 'is in the shared module'
        }
        @{ File = 'Get-SampleResult.ps1'; From = ''; To = "`nif ("; Problem = 'Missing' }
        @{ File = 'Get-SampleResult.ps1'; From = ''; To = "`ngci ."; Problem = 'PSAvoidUsingCmdletAliases' }
    ) {
        # The names of PSScriptAnalyzer's own rules start with PS.
        if ($Problem -clike 'PS*' -and -not (Get-Module -Name PSScriptAnalyzer -ListAvailable)) {
            Set-ItResult -Skipped -Because 'PSScriptAnalyzer is not installed on this PC'
            return
        }
        $folder = Copy-BrokenPlugin -File $File -From $From -To $To
        $found = @(Test-Plugin -Path $folder -TestFolder $PSScriptRoot -WarningAction SilentlyContinue)
        ($found | ForEach-Object { $_.Problem }) -join "`n" | Should -Match ([regex]::Escape($Problem))
    }

    It 'finds that the tests are missing' {
        $found = Test-Plugin -Path (Copy-BrokenPlugin) -TestFolder $TestDrive -WarningAction SilentlyContinue
        $found | ForEach-Object { $_.Problem } | Should -Be 'There are no tests.'
    }

    It 'accepts only the servers that connectsTo names' {
        $named = '"connectsTo": ["https://a.example"]'
        $folder = Copy-BrokenPlugin -File 'Plugin.json' -From '"connectsTo": []' -To $named
        $script = Join-Path $folder 'Get-SampleResult.ps1'
        Add-Content -LiteralPath $script -Value '# https://a.example/x https://b.example'
        $found = (Test-Plugin -Path $folder -WarningAction SilentlyContinue | ForEach-Object { $_.Problem }) -join "`n"
        $found | Should -Match "doesn't name b.example"
        $found | Should -Not -Match "connectsTo in Plugin.json doesn't name a.example"
    }

    It 'ends with <Code> for <Name>' -ForEach @(
        @{ Name = 'a good plugin'; File = ''; Code = 0 }, @{ Name = 'one with a problem'; File = 'Old.log'; Code = 1 }
        @{ Name = 'one that it can not read'; File = 'Plugin.json'; Code = 2 }
    ) {
        $folder = Copy-BrokenPlugin -File $File -To 'x'
        $null = & (Join-Path $script:Root 'tools\Test-Plugin.ps1') -Path $folder 2>&1 3>&1
        $LASTEXITCODE | Should -Be $Code
    }
}
