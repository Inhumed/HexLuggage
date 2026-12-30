#Requires -Version 5.1
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0'; MaximumVersion = '5.99.99' }
<#
.SYNOPSIS
    Pester 5 tests for the package wrapper. Nothing is installed: every installer call is mocked.
#>

BeforeAll {
    $script:SourceFolder = Join-Path -Path $PSScriptRoot -ChildPath '..\src\Package'
    . (Join-Path -Path $script:SourceFolder -ChildPath 'Invoke-Package.ps1')

    function Get-SampleSetting {
        [PSCustomObject]@{
            schemaVersion = 1
            packageId = 'Sample.App'
            actions = @('Install', 'Uninstall')
            detection = [PSCustomObject]@{ file = $script:DetectionFile }
            steps = @([PSCustomObject]@{
                    kind = 'Msi'; when = 'Main'; actions = @('Install', 'Uninstall')
                    file = 'sample.msi'; timeoutMinutes = 5
                })
            files = [PSCustomObject]@{ 'Files\sample.msi' = $script:MsiHash }
        }
    }

    function Save-Setting {
        param([object]$Setting)
        $Setting | ConvertTo-Json -Depth 6 |
            Set-Content -LiteralPath (Join-Path $script:PackageFolder 'Package.json') -Encoding UTF8
    }

    function Invoke-Sample {
        param(
            [string]$Action = 'Install', [switch]$Execute, [string[]]$UnknownArgument,
            [string]$InstallPath = '', [string]$InstallerArguments = ''
        )
        $runArguments = @{
            PackageFolder = $script:PackageFolder; Action = $Action; Execute = $Execute
            LogRoot = $script:LogRoot; UnknownArgument = $UnknownArgument
            InstallPath = $InstallPath; InstallerArguments = $InstallerArguments
        }
        Invoke-PackageRun @runArguments 6>$null 3>$null
    }

    function Get-SampleLog {
        $logs = Get-ChildItem -Path (Join-Path $script:LogRoot 'Sample.App') -Filter '*.log'
        Get-Content -LiteralPath $logs[0].FullName -Encoding UTF8
    }
}

AfterAll {
    # Each test loads its own copy of the modules. A leftover copy would confuse the mocks in other test files.
    Get-Module -Name 'Packaging.*' | Remove-Module
}

