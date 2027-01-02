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
    It 'refuses a long package name with a shortcut on each own desktop' {
        $step = Join-Step -Kind Shortcut -When After -Rest '"name": "Sample", "target": "x.exe", "desktop": "EachUser"'
        $settings = '{ "schemaVersion": 1, "packageId": "", "actions": ["Install", "Uninstall"], "files": {}, ' +
        '"detection": { "file": "x.exe" }, "steps": [' + $step + '] }' | ConvertFrom-Json
        $settings.packageId = 'Sample.' + 'a' * 53
        Get-SettingProblem -Setting $settings | Should -BeNullOrEmpty
        $settings.packageId += 'a'
        Get-SettingProblem -Setting $settings | Should -BeLike '*60 characters*'
        $settings.steps[0].desktop = 'Everyone'
        Get-SettingProblem -Setting $settings | Should -BeNullOrEmpty
    }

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
        @{ Kind = 'Msi'; When = 'Main'; Rest = '"file": "a.msi", "installFolderProperty": "INSTALLDIR"' }
        @{ Kind = 'Exe'; When = 'Main'
            Rest = '"file": "a.exe", "arguments": { "Install": "" }, "installFolderArgument": "/D={path}", ' +
            '"successCodes": [0, 5], "uninstall": { "file": "x.exe", "arguments": "/S" }'
        }
        @{ Kind = 'Exe'; When = 'Main'
            Rest = '"file": "a.exe", "arguments": { "Install": "" }, ' +
            '"uninstall": { "namePattern": "^Sample", "highestVersion": "2.0" }'
        }
        @{ Kind = 'Script'; When = 'After'; Rest = '"file": "a.ps1", "runAs": "User"' }
        @{ Kind = 'Firewall'; When = 'After'
            Rest = '"rules": [{ "name": "a", "direction": "Inbound", "action": "Allow", "localPort": "80" }]'
        }
        @{ Kind = 'Firewall'; When = 'After'
            Rest = '"rules": [{ "name": "a", "direction": "Outbound", "action": "Block", "program": "a.exe" }]'
        }
        @{ Kind = 'Shortcut'; When = 'After'; Rest = '"name": "Sample App", "target": "x.exe"' }
        @{ Kind = 'Shortcut'; When = 'After'; Rest = '"name": "Sample App", "remove": true' }
        @{ Kind = 'Shortcut'; When = 'After'
            Rest = '"name": "Sample", "appName": "Sample App", "desktop": "EachUser", "removeInstallerShortcut": true'
        }
        @{ Kind = 'Shortcut'; When = 'After'; Rest = '"name": "Sample App", "target": "x.exe", "onRequest": true' }
        @{ Kind = 'RemoveOldVersions'; When = 'Before'; Rest = '"namePattern": "^Sample", "belowVersion": "2.0"' }
        @{ Kind = 'RemoveOldVersions'; When = 'Before'
            Rest = '"namePattern": "^Sample", "belowVersion": "2.0", "runAs": "User"'
        }
        @{ Kind = 'RemoveApp'; When = 'After'; Rest = '"namePattern": "^Sample Part$", "publisher": "Sample"' }
        @{ Kind = 'Copy'; When = 'Main'
            Rest = '"file": "a.exe", "folder": "%ProgramFiles%\\Sample App", "name": "Sample", "version": "2.0"'
        }
        @{ Kind = 'UserSetting'; When = 'After'
            Rest = '"name": "License", "key": "Software\\Sample", "valueName": "Accepted", "value": 1'
        }
    ) {
        Get-StepText -Json (Join-Step -Kind $Kind -When $When -Rest $Rest) | Should -BeNullOrEmpty
    }

    It 'refuses a <Kind> step, <Reason>: <Rest>' -ForEach @(
        @{ Kind = 'Other'; When = 'Main'; Reason = 'unknown kind of step*'; Rest = '"file": "a.msi"' }
        @{ Kind = 'Script'; When = 'Later'; Reason = 'when must be*'; Rest = '"file": "a.ps1"' }
        @{ Kind = 'Firewall'; When = 'Main'; Reason = "Firewall can't be a Main step"; Rest = '"rules": []' }
        @{ Kind = 'Script'; When = 'After'; Reason = '*file inside the Scripts folder'; Rest = '"file": "..\\a.ps1"' }
        @{ Kind = 'Script'; When = 'After'; Reason = '*file inside the Scripts folder'; Rest = '"file": " "' }
        @{ Kind = 'Script'; When = 'After'; Reason = 'runAs must be*'; Rest = '"file": "a.ps1", "runAs": "Someone"' }
        @{ Kind = 'Script'; When = 'After'; Reason = '*can have onRequest'
            Rest = '"file": "a.ps1", "onRequest": true'
        }
        @{ Kind = 'Shortcut'; When = 'After'; Reason = "*can't run as the signed-in user"
            Rest = '"name": "Sample App", "target": "x.exe", "runAs": "User"'
        }
        @{ Kind = 'RemoveOldVersions'; When = 'Before'; Reason = '*needs belowVersion'
            Rest = '"namePattern": "^Sample"'
        }
        @{ Kind = 'RemoveOldVersions'; When = 'Before'; Reason = '*needs a namePattern*'
            Rest = '"namePattern": ".*", "belowVersion": "2.0"'
        }
        @{ Kind = 'RemoveApp'; When = 'After'; Reason = '*needs a namePattern*'; Rest = '"namePattern": ".*"' }
        @{ Kind = 'RemoveApp'; When = 'After'; Reason = '*has no belowVersion*'
            Rest = '"namePattern": "^Sample Part$", "belowVersion": "2.0"'
        }
        @{ Kind = 'RemoveApp'; When = 'Main'; Reason = "RemoveApp can't be a Main step"
            Rest = '"namePattern": "^Sample Part$"'
        }
        # Neither fits every name, but each of them fits names that have nothing to do with the app.
        @{ Kind = 'RemoveOldVersions'; When = 'Before'; Reason = '*needs a namePattern*'
            Rest = '"namePattern": "a?$", "belowVersion": "2.0"'
        }
        @{ Kind = 'RemoveOldVersions'; When = 'Before'; Reason = '*needs a namePattern*'
            Rest = '"namePattern": "[a-z]", "belowVersion": "2.0"'
        }
        @{ Kind = 'RemoveOldVersions'; When = 'Before'; Reason = '*needs a namePattern*'
            Rest = '"namePattern": "^$", "belowVersion": "2.0"'
        }
    ) {
        Get-StepText -Json (Join-Step -Kind $Kind -When $When -Rest $Rest) | Should -BeLike $Reason
    }

    It 'refuses an MSI, <Reason>: <Rest>' -ForEach @(
        @{ Reason = '*inside the Files folder'; Rest = '"file": "..\\a.msi"' }
        @{ Reason = '*inside the Files folder'; Rest = '"file": "a.msi", "transforms": ["..\\a.mst"]' }
        @{ Reason = '*inside the Files folder'; Rest = '"file": "a.msi", "patches": ["C:\\a.msp"]' }
        @{ Reason = 'MSI property lang*'; Rest = '"file": "a.msi", "properties": { "lang": "1" }' }
        @{ Reason = 'installFolderProperty*'; Rest = '"file": "a.msi", "installFolderProperty": "My Folder"' }
        @{ Reason = 'uninstall needs a namePattern*'; Rest = '"file": "a.msi", "uninstall": { "namePattern": "" }' }
    ) {
        Get-StepText -Json (Join-Step -Kind Msi -When Main -Rest $Rest) | Should -BeLike $Reason
    }

    It 'refuses an EXE, <Reason>: <Rest>' -ForEach @(
        @{ Reason = '*needs a file*'; Rest = '"file": "..\\a.exe", "arguments": { "Install": "" }' }
        @{ Reason = '*needs arguments for Install'; Rest = '"file": "a.exe"' }
        @{ Reason = '*{path}'; Rest = '"file": "a.exe", "arguments": { "Install": "" }, "installFolderArgument": "/D"' }
        @{ Reason = 'successCodes must*'
            Rest = '"file": "a.exe", "arguments": { "Install": "" }, "successCodes": ["x"]'
        }
        @{ Reason = 'restartCodes must*'
            Rest = '"file": "a.exe", "arguments": { "Install": "" }, "restartCodes": ["x"]'
        }
    ) {
        Get-StepText -Json (Join-Step -Kind Exe -When Main -Rest $Rest) | Should -BeLike $Reason
    }

    It 'refuses an EXE without arguments for a repair' {
        $rest = '"file": "a.exe", "arguments": { "Install": "" }'
        Get-StepText -Json (Join-Step -Kind Exe -When Main -Rest $rest -Actions '"Install", "Repair"') |
            Should -BeLike '*needs arguments for Repair'
    }

    It 'refuses an uninstall of an EXE, <Reason>: <Uninstall>' -ForEach @(
        @{ Reason = '*needs one uninstall way*'; Uninstall = '{}' }
        @{ Reason = '*needs one uninstall way*'; Uninstall = '{ "path": "x.exe", "file": "x.exe", "arguments": "" }' }
        @{ Reason = 'namePattern is not valid*'; Uninstall = '{ "namePattern": ".*" }' }
        @{ Reason = 'namePattern is not valid*'; Uninstall = '{ "namePattern": "(" }' }
        @{ Reason = '*inside the Files folder'; Uninstall = '{ "file": "..\\x.exe", "arguments": "" }' }
        @{ Reason = 'uninstall needs arguments'; Uninstall = '{ "path": "x.exe" }' }
        @{ Reason = 'highestVersion*'; Uninstall = '{ "namePattern": "^Sample", "highestVersion": "new" }' }
    ) {
        $rest = '"file": "a.exe", "arguments": { "Install": "/S" }, "uninstall": ' + $Uninstall
        Get-StepText -Json (Join-Step -Kind Exe -When Main -Rest $rest) | Should -BeLike $Reason
    }

    It 'refuses firewall rules, <Reason>: <Rules>' -ForEach @(
        @{ Reason = 'a firewall step needs rules'; Rules = '' }
        @{ Reason = 'each firewall rule needs a name'; Rules = '{ "direction": "Inbound" }' }
        @{ Reason = "*can't contain |"; Rules = '{ "name": "a|b" }' }
        @{ Reason = '*the same name'; Rules = '{ "name": "a" }, { "name": "a" }' }
        @{ Reason = '*Inbound or Outbound'; Rules = '{ "name": "a", "direction": "Both" }' }
        @{ Reason = '*Allow or Block'; Rules = '{ "name": "a", "direction": "Inbound", "action": "Ask" }' }
        # It would open the whole PC.
        @{ Reason = '*a program, port or remote address'
            Rules = '{ "name": "a", "direction": "Inbound", "action": "Allow" }'
        }
    ) {
        Get-StepText -Json (Join-Step -Kind Firewall -When After -Rest "`"rules`": [$Rules]") | Should -BeLike $Reason
    }

    It 'refuses a shortcut, <Reason>: <Rest>' -ForEach @(
        @{ Reason = '*a valid name'; Rest = '"target": "x.exe"' }
        @{ Reason = '*a valid name'; Rest = '"name": "..\\a", "target": "x.exe"' }
        @{ Reason = '*either a target or an appName'; Rest = '"name": "Sample App"' }
        @{ Reason = '*either a target or an appName'; Rest = '"name": "Sample", "target": "x.exe", "appName": "x"' }
        @{ Reason = "*can't have a target*"; Rest = '"name": "Sample App", "remove": true, "target": "x.exe"' }
        @{ Reason = "*can't have a target*"; Rest = '"name": "Sample App", "remove": true, "appName": "x"' }
        @{ Reason = '*Everyone or EachUser'; Rest = '"name": "Sample App", "target": "x.exe", "desktop": "Mine"' }
        @{ Reason = '*both remove and onRequest'; Rest = '"name": "Sample App", "remove": true, "onRequest": true' }
    ) {
        Get-StepText -Json (Join-Step -Kind Shortcut -When After -Rest $Rest) | Should -BeLike $Reason
    }

    It 'refuses a shortcut on request that the uninstall would leave behind' {
        $rest = '"name": "Sample App", "target": "x.exe", "onRequest": true'
        Get-StepText -Json (Join-Step -Kind Shortcut -When After -Rest $rest -Actions '"Install"') |
            Should -BeLike '*must list Install and Uninstall'
    }

    It 'refuses to copy a program, <Reason>: <Rest>' -ForEach @(
        @{ When = 'After'; Reason = '*must be a Main step'; Rest = '"file": "a.exe"' }
        @{ When = 'Main'; Reason = '*inside the Files folder'; Rest = '"file": "..\\a.exe"' }
        @{ When = 'Main'; Reason = "*the program's name"; Rest = '"file": "a.exe", "folder": "%ProgramFiles%\\Sample"' }
        @{ When = 'Main'; Reason = "*the program's version"
            Rest = '"file": "a.exe", "folder": "%ProgramFiles%\\Sample", "name": "Sample"'
        }
    ) {
        Get-StepText -Json (Join-Step -Kind Copy -When $When -Rest $Rest) | Should -BeLike $Reason
    }

    It 'refuses to copy a program for the actions <Actions>' -ForEach @(
        @{ Reason = '*must list Install and Uninstall'; Actions = '"Install"' }
        @{ Reason = "*can't repair*"; Actions = '"Install", "Uninstall", "Repair"' }
    ) {
        $rest = '"file": "a.exe", "folder": "%ProgramFiles%\\Sample", "name": "Sample", "version": "2.0"'
        Get-StepText -Json (Join-Step -Kind Copy -When Main -Rest $rest -Actions $Actions) | Should -BeLike $Reason
    }

    It 'refuses a value for every user, <Reason>: <Rest>' -ForEach @(
        @{ Reason = '*needs a name'; Rest = '"key": "Software\\Sample"' }
        @{ Reason = '*starts with Software\'; Rest = '"name": "a", "key": "Software\\Sample\" & x"' }
        @{ Reason = '*starts with Software\'; Rest = '"name": "a", "key": "System\\Sample"' }
        @{ Reason = '*needs a valueName'; Rest = '"name": "a", "key": "Software\\Sample", "valueName": "a & b"' }
        @{ Reason = '*160 characters*'
            Rest = '"name": "a", "key": "Software\\{0}", "valueName": "Accepted"' -f ('a' * 150)
        }
        @{ Reason = '*a whole number*'
            Rest = '"name": "a", "key": "Software\\Sample", "valueName": "Accepted", "value": "yes"'
        }
        @{ Reason = '*a whole number*'
            Rest = '"name": "a", "key": "Software\\Sample", "valueName": "Accepted", "value": -1'
        }
    ) {
        Get-StepText -Json (Join-Step -Kind UserSetting -When After -Rest $Rest) | Should -BeLike $Reason
    }

    It 'refuses a step without <Reason>' -ForEach @(
        @{ Reason = 'each step must list Install, Uninstall or Repair'; Actions = ''; Minutes = 5 }
        @{ Reason = 'each step must list Install, Uninstall or Repair'; Actions = '"Install", "Detect"'; Minutes = 5 }
        @{ Reason = 'timeoutMinutes must be from 1 to 1440'; Actions = '"Install"'; Minutes = 0 }
        @{ Reason = 'timeoutMinutes must be from 1 to 1440'; Actions = '"Install"'; Minutes = 1441 }
    ) {
        $step = '{ "kind": "Script", "when": "After", "file": "a.ps1", '
        $step += '"actions": [' + $Actions + '], "timeoutMinutes": ' + $Minutes + ' }'
        Get-StepText -Json $step | Should -Be $Reason
    }

    It 'refuses settings, <Reason>: <Change>' -ForEach @(
        @{ Reason = 'schemaVersion must be 1'; Change = @{ schemaVersion = 2 } }
        @{ Reason = 'packageId must look like*'; Change = @{ packageId = 'Sample' } }
        @{ Reason = 'packageId must look like*'; Change = @{ packageId = 'Sample.App\..' } }
        @{ Reason = 'actions must list*'; Change = @{ actions = @('Remove') } }
        @{ Reason = 'actions must list*'; Change = @{ actions = @() } }
        @{ Reason = 'the files list is missing'; Change = @{ files = $null } }
        @{ Reason = 'detection is missing'; Change = @{ detection = $null } }
    ) {
        $settings = @{
            schemaVersion = 1; packageId = 'Sample.App'; actions = @('Install'); files = @{}; steps = @()
            detection = @{ file = 'x' }
        }
        foreach ($name in $Change.Keys) { $settings[$name] = $Change[$name] }
        Get-SettingProblem -Setting ($settings | ConvertTo-Json -Depth 4 | ConvertFrom-Json) | Should -BeLike $Reason
    }

    It 'refuses to copy a program to <Folder>' -ForEach @(
        @{ Folder = '%ProgramFiles%' }, @{ Folder = '%ProgramFiles%\\' }, @{ Folder = 'C:\\Tools' }
        @{ Folder = '%ProgramFiles%\\..\\Windows' }, @{ Folder = '%ProgramFiles%\\a\\..\\..\\Windows' }
        @{ Folder = '%ProgramFiles%\\%TEMP%' }, @{ Folder = '%ProgramFiles%\\a ' }, @{ Folder = '%SystemRoot%\\a' }
    ) {
        $rest = '"file": "a.exe", "folder": "' + $Folder + '", "name": "Sample", "version": "2.0"'
        Get-StepText -Json (Join-Step -Kind 'Copy' -When 'Main' -Rest $rest) | Should -BeLike '*needs a folder*'
    }

    It 'accepts the detection rule <Rule>' -ForEach @(
        @{ Rule = '{ "file": "x", "minimumVersion": "1.0" }' }
        @{ Rule = '{ "registryKey": "HKLM\\x" }' }
        @{ Rule = '{ "registryKey": "HKCU\\x", "valueName": "Version", "minimumVersion": "1.0" }' }
        @{ Rule = '{ "productCode": "{00000000-0000-0000-0000-000000000000}" }' }
        @{ Rule = '{ "namePattern": "^Sample App$", "minimumVersion": "1.0" }' }
        @{ Rule = '{ "provisionedApp": "Sample.App", "minimumVersion": "1.0" }' }
        @{ Rule = '{ "script": "Test-It.ps1" }' }
    ) {
        $text = '{ "schemaVersion": 1, "packageId": "Sample.App", "actions": ["Install"], "files": {}, "detection": '
        Get-SettingProblem -Setting ("$text $Rule, `"steps`": [] }" | ConvertFrom-Json) | Should -BeNullOrEmpty
    }

    It 'refuses a detection rule, <Reason>: <Rule>' -ForEach @(
        @{ Reason = '*needs one of*'; Rule = '{ "minimumVersion": "1.0" }' }
        @{ Reason = '*needs one of*'; Rule = '{ "file": "x", "script": "y" }' }
        @{ Reason = '*namePattern in detection*'; Rule = '{ "namePattern": ".*" }' }
        @{ Reason = '*start with HKLM or HKCU'; Rule = '{ "registryKey": "HKCR\\x" }' }
        @{ Reason = '*needs valueName*'; Rule = '{ "registryKey": "HKLM\\x", "minimumVersion": "1.0" }' }
        @{ Reason = '*needs valueName*'; Rule = '{ "registryKey": "HKLM\\x", "equals": "" }' }
        @{ Reason = 'productCode*'; Rule = '{ "productCode": "x" }' }
        @{ Reason = 'provisionedApp must be*'; Rule = '{ "provisionedApp": "Sample App*" }' }
        @{ Reason = 'minimumVersion*'; Rule = '{ "file": "x", "minimumVersion": "new" }' }
        @{ Reason = '*inside the Scripts folder'; Rule = '{ "script": "..\\y.ps1" }' }
        @{ Reason = '*checks the version itself'; Rule = '{ "script": "y.ps1", "minimumVersion": "1.0" }' }
        # The second rule counts too.
        @{ Reason = 'productCode*'; Rule = '[{ "file": "x" }, { "productCode": "x" }]' }
    ) {
        $text = '{ "schemaVersion": 1, "packageId": "Sample.App", "actions": ["Install"], "files": {}, "detection": '
        Get-SettingProblem -Setting ("$text $Rule, `"steps`": [] }" | ConvertFrom-Json) | Should -BeLike $Reason
    }

    It 'checks skipInstallFrom: <Version>' -ForEach @(
        @{ Version = '1.2.3'; IsFine = $true }, @{ Version = '8'; IsFine = $true }
        @{ Version = 'newest'; IsFine = $false }, @{ Version = ''; IsFine = $false }
    ) {
        $text = '{ "schemaVersion": 1, "packageId": "Sample.App", "actions": ["Install"], "files": {}, "steps": [], '
        $text += '"detection": { "file": "x" }, "skipInstallFrom": "' + $Version + '" }'
        $problem = Get-SettingProblem -Setting ($text | ConvertFrom-Json)
        if ($IsFine) { $problem | Should -BeNullOrEmpty } else { $problem | Should -BeLike 'skipInstallFrom*' }
    }

    It 'checks refuseWhenOpen: <Names>' -ForEach @(
        @{ Names = '["chrome", "Sample App"]'; IsFine = $true }, @{ Names = '"chrome"'; IsFine = $true }
        @{ Names = '["C:\\\\chrome"]'; IsFine = $false }, @{ Names = '["chr*"]'; IsFine = $false }
        @{ Names = '[" "]'; IsFine = $false }, @{ Names = '[5]'; IsFine = $false }
    ) {
        $text = '{ "schemaVersion": 1, "packageId": "Sample.App", "actions": ["Install"], "files": {}, "steps": [], '
        $text += '"detection": { "file": "x" }, "refuseWhenOpen": ' + $Names + ' }'
        $problem = Get-SettingProblem -Setting ($text | ConvertFrom-Json)
        if ($IsFine) { $problem | Should -BeNullOrEmpty } else { $problem | Should -BeLike 'refuseWhenOpen*' }
    }

    It 'checks when an install may begin: <Text>' -ForEach @(
        @{ Text = '"refuseWhenAppOpen": "^Sample App( |$)"'; Reason = '' }
        @{ Text = '"refuseWhenAppOpen": ".*"'; Reason = 'refuseWhenAppOpen*' }
        @{ Text = '"refuseWhenAppOpen": ""'; Reason = 'refuseWhenAppOpen*' }
        @{ Text = '"wait": { "minutes": 0, "busy": ["Presentation", "Microphone", "Battery"] }'; Reason = '' }
        @{ Text = '"wait": { "minutes": 1380 }'; Reason = '' }
        @{ Text = '"wait": { "minutes": 1381 }'; Reason = 'minutes in wait*' }
        @{ Text = '"wait": { "minutes": -1 }'; Reason = 'minutes in wait*' }
        @{ Text = '"wait": { "busy": ["Battery"] }'; Reason = 'minutes in wait*' }
        @{ Text = '"wait": { "minutes": 5, "busy": ["Music"] }'; Reason = 'busy in wait*' }
        @{ Text = '"checks": { "freeSpaceMB": 1, "pendingRestart": "Stop" }'; Reason = '' }
        @{ Text = '"checks": { "freeSpaceMB": 0 }'; Reason = 'freeSpaceMB*' }
        @{ Text = '"checks": { "pendingRestart": "Ask" }'; Reason = 'pendingRestart*' }
        @{ Text = '"checks": { "openFolder": "Protect" }'; Reason = '' }
        @{ Text = '"checks": { "openFolder": "stop" }'; Reason = 'openFolder*' }
    ) {
        $start = '{ "schemaVersion": 1, "packageId": "Sample.App", "actions": ["Install"], "files": {}, "steps": [], '
        $problem = Get-SettingProblem -Setting ("$start `"detection`": { `"file`": `"x`" }, $Text }" | ConvertFrom-Json)
        "$problem" | Should -BeLike $Reason
    }

    It 'checks a step that turns an updater off: <Mode> <Key> <Name> <Value>' -ForEach @(
        @{ Mode = 'TurnOff'; Key = 'SOFTWARE\\Policies\\Sample'; Name = 'Update{1}'; Value = '0'; Reason = '' }
        @{ Mode = 'Check'; Key = 'SOFTWARE\\Policies\\Sample'; Name = 'Update'; Value = '"off"'; Reason = '' }
        @{ Mode = 'Ask'; Key = 'SOFTWARE\\Policies\\Sample'; Name = 'Update'; Value = '0'; Reason = 'mode*' }
        @{ Mode = 'Check'; Key = 'SOFTWARE\\Policies'; Name = 'Update'; Value = '0'; Reason = '*needs a key*' }
        @{ Mode = 'Check'; Key = 'SYSTEM\\A\\B'; Name = 'Update'; Value = '0'; Reason = '*needs a key*' }
        @{
            Mode = 'Check'; Key = 'SOFTWARE\\Microsoft\\Windows NT\\A'; Name = 'Update'; Value = '0'
            Reason = '*needs a key*'
        }
        @{ Mode = 'Check'; Key = 'SOFTWARE\\A\\B'; Name = 'Up|date'; Value = '0'; Reason = '*needs a name' }
        @{ Mode = 'Check'; Key = 'SOFTWARE\\A\\B'; Name = 'Update'; Value = '-1'; Reason = 'the value*' }
        @{ Mode = 'Check'; Key = 'SOFTWARE\\A\\B'; Name = 'Update'; Value = 'true'; Reason = 'the value*' }
    ) {
        $values = "[{ `"key`": `"$Key`", `"name`": `"$Name`", `"value`": $Value }]"
        $rest = "`"name`": `"Sample`", `"mode`": `"$Mode`", `"values`": $values"
        "$(Get-StepText -Json (Join-Step -Kind Updater -When After -Rest $rest))" | Should -BeLike $Reason
    }

    It 'refuses to remove <File> after a run, <Reason>' -ForEach @(
        @{ Reason = '*in Files or Scripts'; File = 'Package.json'; NeededFor = '"Install"' }
        @{ Reason = '*inside the package'; File = '..\\x'; NeededFor = '"Install"' }
        @{ Reason = '*in Files or Scripts'; File = 'Modules\\Packaging.Logging.psm1'; NeededFor = '"Install"' }
        @{ Reason = '*which actions need the file'; File = 'Files\\x'; NeededFor = '"Never"' }
    ) {
        $text = '{ "schemaVersion": 1, "packageId": "Sample.App", "actions": ["Install"], "files": {}, "steps": [], '
        $text += '"detection": { "file": "x" }, '
        $text += '"removeAfterRun": [{ "file": "' + $File + '", "neededFor": [' + $NeededFor + '] }] }'
        Get-SettingProblem -Setting ($text | ConvertFrom-Json) | Should -BeLike $Reason
    }
}

Describe 'Get-StepFile' {
    It 'names the files that <Action> of <Step> uses' -ForEach @(
        @{ Action = 'Install'
            Step = '{ "kind": "Msi", "file": "a.msi", "transforms": ["a.mst"], "patches": ["a.msp"] }'
            Files = 'Files\a.msi', 'Files\a.mst', 'Files\a.msp'
        }
        @{ Action = 'Repair'; Step = '{ "kind": "Msi", "file": "a.msi", "transforms": ["a.mst"] }'
            Files = 'Files\a.msi'
        }
        @{ Action = 'Uninstall'; Step = '{ "kind": "Msi", "file": "a.msi" }'; Files = 'Files\a.msi' }
        @{ Action = 'Uninstall'; Step = '{ "kind": "Exe", "file": "a.exe", "uninstall": { "namePattern": "^S" } }'
            Files = @()
        }
        @{ Action = 'Uninstall'; Step = '{ "kind": "Exe", "file": "a.exe", "uninstall": { "file": "b.exe" } }'
            Files = 'Files\b.exe'
        }
        @{ Action = 'Install'; Step = '{ "kind": "Exe", "file": "a.exe", "uninstall": { "file": "b.exe" } }'
            Files = 'Files\a.exe'
        }
        @{ Action = 'Install'; Step = '{ "kind": "Copy", "file": "a.exe" }'; Files = 'Files\a.exe' }
        @{ Action = 'Uninstall'; Step = '{ "kind": "Copy", "file": "a.exe" }'; Files = @() }
        @{ Action = 'Uninstall'; Step = '{ "kind": "Script", "file": "a.ps1" }'; Files = 'Scripts\a.ps1' }
        @{ Action = 'Install'; Step = '{ "kind": "Firewall", "rules": [] }'; Files = @() }
    ) {
        @(Get-StepFile -Step ($Step | ConvertFrom-Json) -Action $Action) -join ', ' | Should -Be ($Files -join ', ')
    }
}

Describe 'Get-NeededModule' {
    It 'names only what the steps use' {
        $settings = '{ "steps": [{ "kind": "Msi" }, { "kind": "Exe" }, { "kind": "Firewall" }] }' | ConvertFrom-Json
        Get-NeededModule -Setting $settings | Should -Be 'Packaging.Installer'
    }

    It 'adds two modules for a step that removes another app' {
        $settings = '{ "steps": [{ "kind": "RemoveApp" }] }' | ConvertFrom-Json
        Get-NeededModule -Setting $settings | Should -Be 'Packaging.Installer', 'Packaging.UserApp'
    }

    It 'adds the module for own desktops only when a step uses them' {
        $settings = '{ "steps": [{ "kind": "Shortcut", "desktop": "EachUser" }] }' | ConvertFrom-Json
        Get-NeededModule -Setting $settings | Should -Be 'Packaging.Shortcut', 'Packaging.UserShortcut'
        $settings.steps[0].desktop = 'Everyone'
        Get-NeededModule -Setting $settings | Should -Be 'Packaging.Shortcut'
    }

    It 'adds the module with the checks for <Text>' -ForEach @(
        @{ Text = '"refuseWhenAppOpen": "^Sample"'; IsNeeded = $true }
        @{ Text = '"wait": { "minutes": 5, "busy": ["Battery"] }'; IsNeeded = $true }
        @{ Text = '"checks": { "freeSpaceMB": 5 }'; IsNeeded = $true }
        @{ Text = '"wait": { "minutes": 5 }, "refuseWhenOpen": ["sample"]'; IsNeeded = $false }
    ) {
        $settings = "{ `"steps`": [{ `"kind`": `"Firewall`" }], $Text }" | ConvertFrom-Json
        @(Get-NeededModule -Setting $settings) -contains 'Packaging.Ready' | Should -Be $IsNeeded
    }

    It 'adds the module that looks for a presentation only when the package asks for it' {
        $settings = '{ "steps": [], "wait": { "busy": ["Battery", "Presentation"] } }' | ConvertFrom-Json
        Get-NeededModule -Setting $settings | Should -Be 'Packaging.Presentation', 'Packaging.Ready'
        $settings.wait.busy = @('Battery')
        Get-NeededModule -Setting $settings | Should -Be 'Packaging.Ready'
    }
}
