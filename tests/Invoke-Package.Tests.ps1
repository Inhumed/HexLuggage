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
            [string]$InstallPath = '', [string]$InstallerArguments = '', [switch]$DesktopShortcut
        )
        $runArguments = @{
            PackageFolder = $script:PackageFolder; Action = $Action; Execute = $Execute
            LogRoot = $script:LogRoot; UnknownArgument = $UnknownArgument
            InstallPath = $InstallPath; InstallerArguments = $InstallerArguments
            DesktopShortcut = $DesktopShortcut
        }
        Invoke-PackageRun @runArguments 6>$null 3>$null
    }

    function Get-SampleLog {
        $logs = Get-ChildItem -Path (Join-Path $script:LogRoot 'Sample.App') -Filter '*.log'
        Get-Content -LiteralPath $logs[0].FullName -Encoding UTF8
    }

    function Get-SampleResult {
        $files = @(Get-ChildItem -Path (Join-Path $script:LogRoot 'Sample.App') -Filter '*.json')
        foreach ($file in $files) { Get-Content -LiteralPath $file.FullName -Raw -Encoding UTF8 | ConvertFrom-Json }
    }

    function Find-LogLine {
        # Returns the lines with this text. With -match, a log of one line gives False, which is not empty.
        param([Parameter(Mandatory)][string]$Pattern)
        Get-SampleLog | Where-Object { $_ -match $Pattern }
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
        # Those of the test before, which would confuse the mocks inside a module.
        Get-Module -Name 'Packaging.*' | Remove-Module
        # The wrapper loads the modules itself, so load them first and let the mock stand in for the reload.
        $modules = Get-ChildItem (Join-Path $script:SourceFolder 'Modules') | ForEach-Object { $_.BaseName }
        Import-PackagingModule -PackageFolder $script:PackageFolder -Name $modules
        Mock Import-PackagingModule { }
        # The permissions of this PC. Their own tests are with the modules.
        $script:OpenPlaces = @()
        Mock Get-OpenPlace { $script:OpenPlaces }
        Mock -ModuleName Packaging.Logging Initialize-ProtectedFolder {
            $null = New-Item -Path $Path -ItemType Directory -Force
        }
        Mock -ModuleName Packaging.Logging Assert-ProtectedFolder { }
        $script:LeftRules = @()
        Mock Get-LeftFirewallRule { $script:LeftRules }
        $script:Leftovers = @()
        Mock Get-Leftover { $script:Leftovers }
        $script:IsOwnShortcut = $false
        Mock Test-ShortcutRecord { $script:IsOwnShortcut }
        Mock Save-ShortcutRecord { }
        Mock Remove-ShortcutRecord { }
        Mock Invoke-TimedProcess {
            if ($script:InstallerEffect -eq 'Appears') { Set-Content -LiteralPath $script:DetectionFile -Value 'app' }
            if ($script:InstallerEffect -eq 'Disappears') { Remove-Item -LiteralPath $script:DetectionFile }
            [PSCustomObject]@{
                ExitCode = $script:InstallerCode; TimedOut = $script:InstallerTimedOut; StillWorking = $false
            }
        }
    }

    Context 'A package that users can change' {
        BeforeEach {
            $script:OpenPlaces = foreach ($path in 'X:\Install', 'X:\Install\Sample.App') {
                [PSCustomObject]@{ Path = $path; Accounts = @('BUILTIN\Users', 'Somebody') }
            }
            function Save-OpenFolder {
                param([string]$Mode)
                $settings = Get-SampleSetting
                $checks = [PSCustomObject]@{ openFolder = $Mode }
                $settings | Add-Member -NotePropertyName 'checks' -NotePropertyValue $checks
                Save-Setting -Setting $settings
            }
        }

        It 'warns and goes on' {
            Invoke-Sample -Execute | Should -Be 0
            $pattern = 'Users, Somebody can change X:.Install and 1 more places'
            @(Find-LogLine "\[Warning\].*can change this package: .*$pattern").Count | Should -Be 1
        }

        It 'looks at the files that run, and at the folder' {
            $script:OpenPlaces = @()
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Get-OpenPlace -Times 1 -Exactly -ParameterFilter {
                $Folder -eq $script:PackageFolder -and
                $Inside -contains (Join-Path $script:PackageFolder 'Package.json') -and
                $Inside -contains (Join-Path $script:PackageFolder 'Modules\Packaging.Logging.psm1')
            }
            Find-LogLine 'People without' | Should -BeNullOrEmpty
        }

        It 'refuses <Action> with openFolder set to Stop' -ForEach @(
            @{ Action = 'Install' }, @{ Action = 'Uninstall' }, @{ Action = 'Detect' }
        ) {
            Save-OpenFolder -Mode 'Stop'
            Invoke-Sample -Action $Action -Execute | Should -Be 70032
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
        }

        It 'closes the folder first with openFolder set to Protect' {
            Save-OpenFolder -Mode 'Protect'
            Mock Protect-InstallRoot { $script:OpenPlaces = @(); 'X:\Install' }
            Invoke-Sample -Execute | Should -Be 0
            Find-LogLine 'only administrators can change X:.Install' | Should -Not -BeNullOrEmpty
            Find-LogLine '\[Warning\].*can change this package' | Should -Not -BeNullOrEmpty
        }

        It 'refuses when closing the folder was not enough: <Case>' -ForEach @(
            @{ Case = 'still open'; Problem = '' }, @{ Case = 'not possible'; Problem = 'access denied' }
        ) {
            Save-OpenFolder -Mode 'Protect'
            $script:Problem = $Problem
            Mock Protect-InstallRoot { if ($script:Problem) { throw $script:Problem } }
            Invoke-Sample -Execute | Should -Be 70032
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
            Find-LogLine "The app was not touched.*$Problem" | Should -Not -BeNullOrEmpty
        }

        It 'changes no permissions in a dry run' {
            Save-OpenFolder -Mode 'Protect'
            Mock Protect-InstallRoot { }
            Invoke-Sample | Should -Be 70024
            Should -Invoke Protect-InstallRoot -Times 0 -Exactly
        }

        It 'does not hide that it could not look: <Mode> returns <Code>' -ForEach @(
            @{ Mode = 'Warn'; Code = 0 }, @{ Mode = 'Stop'; Code = 70032 }
        ) {
            Save-OpenFolder -Mode $Mode
            Mock Get-OpenPlace { throw 'no answer' } -ParameterFilter { $Folder -eq $script:PackageFolder }
            Invoke-Sample -Execute | Should -Be $Code
            Find-LogLine 'Could not check who can change this package: no answer' | Should -Not -BeNullOrEmpty
        }

        It 'does not look when it has no administrator rights itself' {
            Mock Test-Administrator { $false }
            Save-OpenFolder -Mode 'Stop'
            Invoke-Sample | Should -Be 70024
            Should -Invoke Get-OpenPlace -Times 0 -Exactly
            Should -Invoke -ModuleName Packaging.Logging Initialize-ProtectedFolder -Times 0 -Exactly
        }

        It 'protects the log folder when it has administrator rights' {
            Invoke-Sample | Should -Be 70024
            Should -Invoke -ModuleName Packaging.Logging Initialize-ProtectedFolder -Times 1 -Exactly
        }

        It 'warns about a program outside the package that it is about to run' {
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Get-OpenPlace -Times 1 -Exactly -ParameterFilter { $Inside -like '*msiexec.exe' }
            @(Find-LogLine '\[Warning\].*can change this program').Count | Should -Be 1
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
            Find-LogLine -Pattern 'since the install began: nothing' | Should -Not -BeNullOrEmpty
        }

        It 'names the apps that are new when it does not find the app' {
            $script:InstallerEffect = 'Nothing'
            $script:Listed = @([PSCustomObject]@{ Name = 'Old App'; Version = '1.0' })
            Mock Find-InstalledApp { $script:Listed }
            Mock Invoke-TimedProcess {
                $script:Listed += [PSCustomObject]@{ Name = 'Maker Sample App (User)'; Version = '2.0' }
                [PSCustomObject]@{ ExitCode = 0; TimedOut = $false; StillWorking = $false }
            }
            Invoke-Sample -Execute | Should -Be 70025
            Find-LogLine -Pattern "install began: 'Maker Sample App \(User\) 2\.0'\. If" | Should -Not -BeNullOrEmpty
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

    Context 'Install when the app may be there already' {
        BeforeEach {
            $settings = Get-SampleSetting
            $settings | Add-Member -NotePropertyName 'skipInstallFrom' -NotePropertyValue '2.0'
            Save-Setting -Setting $settings
            $script:FoundVersion = '2.0.0.0'
            Mock Get-AppState { [PSCustomObject]@{ Present = $true; Version = $script:FoundVersion; Detail = 'app' } }
        }

        It 'changes nothing and returns 0 for version <Found>' -ForEach @(@{ Found = '2.0.0.0' }, @{ Found = '2.1' }) {
            $script:FoundVersion = $Found
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
            (Get-SampleLog)[-1] | Should -BeLike '*Already installed, nothing was changed, exit code 0*skipped 1*'
        }

        It 'installs over version "<Found>"' -ForEach @(@{ Found = '1.9' }, @{ Found = '' }) {
            $script:FoundVersion = $Found
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Invoke-TimedProcess -Times 1 -Exactly
        }

        It 'installs when the app is not there' {
            Mock Get-AppState { [PSCustomObject]@{ Present = $false; Version = ''; Detail = 'app' } }
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Invoke-TimedProcess -Times 1 -Exactly
        }

        It 'installs again when the package does not ask to skip' {
            Save-Setting -Setting (Get-SampleSetting)
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Invoke-TimedProcess -Times 1 -Exactly
        }

        It 'still returns 70024 for a dry run' {
            Invoke-Sample | Should -Be 70024
            (Get-SampleLog)[-1] | Should -BeLike '*Already installed, nothing was changed, exit code 70024*'
        }

        It 'does not skip Uninstall' {
            $null = Invoke-Sample -Action Uninstall -Execute
            Should -Invoke Invoke-TimedProcess -Times 1 -Exactly
        }
    }

    Context 'The result file' {
        It 'holds the code and the failed steps, beside the log' {
            $setting = Get-SampleSetting
            $setting | Add-Member -NotePropertyName version -NotePropertyValue '1.2.3'
            Save-Setting -Setting $setting
            $script:InstallerCode = 1603
            $script:InstallerEffect = 'Nothing'
            Invoke-Sample -Execute | Should -Be 1603
            $result = Get-SampleResult
            $result.package, $result.version, $result.action | Should -Be 'Sample.App', '1.2.3', 'Install'
            $result.exitCode | Should -Be 1603
            $result.failedStep | Should -Be 'Msi sample.msi'
            $result.wrapper | Should -Be $script:WrapperVersion
            $names = Get-ChildItem -Path (Join-Path $script:LogRoot 'Sample.App') | ForEach-Object { $_.BaseName }
            @($names | Select-Object -Unique).Count | Should -Be 1
        }

        It 'is there after a success, without a version when the package has none' {
            Invoke-Sample -Execute | Should -Be 0
            (Get-SampleResult).exitCode | Should -Be 0
            (Get-SampleResult).version | Should -BeNullOrEmpty
            (Get-SampleResult).failedStep | Should -BeNullOrEmpty
        }

        It 'is there when Package.json is damaged' {
            Set-Content -LiteralPath (Join-Path $script:PackageFolder 'Package.json') -Value '{ half'
            Invoke-Sample -Execute | Should -Be 70001
            (Get-SampleResult).exitCode | Should -Be 70001
        }

        It 'is not written by a dry run or by Detect' {
            Invoke-Sample | Should -Be 70024
            $null = Invoke-Sample -Action Detect
            Get-SampleResult | Should -BeNullOrEmpty
        }

        It 'changes nothing when it can not be written' {
            Mock Write-PackageResult { throw 'The disk is full' }
            Invoke-Sample -Execute | Should -Be 0
            Find-LogLine 'The result file was not written: The disk is full' | Should -Not -BeNullOrEmpty
        }
    }

    Context 'Dry run' {
        It 'returns 70024 and only logs what it would do' -ForEach @(@{ Name = 'Install' }, @{ Name = 'Uninstall' }) {
            Invoke-Sample -Action $Name | Should -Be 70024
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
            Find-LogLine -Pattern 'Would run: ' | Should -Not -BeNullOrEmpty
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

        It 'returns 70001 when a listed file is outside the package, also when it is there' {
            $outside = Join-Path (Split-Path $script:PackageFolder) 'outside.txt'
            Set-Content -LiteralPath $outside -Value 'x'
            $settings = Get-SampleSetting
            $hash = (Get-FileHash -LiteralPath $outside).Hash
            $settings.files | Add-Member -NotePropertyName '..\outside.txt' -NotePropertyValue $hash
            Save-Setting -Setting $settings
            Invoke-Sample -Execute | Should -Be 70001
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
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

        It 'tells a script the action, the files, the version and the signed-in user' {
            $script:Setting | Add-Member -NotePropertyName 'version' -NotePropertyValue '10.0.5'
            Save-Setting -Setting $script:Setting
            Mock Get-SignedInUser { [PSCustomObject]@{ Name = 'PC\sample'; Sid = 'S-1-5-21-0' } }
            Mock Resolve-UserPath { 'C:\Users\sample' }
            Invoke-Sample -Execute | Should -Be 0
            $env:PACKAGING_ACTION | Should -Be 'Install'
            $env:PACKAGING_FILES | Should -Be (Join-Path $script:PackageFolder 'Files')
            $env:PACKAGING_VERSION | Should -Be '10.0.5'
            $env:PACKAGING_USER | Should -Be 'PC\sample'
            $env:PACKAGING_USER_SID | Should -Be 'S-1-5-21-0'
            $env:PACKAGING_USER_FOLDER | Should -Be 'C:\Users\sample'
        }

        It 'runs the scripts without a user when <Case>' -ForEach @(
            @{ Case = 'nobody is signed in'; Error = '' }, @{ Case = 'Windows gives an error'; Error = 'broken' }
        ) {
            $message = $Error
            Mock Get-SignedInUser { if ($message) { throw $message } }
            $env:PACKAGING_USER = 'left over'
            Invoke-Sample -Execute | Should -Be 0
            $env:PACKAGING_ACTION | Should -Be 'Install'
            $env:PACKAGING_USER | Should -BeNullOrEmpty
        }

        It 'runs only the steps for this action' {
            $script:Setting.steps[0].actions = @('Uninstall')
            $script:Setting.steps[3].actions = @('Uninstall')
            Save-Setting -Setting $script:Setting
            Invoke-Sample -Execute | Should -Be 0
            $script:Ran -join ',' | Should -Be 'main,cleanup'
        }

        It 'changes nothing in a dry run' {
            Invoke-Sample | Should -Be 70024
            $script:Ran.Count | Should -Be 0
            @(Find-LogLine -Pattern 'Would run: ').Count | Should -Be 4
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

    Context 'Firewall rules' {
        BeforeEach {
            $settings = Get-SampleSetting
            $rule = [PSCustomObject]@{ name = 'Sample in'; direction = 'Inbound'; action = 'Allow'; localPort = '80' }
            $settings.steps += [PSCustomObject]@{
                kind = 'Firewall'; when = 'After'; actions = @('Install', 'Uninstall'); timeoutMinutes = 1
                rules = @($rule)
            }
            Save-Setting -Setting $settings
            $script:RuleIsThere = $true
            $script:IsNewRule = $true
            Mock Add-PackageFirewallRule { $script:IsNewRule }
            Mock Remove-PackageFirewallRule { $script:RuleIsThere }
        }

        It 'adds them on Install' {
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Add-PackageFirewallRule -Times 1 -Exactly -ParameterFilter {
                $PackageId -eq 'Sample.App' -and $Rule.name -eq 'Sample in'
            }
            Should -Invoke Remove-PackageFirewallRule -Times 0 -Exactly
        }

        It 'only says so in a dry run of <Action>' -ForEach @(
            @{ Action = 'Install'; Verb = 'add' }, @{ Action = 'Uninstall'; Verb = 'remove' }
        ) {
            Invoke-Sample -Action $Action | Should -Be 70024
            Should -Invoke Add-PackageFirewallRule -Times 0 -Exactly
            Should -Invoke Remove-PackageFirewallRule -Times 0 -Exactly
            Find-LogLine -Pattern "Would $Verb firewall rule 'Sample in'" | Should -Not -BeNullOrEmpty
        }

        It 'takes them away on Uninstall, and says "<Text>"' -ForEach @(
            @{ IsThere = $true; Text = 'Removed firewall rule' }, @{ IsThere = $false; Text = 'Already gone' }
        ) {
            $script:RuleIsThere = $IsThere
            Set-Content -LiteralPath $script:DetectionFile -Value 'app'
            $script:InstallerEffect = 'Disappears'
            Invoke-Sample -Action Uninstall -Execute | Should -Be 0
            Should -Invoke Remove-PackageFirewallRule -Times 1 -Exactly
            Should -Invoke Add-PackageFirewallRule -Times 0 -Exactly
            Find-LogLine -Pattern $Text | Should -Not -BeNullOrEmpty
        }

        It 'leaves them alone when the install after which they come fails' {
            $script:InstallerCode = 1603
            $script:InstallerEffect = 'Nothing'
            Invoke-Sample -Execute | Should -Be 1603
            Should -Invoke Add-PackageFirewallRule -Times 0 -Exactly
            Should -Invoke Remove-PackageFirewallRule -Times 0 -Exactly
        }
    }

    Context 'Firewall rules before the install' {
        BeforeEach {
            $settings = Get-SampleSetting
            $rules = @('Sample in', 'Sample out' | ForEach-Object {
                    [PSCustomObject]@{ name = $_; direction = 'Inbound'; action = 'Allow'; localPort = '80' }
                })
            $settings.steps += [PSCustomObject]@{
                kind = 'Firewall'; when = 'Before'; actions = @('Install'); timeoutMinutes = 1; rules = $rules
            }
            Save-Setting -Setting $settings
            # The second rule was there before this run.
            Mock Add-PackageFirewallRule {
                $script:RuleSawApp = Test-Path -LiteralPath $script:DetectionFile
                $Rule.name -eq 'Sample in'
            }
            Mock Remove-PackageFirewallRule { $true }
        }

        It 'has them there when the installer starts, and keeps them' {
            Invoke-Sample -Execute | Should -Be 0
            $script:RuleSawApp | Should -BeFalse
            Should -Invoke Add-PackageFirewallRule -Times 2 -Exactly
            Should -Invoke Remove-PackageFirewallRule -Times 0 -Exactly
        }

        It 'takes only the new one away again when the install fails with <Expected>' -ForEach @(
            @{ Code = 1603; Expected = 1603 }, @{ Code = 0; Expected = 70025 }
        ) {
            $script:InstallerCode = $Code
            $script:InstallerEffect = 'Nothing'
            Invoke-Sample -Execute | Should -Be $Expected
            Should -Invoke Remove-PackageFirewallRule -Times 1 -Exactly
            Should -Invoke Remove-PackageFirewallRule -Times 1 -Exactly -ParameterFilter {
                $PackageId -eq 'Sample.App' -and $Name -eq 'Sample in'
            }
            Find-LogLine -Pattern "Removed firewall rule 'Sample in' again" | Should -Not -BeNullOrEmpty
        }

        It 'returns the installer''s code, and logs it, when a rule can''t be taken away' {
            Mock Remove-PackageFirewallRule { throw 'refused' }
            $script:InstallerCode = 1603
            $script:InstallerEffect = 'Nothing'
            Invoke-Sample -Execute | Should -Be 1603
            Find-LogLine -Pattern 'Failed: Remove firewall rule Sample in: refused' | Should -Not -BeNullOrEmpty
        }

        It 'fills in the version and the signed-in user''s folder, for that user only' {
            $script:Setting = Get-SampleSetting
            $script:Setting | Add-Member -NotePropertyName 'version' -NotePropertyValue '10.0.5'
            $rule = [PSCustomObject]@{
                name = 'Sample in'; direction = 'Inbound'; action = 'Allow'
                program = '%LocalAppData%\Sample\{version}\sample.exe'
            }
            $script:Setting.steps += [PSCustomObject]@{
                kind = 'Firewall'; when = 'Before'; actions = @('Install'); timeoutMinutes = 1; rules = @($rule)
            }
            Save-Setting -Setting $script:Setting
            $script:InstallerCode = 1603
            $script:InstallerEffect = 'Nothing'
            Mock Get-SignedInUser { [PSCustomObject]@{ Name = 'AzureAD\Sample'; Sid = 'S-1-12-1-7' } }
            Mock Get-PackageFirewallProgram { '' }
            Mock Resolve-UserPath { $Path -replace '%LocalAppData%', 'C:\Users\Sample.PC\AppData\Local' }
            Mock Add-PackageFirewallRule { $true }
            Invoke-Sample | Should -Be 70024
            Find-LogLine -Pattern 'Would add .*Sample\.PC\\AppData\\Local\\Sample\\10\.0\.5\\' |
                Should -Not -BeNullOrEmpty
            Invoke-Sample -Execute | Should -Be 1603
            Should -Invoke Add-PackageFirewallRule -Times 1 -Exactly -ParameterFilter {
                $Rule.program -eq 'C:\Users\Sample.PC\AppData\Local\Sample\10.0.5\sample.exe' -and
                $UserSid -eq 'S-1-12-1-7'
            }
            Should -Invoke Remove-PackageFirewallRule -Times 1 -Exactly -ParameterFilter {
                $UserSid -eq 'S-1-12-1-7'
            }
        }

        It 'points a rule back to the older version when the update fails' {
            $settings = Get-SampleSetting
            $settings | Add-Member -NotePropertyName 'version' -NotePropertyValue '2.0'
            $rule = [PSCustomObject]@{
                name = 'a'; direction = 'Inbound'; action = 'Allow'; program = 'C:\Apps\{version}\sample.exe'
            }
            $settings.steps += [PSCustomObject]@{
                kind = 'Firewall'; when = 'Before'; actions = @('Install'); timeoutMinutes = 1; rules = @($rule)
            }
            Save-Setting -Setting $settings
            Mock Get-PackageFirewallProgram { 'C:\Apps\1.0\sample.exe' }
            Mock Add-PackageFirewallRule { $false }
            Mock Set-PackageFirewallProgram { }
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Set-PackageFirewallProgram -Times 0 -Exactly
            $script:InstallerCode = 1603
            $script:InstallerEffect = 'Nothing'
            Invoke-Sample -Execute | Should -Be 1603
            Should -Invoke Set-PackageFirewallProgram -Times 1 -Exactly -ParameterFilter {
                $Name -eq 'a' -and $Program -eq 'C:\Apps\1.0\sample.exe'
            }
        }

        It 'still installs, and returns 70020, when a rule needs a user and nobody is signed in' {
            $settings = Get-SampleSetting
            $rule = [PSCustomObject]@{
                name = 'a'; direction = 'Inbound'; action = 'Allow'; program = '%APPDATA%\Sample\sample.exe'
            }
            $settings.steps += [PSCustomObject]@{
                kind = 'Firewall'; when = 'Before'; actions = @('Install'); timeoutMinutes = 1; rules = @($rule)
            }
            Save-Setting -Setting $settings
            Mock Get-SignedInUser { }
            Invoke-Sample -Execute | Should -Be 70020
            Should -Invoke Invoke-TimedProcess -Times 1 -Exactly
            Find-LogLine -Pattern 'Nobody is signed in' | Should -Not -BeNullOrEmpty
        }

        It 'changes no rule in a dry run' {
            Invoke-Sample | Should -Be 70024
            Should -Invoke Add-PackageFirewallRule -Times 0 -Exactly
            Should -Invoke Remove-PackageFirewallRule -Times 0 -Exactly
        }
    }

    Context 'Firewall rules of an earlier version' {
        BeforeEach {
            $settings = Get-SampleSetting
            $rule = [PSCustomObject]@{ name = 'still'; direction = 'Inbound'; action = 'Allow'; localPort = '1' }
            $settings.steps += [PSCustomObject]@{
                kind = 'Firewall'; when = 'After'; actions = @('Install', 'Uninstall'); timeoutMinutes = 1
                rules = @($rule)
            }
            Save-Setting -Setting $settings
            $script:LeftRules = [PSCustomObject]@{ Id = 'Packaging-Sample.App-gone'; Name = 'gone' }
            Mock Add-PackageFirewallRule { $false }
            Mock Remove-PackageFirewallRule { $true }
            Mock Remove-ProgramFirewallRule { }
        }

        It 'removes them after <Action>, and keeps the ones this version has' -ForEach @(
            @{ Action = 'Install'; Effect = 'Appears' }, @{ Action = 'Uninstall'; Effect = 'Disappears' }
        ) {
            if ($Action -eq 'Uninstall') { Set-Content -LiteralPath $script:DetectionFile -Value 'app' }
            $script:InstallerEffect = $Effect
            Invoke-Sample -Action $Action -Execute | Should -Be 0
            Should -Invoke Get-LeftFirewallRule -Times 1 -Exactly -ParameterFilter {
                $PackageId -eq 'Sample.App' -and "$Keep" -eq 'still'
            }
            Should -Invoke Remove-ProgramFirewallRule -Times 1 -Exactly -ParameterFilter {
                $Id -eq 'Packaging-Sample.App-gone'
            }
            Find-LogLine -Pattern "Removed firewall rule 'gone' of an earlier version" | Should -Not -BeNullOrEmpty
        }

        It 'removes them on uninstall when this version has no rules at all' {
            Save-Setting -Setting (Get-SampleSetting)
            Set-Content -LiteralPath $script:DetectionFile -Value 'app'
            $script:InstallerEffect = 'Disappears'
            Invoke-Sample -Action Uninstall -Execute | Should -Be 0
            Should -Invoke Get-LeftFirewallRule -Times 1 -Exactly -ParameterFilter { @($Keep).Count -eq 0 }
            Should -Invoke Remove-ProgramFirewallRule -Times 1 -Exactly
        }

        It 'leaves them to the older version when the update fails' {
            $script:InstallerCode = 1603
            $script:InstallerEffect = 'Nothing'
            Invoke-Sample -Execute | Should -Be 1603
            Should -Invoke Remove-ProgramFirewallRule -Times 0 -Exactly
        }

        It 'only names them in a dry run' {
            Invoke-Sample | Should -Be 70024
            Find-LogLine -Pattern "Would remove firewall rule 'gone' of an earlier" | Should -Not -BeNullOrEmpty
            Should -Invoke Remove-ProgramFirewallRule -Times 0 -Exactly
        }

        It 'returns 70020 when one can''t be removed' {
            Mock Remove-ProgramFirewallRule { throw 'refused' }
            Invoke-Sample -Execute | Should -Be 70020
        }

        It 'only warns when the firewall can''t be read' {
            Mock Get-LeftFirewallRule { throw 'service is off' }
            Invoke-Sample -Execute | Should -Be 0
            Find-LogLine -Pattern '\[Warning\].*earlier version: service is off' | Should -Not -BeNullOrEmpty
        }
    }

    Context 'Other firewall rules for the same program' {
        BeforeEach {
            $settings = Get-SampleSetting
            $rule = [PSCustomObject]@{
                name = 'a'; direction = 'Inbound'; action = 'Allow'; program = 'C:\Apps\sample.exe'
            }
            $settings.steps += [PSCustomObject]@{
                kind = 'Firewall'; when = 'Before'; actions = @('Install'); timeoutMinutes = 1; rules = @($rule)
                replaceOthers = $true
            }
            Save-Setting -Setting $settings
            Mock Add-PackageFirewallRule { $false }
            Mock Get-PackageFirewallProgram { 'C:\Apps\sample.exe' }
            Mock Suspend-ProgramFirewallRule { [PSCustomObject]@{ Id = 'TCP Query'; Name = 'sample.exe' } }
            Mock Resume-ProgramFirewallRule { }
            Mock Remove-ProgramFirewallRule { }
        }

        It 'turns them off before the install, and removes them when it worked' {
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Suspend-ProgramFirewallRule -Times 1 -Exactly -ParameterFilter {
                $PackageId -eq 'Sample.App' -and $Program -eq 'C:\Apps\sample.exe' -and $Direction -eq 'Inbound'
            }
            Should -Invoke Remove-ProgramFirewallRule -Times 1 -Exactly -ParameterFilter { $Id -eq 'TCP Query' }
            Should -Invoke Resume-ProgramFirewallRule -Times 0 -Exactly
        }

        It 'turns them on again when the install fails' {
            $script:InstallerCode = 1603
            $script:InstallerEffect = 'Nothing'
            Invoke-Sample -Execute | Should -Be 1603
            Should -Invoke Resume-ProgramFirewallRule -Times 1 -Exactly -ParameterFilter { $Id -eq 'TCP Query' }
            Should -Invoke Remove-ProgramFirewallRule -Times 0 -Exactly
        }

        It 'turns on again what was off when an error stopped the rest' {
            Mock Suspend-ProgramFirewallRule {
                [PSCustomObject]@{ Id = 'TCP Query'; Name = 'sample.exe' }
                throw 'refused'
            }
            $script:InstallerCode = 1603
            $script:InstallerEffect = 'Nothing'
            Invoke-Sample -Execute | Should -Be 1603
            Should -Invoke Resume-ProgramFirewallRule -Times 1 -Exactly
        }

        It 'only warns when one that is off can''t be removed' {
            Mock Remove-ProgramFirewallRule { throw 'refused' }
            Invoke-Sample -Execute | Should -Be 0
            Find-LogLine -Pattern 'Still there, but off: sample.exe' | Should -Not -BeNullOrEmpty
        }

        It 'leaves them alone in a dry run, and when nobody asked' {
            Invoke-Sample | Should -Be 70024
            $settings = Get-Content -LiteralPath (Join-Path $script:PackageFolder 'Package.json') -Raw |
                ConvertFrom-Json
            $settings.steps[-1].PSObject.Properties.Remove('replaceOthers')
            Save-Setting -Setting $settings
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Suspend-ProgramFirewallRule -Times 0 -Exactly
        }
    }

    Context 'Removing older versions' {
        BeforeEach {
            $settings = Get-SampleSetting
            $settings.steps += [PSCustomObject]@{
                kind = 'RemoveOldVersions'; when = 'Before'; actions = @('Install'); timeoutMinutes = 1
                namePattern = '^Sample App'; belowVersion = '2.0'
            }
            Save-Setting -Setting $settings
            $script:OldApps = @([PSCustomObject]@{
                    Name = 'Sample App 1'; Version = '1.0'; KeyName = 'one'; IsMsi = $false; UninstallString = 'x.exe'
                })
            $script:OldCode = 0
            $script:StaysListed = $false
            Mock Find-InstalledApp { $script:OldApps }
            Mock Get-UninstallCommand {
                [PSCustomObject]@{ Method = 'NSIS'; FilePath = 'uninstall.exe'; Arguments = '/S' }
            }
            Mock Invoke-TimedProcess -ParameterFilter { $FilePath -eq 'uninstall.exe' } {
                if (-not $script:StaysListed) { $script:OldApps = @() }
                [PSCustomObject]@{ ExitCode = $script:OldCode; TimedOut = $false; StillWorking = $false }
            }
        }

        It 'removes them before the install, and only looks for lower versions' {
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Find-InstalledApp -ParameterFilter { $BelowVersion -eq '2.0' }
            Should -Invoke Invoke-TimedProcess -Times 1 -Exactly -ParameterFilter { $FilePath -eq 'uninstall.exe' }
        }

        It 'only says so in a dry run, and expects nothing to be gone' {
            Invoke-Sample | Should -Be 70024
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
            Find-LogLine -Pattern 'Would run: uninstall.exe /S' | Should -Not -BeNullOrEmpty
            (Get-SampleLog)[-1] | Should -BeLike '*failed 0*'
        }

        It 'says so when there is none' {
            $script:OldApps = @()
            Invoke-Sample -Execute | Should -Be 0
            Find-LogLine -Pattern 'No version below 2.0 is installed' | Should -Not -BeNullOrEmpty
        }

        It 'returns 70021 when an old version stays in the list' {
            $script:StaysListed = $true
            Invoke-Sample -Execute | Should -Be 70021
            Find-LogLine -Pattern 'Windows still lists Sample App 1' | Should -Not -BeNullOrEmpty
        }

        It 'returns 3010 when a restart has to finish it' {
            $script:StaysListed = $true
            $script:OldCode = 3010
            Invoke-Sample -Execute | Should -Be 3010
            Find-LogLine -Pattern 'A restart is needed to finish' | Should -Not -BeNullOrEmpty
        }
    }

    Context 'Detecting an app in Store format' {
        BeforeEach {
            $settings = Get-SampleSetting
            $settings.detection = [PSCustomObject]@{ provisionedApp = 'Sample.App'; minimumVersion = '1.0' }
            Save-Setting -Setting $settings
            Mock Get-AppState { [PSCustomObject]@{ Present = $false; Version = ''; Detail = 'the app' } }
        }

        It 'never says that the app is missing to somebody who may not look' {
            Mock Test-Administrator { $false }
            Invoke-Sample -Action Detect | Should -Be 70005
            Should -Invoke Get-AppState -Times 0 -Exactly
        }

        It 'looks when an administrator asks' {
            Invoke-Sample -Action Detect | Should -Be 1
        }
    }

    Context 'An app that the uninstall leaves behind' {
        BeforeEach {
            $settings = Get-SampleSetting
            $settings.steps += [PSCustomObject]@{
                kind = 'RemoveApp'; when = 'After'; actions = @('Uninstall'); timeoutMinutes = 1
                namePattern = '^Sample Part$'; publisher = 'Sample'
            }
            Save-Setting -Setting $settings
            $script:Left = @([PSCustomObject]@{
                    Name = 'Sample Part'; Version = '1.0'; KeyName = '{1}'; IsMsi = $true; UninstallString = 'x.exe'
                })
            Mock Find-InstalledApp {
                if ($NamePattern -eq '^Sample Part$' -and $Publisher -eq 'Sample') {
                    $script:Left | Where-Object { $_.KeyName -notin $ExceptKeyName }
                }
            }
            $script:UserApps = @()
            Mock Get-UserApp { if ($NamePattern -eq '^Sample Part$') { $script:UserApps } }
            Mock Register-UserAppRemoval { }
            Mock Get-SignedInUser { }
            Mock Get-UninstallCommand {
                [PSCustomObject]@{ Method = 'MSI'; FilePath = 'part.exe'; Arguments = "/x $($App.KeyName) /qn" }
            }
            Mock Invoke-TimedProcess -ParameterFilter { $FilePath -eq 'part.exe' } {
                $script:Left = @()
                [PSCustomObject]@{ ExitCode = 0; TimedOut = $false; StillWorking = $false }
            }
        }

        It 'removes it after the uninstall, and not after the install' {
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly -ParameterFilter { $FilePath -eq 'part.exe' }
            Set-Content -LiteralPath $script:DetectionFile -Value 'app'
            $script:InstallerEffect = 'Disappears'
            Invoke-Sample -Action Uninstall -Execute | Should -Be 0
            Should -Invoke Invoke-TimedProcess -Times 1 -Exactly -ParameterFilter { $FilePath -eq 'part.exe' }
        }

        It 'is content when nothing is left' {
            $script:Left = @()
            Set-Content -LiteralPath $script:DetectionFile -Value 'app'
            $script:InstallerEffect = 'Disappears'
            Invoke-Sample -Action Uninstall -Execute | Should -Be 0
            Find-LogLine -Pattern 'Nothing named like' | Should -Not -BeNullOrEmpty
        }

        It 'removes nothing when <Reason>' -ForEach @(
            @{ Reason = 'two apps fit'; Count = 2; IsMsi = $true; Line = '2 apps match the name pattern' }
            @{
                Reason = 'Windows Installer does not manage it'; Count = 1; IsMsi = $false
                Line = "doesn't manage Sample Part"
            }
        ) {
            $script:Left = @($script:Left[0]) * $Count
            $script:Left | ForEach-Object { $_.IsMsi = $IsMsi }
            Set-Content -LiteralPath $script:DetectionFile -Value 'app'
            $script:InstallerEffect = 'Disappears'
            Invoke-Sample -Action Uninstall -Execute | Should -Be 70021
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly -ParameterFilter { $FilePath -eq 'part.exe' }
            Find-LogLine -Pattern $Line | Should -Not -BeNullOrEmpty
        }

        It 'does not wait when Windows Installer does not know what Windows lists' {
            $script:RemovalWaitSeconds = 60
            Mock Invoke-TimedProcess -ParameterFilter { $FilePath -eq 'part.exe' } {
                [PSCustomObject]@{ ExitCode = 1605; TimedOut = $false; StillWorking = $false }
            }
            Mock Start-Sleep { throw 'It waited' }
            Set-Content -LiteralPath $script:DetectionFile -Value 'app'
            $script:InstallerEffect = 'Disappears'
            Invoke-Sample -Action Uninstall -Execute | Should -Be 70021
            Find-LogLine -Pattern "Windows Installer doesn't know it for this account" | Should -Not -BeNullOrEmpty
        }

        Context 'that is there for one user only' {
            BeforeEach {
                function Add-UserApp {
                    param([string]$Sid, [string]$Code = '{1}')
                    $script:UserApps += [PSCustomObject]@{
                        Name = 'Sample Part'; Version = '1.0'; IsMsi = $true; KeyName = $Code; Sid = $Sid
                    }
                }
                Set-Content -LiteralPath $script:DetectionFile -Value 'app'
                $script:InstallerEffect = 'Disappears'
                $script:PartCode = 0
                Mock Get-SignedInUser { [PSCustomObject]@{ Name = 'PC\Sample'; Sid = 'S-1-5-21-1' } }
                Mock Resolve-UserPath { 'X:\Not there' }
                Mock Invoke-TimedProcessAsUser {
                    if ($script:PartCode -eq 0) {
                        $script:UserApps = @($script:UserApps | Where-Object { $_.Sid -ne 'S-1-5-21-1' })
                    }
                    [PSCustomObject]@{ ExitCode = $script:PartCode; TimedOut = $false; StillWorking = $false }
                }
            }

            It 'removes it as the signed-in user, also when Windows lists it for the whole PC' {
                Add-UserApp -Sid 'S-1-5-21-1'
                Invoke-Sample -Action Uninstall -Execute | Should -Be 0
                Should -Invoke Invoke-TimedProcessAsUser -Times 1 -Exactly -ParameterFilter {
                    $FilePath -eq 'part.exe' -and $Arguments -eq '/x {1} /qn' -and $User.Sid -eq 'S-1-5-21-1'
                }
                Should -Invoke Invoke-TimedProcess -Times 0 -Exactly -ParameterFilter { $FilePath -eq 'part.exe' }
                Should -Invoke Register-UserAppRemoval -Times 0 -Exactly
                Find-LogLine -Pattern 'there was nothing to remove' | Should -BeNullOrEmpty
            }

            It 'leaves it to the next sign-in of everybody else, once for each version' {
                foreach ($sid in 'S-1-5-21-1', 'S-1-5-21-2', 'S-1-5-21-3') { Add-UserApp -Sid $sid }
                Add-UserApp -Sid 'S-1-5-21-4' -Code '{2}'
                Invoke-Sample -Action Uninstall -Execute | Should -Be 0
                Should -Invoke Invoke-TimedProcessAsUser -Times 1 -Exactly
                foreach ($code in '{1}', '{2}') {
                    Should -Invoke Register-UserAppRemoval -Times 1 -Exactly -ParameterFilter {
                        $PackageId -eq 'Sample.App' -and $App.KeyName -eq $code
                    }
                }
                Find-LogLine -Pattern "at the next sign-in.*aren't signed in: 2" | Should -Not -BeNullOrEmpty
            }

            It 'leaves everything to the next sign-in when nobody is there' {
                Mock Get-SignedInUser { }
                Add-UserApp -Sid 'S-1-5-21-1'
                Invoke-Sample -Action Uninstall -Execute | Should -Be 0
                Should -Invoke Invoke-TimedProcessAsUser -Times 0 -Exactly
                Should -Invoke Register-UserAppRemoval -Times 1 -Exactly
            }

            It 'also removes another version that is there for the whole PC' {
                Add-UserApp -Sid 'S-1-5-21-1' -Code '{2}'
                # Windows lists both.
                $script:Left += [PSCustomObject]@{
                    Name = 'Sample Part'; Version = '1.0'; KeyName = '{2}'; IsMsi = $true
                }
                Invoke-Sample -Action Uninstall -Execute | Should -Be 0
                Should -Invoke Invoke-TimedProcess -Times 1 -Exactly -ParameterFilter { $Arguments -eq '/x {1} /qn' }
                Should -Invoke Invoke-TimedProcessAsUser -Times 1 -Exactly -ParameterFilter {
                    $Arguments -eq '/x {2} /qn'
                }
            }

            It 'says so when the user still has it after code <Code>, and has told the others' -ForEach @(
                @{ Code = 1603; Line = 'failed with code 1603' }
                @{ Code = 1605; Line = 'Sample Part is still there for the signed-in user' }
            ) {
                $script:PartCode = $Code
                Add-UserApp -Sid 'S-1-5-21-1'
                Add-UserApp -Sid 'S-1-5-21-2'
                Invoke-Sample -Action Uninstall -Execute | Should -Be 70021
                Find-LogLine -Pattern $Line | Should -Not -BeNullOrEmpty
                Should -Invoke Register-UserAppRemoval -Times 1 -Exactly
            }

            It 'only says so in a dry run' {
                Add-UserApp -Sid 'S-1-5-21-1'
                Add-UserApp -Sid 'S-1-5-21-2'
                Invoke-Sample -Action Uninstall | Should -Be 70024
                Should -Invoke Invoke-TimedProcessAsUser -Times 0 -Exactly
                Should -Invoke Register-UserAppRemoval -Times 0 -Exactly
                Find-LogLine -Pattern 'Would run: part\.exe.*as the signed-in user' | Should -Not -BeNullOrEmpty
                Find-LogLine -Pattern 'Would be removed at the next sign-in' | Should -Not -BeNullOrEmpty
            }

            It 'calls the removal off when the app is installed again' {
                Mock Unregister-UserAppRemoval { }
                Mock Test-Path -ParameterFilter { "$LiteralPath" -like '*Packaging.UserApp.psm1' } { $true }
                $script:Leftovers = @([PSCustomObject]@{
                        Kind = 'UserAppRemoval'; Name = 'Sample Part'; Module = 'Packaging.UserApp'
                    })
                Invoke-Sample -Action Uninstall -Execute | Should -Be 0
                Should -Invoke Unregister-UserAppRemoval -Times 0 -Exactly
                $script:InstallerEffect = 'Appears'
                Invoke-Sample -Execute | Should -Be 0
                Should -Invoke Unregister-UserAppRemoval -Times 1 -Exactly -ParameterFilter {
                    $PackageId -eq 'Sample.App'
                }
            }
        }

        It 'leaves it alone when the uninstall failed' {
            Set-Content -LiteralPath $script:DetectionFile -Value 'app'
            $script:InstallerCode = 1603
            $script:InstallerEffect = 'Nothing'
            Invoke-Sample -Action Uninstall -Execute | Should -Be 1603
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly -ParameterFilter { $FilePath -eq 'part.exe' }
        }

        It 'only says so in a dry run' {
            Invoke-Sample -Action Uninstall | Should -Be 70024
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
            Find-LogLine -Pattern 'Would run: part.exe' | Should -Not -BeNullOrEmpty
        }
    }

    Context 'An app that installs as the signed-in user' {
        BeforeEach {
            $script:Setting = Get-SampleSetting
            $script:Setting.steps[0] | Add-Member -NotePropertyName 'runAs' -NotePropertyValue 'User'
            $script:Setting.detection = [PSCustomObject]@{ productCode = '{00000000-0000-0000-0000-000000000000}' }
            Save-Setting -Setting $script:Setting
            $script:IsThere = $false
            $script:UserCode = 0
            $script:UserTemp = Join-Path -Path (Split-Path -Path $script:DetectionFile) -ChildPath 'Temp'
            $null = New-Item -Path $script:UserTemp -ItemType Directory

            Mock Get-SignedInUser { [PSCustomObject]@{ Name = 'PC\sample'; Sid = 'S-1-5-21-0' } }
            Mock Resolve-UserPath {
                $Path.Replace('%LOCALAPPDATA%\Temp', $script:UserTemp).Replace('%LOCALAPPDATA%', 'U:')
            }
            Mock Invoke-TimedProcessAsUser {
                if ($script:UserCode -eq 0) { $script:IsThere = -not $script:IsThere }
                [PSCustomObject]@{ ExitCode = $script:UserCode; TimedOut = $false; StillWorking = $false }
            }
            # Only that user has the app, so a search for the whole PC finds nothing.
            Mock Get-AppState {
                [PSCustomObject]@{
                    Present = $script:IsThere -and $OnlyUser -and $UserSid -eq 'S-1-5-21-0'; Version = '1.0'
                    Detail = 'the app'
                }
            }
            Mock Wait-AppState {
                Get-AppState -Rule $Rule -ScriptFolder $ScriptFolder -UserSid $UserSid -OnlyUser:$OnlyUser
            }
        }

        It 'installs as that user, and then finds the app in that user''s own list' {
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Invoke-TimedProcessAsUser -Times 1 -Exactly -ParameterFilter {
                $User.Sid -eq 'S-1-5-21-0' -and $Arguments -like '/i "*sample.msi" /qn /norestart*'
            }
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
        }

        It 'uninstalls as that user' {
            $script:IsThere = $true
            Invoke-Sample -Action Uninstall -Execute | Should -Be 0
            Should -Invoke Invoke-TimedProcessAsUser -Times 1 -Exactly -ParameterFilter { $Arguments -like '/x *' }
        }

        It 'finds the app with Detect' {
            $script:IsThere = $true
            Invoke-Sample -Action Detect | Should -Be 0
        }

        It 'returns 70022 for <_> when nobody is signed in' -ForEach 'Install', 'Uninstall', 'Detect' {
            Mock Get-SignedInUser { }
            Invoke-Sample -Action $_ -Execute:($_ -ne 'Detect') | Should -Be 70022
            Should -Invoke Invoke-TimedProcessAsUser -Times 0 -Exactly
        }

        It 'puts the log of Windows Installer in that user''s Temp folder, and says where it is' {
            $null = Invoke-Sample -Execute
            Should -Invoke Invoke-TimedProcessAsUser -Times 1 -Exactly -ParameterFilter {
                $folder = [regex]::Escape($script:UserTemp)
                $Arguments -match ('/l\*v "{0}.Sample\.App-HL-Install-.+-msi\.log"' -f $folder)
            }
            Find-LogLine -Pattern 'Windows Installer writes its log to .*Temp' | Should -Not -BeNullOrEmpty
        }

        It 'asks for no log when that user has no Temp folder' {
            Remove-Item -LiteralPath $script:UserTemp
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Invoke-TimedProcessAsUser -Times 1 -Exactly -ParameterFilter { $Arguments -notlike '*/l`**' }
        }

        It 'returns 70028 when the installer needs administrator rights: <Code>' -ForEach @(
            @{ Code = 740 }, @{ Code = -2147024156 }
        ) {
            $script:UserCode = $Code
            Invoke-Sample -Execute | Should -Be 70028
            (Get-SampleLog)[-1] | Should -BeLike '*70028*Msi sample.msi*'
            Find-LogLine -Pattern 'needs administrator rights' | Should -Not -BeNullOrEmpty
        }

        It 'returns 70028 and names the file when that user may not open it' {
            $script:UserCode = -2147024891
            Invoke-Sample -Execute | Should -Be 70028
            Find-LogLine -Pattern 'the signed-in user may not open .*msiexec' | Should -Not -BeNullOrEmpty
        }

        It 'keeps the installer''s own code, and says that it had no administrator rights' {
            $script:UserCode = 1603
            Invoke-Sample -Execute | Should -Be 1603
            Find-LogLine -Pattern 'code 1603\. It ran as the signed-in user without administrator rights' |
                Should -Not -BeNullOrEmpty
        }

        It 'passes 740 on when the package''s own account ran the installer' {
            Save-Setting -Setting (Get-SampleSetting)
            $script:InstallerCode = 740
            Invoke-Sample -Execute | Should -Be 740
        }

        It 'removes older versions as that user, and only that user''s own' {
            $script:Setting.steps += [PSCustomObject]@{
                kind = 'RemoveOldVersions'; when = 'Before'; actions = @('Install'); timeoutMinutes = 1
                namePattern = '^Sample App'; belowVersion = '2.0'; runAs = 'User'
            }
            Save-Setting -Setting $script:Setting
            $script:OldApps = @([PSCustomObject]@{
                    Name = 'Sample App 1'; Version = '1.0'; KeyName = 'one'; IsMsi = $false; UninstallString = 'x.exe'
                })
            Mock Find-InstalledApp { if ($OnlyUser -and $UserSid) { $script:OldApps } }
            Mock Get-UninstallCommand {
                [PSCustomObject]@{ Method = 'NSIS'; FilePath = 'uninstall.exe'; Arguments = '/S' }
            }
            Mock Invoke-TimedProcessAsUser -ParameterFilter { $FilePath -eq 'uninstall.exe' } {
                $script:OldApps = @()
                [PSCustomObject]@{ ExitCode = 0; TimedOut = $false; StillWorking = $false }
            }
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Invoke-TimedProcessAsUser -Times 1 -Exactly -ParameterFilter {
                $FilePath -eq 'uninstall.exe'
            }
        }

        It 'looks for an uninstaller with a fixed path in that user''s folder' {
            $step = $script:Setting.steps[0]
            $step.kind = 'Exe'
            $step | Add-Member -NotePropertyName 'arguments' -NotePropertyValue ([PSCustomObject]@{ Install = '/S' })
            $uninstall = [PSCustomObject]@{ path = '%LOCALAPPDATA%\Sample\remove.exe'; arguments = '/S' }
            $step | Add-Member -NotePropertyName 'uninstall' -NotePropertyValue $uninstall
            Save-Setting -Setting $script:Setting
            Invoke-Sample -Action Uninstall -Execute | Should -Be 0
            Find-LogLine -Pattern 'The uninstaller is not there: U:\\Sample\\remove\.exe' | Should -Not -BeNullOrEmpty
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
            Mock Protect-SecretFile { }
        }

        It 'takes the read access off users before anything else, also when it has to wait' {
            Mock Assert-PcReady {
                Should -Invoke Protect-SecretFile -Times 1 -Exactly -ParameterFilter { $Path -eq $script:Secret }
                throw (Get-PackageError -ExitCode 70027 -Message 'Nothing was changed')
            }
            Invoke-Sample -Execute | Should -Be 70027
            Should -Invoke Assert-PcReady -Times 1 -Exactly
            Find-LogLine -Pattern 'only administrators can read this: Files\\credentials.txt' |
                Should -Not -BeNullOrEmpty
        }

        It 'leaves them readable in a dry run' {
            Invoke-Sample | Should -Be 70024
            Should -Invoke Protect-SecretFile -Times 0 -Exactly
        }

        It 'leaves them readable, and says so, when a step runs as the signed-in user' {
            $settings = Get-Content -LiteralPath (Join-Path $script:PackageFolder 'Package.json') -Raw |
                ConvertFrom-Json
            $settings.steps[0] | Add-Member -NotePropertyName 'runAs' -NotePropertyValue 'User'
            Save-Setting -Setting $settings
            Mock Assert-PcReady { throw (Get-PackageError -ExitCode 70027 -Message 'Nothing was changed') }
            $null = Invoke-Sample -Execute
            Should -Invoke Protect-SecretFile -Times 0 -Exactly
            Find-LogLine -Pattern 'Users can read these files until they are removed' | Should -Not -BeNullOrEmpty
        }

        It 'installs all the same when that did not work, and says so' {
            Mock Protect-SecretFile { throw 'not allowed' }
            Invoke-Sample -Execute | Should -Be 0
            Find-LogLine -Pattern 'may still be able to read Files\\credentials.txt: not allowed' |
                Should -Not -BeNullOrEmpty
        }

        It 'removes them after a run that works, and never logs what is in them' {
            Invoke-Sample -Execute | Should -Be 0
            Test-Path -LiteralPath $script:Secret | Should -BeFalse
            Find-LogLine -Pattern 'Removed from this PC as marked: Files\\credentials.txt' | Should -Not -BeNullOrEmpty
            Find-LogLine -Pattern 'fake secret' | Should -BeNullOrEmpty
        }

        It 'removes them after a run that fails' {
            $script:InstallerCode = 1603
            $script:InstallerEffect = 'Nothing'
            Invoke-Sample -Execute | Should -Be 1603
            Test-Path -LiteralPath $script:Secret | Should -BeFalse
        }

        It 'keeps them when nothing was changed, so the next try works: <Why>' -ForEach @(
            @{ Why = 'the app is open'; Code = 70027 }, @{ Why = 'the disk is too full'; Code = 70030 }
            @{ Why = 'a restart is pending'; Code = 70031 }, @{ Why = 'nobody is signed in'; Code = 70022 }
            @{ Why = 'somebody is busy'; Code = 70029 }
        ) {
            Mock Assert-PcReady { throw (Get-PackageError -ExitCode $Code -Message 'Nothing was changed') }
            Invoke-Sample -Execute | Should -Be $Code
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
            Test-Path -LiteralPath $script:Secret | Should -BeTrue
            Mock Assert-PcReady { }
            Invoke-Sample -Execute | Should -Be 0
            Test-Path -LiteralPath $script:Secret | Should -BeFalse
        }

        It 'keeps them when another install was running' {
            $script:InstallerCode = 1618
            $script:InstallerEffect = 'Nothing'
            Invoke-Sample -Execute | Should -Be 1618
            Test-Path -LiteralPath $script:Secret | Should -BeTrue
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

        It 'tells the installer where the files of the package are' {
            Remove-Item -LiteralPath $script:DetectionFile
            $script:InstallerEffect = 'Appears'
            $script:Setting.steps[0].arguments.Install = '/configure "{files}\Install.xml"'
            Save-Setting -Setting $script:Setting
            Invoke-Sample -Execute | Should -Be 0
            $wanted = '/configure "{0}\Install.xml"' -f (Join-Path $script:PackageFolder 'Files')
            Should -Invoke Invoke-TimedProcess -Times 1 -Exactly -ParameterFilter { $Arguments -eq $wanted }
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
            @(Find-LogLine -Pattern 'Found by name: Sample App [12]').Count | Should -Be 2
        }

        It 'removes nothing and returns 70026 when no silent way is known, and logs the registered command' {
            Mock Get-UninstallCommand { }
            Invoke-Sample -Action Uninstall -Execute | Should -Be 70026
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
            Find-LogLine -Pattern 'registered is: x.exe' | Should -Not -BeNullOrEmpty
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

        It 'returns 3010 when the app stays in the list until a restart' {
            $script:InstallerEffect = 'Nothing'
            $script:InstallerCode = 3010
            Invoke-Sample -Action Uninstall -Execute | Should -Be 3010
        }

        It 'looks at the apps of the signed-in user when the step runs as that user' {
            Mock Get-SignedInUser { [PSCustomObject]@{ Name = 'PC\sample'; Sid = 'S-1-5-21-0' } }
            Mock Invoke-TimedProcessAsUser {
                Remove-Item -LiteralPath $script:DetectionFile
                [PSCustomObject]@{ ExitCode = 0; TimedOut = $false; StillWorking = $false }
            }
            $script:Setting.steps[0] | Add-Member -NotePropertyName 'runAs' -NotePropertyValue 'User'
            Save-Setting -Setting $script:Setting
            Invoke-Sample -Action Uninstall -Execute | Should -Be 0
            Should -Invoke Find-InstalledApp -ParameterFilter { $UserSid -eq 'S-1-5-21-0' -and $OnlyUser }
            Should -Invoke Find-InstalledApp -Times 0 -Exactly -ParameterFilter { -not $UserSid -or -not $OnlyUser }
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

        It 'returns 70003 for arguments when the package has two main installers' {
            $second = $script:Setting.steps[0].PSObject.Copy()
            $script:Setting.steps += $second
            Save-Setting -Setting $script:Setting
            Invoke-Sample -Execute -InstallerArguments 'LANG=1033' | Should -Be 70003
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
        }

        It 'returns 70003 for -InstallPath when the package does not support it' {
            Save-Setting -Setting (Get-SampleSetting)
            Invoke-Sample -Execute -InstallPath 'D:\Apps' | Should -Be 70003
        }
    }

    Context 'A desktop shortcut on request' {
        BeforeEach {
            $settings = Get-SampleSetting
            $settings.steps += [PSCustomObject]@{
                kind = 'Shortcut'; when = 'After'; actions = @('Install', 'Uninstall'); timeoutMinutes = 1
                name = 'Sample App'; target = 'sample.exe'; onRequest = $true
            }
            Save-Setting -Setting $settings
            Mock Add-DesktopShortcut { 'Sample App.lnk' }
            Mock Remove-DesktopShortcut { $true }
        }

        It 'adds nothing when nobody asked for it' {
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Add-DesktopShortcut -Times 0 -Exactly
        }

        It 'adds it with -DesktopShortcut' {
            Invoke-Sample -Execute -DesktopShortcut | Should -Be 0
            Should -Invoke Add-DesktopShortcut -Times 1 -Exactly -ParameterFilter { $Name -eq 'Sample App' }
            Should -Invoke Save-ShortcutRecord -Times 1 -Exactly -ParameterFilter {
                $PackageId -eq 'Sample.App' -and $Name -eq 'Sample App'
            }
        }

        It 'writes down only a shortcut of its own: <Case>' -ForEach @(
            @{ Case = 'made by the installer'; IsOwn = $false; Saved = 0 }
            @{ Case = 'made by an earlier run'; IsOwn = $true; Saved = 1 }
        ) {
            $script:IsOwnShortcut = $IsOwn
            # It is found on the public desktop, where the package's own shortcut goes.
            Mock Get-ShortcutProgram {
                [PSCustomObject]@{ Path = 'Sample App.lnk'; Target = 'sample.exe'; Opens = 'sample.exe' }
            }
            Invoke-Sample -Execute -DesktopShortcut | Should -Be 0
            Should -Invoke Save-ShortcutRecord -Times $Saved -Exactly
            Should -Invoke Remove-ShortcutRecord -Times (1 - $Saved) -Exactly
        }

        It 'only says so in a dry run' {
            Invoke-Sample -DesktopShortcut | Should -Be 70024
            Should -Invoke Add-DesktopShortcut -Times 0 -Exactly
            Get-SampleLog | Where-Object { $_ -like "*Would create the desktop shortcut 'Sample App'*" } |
                Should -Not -BeNullOrEmpty
        }

        It 'only says so in a dry run of Uninstall' {
            Invoke-Sample -Action Uninstall | Should -Be 70024
            Should -Invoke Remove-DesktopShortcut -Times 0 -Exactly
            Find-LogLine -Pattern "Would remove the desktop shortcut 'Sample App'" | Should -Not -BeNullOrEmpty
        }

        It 'removes it on Uninstall without the argument' {
            Set-Content -LiteralPath $script:DetectionFile -Value 'app'
            $script:InstallerEffect = 'Disappears'
            Invoke-Sample -Action Uninstall -Execute | Should -Be 0
            Should -Invoke Remove-DesktopShortcut -Times 1 -Exactly
            Should -Invoke Remove-ShortcutRecord -Times 1 -Exactly -ParameterFilter { $Name -eq 'Sample App' }
        }

        It 'returns 70003 with another action' {
            Invoke-Sample -Action Uninstall -Execute -DesktopShortcut | Should -Be 70003
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
        }

        It 'returns 70003 when the package has no shortcut to add' {
            Save-Setting -Setting (Get-SampleSetting)
            Invoke-Sample -Execute -DesktopShortcut | Should -Be 70003
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
        }
    }

    Context 'A shortcut on each user''s own desktop' {
        BeforeEach {
            $settings = Get-SampleSetting
            $settings.steps += [PSCustomObject]@{
                kind = 'Shortcut'; when = 'After'; actions = @('Install', 'Uninstall'); timeoutMinutes = 1
                name = 'Sample'; appName = 'Sample App'; desktop = 'EachUser'; removeInstallerShortcut = $true
            }
            Save-Setting -Setting $settings
            Mock Find-InstalledApp { [PSCustomObject]@{ DisplayIcon = 'icon.exe' } }
            Mock Find-AppProgram { [PSCustomObject]@{ Path = 'a.lnk'; Target = 'found.exe'; Opens = 'found.exe' } }
            Mock Initialize-UserShortcut { 'Shortcut.lnk' }
            Mock Save-Shortcut { }
            Mock Register-UserShortcut { }
            Mock Unregister-UserShortcut { $true }
            Mock Clear-UserShortcut { $false }
            Mock Remove-InstallerShortcut { 'Sample App' }
            Mock Get-SignedInUser { [PSCustomObject]@{ Name = 'PC\sample'; Sid = 'S-1-5-21-1' } }
            $script:UserCode = 0
            Mock Invoke-TimedProcessAsUser {
                [PSCustomObject]@{ ExitCode = $script:UserCode; TimedOut = $false; StillWorking = $false }
            }
        }

        It 'finds the program, updates the signed-in user and removes the installer''s shortcut' {
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Find-AppProgram -Times 1 -Exactly -ParameterFilter {
                $AppName -eq 'Sample App' -and $Icon -eq 'icon.exe'
            }
            Should -Invoke Save-Shortcut -Times 1 -Exactly -ParameterFilter { $CopyFrom -eq 'a.lnk' }
            Should -Invoke Register-UserShortcut -Times 1 -Exactly -ParameterFilter { $Name -eq 'Sample' }
            Should -Invoke Invoke-TimedProcessAsUser -Times 1 -Exactly
            Should -Invoke Remove-InstallerShortcut -Times 1 -Exactly -ParameterFilter { $Target -eq 'found.exe' }
        }

        It 'says so when the user''s desktop stays as it is' {
            $script:UserCode = 10
            Invoke-Sample -Execute | Should -Be 0
            @(Get-SampleLog) -like '*desktop alone: they got this shortcut before' | Should -Not -BeNullOrEmpty
            @(Get-SampleLog) -like '*Updated the signed-in*' | Should -BeNullOrEmpty
        }

        It 'works when nobody is signed in' {
            Mock Get-SignedInUser { }
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Invoke-TimedProcessAsUser -Times 0 -Exactly
        }

        It 'returns 70021 when the program is not clear or the desktop can''t be updated' {
            $script:UserCode = 1
            Invoke-Sample -Execute | Should -Be 70021
            Mock Find-AppProgram { throw 'not clear' }
            Invoke-Sample -Execute | Should -Be 70021
        }

        It 'removes it for everyone on Uninstall' {
            Set-Content -LiteralPath $script:DetectionFile -Value 'app'
            $script:InstallerEffect = 'Disappears'
            Invoke-Sample -Action Uninstall -Execute | Should -Be 0
            Should -Invoke Unregister-UserShortcut -Times 1 -Exactly
            Should -Invoke Clear-UserShortcut -Times 1 -Exactly -ParameterFilter { $DoneSid -eq 'S-1-5-21-1' }
            Should -Invoke Find-AppProgram -Times 0 -Exactly
        }
    }

    Context 'A program without an installer' {
        BeforeEach {
            $program = Join-Path $script:PackageFolder 'Files\sample.exe'
            Set-Content -LiteralPath $program -Value 'program' -Encoding ASCII
            $script:CopySetting = Get-SampleSetting
            $script:CopySetting.steps = @([PSCustomObject]@{
                    kind = 'Copy'; when = 'Main'; actions = @('Install', 'Uninstall'); timeoutMinutes = 5
                    file = 'sample.exe'; folder = '%ProgramFiles%\Sample App'; name = 'Sample App'; version = '2.0'
                    publisher = 'Sample'; addToPath = $true
                })
            $hash = (Get-FileHash -LiteralPath $program).Hash
            $script:CopySetting.files | Add-Member -NotePropertyName 'Files\sample.exe' -NotePropertyValue $hash
            Save-Setting -Setting $script:CopySetting
            $script:Copied = $null
            $script:AppFolder = Split-Path $script:DetectionFile
            Mock Resolve-AppFolder { $script:AppFolder }
            Mock Get-CopiedApp { $script:Copied }
            Mock Get-FolderProgram { }
            Mock Install-AppFolder { Set-Content -LiteralPath $script:DetectionFile -Value 'app' }
            Mock Remove-AppFolder { Remove-Item -LiteralPath $script:DetectionFile }
            Mock Register-CopiedApp { }
            Mock Unregister-CopiedApp { }
            Mock Update-MachinePath { $true }
        }

        It 'copies every file, lists the program and adds its folder to the PATH' {
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Install-AppFolder -Times 1 -Exactly -ParameterFilter {
                ($File | Sort-Object) -join ',' -eq 'sample.exe,sample.msi' -and $Folder -eq $script:AppFolder
            }
            Should -Invoke Register-CopiedApp -Times 1 -Exactly -ParameterFilter {
                $Name -eq 'Sample App' -and $Version -eq '2.0' -and $Publisher -eq 'Sample'
            }
            Should -Invoke Update-MachinePath -Times 1 -Exactly -ParameterFilter { -not $Remove }
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
        }

        It 'never copies a secret file' {
            $secret = [PSCustomObject]@{ file = 'Files\sample.msi'; neededFor = @('Install') }
            $script:CopySetting | Add-Member -NotePropertyName 'removeAfterRun' -NotePropertyValue @($secret)
            Save-Setting -Setting $script:CopySetting
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Install-AppFolder -Times 1 -Exactly -ParameterFilter { "$File" -eq 'sample.exe' }
        }

        It 'changes nothing in a dry run' {
            Invoke-Sample | Should -Be 70024
            Should -Invoke Install-AppFolder -Times 0 -Exactly
            Should -Invoke Update-MachinePath -Times 0 -Exactly
            Find-LogLine -Pattern 'Would copy 2 files' | Should -Not -BeNullOrEmpty
        }

        It 'takes the folder out of the PATH when a new version does not want it there' {
            $script:Copied = [PSCustomObject]@{ Folder = $script:AppFolder; Version = '1.0' }
            $script:CopySetting.steps[0].addToPath = $false
            Save-Setting -Setting $script:CopySetting
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Update-MachinePath -Times 1 -Exactly -ParameterFilter { $Remove }
            Should -Invoke Update-MachinePath -Times 0 -Exactly -ParameterFilter { -not $Remove }
        }

        It 'takes only an earlier folder that is not used any more out of the PATH: <Earlier>' -ForEach @(
            @{ Earlier = 'another folder'; Times = 1 }, @{ Earlier = 'the same folder'; Times = 0 }
        ) {
            $folder = $script:AppFolder
            if ($Times) { $folder = 'old folder' }
            $script:Copied = [PSCustomObject]@{ Folder = $folder; Version = '1.0' }
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Update-MachinePath -Times $Times -Exactly -ParameterFilter {
                $Remove -and $Folder -eq 'old folder'
            }
            Should -Invoke Update-MachinePath -Times $Times -Exactly -ParameterFilter { $Remove }
            Should -Invoke Update-MachinePath -Times 1 -Exactly -ParameterFilter { -not $Remove }
        }

        It 'returns 70027 and changes nothing while the program runs: <Action>' -ForEach @(
            @{ Action = 'Install' }, @{ Action = 'Uninstall' }
        ) {
            $script:Copied = [PSCustomObject]@{ Folder = $script:AppFolder; Version = '1.0' }
            Mock Get-FolderProgram { 'sample (1)' }
            Invoke-Sample -Action $Action -Execute | Should -Be 70027
            Should -Invoke Install-AppFolder -Times 0 -Exactly
            Should -Invoke Remove-AppFolder -Times 0 -Exactly
        }

        It 'removes the folder, the PATH entry and the listing on Uninstall' {
            $script:Copied = [PSCustomObject]@{ Folder = $script:AppFolder; Version = '2.0' }
            Set-Content -LiteralPath $script:DetectionFile -Value 'app'
            Invoke-Sample -Action Uninstall -Execute | Should -Be 0
            Should -Invoke Remove-AppFolder -Times 1 -Exactly
            Should -Invoke Unregister-CopiedApp -Times 1 -Exactly
            Should -Invoke Update-MachinePath -Times 1 -Exactly -ParameterFilter { $Remove }
        }

        It 'returns 0 on Uninstall when it was not there' {
            Invoke-Sample -Action Uninstall -Execute | Should -Be 0
            Should -Invoke Remove-AppFolder -Times 0 -Exactly
        }

        It 'refuses -InstallPath' {
            Invoke-Sample -Execute -InstallPath 'D:\Apps' | Should -Be 70003
        }
    }

    Context 'A value for every user' {
        BeforeEach {
            $settings = Get-SampleSetting
            $settings.steps += [PSCustomObject]@{
                kind = 'UserSetting'; when = 'After'; actions = @('Install', 'Uninstall'); timeoutMinutes = 1
                name = 'License'; key = 'Software\Sample'; valueName = 'Accepted'; value = 1
            }
            Save-Setting -Setting $settings
            Mock Register-UserSetting { }
            Mock Unregister-UserSetting { $true }
            Mock Get-UserSettingCommand { [PSCustomObject]@{ FilePath = 'reg.exe'; Arguments = 'add' } }
            Mock Get-SignedInUser { [PSCustomObject]@{ Name = 'Sample'; Sid = 'S-1-5-21-1' } }
            Mock Invoke-TimedProcessAsUser {
                [PSCustomObject]@{ ExitCode = $script:UserCode; TimedOut = $script:UserTimedOut }
            }
            $script:UserCode = 0
            $script:UserTimedOut = $false
        }

        It 'returns 70021 when it took too long for the signed-in user' {
            $script:UserTimedOut = $true
            Invoke-Sample -Execute | Should -Be 70021
        }

        It 'registers it, and sets it for the signed-in user at once' {
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Register-UserSetting -Times 1 -Exactly -ParameterFilter { $Setting.Value -eq 1 }
            Should -Invoke Invoke-TimedProcessAsUser -Times 1 -Exactly
        }

        It 'returns 70021 when the signed-in user could not get it' {
            $script:UserCode = 1
            Invoke-Sample -Execute | Should -Be 70021
        }

        It 'only says so in a dry run' {
            Invoke-Sample | Should -Be 70024
            Should -Invoke Register-UserSetting -Times 0 -Exactly
        }

        It 'stops it on Uninstall' {
            Set-Content -LiteralPath $script:DetectionFile -Value 'app'
            $script:InstallerEffect = 'Disappears'
            Invoke-Sample -Action Uninstall -Execute | Should -Be 0
            Should -Invoke Unregister-UserSetting -Times 1 -Exactly -ParameterFilter {
                $Setting.Key -eq 'Software\Sample' -and $Setting.ValueName -eq 'Accepted'
            }
        }
    }

    Context 'What an earlier version left behind' {
        BeforeEach {
            function Get-TestLeftover {
                param([string]$Kind, [string]$Module)
                [PSCustomObject]@{
                    Kind = $Kind; Name = 'Old'; Module = $Module; Key = 'Software\Old'; ValueName = 'Accepted'
                }
            }
            $shortcut = Get-TestLeftover -Kind 'Shortcut' -Module 'Packaging.Shortcut'
            $userShortcut = Get-TestLeftover -Kind 'UserShortcut' -Module 'Packaging.UserShortcut'
            $setting = Get-TestLeftover -Kind 'UserSetting' -Module 'Packaging.UserSetting'
            $script:Leftovers = $shortcut, $userShortcut, $setting
            $script:IsOwnShortcut = $true
            $script:Order = @()
            Mock Remove-DesktopShortcut { $script:Order += 'shortcut'; $true }
            Mock Unregister-UserShortcut { $true }
            Mock Clear-UserShortcut { $true }
            Mock Unregister-UserSetting { $true }
            Mock Get-SignedInUser { }
            Mock Get-FolderProgram { }
            Mock Update-MachinePath { $true }
            Mock Remove-AppFolder { $script:Order += 'program' }
            Mock Unregister-CopiedApp { }
            Mock Get-CopiedApp { [PSCustomObject]@{ Folder = 'Old'; Version = '1.0' } }
            Mock Suspend-CopiedApp { $script:Order += 'aside' }
            Mock Restore-CopiedApp { $script:Order += 'back'; $true }
            Mock Remove-SuspendedApp { $script:Order += 'gone'; $true }
        }

        It 'removes the shortcuts and the value after <Action>' -ForEach @(
            @{ Action = 'Install'; Effect = 'Appears' }, @{ Action = 'Uninstall'; Effect = 'Disappears' }
        ) {
            if ($Action -eq 'Uninstall') { Set-Content -LiteralPath $script:DetectionFile -Value 'app' }
            $script:InstallerEffect = $Effect
            Invoke-Sample -Action $Action -Execute | Should -Be 0
            Should -Invoke Get-Leftover -Times 1 -Exactly -ParameterFilter {
                $PackageId -eq 'Sample.App' -and $Step[0].kind -eq 'Msi'
            }
            Should -Invoke Remove-DesktopShortcut -Times 1 -Exactly -ParameterFilter { $Name -eq 'Old' }
            Should -Invoke Remove-ShortcutRecord -Times 1 -Exactly -ParameterFilter { $Name -eq 'Old' }
            Should -Invoke Unregister-UserShortcut -Times 1 -Exactly
            Should -Invoke Clear-UserShortcut -Times 1 -Exactly
            Should -Invoke Unregister-UserSetting -Times 1 -Exactly -ParameterFilter {
                $Setting.Key -eq 'Software\Old' -and $Setting.ValueName -eq 'Accepted'
            }
        }

        It 'leaves a shortcut alone that is not its own any more, and forgets it' {
            $script:IsOwnShortcut = $false
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Remove-DesktopShortcut -Times 0 -Exactly
            Should -Invoke Remove-ShortcutRecord -Times 1 -Exactly
            Find-LogLine -Pattern "Left alone, .*Shortcut 'Old'" | Should -Not -BeNullOrEmpty
        }

        It 'keeps all of it when the install fails' {
            $script:InstallerCode = 1603
            Invoke-Sample -Execute | Should -Be 1603
            Should -Invoke Remove-DesktopShortcut -Times 0 -Exactly
            Should -Invoke Unregister-UserShortcut -Times 0 -Exactly
            Should -Invoke Unregister-UserSetting -Times 0 -Exactly
        }

        It 'only says so in a dry run' {
            $script:Leftovers += Get-TestLeftover -Kind 'Program' -Module 'Packaging.Copy'
            Invoke-Sample | Should -Be 70024
            Should -Invoke Remove-DesktopShortcut -Times 0 -Exactly
            Should -Invoke Unregister-UserShortcut -Times 0 -Exactly
            Should -Invoke Unregister-UserSetting -Times 0 -Exactly
            $script:Order | Should -BeNullOrEmpty
            @(Find-LogLine -Pattern "Would remove .*'Old' of an earlier version").Count | Should -Be 3
            Find-LogLine -Pattern 'Would move Old aside, and remove it once' | Should -Not -BeNullOrEmpty
        }

        It 'moves a copied program aside before the installer runs, and removes it afterwards' {
            $script:Leftovers = @(Get-TestLeftover -Kind 'Program' -Module 'Packaging.Copy')
            Mock Invoke-TimedProcess {
                $script:Order += 'installer'
                Set-Content -LiteralPath $script:DetectionFile -Value 'app'
                [PSCustomObject]@{ ExitCode = 0; TimedOut = $false; StillWorking = $false }
            }
            Invoke-Sample -Execute | Should -Be 0
            $script:Order -join ',' | Should -Be 'aside,installer,gone'
            Should -Invoke Suspend-CopiedApp -Times 1 -Exactly -ParameterFilter { $PackageId -eq 'Sample.App' }
        }

        It 'puts the copied program back when <Reason>' -ForEach @(
            @{ Reason = 'the installer fails'; Code = 1603; Effect = 'Nothing'; Expected = 1603 }
            @{ Reason = 'the app is not there afterwards'; Code = 0; Effect = 'Nothing'; Expected = 70025 }
        ) {
            $script:Leftovers = @(Get-TestLeftover -Kind 'Program' -Module 'Packaging.Copy')
            $script:InstallerCode = $Code
            $script:InstallerEffect = $Effect
            Invoke-Sample -Execute | Should -Be $Expected
            $script:Order -join ',' | Should -Be 'aside,back'
            Find-LogLine -Pattern 'earlier version is back in its place' | Should -Not -BeNullOrEmpty
        }

        It 'keeps the installer''s code and says where the program is when it can''t go back' {
            $script:Leftovers = @(Get-TestLeftover -Kind 'Program' -Module 'Packaging.Copy')
            $script:InstallerCode = 1603
            Mock Restore-CopiedApp { throw 'Other files are in D:\New' }
            Invoke-Sample -Execute | Should -Be 1603
            Find-LogLine -Pattern 'Put back the program of an earlier version.*Other files' |
                Should -Not -BeNullOrEmpty
        }

        It 'says that the install worked but the old copy is still there' {
            $script:Leftovers = @(Get-TestLeftover -Kind 'Program' -Module 'Packaging.Copy')
            Mock Remove-SuspendedApp { throw 'in use' }
            Invoke-Sample -Execute | Should -Be 70021
        }

        It 'removes a copied program for good with an uninstall, also one that was moved aside' {
            Set-Content -LiteralPath $script:DetectionFile -Value 'app'
            $script:InstallerEffect = 'Disappears'
            $script:Leftovers = @(Get-TestLeftover -Kind 'Program' -Module 'Packaging.Copy')
            Invoke-Sample -Action Uninstall -Execute | Should -Be 0
            $script:Order -join ',' | Should -Be 'gone,program'
            Should -Invoke Update-MachinePath -Times 1 -Exactly -ParameterFilter { $Remove -and $Folder -eq 'Old' }
            Should -Invoke Unregister-CopiedApp -Times 1 -Exactly
        }

        It 'returns 70027 and changes nothing while that program runs' {
            $script:Leftovers = @(Get-TestLeftover -Kind 'Program' -Module 'Packaging.Copy')
            Mock Get-FolderProgram { 'old (1)' }
            Invoke-Sample -Execute | Should -Be 70027
            $script:Order | Should -BeNullOrEmpty
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
        }

        It 'installs all the same, and warns, when the package was built without the module' {
            $script:Leftovers += Get-TestLeftover -Kind 'Program' -Module 'Packaging.Copy'
            foreach ($name in 'Copy', 'Shortcut', 'UserShortcut', 'UserSetting') {
                Remove-Item -LiteralPath (Join-Path $script:PackageFolder "Modules\Packaging.$name.psm1")
            }
            Invoke-Sample -Execute | Should -Be 0
            @(Find-LogLine -Pattern '\[Warning\].*An earlier version left this behind').Count | Should -Be 4
            Should -Invoke Remove-DesktopShortcut -Times 0 -Exactly
            $script:Order | Should -BeNullOrEmpty
        }

        It 'returns 70021 when one can''t be removed, and removes the others' {
            Mock Remove-DesktopShortcut { throw 'in use' }
            Invoke-Sample -Execute | Should -Be 70021
            Should -Invoke Unregister-UserSetting -Times 1 -Exactly
            # Still written down, so the next run tries again.
            Should -Invoke Remove-ShortcutRecord -Times 0 -Exactly
        }

        It 'installs all the same when it can''t look' {
            Mock Get-Leftover { throw 'broken' }
            Invoke-Sample -Execute | Should -Be 0
            Find-LogLine -Pattern '\[Warning\].*Not checked for what .*broken' | Should -Not -BeNullOrEmpty
        }
    }

    Context 'The app is open' {
        BeforeEach {
            $settings = Get-SampleSetting
            $settings | Add-Member -NotePropertyName 'refuseWhenOpen' -NotePropertyValue @('sample')
            Save-Setting -Setting $settings
        }

        It 'changes nothing and returns 70027 for <_>' -ForEach 'Install', 'Uninstall' {
            Mock Get-RunningProgram { 'sample (2)' }
            Invoke-Sample -Action $_ -Execute | Should -Be 70027
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
            @(Get-SampleLog) -like '*Nothing was changed*open: sample (2)*' | Should -Not -BeNullOrEmpty
        }

        It 'only says so in a dry run' {
            Mock Get-RunningProgram { 'sample (2)' }
            Invoke-Sample | Should -Be 70024
            @(Get-SampleLog) -like '*Would stop with 70027*sample (2)*' | Should -Not -BeNullOrEmpty
        }

        It 'goes on when nobody has it open' {
            Mock Get-RunningProgram { }
            Invoke-Sample -Execute | Should -Be 0
        }
    }

    Context 'Waiting for a better moment' {
        BeforeEach {
            # Time only passes while the package waits.
            $script:Now = [datetime]'2027-01-01 08:00'
            $script:Waited = 0
            Mock Get-Date { $script:Now }
            Mock Start-Sleep { $script:Now = $script:Now.AddSeconds($Seconds); $script:Waited += $Seconds }
            $script:OpenUntil = 5
            Mock Get-RunningProgram { if ($script:Waited -lt $script:OpenUntil * 60) { 'sample (2)' } }
            Mock Get-SignedInUser { [PSCustomObject]@{ Name = 'PC\sample'; Sid = 'S-1-5-21-0' } }
            Mock Test-MicrophoneInUse { $false }
            Mock Test-LowBattery { $false }
            $script:Wait = [PSCustomObject]@{ minutes = 60 }
            $script:Settings = Get-SampleSetting
            $script:Settings | Add-Member -NotePropertyMembers @{ refuseWhenOpen = @('sample'); wait = $script:Wait }
            Save-Setting -Setting $script:Settings
        }

        It 'installs as soon as the app is closed' {
            Invoke-Sample -Execute | Should -Be 0
            $script:Waited | Should -Be 300
            Should -Invoke Invoke-TimedProcess -Times 1 -Exactly
            Find-LogLine -Pattern 'Waiting up to 60 minutes, because this is open: sample' | Should -Not -BeNullOrEmpty
            Find-LogLine -Pattern 'Nothing is in the way any more' | Should -Not -BeNullOrEmpty
        }

        It 'changes nothing and returns 70027 when it is still open after the wait' {
            $script:OpenUntil = 999
            $script:Wait.minutes = 2
            Save-Setting -Setting $script:Settings
            Invoke-Sample -Execute | Should -Be 70027
            $script:Waited | Should -Be 120
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
        }

        It 'goes on after the wait when the package says so' {
            $script:OpenUntil = 999
            $script:Wait | Add-Member -NotePropertyName 'thenGoOn' -NotePropertyValue $true
            Save-Setting -Setting $script:Settings
            Invoke-Sample -Execute | Should -Be 0
            $script:Waited | Should -Be 3600
            Find-LogLine -Pattern '\[Warning\].*Goes on after 60 minutes, although this is open' |
                Should -Not -BeNullOrEmpty
        }

        It 'never goes on with a low battery' {
            $script:OpenUntil = 0
            $script:Wait | Add-Member -NotePropertyMembers @{ thenGoOn = $true; busy = @('Battery') }
            Save-Setting -Setting $script:Settings
            Mock Test-LowBattery { $true }
            Invoke-Sample -Execute | Should -Be 70029
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
        }

        It 'waits for somebody in a call, and shares one wait with the open app' {
            $script:Wait | Add-Member -NotePropertyName 'busy' -NotePropertyValue @('Microphone')
            $script:Wait.minutes = 10
            Save-Setting -Setting $script:Settings
            Mock Test-MicrophoneInUse { $true }
            Invoke-Sample -Execute | Should -Be 70029
            $script:Waited | Should -Be 600
            (Get-SampleLog) -match 'because the microphone is in use' | Should -Not -BeNullOrEmpty
        }

        It 'waits until the presentation is over' {
            $script:OpenUntil = 0
            $script:Wait | Add-Member -NotePropertyName 'busy' -NotePropertyValue @('Presentation')
            Save-Setting -Setting $script:Settings
            Mock Test-Presentation { $script:Waited -lt 180 }
            Invoke-Sample -Execute | Should -Be 0
            $script:Waited | Should -Be 180
            Should -Invoke Test-Presentation -ParameterFilter { $User.Sid -eq 'S-1-5-21-0' }
            Find-LogLine -Pattern 'because somebody presents or uses the full screen' | Should -Not -BeNullOrEmpty
        }

        It 'goes on when nobody is signed in' {
            $script:OpenUntil = 0
            $script:Wait | Add-Member -NotePropertyName 'busy' -NotePropertyValue @('Microphone')
            Save-Setting -Setting $script:Settings
            Mock Get-SignedInUser { }
            Mock Test-MicrophoneInUse { $true }
            Invoke-Sample -Execute | Should -Be 0
        }

        It 'goes on with a warning when a check does not work' {
            $script:OpenUntil = 0
            $script:Wait | Add-Member -NotePropertyName 'busy' -NotePropertyValue @('Microphone')
            Save-Setting -Setting $script:Settings
            Mock Test-MicrophoneInUse { throw 'no access' }
            Invoke-Sample -Execute | Should -Be 0
            Find-LogLine -Pattern '\[Warning\].*Could not check this: Microphone. no access' |
                Should -Not -BeNullOrEmpty
        }

        It 'looks at the PC and the package again after the wait' {
            $script:Settings | Add-Member -NotePropertyName 'skipInstallFrom' -NotePropertyValue '1.0'
            Save-Setting -Setting $script:Settings
            Mock Get-AppState { [PSCustomObject]@{ Present = $script:Waited -gt 0; Version = '1.0'; Detail = 'app' } }
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly

            $script:Waited = 0
            $script:Settings.PSObject.Properties.Remove('skipInstallFrom')
            Save-Setting -Setting $script:Settings
            $msi = Join-Path $script:PackageFolder 'Files\sample.msi'
            Mock Get-RunningProgram {
                if ($script:Waited) { Set-Content -LiteralPath $msi -Value 'changed' } else { 'sample (2)' }
            }
            Invoke-Sample -Execute | Should -Be 70010
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
        }

        It 'does not wait in a dry run' {
            Invoke-Sample | Should -Be 70024
            $script:Waited | Should -Be 0
            Find-LogLine -Pattern 'Would wait up to 60 minutes first' | Should -Not -BeNullOrEmpty
        }

        It 'waits for a program it will replace, and never goes on while that is open' {
            $script:OpenUntil = 0
            $script:Wait | Add-Member -NotePropertyName 'thenGoOn' -NotePropertyValue $true
            Save-Setting -Setting $script:Settings
            $script:Leftovers = [PSCustomObject]@{ Kind = 'Program'; Name = 'D:\Old'; Module = 'Packaging.Copy' }
            Mock Get-FolderProgram { 'old (1)' } -ParameterFilter { $Folder -eq 'D:\Old' }
            Invoke-Sample -Execute | Should -Be 70027
            $script:Waited | Should -Be 3600
        }

        It 'finds the app by its own folder' {
            $script:Settings.refuseWhenOpen = @()
            $script:Settings | Add-Member -NotePropertyName 'refuseWhenAppOpen' -NotePropertyValue '^Sample App'
            $script:Wait.minutes = 0
            # The package needs the signed-in user for its detection. The app is still one of the whole PC.
            $script:Settings.detection = @([PSCustomObject]@{ registryKey = 'HKCU\Software\Sample' })
            Save-Setting -Setting $script:Settings
            Mock Find-InstalledApp { [PSCustomObject]@{ InstallLocation = 'D:\Apps\Sample'; DisplayIcon = '' } }
            Mock Get-FolderProgram { 'sample (1)' } -ParameterFilter { $Folder -eq 'D:\Apps\Sample' -and $OnlyDesktop }
            Invoke-Sample -Execute | Should -Be 70027
            $script:Waited | Should -Be 0
            Should -Invoke Find-InstalledApp -ParameterFilter { $NamePattern -eq '^Sample App' }
            Should -Invoke Find-InstalledApp -Times 0 -Exactly -ParameterFilter { $UserSid }
        }
    }

    Context 'The updater of the app itself' {
        BeforeEach {
            $script:Step = [PSCustomObject]@{
                kind = 'Updater'; when = 'After'; actions = @('Install', 'Uninstall'); timeoutMinutes = 1
                name = 'Sample App'; mode = 'TurnOff'
                values = @([PSCustomObject]@{ key = 'SOFTWARE\Policies\Sample'; name = 'Update'; value = 0 })
            }
            $script:Settings = Get-SampleSetting
            $script:Settings.steps += $script:Step
            Save-Setting -Setting $script:Settings
            $script:State = 'Set'
            Mock Set-UpdaterValue { $script:State }
            Mock Get-UpdaterState { $script:State }
            Mock Reset-UpdaterValue { $true }
            Mock Test-ManagedPC { $false }
        }

        It 'turns it off after the install, and takes that back with the uninstall' {
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Set-UpdaterValue -Times 1 -Exactly -ParameterFilter {
                $PackageId -eq 'Sample.App' -and $Setting.name -eq 'Update'
            }
            Should -Invoke Test-ManagedPC -Times 0 -Exactly
            $script:InstallerEffect = 'Disappears'
            Invoke-Sample -Action Uninstall -Execute | Should -Be 0
            Should -Invoke Reset-UpdaterValue -Times 1 -Exactly
            Should -Invoke Set-UpdaterValue -Times 1 -Exactly
        }

        It 'changes nothing in a dry run of <Action>' -ForEach @(
            @{ Action = 'Install'; Text = 'Would set Update = 0' }
            @{ Action = 'Uninstall'; Text = 'Would take back Update = 0' }
        ) {
            $script:State = 'Missing'
            Invoke-Sample -Action $Action | Should -Be 70024
            Find-LogLine -Pattern $Text | Should -Not -BeNullOrEmpty
            Should -Invoke Set-UpdaterValue -Times 0 -Exactly
            Should -Invoke Reset-UpdaterValue -Times 0 -Exactly
        }

        It 'only looks when Group Policy does it: <State>' -ForEach @(
            @{ State = 'Missing'; Text = '\[Warning\].*has not set this yet' }
            @{ State = 'Same'; Text = '\[Info\].*by somebody else' }
            @{ State = 'Other'; Text = '\[Warning\].*another value' }
        ) {
            $script:State = $State
            $script:Step.mode = 'Check'
            Save-Setting -Setting $script:Settings
            Invoke-Sample -Execute | Should -Be 0
            Find-LogLine -Pattern $Text | Should -Not -BeNullOrEmpty
            Should -Invoke Set-UpdaterValue -Times 0 -Exactly
        }

        It 'returns 70021 when the value can not be set' {
            Mock Set-UpdaterValue { throw 'Update could not be set' }
            Invoke-Sample -Execute | Should -Be 70021
        }

        It 'warns where the app ignores the value' {
            $script:Step | Add-Member -NotePropertyName 'onlyManaged' -NotePropertyValue $true
            Save-Setting -Setting $script:Settings
            Invoke-Sample -Execute | Should -Be 0
            Find-LogLine -Pattern '\[Warning\].*still updates itself here' | Should -Not -BeNullOrEmpty
        }

        It 'takes back what an earlier version set: <IsOwn>' -ForEach @(@{ IsOwn = $true }, @{ IsOwn = $false }) {
            $script:IsOwnValue = $IsOwn
            Mock Reset-UpdaterValue { $script:IsOwnValue }
            Save-Setting -Setting (Get-SampleSetting)
            $script:Leftovers = [PSCustomObject]@{
                Kind = 'Updater'; Name = 'Old'; Module = 'Packaging.Updater'
                Key = 'SOFTWARE\Policies\Old'; ValueName = 'Old'
            }
            Invoke-Sample -Execute | Should -Be 0
            Should -Invoke Reset-UpdaterValue -Times 1 -Exactly -ParameterFilter {
                $Setting.key -eq 'SOFTWARE\Policies\Old' -and $Setting.name -eq 'Old'
            }
            $text = if ($IsOwn) { "Removed Updater 'Old'" } else { 'because somebody changed it' }
            Find-LogLine -Pattern $text | Should -Not -BeNullOrEmpty
        }
    }

    Context 'Room on the disk and a pending restart' {
        BeforeEach {
            $script:Checks = [PSCustomObject]@{ freeSpaceMB = 500 }
            $script:Settings = Get-SampleSetting
            $script:Settings | Add-Member -NotePropertyName 'checks' -NotePropertyValue $script:Checks
            Save-Setting -Setting $script:Settings
            $script:Free = 500
            Mock Get-FreeSpace { $script:Free }
            $script:Reason = @()
            Mock Get-RestartReason { $script:Reason }
        }

        It 'installs with just enough room' {
            Invoke-Sample -Execute | Should -Be 0
        }

        It 'changes nothing and returns 70030 with too little room' {
            $script:Free = 499
            Invoke-Sample -Execute | Should -Be 70030
            Should -Invoke Invoke-TimedProcess -Times 0 -Exactly
            Find-LogLine -Pattern 'has 499 MB free, and this package needs 500 MB' | Should -Not -BeNullOrEmpty
        }

        It 'still uninstalls on a full disk that waits for a restart' {
            $script:Free = 0
            $script:Reason = 'an update'
            $script:Checks | Add-Member -NotePropertyName 'pendingRestart' -NotePropertyValue 'Stop'
            Save-Setting -Setting $script:Settings
            Set-Content -LiteralPath $script:DetectionFile -Value 'app'
            $script:InstallerEffect = 'Disappears'
            Invoke-Sample -Action Uninstall -Execute | Should -Be 0
        }

        It 'returns <Code> with a pending restart and the choice <Choice>' -ForEach @(
            @{ Choice = 'Warn'; Code = 0 }, @{ Choice = 'Stop'; Code = 70031 }
        ) {
            $script:Reason = 'an update', 'a new name'
            $script:Checks | Add-Member -NotePropertyName 'pendingRestart' -NotePropertyValue $Choice
            Save-Setting -Setting $script:Settings
            Invoke-Sample -Execute | Should -Be $Code
            Find-LogLine -Pattern 'Windows waits for a restart: an update, and a new name' | Should -Not -BeNullOrEmpty
        }

        It 'only says so in a dry run' {
            $script:Free = 0
            Invoke-Sample | Should -Be 70024
            Find-LogLine -Pattern 'Would stop with 70030, because' | Should -Not -BeNullOrEmpty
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
        It 'names the programs that were closed, also when the step failed' {
            Mock Get-OpenProgram { 'before' }
            Mock Get-ClosedProgram { 'chrome (9)', 'updater (1)' }
            $script:InstallerCode = 1603
            Invoke-Sample -Execute | Should -Be 1603
            @(Get-SampleLog) -like '*`[Warning`]*closed during the Install: chrome (9), updater (1)' |
                Should -Not -BeNullOrEmpty
        }

        It 'has the agreed file name, line format, start line and end line' {
            Invoke-Sample -Execute | Should -Be 0
            # Beside the log is the result file, with the same name.
            $files = @(Get-ChildItem -Path (Join-Path $script:LogRoot 'Sample.App') -Filter '*.log')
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
            Find-LogLine -Pattern 'Before: the app is not present' | Should -Not -BeNullOrEmpty
            Find-LogLine -Pattern 'After: the app is present' | Should -Not -BeNullOrEmpty
        }

        It 'also records a refusal' {
            Invoke-Sample -Action Install -UnknownArgument '-Excute' | Should -Be 70003
            (Get-SampleLog)[-1] | Should -BeLike '*Failed, exit code 70003*'
        }
    }
}

Describe 'Default values of scripts' {
    # With powershell.exe -File, Windows PowerShell 5.1 fills in these variables only after the default values.
    It 'has none that needs the script''s own folder in <Name>' -ForEach @(
        Get-ChildItem -Path (Join-Path $PSScriptRoot '..') -Recurse -Filter '*.ps1' |
            Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' } |
            ForEach-Object { @{ Name = $_.Name; Path = $_.FullName } }
    ) {
        $tokens = $null
        $parseErrors = $null
        $script = [System.Management.Automation.Language.Parser]::ParseFile($Path, [ref]$tokens, [ref]$parseErrors)
        [string]$script.ParamBlock | Should -Not -Match '\$(PSScriptRoot|PSCommandPath|MyInvocation)\b'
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