Describe 'Invoke-PackageRun' {
    BeforeEach {
        $root = Join-Path -Path (Get-Item -Path 'TestDrive:\').FullName -ChildPath ([guid]::NewGuid().ToString())
        $script:PackageFolder = Join-Path -Path $root -ChildPath 'Sample.App'
        $script:LogRoot = Join-Path -Path $root -ChildPath 'Logs'
        $script:DetectionFile = Join-Path -Path $root -ChildPath 'app\sample.exe'
        $null = New-Item -Path (Join-Path $script:PackageFolder 'Files') -ItemType Directory -Force
        $null = New-Item -Path (Split-Path $script:DetectionFile) -ItemType Directory -Force
        Copy-Item -LiteralPath (Join-Path $script:SourceFolder 'Modules') -Destination $script:PackageFolder -Recurse
        $msiPath = Join-Path $script:PackageFolder 'Files\sample.msi'
        Set-Content -LiteralPath $msiPath -Value 'not a real installer' -Encoding ASCII
        $script:MsiHash = (Get-FileHash -LiteralPath $msiPath).Hash
        Save-Setting -Setting (Get-SampleSetting)

        $script:DetectionWaitSeconds = 0
        $script:RemovalWaitSeconds = 0
        $script:InstallerCode = 0
        $script:InstallerTimedOut = $false
        # The app that the fake installer leaves behind: Appears, Disappears or Nothing.
        $script:InstallerEffect = 'Appears'
        Mock Test-Administrator { $true }
        # The wrapper loads the modules itself, so load them first and let the mock stand in for the reload.
        $modules = Get-ChildItem (Join-Path $script:SourceFolder 'Modules') | ForEach-Object { $_.BaseName }
        Import-PackagingModule -PackageFolder $script:PackageFolder -Name $modules
        Mock Import-PackagingModule { }
        Mock Invoke-TimedProcess {
            if ($script:InstallerEffect -eq 'Appears') { Set-Content -LiteralPath $script:DetectionFile -Value 'app' }
            if ($script:InstallerEffect -eq 'Disappears') { Remove-Item -LiteralPath $script:DetectionFile }
            [PSCustomObject]@{
                ExitCode = $script:InstallerCode; TimedOut = $script:InstallerTimedOut; StillWorking = $false
            }
        }
    }

    Context 'Install' {
        It 'returns 0 and runs msiexec silently without a restart' {
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Invoke-TimedProcess -Times 1 -Exactly -ParameterFilter {
                $FilePath -like '*msiexec.exe' -and $TimeoutSeconds -eq 300 -and
                $Arguments -like '/i "*sample.msi" /qn /norestart /l`*v "*-msi.log"'
            }
        }

        It 'passes a restart code on' -ForEach @(@{ Code = 3010 }, @{ Code = 1641 }) {
            $script:InstallerCode = $Code
            Invoke-Sample -Execute | Should -Be $Code
        }

        It 'passes a failure code on and names the failed step' -ForEach @(@{ Code = 1603 }, @{ Code = 1618 }) {
            $script:InstallerCode = $Code
            $script:InstallerEffect = 'Nothing'
            Invoke-Sample -Execute | Should -Be $Code
            (Get-SampleLog)[-1] | Should -BeLike "*Failed, exit code $Code*failed 1 (Msi sample.msi)*"
        }

        It 'returns 70025 when the installer succeeds but the app is not there' {
            $script:InstallerEffect = 'Nothing'
            Invoke-Sample -Execute | Should -Be 70025
        }

        It 'keeps the restart code when detection only works after the restart' {
            $script:InstallerCode = 3010
            $script:InstallerEffect = 'Nothing'
            Invoke-Sample -Execute | Should -Be 3010
        }

        It 'returns 70023 when the time limit passes' {
            $script:InstallerTimedOut = $true
            Invoke-Sample -Execute | Should -Be 70023
        }
    }

    Context 'Dry run' {
        It 'returns 70024 and only logs what it would do' -ForEach @(@{ Name = 'Install' }, @{ Name = 'Uninstall' }) {
            Invoke-Sample -Action $Name | Should -Be 70024
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
            (Get-SampleLog) -match 'Would run: ' | Should -Not -BeNullOrEmpty
        }

        It 'works without administrator rights' {
            Mock Test-Administrator { $false }
            Invoke-Sample | Should -Be 70024
        }
    }

    Context 'Uninstall' {
        It 'returns 0 when the app is gone' {
            Set-Content -LiteralPath $script:DetectionFile -Value 'app'
            $script:InstallerEffect = 'Disappears'
            Invoke-Sample -Action Uninstall -Execute | Should -Be 0
        }

        It 'returns 70025 when the app is still there' {
            Set-Content -LiteralPath $script:DetectionFile -Value 'app'
            $script:InstallerEffect = 'Nothing'
            Invoke-Sample -Action Uninstall -Execute | Should -Be 70025
        }

        It 'returns 0 when there was nothing to remove' {
            $script:InstallerCode = 1605
            $script:InstallerEffect = 'Nothing'
            Invoke-Sample -Action Uninstall -Execute | Should -Be 0
        }

        It 'returns 1605 when another version of the app is installed' {
            Set-Content -LiteralPath $script:DetectionFile -Value 'app'
            $script:InstallerCode = 1605
            $script:InstallerEffect = 'Nothing'
            Invoke-Sample -Action Uninstall -Execute | Should -Be 1605
        }
    }

    Context 'Detect' {
        It 'returns 0 when the app is there and writes no log file' {
            Set-Content -LiteralPath $script:DetectionFile -Value 'app'
            Invoke-Sample -Action Detect | Should -Be 0
            Test-Path -LiteralPath $script:LogRoot | Should -BeFalse
        }

        It 'returns 1 when the app is not there' {
            Invoke-Sample -Action Detect | Should -Be 1
        }
    }

    Context 'Refusals' {
        It 'returns 70003 for a wrong or missing action' -ForEach @(@{ Name = 'Remove' }, @{ Name = '' }) {
            Invoke-Sample -Action $Name | Should -Be 70003
        }

        It 'returns 70003 for an unknown argument' {
            Invoke-Sample -UnknownArgument '-Excute' | Should -Be 70003
        }

        It 'returns 70005 for a real run without administrator rights' {
            Mock Test-Administrator { $false }
            Invoke-Sample -Execute | Should -Be 70005
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
        }

        It 'returns 70014 for an action the package does not allow' {
            $settings = Get-SampleSetting
            $settings.actions = @('Install')
            Save-Setting -Setting $settings
            Invoke-Sample -Action Uninstall -Execute | Should -Be 70014
        }

        It 'returns 70010 when a package file changed' {
            Add-Content -LiteralPath (Join-Path $script:PackageFolder 'Files\sample.msi') -Value 'x'
            Invoke-Sample -Execute | Should -Be 70010
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
        }

        It 'returns 70010 when a package file is missing' {
            Remove-Item -LiteralPath (Join-Path $script:PackageFolder 'Files\sample.msi')
            Invoke-Sample -Execute | Should -Be 70010
        }

        It 'returns 70010 when the installer has no hash' {
            $settings = Get-SampleSetting
            $settings.files = [PSCustomObject]@{}
            Save-Setting -Setting $settings
            Invoke-Sample -Execute | Should -Be 70010
        }

        It 'returns 70010 when a module is missing' {
            Remove-Item -LiteralPath (Join-Path $script:PackageFolder 'Modules\Packaging.Logging.psm1')
            Mock Import-PackagingModule { throw (Get-PackageError -ExitCode 70010 -Message 'Module missing') }
            Invoke-Sample -Execute | Should -Be 70010
        }

        It 'returns 70007 when another process holds the lock' {
            Mock Enter-PackageLock { throw (Get-PackageError -ExitCode 70007 -Message 'In progress') }
            Invoke-Sample -Execute | Should -Be 70007
        }

        It 'returns 70099 for an error nobody expected' {
            Mock Invoke-TimedProcess { throw 'Something odd' }
            Invoke-Sample -Execute | Should -Be 70099
        }
    }

    Context 'Package.json' {
        It 'returns 70001 when it is not JSON' {
            Set-Content -LiteralPath (Join-Path $script:PackageFolder 'Package.json') -Value '{ broken'
            Invoke-Sample | Should -Be 70001
        }

        It 'returns 70001 when <Name> is wrong' -ForEach @(
            @{ Name = 'schemaVersion'; Value = 2 }
            @{ Name = 'packageId'; Value = 'Sample App' }
            @{ Name = 'packageId'; Value = 'Sample.App_bmc' }
            @{ Name = 'actions'; Value = @() }
            @{ Name = 'actions'; Value = @('Install', 'Format') }
            @{ Name = 'detection'; Value = $null }
            @{ Name = 'files'; Value = $null }
            @{ Name = 'steps'; Value = @() }
        ) {
            $settings = Get-SampleSetting
            $settings.$Name = $Value
            Save-Setting -Setting $settings
            Invoke-Sample | Should -Be 70001
        }

        It 'returns 70001 when a step has a wrong <Name>' -ForEach @(
            @{ Name = 'kind'; Value = 'Other' }
            @{ Name = 'when'; Value = 'Later' }
            @{ Name = 'actions'; Value = @() }
            @{ Name = 'file'; Value = '..\other.msi' }
            @{ Name = 'file'; Value = 'C:\other.msi' }
            @{ Name = 'timeoutMinutes'; Value = 0 }
        ) {
            $settings = Get-SampleSetting
            $settings.steps[0].$Name = $Value
            Save-Setting -Setting $settings
            Invoke-Sample | Should -Be 70001
        }
    }

    Context 'Other steps' {
        BeforeEach {
            $script:Ran = New-Object -TypeName 'System.Collections.Generic.List[string]'
            $script:ScriptCodes = @{}
            Mock Invoke-TimedProcess {
                if ($FilePath -like '*msiexec.exe') {
                    $script:Ran.Add('main')
                    if ($script:InstallerEffect -eq 'Appears') {
                        Set-Content -LiteralPath $script:DetectionFile -Value 'app'
                    }
                    return [PSCustomObject]@{ ExitCode = $script:InstallerCode; TimedOut = $false }
                }
                $name = [regex]::Match($Arguments, '([a-z]+)\.ps1').Groups[1].Value
                $script:Ran.Add($name)
                $code = 0
                if ($script:ScriptCodes.ContainsKey($name)) { $code = $script:ScriptCodes[$name] }
                [PSCustomObject]@{ ExitCode = $code; TimedOut = $false }
            }
            $settings = Get-SampleSetting
            $scripts = Join-Path $script:PackageFolder 'Scripts'
            $null = New-Item -Path $scripts -ItemType Directory
            $steps = foreach ($name in 'after', 'cleanup', 'before') {
                Set-Content -LiteralPath (Join-Path $scripts "$name.ps1") -Value "# $name"
                $hash = (Get-FileHash -LiteralPath (Join-Path $scripts "$name.ps1")).Hash
                $settings.files | Add-Member -NotePropertyName "Scripts\$name.ps1" -NotePropertyValue $hash
                [PSCustomObject]@{
                    kind = 'Script'; when = 'After'; actions = @('Install'); file = "$name.ps1"; timeoutMinutes = 1
                    runIfMainFailed = $name -eq 'cleanup'
                }
            }
            $steps[2].when = 'Before'
            $settings.steps = @($steps[0], $settings.steps[0], $steps[1], $steps[2])
            $script:Setting = $settings
            Save-Setting -Setting $settings
        }

        It 'runs before, main and after steps in that order' {
            Invoke-Sample -Execute | Should -Be 0
            $script:Ran -join ',' | Should -Be 'before,main,after,cleanup'
            (Get-SampleLog)[-1] | Should -BeLike '*Steps done 4, failed 0, skipped 0*'
        }

        It 'returns 70021 and names the step when a script fails, and still runs the others' {
            $script:ScriptCodes = @{ before = 9 }
            Invoke-Sample -Execute | Should -Be 70021
            $script:Ran -join ',' | Should -Be 'before,main,after,cleanup'
            (Get-SampleLog)[-1] | Should -BeLike '*failed 1 (Script before.ps1)*'
        }

        It 'returns the restart code before a failed step, with a warning that names it' {
            $script:InstallerCode = 3010
            $script:ScriptCodes = @{ after = 9 }
            Invoke-Sample -Execute | Should -Be 3010
            (Get-SampleLog)[-1] | Should -BeLike '*[[]Warning[]]*exit code 3010*Script after.ps1*'
        }

        It 'returns the main step''s code when it fails, and runs only the steps that should' {
            $script:InstallerCode = 1603
            $script:InstallerEffect = 'Nothing'
            $script:ScriptCodes = @{ cleanup = 9 }
            Invoke-Sample -Execute | Should -Be 1603
            $script:Ran -join ',' | Should -Be 'before,main,cleanup'
            (Get-SampleLog)[-1] | Should -BeLike '*done 1, failed 2 (Msi sample.msi, Script cleanup.ps1), skipped 1*'
        }

        It 'returns 70020 before 70021' {
            Mock Add-PackageFirewallRule { throw 'refused' }
            $rule = [PSCustomObject]@{ name = 'a'; direction = 'Inbound'; action = 'Allow'; localPort = '80' }
            $script:Setting.steps += [PSCustomObject]@{
                kind = 'Firewall'; when = 'After'; actions = @('Install'); timeoutMinutes = 1; rules = @($rule)
            }
            Save-Setting -Setting $script:Setting
            $script:ScriptCodes = @{ after = 9 }
            Invoke-Sample -Execute | Should -Be 70020
        }

        It 'changes nothing in a dry run' {
            Invoke-Sample | Should -Be 70024
            $script:Ran.Count | Should -Be 0
            @((Get-SampleLog) -match 'Would run: ').Count | Should -Be 4
        }

        It 'returns 70022 before any change when nobody is signed in' {
            Mock Get-SignedInUser { }
            $script:Setting.steps[0] | Add-Member -NotePropertyName 'runAs' -NotePropertyValue 'User'
            Save-Setting -Setting $script:Setting
            Invoke-Sample -Execute | Should -Be 70022
            $script:Ran.Count | Should -Be 0
        }

        It 'runs a step as the signed-in user' {
            Mock Get-SignedInUser { [PSCustomObject]@{ Name = 'PC\sample'; Sid = 'S-1-5-21-0' } }
            Mock Invoke-TimedProcessAsUser { [PSCustomObject]@{ ExitCode = 0; TimedOut = $false } }
            $script:Setting.steps[0] | Add-Member -NotePropertyName 'runAs' -NotePropertyValue 'User'
            Save-Setting -Setting $script:Setting
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Invoke-TimedProcessAsUser -Times 1 -Exactly -ParameterFilter {
                $User.Name -eq 'PC\sample' -and $Arguments -like '*-WindowStyle Hidden*after.ps1*'
            }
        }
    }

    Context 'Secret files' {
        BeforeEach {
            $script:Secret = Join-Path $script:PackageFolder 'Files\credentials.txt'
            Set-Content -LiteralPath $script:Secret -Value 'fake secret' -Encoding ASCII
            $settings = Get-SampleSetting
            $hash = (Get-FileHash -LiteralPath $script:Secret).Hash
            $settings.files | Add-Member -NotePropertyName 'Files\credentials.txt' -NotePropertyValue $hash
            $marked = [PSCustomObject]@{ file = 'Files\credentials.txt'; neededFor = @('Install') }
            $settings | Add-Member -NotePropertyName 'removeAfterRun' -NotePropertyValue @($marked)
            Save-Setting -Setting $settings
        }

        It 'removes them after a run that works, and never logs what is in them' {
            Invoke-Sample -Execute | Should -Be 0
            Test-Path -LiteralPath $script:Secret | Should -BeFalse
            (Get-SampleLog) -match 'Removed from this PC as marked: Files\\credentials.txt' | Should -Not -BeNullOrEmpty
            (Get-SampleLog) -match 'fake secret' | Should -BeNullOrEmpty
        }

        It 'removes them after a run that fails' {
            $script:InstallerCode = 1603
            $script:InstallerEffect = 'Nothing'
            Invoke-Sample -Execute | Should -Be 1603
            Test-Path -LiteralPath $script:Secret | Should -BeFalse
        }

        It 'keeps them in a dry run and in Detect' {
            Invoke-Sample | Should -Be 70024
            Invoke-Sample -Action Detect | Should -Be 1
            Test-Path -LiteralPath $script:Secret | Should -BeTrue
        }

        It 'keeps them while another run holds the lock' {
            Mock Enter-PackageLock { throw (Get-PackageError -ExitCode 70007 -Message 'In progress') }
            Invoke-Sample -Execute | Should -Be 70007
            Test-Path -LiteralPath $script:Secret | Should -BeTrue
        }

        It 'then still uninstalls, but stops an install with 70010' {
            Remove-Item -LiteralPath $script:Secret
            Set-Content -LiteralPath $script:DetectionFile -Value 'app'
            $script:InstallerEffect = 'Disappears'
            Invoke-Sample -Action Uninstall -Execute | Should -Be 0
            Invoke-Sample -Execute | Should -Be 70010
        }

        It 'returns 70021 when one can not be removed' {
            Mock Remove-Item { throw 'in use' } -ParameterFilter { $LiteralPath -like '*credentials.txt' }
            Invoke-Sample -Execute | Should -Be 70021
            (Get-SampleLog)[-1] | Should -BeLike '*Remove Files\credentials.txt*'
        }
    }

    Context 'Uninstall by name' {
        BeforeEach {
            $settings = Get-SampleSetting
            $settings.steps[0].kind = 'Exe'
            $arguments = [PSCustomObject]@{ Install = '/S' }
            $settings.steps[0] | Add-Member -NotePropertyName 'arguments' -NotePropertyValue $arguments
            $settings.steps[0] | Add-Member -NotePropertyName 'installFolderArgument' -NotePropertyValue '/D={path}'
            $uninstall = [PSCustomObject]@{ namePattern = '^Sample App \d+$' }
            $settings.steps[0] | Add-Member -NotePropertyName 'uninstall' -NotePropertyValue $uninstall
            $script:Setting = $settings
            Save-Setting -Setting $settings

            Set-Content -LiteralPath $script:DetectionFile -Value 'app'
            $script:InstallerEffect = 'Disappears'
            $script:Apps = @([PSCustomObject]@{
                    Name = 'Sample App 1'; Version = '1.0'; KeyName = 'one'; IsMsi = $false; UninstallString = 'x.exe'
                })
            Mock Find-InstalledApp { if (Test-Path -LiteralPath $script:DetectionFile) { $script:Apps } }
            Mock Get-UninstallCommand {
                [PSCustomObject]@{ Method = 'NSIS'; FilePath = 'uninstall.exe'; Arguments = '/S' }
            }
        }

        It 'removes the one app that matches' {
            Invoke-Sample -Action Uninstall -Execute | Should -Be 0
            Should -Invoke Invoke-TimedProcess -Times 1 -Exactly -ParameterFilter { $FilePath -eq 'uninstall.exe' }
        }

        It 'removes nothing and returns 70026 when two apps match, and logs both' {
            $second = $script:Apps[0].PSObject.Copy()
            $second.Name = 'Sample App 2'
            $script:Apps += $second
            Invoke-Sample -Action Uninstall -Execute | Should -Be 70026
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
            @((Get-SampleLog) -match 'Found by name: Sample App [12]').Count | Should -Be 2
        }

        It 'removes nothing and returns 70026 when no silent way is known, and logs the registered command' {
            Mock Get-UninstallCommand { }
            Invoke-Sample -Action Uninstall -Execute | Should -Be 70026
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
            (Get-SampleLog) -match 'registered is: x.exe' | Should -Not -BeNullOrEmpty
        }

        It 'returns 70025 when nothing matches but the app is there' {
            $script:Apps = @()
            Invoke-Sample -Action Uninstall -Execute | Should -Be 70025
        }

        It 'returns 0 when nothing matches and the app is gone' {
            Remove-Item -LiteralPath $script:DetectionFile
            Invoke-Sample -Action Uninstall -Execute | Should -Be 0
        }

        It 'returns 70025 when the app stays in the list' {
            $script:InstallerEffect = 'Nothing'
            Invoke-Sample -Action Uninstall -Execute | Should -Be 70025
        }

        It 'puts the folder last and without quotes when the package says so' {
            $script:InstallerEffect = 'Appears'
            $runTime = @{ InstallPath = 'D:\My Apps\Sample\'; InstallerArguments = '/LANG=en' }
            Invoke-Sample -Execute @runTime | Should -Be 0
            Should -Invoke Invoke-TimedProcess -Times 1 -Exactly -ParameterFilter {
                $Arguments -eq '/S /LANG=en /D=D:\My Apps\Sample'
            }
        }
    }

    Context 'Arguments at run time' {
        BeforeEach {
            $settings = Get-SampleSetting
            $settings.steps[0] | Add-Member -NotePropertyName 'installFolderProperty' -NotePropertyValue 'INSTALLDIR'
            $properties = [PSCustomObject]@{ LANG = '1031'; ICON = '1' }
            $settings.steps[0] | Add-Member -NotePropertyName 'properties' -NotePropertyValue $properties
            $script:Setting = $settings
            Save-Setting -Setting $settings
        }

        It 'replaces a property from the package and adds the folder' {
            Invoke-Sample -Execute -InstallPath 'D:\My Apps' -InstallerArguments 'LANG=1033 X="a b"' | Should -Be 0
            Should -Invoke Invoke-TimedProcess -Times 1 -Exactly -ParameterFilter {
                $Arguments -like '*.msi" LANG="1033" ICON="1" X="a b" INSTALLDIR="D:\My Apps" /qn*'
            }
        }

        It 'returns 70003 for <Name> = <Value> with <Action>' -ForEach @(
            @{ Action = 'Install'; Name = 'InstallerArguments'; Value = '/qb' }
            @{ Action = 'Install'; Name = 'InstallerArguments'; Value = 'REBOOT=Force' }
            @{ Action = 'Uninstall'; Name = 'InstallerArguments'; Value = 'LANG=1033' }
            @{ Action = 'Install'; Name = 'InstallPath'; Value = 'Apps' }
            @{ Action = 'Install'; Name = 'InstallPath'; Value = 'D:\Apps\..\Windows' }
            @{ Action = 'Install'; Name = 'InstallPath'; Value = 'D:\Apps" REBOOT=Force' }
        ) {
            $runTime = @{ $Name = $Value }
            Invoke-Sample -Action $Action -Execute @runTime | Should -Be 70003
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
        }

        It 'returns 70003 for -InstallPath when the package does not support it' {
            Save-Setting -Setting (Get-SampleSetting)
            Invoke-Sample -Execute -InstallPath 'D:\Apps' | Should -Be 70003
        }
    }

    Context 'Repair' {
        It 'repairs with the MSI' {
            $settings = Get-SampleSetting
            $settings.actions += 'Repair'
            $settings.steps[0].actions += 'Repair'
            Save-Setting -Setting $settings
            Invoke-Sample -Action Repair -Execute | Should -Be 0
            Should -Invoke Invoke-TimedProcess -Times 1 -Exactly -ParameterFilter { $Arguments -like '/fomus "*' }
        }
    }

    Context 'Log' {
        It 'has the agreed file name, line format, start line and end line' {
            Invoke-Sample -Execute | Should -Be 0
            $files = @(Get-ChildItem -Path (Join-Path $script:LogRoot 'Sample.App'))
            $files.Count | Should -Be 1
            $files[0].Name | Should -Match '^Sample\.App-HL-Install-\d{8}_\d{6}\.log$'
            $lines = Get-SampleLog
            foreach ($line in $lines) {
                $line | Should -Match '^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d \[(Info|Success|Warning|Error)\] \[[^\]]+\] .'
            }
            $lines[0] | Should -BeLike '*Start: Invoke-Package.ps1*Action=Install, Execute=True*'
            $lines[-1] | Should -BeLike '*[[]Success[]]*End: Success, exit code 0*done 1, failed 0, skipped 0*'
        }

        It 'records the state before and after the change' {
            $null = Invoke-Sample -Execute
            (Get-SampleLog) -match 'Before: the app is not present' | Should -Not -BeNullOrEmpty
            (Get-SampleLog) -match 'After: the app is present' | Should -Not -BeNullOrEmpty
        }

        It 'also records a refusal' {
            Invoke-Sample -Action Install -UnknownArgument '-Excute' | Should -Be 70003
            (Get-SampleLog)[-1] | Should -BeLike '*Failed, exit code 70003*'
        }
    }
}

Describe 'No fixed paths' {
    It 'has no drive letter or server name outside help examples in <Name>' -ForEach @(
        Get-ChildItem -Path (Join-Path $PSScriptRoot '..\src') -Recurse |
            Where-Object { $_.Extension -in '.ps1', '.psm1' } |
            ForEach-Object { @{ Name = $_.Name; Path = $_.FullName } }
    ) {
        $tokens = $null
        $parseErrors = $null
        $null = [System.Management.Automation.Language.Parser]::ParseFile($Path, [ref]$tokens, [ref]$parseErrors)
        $code = $tokens | Where-Object { $_.Kind -ne 'Comment' } | ForEach-Object { $_.Text }
        # A drive letter such as D:\ or a server name such as \\server.
        $code -match '(^|[^A-Za-z])[A-Za-z]:\\|\\\\[A-Za-z]' | Should -BeNullOrEmpty
    }
}
