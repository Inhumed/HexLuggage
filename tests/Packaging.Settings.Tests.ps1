#Requires -Version 5.1
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0'; MaximumVersion = '5.99.99' }
<#
.SYNOPSIS
    Pester 5 tests for the checks on Package.json.
#>

BeforeAll {
    Get-Module -Name 'Packaging.*' | Remove-Module
    Import-Module -Name (Join-Path $PSScriptRoot '..\src\Package\Modules\Packaging.Settings.psm1') -Force

    function Get-StepText {
        # Returns the problem for a package with one step, written as JSON.
        param([string]$Json)
        $text = '{ "schemaVersion": 1, "packageId": "Sample.App", "actions": ["Install"], "files": {}, '
        $text += '"detection": { "file": "x.exe" }, "steps": [' + $Json + '] }'
        Get-SettingProblem -Setting ($text | ConvertFrom-Json)
    }

    function Join-Step {
        param([string]$Kind, [string]$When, [string]$Rest, [string]$Actions = '"Install", "Uninstall"')
        "{ `"kind`": `"$Kind`", `"when`": `"$When`", `"actions`": [$Actions], `"timeoutMinutes`": 5, $Rest }"
    }
}

AfterAll {
    Get-Module -Name 'Packaging.*' | Remove-Module
}

Describe 'Get-SettingProblem' {
    It 'accepts a <Kind> step: <Rest>' -ForEach @(
        @{ Kind = 'Msi'; When = 'Main'
            Rest = '"file": "a.msi", "transforms": ["a.mst"], "properties": { "LANG": "1" }'
        }
        @{ Kind = 'Msi'; When = 'Main'; Rest = '"file": "a.msi", "uninstall": { "namePattern": "^Sample App$" }' }
        @{ Kind = 'Exe'; When = 'Main'
            Rest = '"file": "a.exe", "arguments": { "Install": "" }, "uninstall": { "namePattern": "^Sample \\d+$" }'
        }
        @{ Kind = 'Exe'; When = 'Before'
            Rest = '"file": "a.exe", "arguments": { "Install": "" }, "uninstall": { "path": "x", "arguments": "" }'
        }
        @{ Kind = 'Script'; When = 'After'; Rest = '"file": "a.ps1", "runAs": "User"' }
        @{ Kind = 'Firewall'; When = 'After'
            Rest = '"rules": [{ "name": "a", "direction": "Inbound", "action": "Allow", "localPort": "80" }]'
        }
        @{ Kind = 'Shortcut'; When = 'After'; Rest = '"name": "Sample App", "target": "x.exe"' }
        @{ Kind = 'Shortcut'; When = 'After'; Rest = '"name": "Sample App", "remove": true' }
        @{ Kind = 'RemoveOldVersions'; When = 'Before'; Rest = '"namePattern": "^Sample", "belowVersion": "2.0"' }
    ) {
        Get-StepText -Json (Join-Step -Kind $Kind -When $When -Rest $Rest) | Should -BeNullOrEmpty
    }

    It 'refuses a <Kind> step: <Rest>' -ForEach @(
        @{ Kind = 'Other'; When = 'Main'; Rest = '"file": "a.msi"' }
        @{ Kind = 'Firewall'; When = 'Main'; Rest = '"rules": []' }
        @{ Kind = 'Msi'; When = 'Main'; Rest = '"file": "a.msi", "transforms": ["..\\a.mst"]' }
        @{ Kind = 'Msi'; When = 'Main'; Rest = '"file": "a.msi", "properties": { "lang": "1" }' }
        @{ Kind = 'Msi'; When = 'Main'; Rest = '"file": "a.msi", "uninstall": { "namePattern": "" }' }
        @{ Kind = 'Exe'; When = 'Main'; Rest = '"file": "a.exe", "arguments": { "Install": "/S" }' }
        @{ Kind = 'Exe'; When = 'Main'; Rest = '"file": "a.exe", "uninstall": { "namePattern": "^Sample" }' }
        @{ Kind = 'Exe'; When = 'Main'
            Rest = '"file": "a.exe", "arguments": { "Install": "/S" }, "uninstall": { "namePattern": ".*" }'
        }
        @{ Kind = 'Exe'; When = 'Main'
            Rest = '"file": "a.exe", "arguments": { "Install": "/S" }, "uninstall": { "namePattern": "(" }'
        }
        @{ Kind = 'Exe'; When = 'Main'
            Rest = '"file": "a.exe", "arguments": { "Install": "" }, "uninstall": { "path": "x.exe" }'
        }
        @{ Kind = 'Script'; When = 'After'; Rest = '"file": "a.ps1", "runAs": "Someone"' }
        @{ Kind = 'Firewall'; When = 'After'
            Rest = '"rules": [{ "name": "a", "direction": "Inbound", "action": "Allow" }]'
        }
        @{ Kind = 'Shortcut'; When = 'After'; Rest = '"name": "..\\a", "target": "x.exe"' }
        @{ Kind = 'Shortcut'; When = 'After'; Rest = '"name": "Sample App"' }
        @{ Kind = 'RemoveOldVersions'; When = 'Before'; Rest = '"namePattern": "^Sample"' }
    ) {
        Get-StepText -Json (Join-Step -Kind $Kind -When $When -Rest $Rest) | Should -Not -BeNullOrEmpty
    }

    It 'refuses the detection rule <Rule>' -ForEach @(
        @{ Rule = '{}' }
        @{ Rule = '{ "file": "x", "script": "y" }' }
        @{ Rule = '{ "registryKey": "HKCR\\x" }' }
        @{ Rule = '{ "registryKey": "HKLM\\x", "minimumVersion": "1.0" }' }
        @{ Rule = '{ "productCode": "x" }' }
        @{ Rule = '{ "file": "x", "minimumVersion": "new" }' }
    ) {
        $text = '{ "schemaVersion": 1, "packageId": "Sample.App", "actions": ["Install"], "files": {}, "detection": '
        Get-SettingProblem -Setting ("$text $Rule, `"steps`": [] }" | ConvertFrom-Json) | Should -Not -BeNullOrEmpty
    }

    It 'refuses to remove <File> after a run' -ForEach @(
        @{ File = 'Package.json' }, @{ File = '..\\x' }, @{ File = 'Modules\\Packaging.Logging.psm1' }
    ) {
        $text = '{ "schemaVersion": 1, "packageId": "Sample.App", "actions": ["Install"], "files": {}, "steps": [], '
        $text += '"detection": { "file": "x" }, '
        $text += '"removeAfterRun": [{ "file": "' + $File + '", "neededFor": ["Install"] }] }'
        Get-SettingProblem -Setting ($text | ConvertFrom-Json) | Should -Not -BeNullOrEmpty
    }
}

Describe 'Get-NeededModule' {
    It 'names only what the steps use' {
        $settings = '{ "steps": [{ "kind": "Msi" }, { "kind": "Exe" }, { "kind": "Firewall" }] }' | ConvertFrom-Json
        Get-NeededModule -Setting $settings | Should -Be 'Packaging.Firewall', 'Packaging.Installer'
    }
}
