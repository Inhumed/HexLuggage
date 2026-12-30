#Requires -Version 5.1
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0'; MaximumVersion = '5.99.99' }
<#
.SYNOPSIS
    Pester 5 tests for the Packaging modules.
#>

BeforeAll {
    Get-Module -Name 'Packaging.*' | Remove-Module
    $moduleFolder = Join-Path -Path $PSScriptRoot -ChildPath '..\src\Package\Modules'
    foreach ($name in 'Logging', 'Settings', 'Process', 'Detection', 'Installer', 'Secrets') {
        Import-Module -Name (Join-Path $moduleFolder "Packaging.$name.psm1") -Force
    }
    # Firewall and shortcut commands exist only on Windows, where the pipeline runs these tests.
    foreach ($name in 'Firewall', 'Shortcut') {
        Import-Module -Name (Join-Path $moduleFolder "Packaging.$name.psm1") -Force
    }
    $script:Root = (Get-Item -Path 'TestDrive:\').FullName
}

Describe 'Packaging.Logging' {
    AfterEach { Close-PackageLog }

    It 'never overwrites a log from the same second' {
        Mock -ModuleName Packaging.Logging Get-Date { '20260102_030405' }
        $first = Open-PackageLog -Folder (Join-Path $script:Root 'same') -Name 'Sample.App-HL-Install'
        $second = Open-PackageLog -Folder (Join-Path $script:Root 'same') -Name 'Sample.App-HL-Install'
        $second | Should -Be ($first -replace '\.log$', '-2.log')
    }

    It 'keeps one event on one line and keeps accents' {
        $path = Open-PackageLog -Folder (Join-Path $script:Root 'text') -Name 'Sample'
        $accent = [string][char]0xE9
        Write-PackageLog -Message "first`r`nsecond $accent" 6>$null
        $lines = @(Get-Content -LiteralPath $path -Encoding UTF8)
        $lines.Count | Should -Be 1
        $lines[0] | Should -BeLike "*first second $accent"
    }

    It 'uses the temp folder when the log folder cannot be created' {
        $blocker = Join-Path $script:Root 'a-file'
        Set-Content -LiteralPath $blocker -Value 'x'
        $path = Open-PackageLog -Folder (Join-Path $blocker 'logs') -Name 'Sample' 3>$null
        try {
            $path | Should -BeLike "$([System.IO.Path]::GetTempPath())*"
        } finally {
            Remove-Item -LiteralPath $path
        }
    }

    It 'does not stop the caller when a line cannot be written' {
        $null = Open-PackageLog -Folder (Join-Path $script:Root 'locked') -Name 'Sample'
        Mock -ModuleName Packaging.Logging Add-Content { throw 'disk full' }
        { Write-PackageLog -Message 'text' 6>$null 3>$null } | Should -Not -Throw
    }
}

Describe 'Packaging.Process' {
    BeforeAll { $script:PowerShell = (Get-Process -Id $PID).Path }

    It 'returns the exit code of the program' {
        $quick = '-NoProfile -Command "exit 70"'
        $result = Invoke-TimedProcess -FilePath $script:PowerShell -Arguments $quick -TimeoutSeconds 60
        $result.ExitCode | Should -Be 70
        $result.TimedOut | Should -BeFalse
    }

    It 'ends a program that passes the time limit' {
        $watch = [System.Diagnostics.Stopwatch]::StartNew()
        $slow = '-NoProfile -Command "Start-Sleep -Seconds 60"'
        $result = Invoke-TimedProcess -FilePath $script:PowerShell -Arguments $slow -TimeoutSeconds 2
        $result.TimedOut | Should -BeTrue
        $watch.Elapsed.TotalSeconds | Should -BeLessThan 30
    }

    It 'throws when the program does not exist' {
        { Invoke-TimedProcess -FilePath (Join-Path $script:Root 'none.exe') -TimeoutSeconds 5 } | Should -Throw
    }
}

Describe 'Ending what a program started' {
    It 'also ends the child of a program that passes the time limit' {
        $marker = "packaging-test-$([guid]::NewGuid())"
        $shell = (Get-Process -Id $PID).Path
        $inner = "-NoProfile -Command `"Start-Sleep -Seconds 120 # $marker`""
        $inner = $inner -replace '"', '\"'
        $outer = "-NoProfile -Command `"Start-Process -FilePath '$shell' -Wait -ArgumentList '$inner'`""
        $result = Invoke-TimedProcess -FilePath $shell -Arguments $outer -TimeoutSeconds 15
        $result.TimedOut | Should -BeTrue
        Start-Sleep -Seconds 1
        $left = Get-CimInstance -ClassName Win32_Process | Where-Object { $_.CommandLine -like "*$marker*" }
        $left | Should -BeNullOrEmpty
    }
}

Describe 'Packaging.Detection' {
    BeforeAll {
        $script:Key = 'HKLM:\SOFTWARE\PackagingTest'
        $null = New-Item -Path $script:Key -Force
        $null = New-ItemProperty -Path $script:Key -Name 'Version' -Value '2.10.1'
        function Get-TestState {
            param([hashtable[]]$Rule, [string]$UserSid)
            $rules = @($Rule | ForEach-Object { [PSCustomObject]$_ })
            Get-AppState -Rule $rules -ScriptFolder $script:Root -UserSid $UserSid
        }
    }

    AfterAll { Remove-Item -Path $script:Key -Recurse }

    It 'reads Windows variables in the path' {
        $env:PACKAGING_TEST = $script:Root
        Set-Content -LiteralPath (Join-Path $script:Root 'here.txt') -Value 'x'
        try {
            (Get-TestState -Rule @{ file = '%PACKAGING_TEST%\here.txt' }).Present | Should -BeTrue
            (Get-TestState -Rule @{ file = '%PACKAGING_TEST%\gone.txt' }).Present | Should -BeFalse
        } finally {
            Remove-Item -Path 'Env:\PACKAGING_TEST'
        }
    }

    It 'throws for a variable that does not exist, instead of saying the app is missing' {
        { Get-TestState -Rule @{ file = '%NO_SUCH_VARIABLE%\app.exe' } } | Should -Throw '*does not exist here*'
    }

    It 'compares registry versions as numbers: at least <Minimum> is <Present>' -ForEach @(
        @{ Minimum = '2.9'; Present = $true }, @{ Minimum = '2.10.1'; Present = $true }
        @{ Minimum = '2.10.1.0'; Present = $true }, @{ Minimum = '2.11'; Present = $false }
    ) {
        $rule = @{ registryKey = 'HKLM\SOFTWARE\PackagingTest'; valueName = 'Version'; minimumVersion = $Minimum }
        (Get-TestState -Rule $rule).Present | Should -Be $Present
    }

    It 'checks a registry key and an exact value' {
        $key = 'HKLM\SOFTWARE\PackagingTest'
        (Get-TestState -Rule @{ registryKey = $key }).Present | Should -BeTrue
        (Get-TestState -Rule @{ registryKey = "$key\None" }).Present | Should -BeFalse
        (Get-TestState -Rule @{ registryKey = $key; valueName = 'Version'; equals = '2.10.1' }).Present | Should -BeTrue
        (Get-TestState -Rule @{ registryKey = $key; valueName = 'Version'; equals = '2.10' }).Present | Should -BeFalse
        (Get-TestState -Rule @{ registryKey = $key; valueName = 'None' }).Present | Should -BeFalse
    }

    It 'needs every rule to be true, and names the one that is not' {
        $rules = @{ registryKey = 'HKLM\SOFTWARE\PackagingTest' }, @{ registryKey = 'HKLM\SOFTWARE\None' }
        $state = Get-TestState -Rule $rules
        $state.Present | Should -BeFalse
        $state.Detail | Should -BeLike '*None*'
    }

    It 'says a product code that Windows does not list is not there' {
        (Get-TestState -Rule @{ productCode = '{00000000-0000-0000-0000-000000000000}' }).Present | Should -BeFalse
    }

    It 'reads script code <Code> as <Present>' -ForEach @(
        @{ Code = 0; Present = $true }, @{ Code = 1; Present = $false }
    ) {
        Set-Content -LiteralPath (Join-Path $script:Root 'Test-It.ps1') -Value "exit $Code"
        (Get-TestState -Rule @{ script = 'Test-It.ps1' }).Present | Should -Be $Present
    }

    It 'throws for any other script code' {
        Set-Content -LiteralPath (Join-Path $script:Root 'Test-It.ps1') -Value 'exit 5'
        { Get-TestState -Rule @{ script = 'Test-It.ps1' } } | Should -Throw '*instead of 0 or 1*'
    }

    It 'looks in the signed-in user''s own files and registry' {
        $sid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
        (Get-TestState -Rule @{ registryKey = 'HKCU\Software' } -UserSid $sid).Present | Should -BeTrue
        (Get-TestState -Rule @{ file = '%USERPROFILE%\NTUSER.DAT' } -UserSid $sid).Present | Should -BeTrue
        { Get-TestState -Rule @{ registryKey = 'HKCU\Software' } } | Should -Throw '*Nobody is signed in*'
    }

    It 'stops waiting at the time limit' {
        $rule = [PSCustomObject]@{ file = Join-Path $script:Root 'never.txt' }
        $state = Wait-AppState -Rule $rule -ScriptFolder $script:Root -Present $true -TimeoutSeconds 1
        $state.Present | Should -BeFalse
    }
}

Describe 'Packaging.Installer: commands and codes' {
    It 'quotes paths and picks the right switch for <Action>' -ForEach @(
        @{ Action = 'Install'; Switch = '/i' }, @{ Action = 'Uninstall'; Switch = '/x' }
        @{ Action = 'Repair'; Switch = '/fomus' }
    ) {
        $command = Get-MsiCommand -Action $Action -Product 'D:\My Files\a.msi' -LogPath 'D:\Logs\a-msi.log'
        $command.Arguments | Should -Be "$Switch `"D:\My Files\a.msi`" /qn /norestart /l*v `"D:\Logs\a-msi.log`""
    }

    It 'adds transforms, patches and properties' {
        $options = @{
            Transform = 'D:\a.mst', 'D:\b.mst'; Patch = 'D:\c.msp'; Property = [ordered]@{ A = 'x "y"'; B = 1 }
        }
        $command = Get-MsiCommand -Action Install -Product 'D:\a.msi' @options
        $expected = '/i "D:\a.msi" TRANSFORMS="D:\a.mst;D:\b.mst" PATCH="D:\c.msp" A="x ""y""" B="1" /qn /norestart'
        $command.Arguments | Should -Be $expected
    }

    It 'reads <Code> as <Meaning>' -ForEach @(
        @{ Code = 0; Meaning = 'Success' }, @{ Code = 1707; Meaning = 'Success' }
        @{ Code = 3010; Meaning = 'Restart' }, @{ Code = 1641; Meaning = 'Restart' }
        @{ Code = 5; Meaning = 'Success' }, @{ Code = 8; Meaning = 'Restart' }
        @{ Code = 1605; Meaning = 'NotInstalled' }
        @{ Code = 1603; Meaning = 'Failed' }, @{ Code = 1618; Meaning = 'Failed' }, @{ Code = -1; Meaning = 'Failed' }
    ) {
        Get-InstallerResult -ExitCode $Code -SuccessCode 5 -RestartCode 8 -IsMsi | Should -Be $Meaning
    }

    It 'gives 1605 no special meaning for an EXE' {
        Get-InstallerResult -ExitCode 1605 | Should -Be 'Failed'
    }

    It 'reads MSI properties from the command line' {
        $properties = ConvertTo-MsiProperty -Text ' LANG=1033 NAME="two ""words""" EMPTY= '
        $properties.Count | Should -Be 3
        $properties.LANG | Should -Be '1033'
        $properties.NAME | Should -Be 'two "words"'
        $properties.EMPTY | Should -Be ''
    }

    It 'refuses <Text> for an MSI' -ForEach @(
        @{ Text = '/qb' }, @{ Text = 'LANG=1033 /l*v x.log' }, @{ Text = 'REBOOT=Force' }, @{ Text = 'REMOVE=ALL' }
        @{ Text = 'TRANSFORMS=x.mst' }, @{ Text = 'lang=1033' }, @{ Text = 'A="open' }, @{ Text = 'A="x"/qb' }
    ) {
        { ConvertTo-MsiProperty -Text $Text } | Should -Throw
    }

    It 'refuses <Text> for an EXE' -ForEach @(
        @{ Text = '/passive' }, @{ Text = '/LANG=en /SILENT' }, @{ Text = '--uninstall' }, @{ Text = '/LOG="x"' }
        @{ Text = '/D=D:\Apps' }, @{ Text = '/DIR=x' }, @{ Text = '/qb!' }, @{ Text = '/l*v x' }
        @{ Text = 'REBOOT=Force' }, @{ Text = '/forcerestart' }
    ) {
        Get-ArgumentProblem -Text $Text | Should -Not -BeNullOrEmpty
    }

    It 'accepts <Text> for an EXE' -ForEach @(
        @{ Text = '/LANG=en' }, @{ Text = '/TASKS="desktopicon,data"' }
        @{ Text = '--no-telemetry' }, @{ Text = 'ICON=0' }
    ) {
        Get-ArgumentProblem -Text $Text | Should -BeNullOrEmpty
    }
}

Describe 'Packaging.Installer: finding and removing by name' {
    BeforeAll {
        $script:ListKey = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall'
        $script:Program = Join-Path $script:Root 'my app\uninstall.exe'
        $null = New-Item -Path (Split-Path $script:Program) -ItemType Directory
        Set-Content -LiteralPath $script:Program -Value 'not a real program'
        function Add-TestApp {
            param([string]$KeyName, [hashtable]$Value)
            $null = New-Item -Path "$script:ListKey\$KeyName" -Force
            foreach ($name in $Value.Keys) {
                $null = New-ItemProperty -Path "$script:ListKey\$KeyName" -Name $name -Value $Value[$name]
            }
        }
        Add-TestApp -KeyName 'PkgTest1' -Value @{
            DisplayName = 'Pkg Test 1.0'; DisplayVersion = '1.0'; Publisher = 'Sample'
        }
        Add-TestApp -KeyName 'PkgTest2' -Value @{
            DisplayName = 'Pkg Test 2.0'; DisplayVersion = '2.0'; Publisher = 'Other'
        }
        Add-TestApp -KeyName 'PkgTest3' -Value @{ DisplayName = 'Pkg Test 3.0' }
        Add-TestApp -KeyName 'PkgTest4' -Value @{ DisplayName = 'Pkg Test part'; SystemComponent = 1 }

        function Get-TestCommand {
            param([hashtable]$App, [string]$SilentArguments)
            $values = @{
                Name = 'Sample App'; KeyName = 'Sample'; IsMsi = $false; IsBundle = $false
                UninstallString = ''; QuietUninstallString = ''
            }
            foreach ($name in $App.Keys) { $values[$name] = $App[$name] }
            Get-UninstallCommand -App ([PSCustomObject]$values) -SilentArguments $SilentArguments
        }
    }

    AfterAll { Remove-Item -Path "$script:ListKey\PkgTest*" -Recurse }

    It 'matches names in any case and leaves out hidden parts' {
        $apps = @(Find-InstalledApp -NamePattern '^pkg test')
        $apps.Count | Should -Be 3
    }

    It 'can limit publisher and version, and never guesses a missing version' {
        @(Find-InstalledApp -NamePattern '^Pkg Test' -Publisher 'Sample').KeyName | Should -Be 'PkgTest1'
        @(Find-InstalledApp -NamePattern '^Pkg Test' -HighestVersion '1.0').KeyName | Should -Be 'PkgTest1'
        @(Find-InstalledApp -NamePattern '^Pkg Test' -BelowVersion '1.0').Count | Should -Be 0
        @(Find-InstalledApp -NamePattern '^Pkg Test' -BelowVersion '9').Count | Should -Be 2
    }

    It 'removes an MSI by its product code' {
        $code = '{11111111-2222-3333-4444-555555555555}'
        $command = Get-TestCommand -App @{ KeyName = $code; IsMsi = $true; UninstallString = "MsiExec.exe /I$code" }
        $command.Arguments | Should -Be "/x `"$code`" /qn /norestart"
    }

    It 'uses the known arguments for Inno Setup, even when the app has a quiet command' {
        $app = @{ KeyName = 'App_is1'; UninstallString = "`"$script:Program`"" }
        $app.QuietUninstallString = "`"$script:Program`" /SILENT"
        $command = Get-TestCommand -App $app
        $command.FilePath | Should -Be $script:Program
        $command.Arguments | Should -Be '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART'
    }

    It 'keeps the registered arguments of a WiX bundle' {
        $command = Get-TestCommand -App @{ IsBundle = $true; UninstallString = "`"$script:Program`" /uninstall" }
        $command.Arguments | Should -Be '/uninstall /quiet /norestart'
    }

    It 'uses the quiet command of any other app' {
        (Get-TestCommand -App @{ QuietUninstallString = "`"$script:Program`" /q" }).Arguments | Should -Be '/q'
    }

    It 'reads a path with a space and without quotes' {
        $command = Get-TestCommand -App @{ QuietUninstallString = "$script:Program /q" }
        $command.FilePath | Should -Be $script:Program
    }

    It 'recognizes NSIS from the file' {
        $nsis = Join-Path $script:Root 'nsis.exe'
        Set-Content -LiteralPath $nsis -Value 'x name="Nullsoft.NSIS.exehead" x' -Encoding ASCII
        (Get-TestCommand -App @{ UninstallString = $nsis }).Arguments | Should -Be '/S'
    }

    It 'falls back to the arguments from the package' {
        $command = Get-TestCommand -App @{ UninstallString = $script:Program } -SilentArguments '--quiet'
        $command.Arguments | Should -Be '--quiet'
    }

    It 'returns nothing when no silent way is known or the uninstaller is missing' {
        Get-TestCommand -App @{ UninstallString = $script:Program } | Should -BeNullOrEmpty
        $gone = Join-Path $script:Root 'gone.exe'
        Get-TestCommand -App @{ UninstallString = $gone } -SilentArguments '/S' | Should -BeNullOrEmpty
    }
}

Describe 'Packaging.Firewall' {
    BeforeAll {
        $script:Rule = [PSCustomObject]@{
            name = 'Pkg [Test] in'; direction = 'Inbound'; action = 'Block'; localPort = '49999'
        }
    }

    AfterAll { Get-NetFirewallRule -Group 'Packaging.Test' -ErrorAction SilentlyContinue | Remove-NetFirewallRule }

    It 'adds a rule once, also when it runs twice, and removes only that rule' {
        Add-PackageFirewallRule -PackageId 'Packaging.Test' -Rule $script:Rule
        Add-PackageFirewallRule -PackageId 'Packaging.Test' -Rule $script:Rule
        $stored = @(Get-NetFirewallRule -Group 'Packaging.Test')
        $stored.Count | Should -Be 1
        ($stored[0] | Get-NetFirewallPortFilter).LocalPort | Should -Be '49999'
        Remove-PackageFirewallRule -PackageId 'Another.Test' -Name $script:Rule.name | Should -BeFalse
        Remove-PackageFirewallRule -PackageId 'Packaging.Test' -Name $script:Rule.name | Should -BeTrue
        Remove-PackageFirewallRule -PackageId 'Packaging.Test' -Name $script:Rule.name | Should -BeFalse
    }
}

Describe 'Packaging.Shortcut' {
    It 'creates and removes a shortcut on the shared desktop' {
        $target = Join-Path ([System.Environment]::SystemDirectory) 'notepad.exe'
        $path = Add-DesktopShortcut -Name 'Packaging Test' -Target $target -Arguments '/x'
        Test-Path -LiteralPath $path | Should -BeTrue
        Remove-DesktopShortcut -Name 'Packaging Test' | Should -BeTrue
        Test-Path -LiteralPath $path | Should -BeFalse
        Remove-DesktopShortcut -Name 'Packaging Test' | Should -BeFalse
    }

    It 'throws when the target is missing' {
        { Add-DesktopShortcut -Name 'Packaging Test' -Target (Join-Path $script:Root 'none.exe') } | Should -Throw
    }
}

Describe 'Packaging.Secrets' {
    It 'reads back what was hidden, and never stores it as plain text' {
        $folder = Join-Path $script:Root 'secrets'
        $null = New-Item -Path $folder -ItemType Directory
        New-PackageSecretKey -FilesFolder $folder
        $value = New-Object -TypeName securestring
        foreach ($letter in 'fake-value-1'.ToCharArray()) { $value.AppendChar($letter) }
        Set-PackageSecret -Name 'First' -Value $value -FilesFolder $folder
        Set-PackageSecret -Name 'Second' -Value $value -FilesFolder $folder

        Get-Content -LiteralPath (Join-Path $folder 'Secrets.json') -Raw | Should -Not -BeLike '*fake-value*'
        $read = Get-PackageSecret -Name 'First' -FilesFolder $folder
        (New-Object -TypeName pscredential -ArgumentList 'x', $read).GetNetworkCredential().Password |
            Should -Be 'fake-value-1'
        { Get-PackageSecret -Name 'None' -FilesFolder $folder } | Should -Throw
        { New-PackageSecretKey -FilesFolder $folder } | Should -Throw '*already a key*'
    }
}
