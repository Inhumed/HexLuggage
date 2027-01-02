#Requires -Version 5.1
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0'; MaximumVersion = '5.99.99' }
<#
.SYNOPSIS
    Pester 5 tests for the Packaging modules.
#>

BeforeAll {
    Get-Module -Name 'Packaging.*' | Remove-Module
    $moduleFolder = Join-Path -Path $PSScriptRoot -ChildPath '..\src\Package\Modules'
    foreach ($name in 'Rights', 'Logging', 'Settings', 'Process', 'Detection', 'Installer', 'Secrets') {
        Import-Module -Name (Join-Path $moduleFolder "Packaging.$name.psm1") -Force
    }
    # Firewall and shortcut commands exist only on Windows, where the pipeline runs these tests.
    foreach ($name in 'Firewall', 'Shortcut', 'UserShortcut', 'Copy', 'UserSetting', 'UserApp', 'Leftover', 'Ready',
        'Updater', 'Presentation') {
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
            Close-PackageLog
            Remove-Item -LiteralPath $path
        }
    }

    It 'does not stop the caller when a line cannot be written' {
        $null = Open-PackageLog -Folder (Join-Path $script:Root 'locked') -Name 'Sample'
        InModuleScope Packaging.Logging { $script:LogWriter.Dispose() }
        $warnings = Write-PackageLog -Message 'text' 6>$null 3>&1
        $warnings | Should -BeLike 'Could not write to the log*'
    }

    It "takes another name when somebody has one that Windows Installer's log would get" {
        Mock -ModuleName Packaging.Logging Get-Date { '20260102_030405' }
        $folder = Join-Path $script:Root 'planted'
        $null = New-Item -Path (Join-Path $folder 'Sample-20260102_030405-msi.log') -ItemType File -Force
        Open-PackageLog -Folder $folder -Name 'Sample' | Should -BeLike '*Sample-20260102_030405-2.log'
    }

    Context 'for a run with administrator rights' {
        BeforeEach {
            $script:Folder = Join-Path $script:Root ([guid]::NewGuid())
            $script:Aside = ''
            Mock -ModuleName Packaging.Logging Initialize-ProtectedFolder {
                $null = New-Item -Path $Path -ItemType Directory -Force
                $script:Aside
            }
            Mock -ModuleName Packaging.Logging Assert-ProtectedFolder { }
        }

        It 'protects the folder, and looks again while the log is open' {
            Mock -ModuleName Packaging.Logging Assert-ProtectedFolder {
                if (-not (Get-ChildItem -LiteralPath $Path -Filter '*.log')) { throw 'the log is not open' }
            }
            Open-PackageLog -Folder $script:Folder -Name 'Sample' -Protected | Should -BeLike "$($script:Folder)*"
            Should -Invoke -ModuleName Packaging.Logging Initialize-ProtectedFolder -Times 1 -Exactly
            Should -Invoke -ModuleName Packaging.Logging Assert-ProtectedFolder -Times 1 -Exactly
        }

        It 'says after the first line that it did not trust a folder' {
            $script:Aside = 'X:\old'
            $path = Open-PackageLog -Folder $script:Folder -Name 'Sample' -Protected
            Write-PackageLog -Message 'Start' 6>$null
            Write-PackageLog -Message 'Next' 6>$null
            $lines = @(Get-Content -LiteralPath $path)
            $lines.Count | Should -Be 3
            $lines[0] | Should -BeLike '*Start'
            $lines[1] | Should -BeLike '*`[Warning`]*the old one is now called X:\old'
        }

        It 'uses a folder of its own in the temp folder when somebody swapped the folder' {
            Mock -ModuleName Packaging.Logging Assert-ProtectedFolder {
                if ($Path -eq $script:Folder) { throw 'This is a link' }
            }
            $path = Open-PackageLog -Folder $script:Folder -Name 'Sample' -Protected 3>$null
            try {
                Split-Path $path | Split-Path -Leaf | Should -Match '^Packaging-[0-9a-f-]{36}$'
                Write-PackageLog -Message 'Start' 6>$null
                @(Get-Content -LiteralPath $path)[1] | Should -BeLike "*Could not write a log in*This is a link*"
                # A note that no line followed belongs to that log, and not to the next one.
                $unused = Open-PackageLog -Folder $script:Folder -Name 'Sample' -Protected 3>$null
                $next = Open-PackageLog -Folder (Join-Path $script:Root 'next') -Name 'Sample' -Protected
                Write-PackageLog -Message 'Start' 6>$null
                @(Get-Content -LiteralPath $next).Count | Should -Be 1
                Remove-Item -LiteralPath (Split-Path $unused) -Recurse
            } finally {
                Close-PackageLog
                Remove-Item -LiteralPath (Split-Path $path) -Recurse
            }
        }
    }
}

Describe 'Packaging.Rights' {
    Context 'who can change what' {
        BeforeEach {
            $script:Folder = Join-Path $script:Root 'Install\Applications\Sample.App'
            $null = New-Item -Path $script:Folder -ItemType Directory -Force
            $script:Lists = @{}
            Mock -ModuleName Packaging.Rights Get-OwnSid { 'S-1-5-21-1-500' }
            Mock -ModuleName Packaging.Rights Get-AccountName { "name of $Sid" }
            Mock -ModuleName Packaging.Rights Get-AccessList {
                if ($script:Lists.ContainsKey($Path)) { return $script:Lists[$Path] }
                # SYSTEM, administrators, Windows' own installers and this account. Users read.
                $all = 0x1F01FF
                [PSCustomObject]@{
                    Owner = 'S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464'
                    Rules = @(
                        foreach ($sid in 'S-1-5-18', 'S-1-5-32-544', 'S-1-5-21-1-500') {
                            [PSCustomObject]@{ Sid = $sid; Rights = $all; OnlyInside = $false }
                        }
                        [PSCustomObject]@{ Sid = 'S-1-5-32-545'; Rights = 0x1200A9; OnlyInside = $false })
                }
            }
            function Use-AccessList {
                param([string]$Path, [string]$Owner = 'S-1-5-18', [int]$Rights = 0x1200A9, [string]$Sid = 'S-1-5-11',
                    [switch]$OnlyInside)
                $script:Lists[$Path] = [PSCustomObject]@{
                    Owner = $Owner; Rules = @(
                        [PSCustomObject]@{ Sid = $Sid; Rights = $Rights; OnlyInside = [bool]$OnlyInside })
                }
            }
        }

        It 'finds a folder where users can change only what is made in it' {
            Use-AccessList -Path $script:Folder -Rights 0x1301BF -OnlyInside
            @(Get-OpenPlace -Folder $script:Folder).Count | Should -Be 1
        }

        It 'leaves out what Windows gives to whoever makes a new file' {
            Use-AccessList -Path $script:Folder -Rights 0x10000000 -Sid 'S-1-3-0' -OnlyInside
            @(Get-OpenPlace -Folder $script:Folder).Count | Should -Be 0
        }

        It 'finds nothing when users can only read' {
            @(Get-OpenPlace -Folder $script:Folder).Count | Should -Be 0
        }

        It 'finds a folder where users may <Right>' -ForEach @(
            @{ Right = 'add files'; Rights = 0x2 }, @{ Right = 'add folders'; Rights = 0x4 }
            @{ Right = 'change attributes'; Rights = 0x100 }, @{ Right = 'change more attributes'; Rights = 0x10 }
            @{ Right = 'delete inside'; Rights = 0x40 }, @{ Right = 'delete'; Rights = 0x10000 }
            @{ Right = 'change permissions'; Rights = 0x40000 }, @{ Right = 'take ownership'; Rights = 0x80000 }
            @{ Right = 'write in general'; Rights = 0x40000000 }, @{ Right = 'do everything'; Rights = 0x10000000 }
        ) {
            Use-AccessList -Path $script:Folder -Rights $Rights
            $found = @(Get-OpenPlace -Folder $script:Folder)
            $found.Count | Should -Be 1
            $found[0].Path | Should -Be $script:Folder
            $found[0].Accounts | Should -Be 'name of S-1-5-11'
        }

        It 'finds a file inside that somebody else owns' {
            $file = Join-Path $script:Folder 'Package.json'
            Use-AccessList -Path $file -Owner 'S-1-5-21-1-1001'
            (Get-OpenPlace -Folder $script:Folder -Inside $file).Accounts | Should -Be 'name of S-1-5-21-1-1001'
        }

        It 'only minds a folder above it when users can rename or delete it' {
            $above = Split-Path (Split-Path $script:Folder)
            Use-AccessList -Path $above -Rights 0x6
            @(Get-OpenPlace -Folder $script:Folder).Count | Should -Be 0
            Use-AccessList -Path $above -Rights 0x10000 -OnlyInside
            @(Get-OpenPlace -Folder $script:Folder).Count | Should -Be 0
            Use-AccessList -Path $above -Rights 0x10000
            (Get-OpenPlace -Folder $script:Folder).Path | Should -Be $above
        }
    }

    It 'finds the folder with the packages for <Folder>' -Skip:($env:OS -ne 'Windows_NT') -ForEach @(
        @{ Folder = 'X:\Install\Applications\Sample.App'; Expected = 'X:\Install' }
        @{ Folder = 'X:\Company\Install\Tools\Sample.App'; Expected = 'X:\Company\Install' }
        @{ Folder = 'X:\Applications\Sample.App'; Expected = $null }
        @{ Folder = 'X:\Install\Other\Sample.App'; Expected = $null }
        @{ Folder = "$env:ProgramData\Applications\Sample.App"; Expected = $null }
        @{ Folder = "$env:USERPROFILE\Applications\Sample.App"; Expected = $null }
        @{ Folder = "$env:SystemRoot\Any\Applications\Sample.App"; Expected = $null }
    ) {
        InModuleScope Packaging.Rights -Parameters @{ Folder = $Folder; Expected = $Expected } {
            Get-InstallRoot -PackageFolder $Folder | Should -Be $Expected
        }
    }

    # These change real permissions, in a folder of the test only.
    Context 'with real permissions' -Skip:($env:OS -ne 'Windows_NT' -or -not ([Security.Principal.WindowsPrincipal](
                [Security.Principal.WindowsIdentity]::GetCurrent())).IsInRole('Administrators')) {
        BeforeEach {
            $script:Top = Join-Path $script:Root ([guid]::NewGuid())
            $script:Folder = Join-Path $script:Top 'Logs\Sample.App'
            $null = New-Item -Path $script:Top -ItemType Directory
            # What Windows gives a new folder directly on the system drive.
            & icacls.exe $script:Top /grant '*S-1-5-11:(OI)(CI)M' | Out-Null
            function Get-Writer {
                param([string]$Path)
                InModuleScope Packaging.Rights -Parameters @{ Path = $Path } { Get-OtherWriter -Path $Path }
            }
        }

        It 'makes a folder that users can only read, and leaves the folder above it alone' {
            Initialize-ProtectedFolder -Path $script:Folder | Should -BeNullOrEmpty
            Get-Writer -Path $script:Folder | Should -BeNullOrEmpty
            Get-Writer -Path (Split-Path $script:Folder) | Should -Be 'S-1-5-11'
            Set-Content -LiteralPath (Join-Path $script:Folder 'new.log') -Value 'x'
            Get-Writer -Path (Join-Path $script:Folder 'new.log') | Should -BeNullOrEmpty
        }

        It 'protects a folder that an earlier package made, and keeps its logs' {
            $null = New-Item -Path (Join-Path $script:Folder 'old.log') -ItemType File -Force
            & icacls.exe $script:Folder /setowner '*S-1-5-32-544' | Out-Null
            Get-Writer -Path $script:Folder | Should -Be 'S-1-5-11'
            Initialize-ProtectedFolder -Path $script:Folder | Should -BeNullOrEmpty
            Get-Writer -Path (Join-Path $script:Folder 'old.log') | Should -BeNullOrEmpty
        }

        It 'protects a folder where users can change only the files in it' {
            $null = New-Item -Path $script:Folder -ItemType Directory -Force
            & icacls.exe $script:Folder /inheritance:r /grant '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' (
                '*S-1-5-11:(OI)(CI)(IO)M') | Out-Null
            & icacls.exe $script:Folder /setowner '*S-1-5-32-544' | Out-Null
            Get-Writer -Path $script:Folder | Should -Be 'S-1-5-11'
            Initialize-ProtectedFolder -Path $script:Folder | Should -BeNullOrEmpty
            Set-Content -LiteralPath (Join-Path $script:Folder 'new.log') -Value 'x'
            Get-Writer -Path (Join-Path $script:Folder 'new.log') | Should -BeNullOrEmpty
        }

        It 'does not use a folder that a user made' {
            $null = New-Item -Path (Join-Path $script:Folder 'theirs.log') -ItemType File -Force
            & icacls.exe $script:Folder /setowner '*S-1-5-32-545' | Out-Null
            $aside = Initialize-ProtectedFolder -Path $script:Folder
            Test-Path -LiteralPath (Join-Path $aside 'theirs.log') | Should -BeTrue
            @(Get-ChildItem -LiteralPath $script:Folder).Count | Should -Be 0
            Get-Writer -Path $script:Folder | Should -BeNullOrEmpty
        }

        It 'puts a link aside and does not touch the folder behind it' {
            $target = (New-Item -Path (Join-Path $script:Top 'target') -ItemType Directory).FullName
            $null = New-Item -Path (Split-Path $script:Folder) -ItemType Directory
            $null = New-Item -Path $script:Folder -ItemType Junction -Value $target
            Initialize-ProtectedFolder -Path $script:Folder | Should -Not -BeNullOrEmpty
            Get-Writer -Path $script:Folder | Should -BeNullOrEmpty
            Get-Writer -Path $target | Should -Be 'S-1-5-11'
        }

        It 'refuses a path with a link further up' {
            $target = (New-Item -Path (Join-Path $script:Top 'target') -ItemType Directory).FullName
            $null = New-Item -Path (Split-Path $script:Folder) -ItemType Junction -Value $target
            { Initialize-ProtectedFolder -Path $script:Folder } | Should -Throw 'This is a link to another folder*'
            @(Get-ChildItem -LiteralPath $target).Count | Should -Be 0
        }

        It 'lets only administrators read a secret file' {
            $file = Join-Path $script:Top 'credentials.txt'
            Set-Content -LiteralPath $file -Value 'fake secret' -Encoding ASCII
            Protect-SecretFile -Path $file
            $rules = (Get-Acl -LiteralPath $file).GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])
            @($rules | ForEach-Object { $_.IdentityReference.Value } | Sort-Object) |
                Should -Be 'S-1-5-18', 'S-1-5-32-544'
            Get-Content -LiteralPath $file | Should -Be 'fake secret'
            Remove-Item -LiteralPath $file -Force
            Test-Path -LiteralPath $file | Should -BeFalse
        }

        It 'does not touch a secret file behind a link' {
            $target = (New-Item -Path (Join-Path $script:Top 'target') -ItemType Directory).FullName
            $file = Join-Path $target 'credentials.txt'
            Set-Content -LiteralPath $file -Value 'fake secret' -Encoding ASCII
            $before = (Get-Acl -LiteralPath $file).Sddl
            $link = Join-Path $script:Top 'link'
            $null = New-Item -Path $link -ItemType Junction -Value $target
            { Protect-SecretFile -Path (Join-Path $link 'credentials.txt') } | Should -Throw 'This is a link*'
            (Get-Acl -LiteralPath $file).Sddl | Should -Be $before
        }

        It 'protects the folder with the packages, and not what a link in it leads to' {
            $package = Join-Path $script:Top 'Applications\Sample.App'
            $null = New-Item -Path (Join-Path $package 'Package.json') -ItemType File -Force
            $target = (New-Item -Path "$($script:Top)-target" -ItemType Directory).FullName
            & icacls.exe $target /grant '*S-1-5-11:(OI)(CI)M' | Out-Null
            $null = New-Item -Path (Join-Path $script:Top 'link') -ItemType Junction -Value $target
            $script:InstallRoot = $script:Top
            Mock -ModuleName Packaging.Rights Get-InstallRoot { $script:InstallRoot }
            Protect-InstallRoot -PackageFolder $package | Should -Be $script:Top
            Get-Writer -Path (Join-Path $package 'Package.json') | Should -BeNullOrEmpty
            Get-Writer -Path $target | Should -Be 'S-1-5-11'
            Protect-InstallRoot -PackageFolder $package | Should -BeNullOrEmpty
        }
    }
}

Describe 'Packaging.Process' {
    BeforeAll { $script:PowerShell = (Get-Process -Id $PID).Path }

    Context 'a task for the signed-in user' {
        BeforeAll {
            # Only there on Windows.
            $names = 'Register-ScheduledTask', 'Start-ScheduledTask', 'Stop-ScheduledTask', 'Unregister-ScheduledTask',
            'Get-ScheduledTask', 'Get-ScheduledTaskInfo', 'New-ScheduledTaskAction', 'New-ScheduledTaskPrincipal',
            'New-ScheduledTaskSettingsSet'
            $script:StandIns = @($names | Where-Object { -not (Get-Command -Name $_ -ErrorAction SilentlyContinue) })
            foreach ($name in $script:StandIns) {
                Set-Item -Path "function:global:$name" -Value {
                    [CmdletBinding()]
                    param([Parameter(ValueFromRemainingArguments)]$Rest)
                    $null = $Rest
                }
            }
        }

        AfterAll { foreach ($name in $script:StandIns) { Remove-Item -Path "function:global:$name" } }

        BeforeEach {
            $script:TaskResult = 267011
            $script:TaskState = 'Ready'
            Mock -ModuleName Packaging.Process Register-ScheduledTask { }
            Mock -ModuleName Packaging.Process Start-ScheduledTask { }
            Mock -ModuleName Packaging.Process Stop-ScheduledTask { }
            Mock -ModuleName Packaging.Process Unregister-ScheduledTask { }
            Mock -ModuleName Packaging.Process Get-ScheduledTask { [PSCustomObject]@{ State = $script:TaskState } }
            Mock -ModuleName Packaging.Process Get-ScheduledTaskInfo {
                [PSCustomObject]@{ LastTaskResult = $script:TaskResult }
            }
            InModuleScope Packaging.Process { $script:StartWaitSeconds = 0 }
            $script:Start = @{
                User = [PSCustomObject]@{ Sid = 'S-1-5-21-1-1001' }; FilePath = 'sample.exe'; TimeoutSeconds = 3
            }
        }

        AfterEach { InModuleScope Packaging.Process { $script:StartWaitSeconds = 60 } }

        It 'gives the real reason when Windows refuses the task' {
            # As the cmdlet does it: the error only stops the function when it was asked to.
            Mock -ModuleName Packaging.Process Register-ScheduledTask {
                if ($PesterBoundParameters['ErrorAction'] -eq 'Stop') { throw 'The account is not known' }
            }
            { Invoke-TimedProcessAsUser @script:Start 2>$null } | Should -Throw 'The account is not known'
            Should -Invoke -ModuleName Packaging.Process Start-ScheduledTask -Times 0 -Exactly
        }

        It 'does not wait for the time limit when the task never starts, and removes the task' {
            { Invoke-TimedProcessAsUser @script:Start } | Should -Throw '*did not start sample.exe*signed out*'
            Should -Invoke -ModuleName Packaging.Process Unregister-ScheduledTask -Times 1 -Exactly
        }

        It 'waits for a task that is just starting, and returns what the program returned' {
            $script:TaskState = 'Running'
            Mock -ModuleName Packaging.Process Get-ScheduledTask {
                $script:TaskResult = 5
                [PSCustomObject]@{ State = 'Running' }
            }
            (Invoke-TimedProcessAsUser @script:Start).ExitCode | Should -Be 5
        }

        It 'ends a task that passes its time limit' {
            $script:TaskResult = 267009
            (Invoke-TimedProcessAsUser @script:Start).TimedOut | Should -BeTrue
            Should -Invoke -ModuleName Packaging.Process Stop-ScheduledTask -Times 1 -Exactly
        }
    }

    It 'names the programs that stopped while their file changed, and no others' {
        $files = @{}
        foreach ($name in 'app', 'old', 'other', 'stays') {
            $files[$name] = Join-Path $script:Root "$name.exe"
            Set-Content -LiteralPath $files[$name] -Value 'one'
        }
        $script:Processes = @(
            foreach ($id in 1, 2) { [PSCustomObject]@{ Id = $id; Name = 'app'; Path = $files.app } }
            [PSCustomObject]@{ Id = 3; Name = 'old'; Path = $files.old }
            [PSCustomObject]@{ Id = 4; Name = 'other'; Path = $files.other }
            [PSCustomObject]@{ Id = 5; Name = 'stays'; Path = $files.stays }
            [PSCustomObject]@{ Id = 6; Name = 'System'; Path = $null }
        )
        Mock -ModuleName Packaging.Process Get-Process { $script:Processes }
        $before = @(Get-OpenProgram)
        $before.Count | Should -Be 5
        Get-ClosedProgram -Before $before | Should -BeNullOrEmpty
        # One app is replaced, one is removed, one was closed by its user, and one still runs with a new file.
        Set-Content -LiteralPath $files.app, $files.stays -Value 'a newer one'
        Remove-Item -LiteralPath $files.old
        $script:Processes = @($script:Processes | Where-Object { $_.Id -ge 5 })
        Get-ClosedProgram -Before $before | Should -Be 'app (2)', 'old (1)'
    }

    It 'counts the programs that run, by name' {
        Mock -ModuleName Packaging.Process Get-Process {
            # Get-Process always returns programs in the order of their names.
            foreach ($name in 'app', 'chrome', 'Chrome', 'chrome_proxy') { [PSCustomObject]@{ Name = $name } }
        }
        Get-RunningProgram -Name 'chrome.exe', 'app', 'other' | Should -Be 'app (1)', 'chrome (2)'
        Get-RunningProgram -Name 'chr*' | Should -BeNullOrEmpty
    }

    It 'finds the programs in a folder, and leaves out services when asked' {
        Mock -ModuleName Packaging.Process Get-Process {
            [PSCustomObject]@{ Name = 'sample'; Path = 'D:\Apps\Sample\sample.exe'; SessionId = 1 }
            [PSCustomObject]@{ Name = 'service'; Path = 'd:\apps\sample\bin\service.exe'; SessionId = 0 }
            [PSCustomObject]@{ Name = 'other'; Path = 'D:\Apps\Sample 2\other.exe'; SessionId = 1 }
            [PSCustomObject]@{ Name = 'System'; Path = $null; SessionId = 0 }
        }
        Get-FolderProgram -Folder 'D:\Apps\Sample' | Should -Be 'sample (1)', 'service (1)'
        Get-FolderProgram -Folder 'D:\Apps\Sample' -OnlyDesktop | Should -Be 'sample (1)'
    }

    It 'goes on when Windows gives a path that can not be opened' {
        Mock -ModuleName Packaging.Process Get-Process { [PSCustomObject]@{ Id = 1; Name = 'odd'; Path = "a`0b" } }
        $before = @(Get-OpenProgram)
        $before[0].Stamp | Should -Be ''
        Mock -ModuleName Packaging.Process Get-Process { }
        Get-ClosedProgram -Before $before | Should -BeNullOrEmpty
    }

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

Describe 'A file that is in use for a moment' {
    BeforeEach { $script:Tries = 0 }

    It 'tries again while <Case>' -ForEach @(
        @{ Case = 'the file is in use'; Problem = [System.IO.IOException]::new('in use') }
        @{ Case = 'Windows denies access'; Problem = [System.UnauthorizedAccessException]::new('denied') }
    ) {
        Invoke-FileAction -Action {
            $script:Tries++
            if ($script:Tries -lt 3) { throw $Problem }
            'done'
        } | Should -Be 'done'
        $script:Tries | Should -Be 3
    }

    It 'gives up in time, and says what is wrong' {
        { Invoke-FileAction -Seconds 1 -Action { throw [System.IO.IOException]::new('a.lnk is in use.') } } |
            Should -Throw 'a.lnk is in use. Tried for 1 seconds.'
    }

    It 'does not repeat another problem' {
        { Invoke-FileAction -Action { $script:Tries++; throw 'broken' } } | Should -Throw 'broken'
        $script:Tries | Should -Be 1
    }

    It 'removes a file that another program lets go of' {
        $file = Join-Path -Path $TestDrive -ChildPath 'busy.lnk'
        Set-Content -LiteralPath $file -Value 'x'
        $stream = [System.IO.File]::Open($file, 'Open', 'Read', 'None')
        try {
            Invoke-FileAction -Action {
                $script:Tries++
                if ($script:Tries -eq 3) { $stream.Dispose() }
                Remove-Item -LiteralPath $file -Force -ErrorAction Stop
            }
        } finally {
            $stream.Dispose()
        }
        $file | Should -Not -Exist
        # Only Windows refuses to remove an open file.
        if ($env:OS -eq 'Windows_NT') { $script:Tries | Should -Be 3 }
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

    It 'says in plain words that the folder of a user is not known' {
        { Resolve-UserPath -Path '%APPDATA%\a.txt' -UserSid 'S-1-5-21-0' } |
            Should -Throw 'Windows lists no folder for the signed-in user*%APPDATA%\a.txt'
    }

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
        # Windows only loads an account's own registry when it signs in. Read without the code that is tested here.
        $ownKey = [Microsoft.Win32.Registry]::Users.OpenSubKey("$sid\Software")
        if ($null -eq $ownKey) {
            Set-ItResult -Skipped -Because 'this account is not signed in to Windows, so its own registry is not loaded'
            return
        }
        $ownKey.Dispose()
        (Get-TestState -Rule @{ registryKey = 'HKCU\Software' } -UserSid $sid).Present | Should -BeTrue
        (Get-TestState -Rule @{ file = '%USERPROFILE%\NTUSER.DAT' } -UserSid $sid).Present | Should -BeTrue
    }

    It 'refuses to look in a user''s own registry when nobody is signed in' {
        { Get-TestState -Rule @{ registryKey = 'HKCU\Software' } } | Should -Throw '*Nobody is signed in*'
    }

    Context 'An app in Store format' {
        BeforeAll {
            # Windows has this command, but only an administrator may use it.
            function global:Get-AppxProvisionedPackage {
                [CmdletBinding()]
                param([switch]$Online)
                $null = $Online
                Write-Error -Message 'The requested operation requires elevation.'
            }
            $script:StoreRule = @{ provisionedApp = 'Sample.App'; minimumVersion = '2.10' }
        }

        AfterAll { Remove-Item -Path 'Function:\Get-AppxProvisionedPackage' }

        It 'finds <Version> with at least 2.10: <Present>' -ForEach @(
            @{ Version = '2.9.1.0'; Present = $false }, @{ Version = '2.10.0.0'; Present = $true }
            @{ Version = '11.0.0.0'; Present = $true }
        ) {
            Mock Get-AppxProvisionedPackage -ModuleName Packaging.Detection {
                [PSCustomObject]@{ DisplayName = 'Sample.App.More'; Version = '99.0.0.0' }
                [PSCustomObject]@{ DisplayName = 'Sample.App'; Version = $Version }
            }
            $state = Get-TestState -Rule $script:StoreRule
            $state.Present | Should -Be $Present
            $state.Version | Should -Be $Version
        }

        It 'says that Windows has no such app' {
            Mock Get-AppxProvisionedPackage -ModuleName Packaging.Detection {
                [PSCustomObject]@{ DisplayName = 'Other.App'; Version = '99.0.0.0' }
            }
            $state = Get-TestState -Rule $script:StoreRule
            $state.Present | Should -BeFalse
            $state.Detail | Should -Be 'Windows has no app Sample.App for every user'
        }

        It 'stops when it may not look, instead of saying the app is missing' {
            { Get-TestState -Rule $script:StoreRule } | Should -Throw '*requires elevation*'
        }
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
        $apps = @(Find-InstalledApp -NamePattern '^pkg test' -ExceptKeyName 'PkgTest1', 'PkgTest3')
        $apps.KeyName | Should -Be 'PkgTest2'
    }

    It 'detects an app by name: <Pattern> from <Publisher>, at least <Minimum>, is <Present>' -ForEach @(
        @{ Pattern = '^Pkg Test \d'; Publisher = ''; Minimum = ''; Present = $true }
        @{ Pattern = '^Pkg Test \d'; Publisher = ''; Minimum = '1.5'; Present = $true }
        @{ Pattern = '^Pkg Test 1'; Publisher = ''; Minimum = '1.5'; Present = $false }
        @{ Pattern = '^Pkg Test 1'; Publisher = 'Other'; Minimum = ''; Present = $false }
        @{ Pattern = '^Pkg Test 9'; Publisher = ''; Minimum = ''; Present = $false }
    ) {
        $rule = [PSCustomObject]@{ namePattern = $Pattern; publisher = $Publisher; minimumVersion = $Minimum }
        (Get-AppState -Rule $rule -ScriptFolder $script:Root).Present | Should -Be $Present
    }

    It 'can limit publisher and version, and never guesses a missing version' {
        @(Find-InstalledApp -NamePattern '^Pkg Test' -Publisher 'Sample').KeyName | Should -Be 'PkgTest1'
        @(Find-InstalledApp -NamePattern '^Pkg Test' -HighestVersion '1.0').KeyName | Should -Be 'PkgTest1'
        @(Find-InstalledApp -NamePattern '^Pkg Test' -BelowVersion '1.0').Count | Should -Be 0
        @(Find-InstalledApp -NamePattern '^Pkg Test' -BelowVersion '9').Count | Should -Be 2
    }

    It 'keeps the apps of one user apart from those of the whole PC' {
        $sid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
        # As above: an account that is not signed in to Windows has no registry of its own here.
        $ownKey = [Microsoft.Win32.Registry]::Users.OpenSubKey("$sid\Software", $true)
        if ($null -eq $ownKey) {
            Set-ItResult -Skipped -Because 'this account is not signed in to Windows, so its own registry is not loaded'
            return
        }
        $list = 'Microsoft\Windows\CurrentVersion\Uninstall'
        $code = '{00000000-0000-0000-0000-00000000ABCD}'
        try {
            $app = $ownKey.CreateSubKey("$list\$code")
            $app.SetValue('DisplayName', 'Pkg Test 1 for one user')
            $app.SetValue('DisplayVersion', '1.5')
            $command = '"%LOCALAPPDATA%\Sample\remove.exe" /from %SystemDrive%'
            $app.SetValue('UninstallString', $command, [Microsoft.Win32.RegistryValueKind]::ExpandString)
            $app.Dispose()

            @(Find-InstalledApp -NamePattern '^Pkg Test 1').KeyName | Should -Be 'PkgTest1'
            @(Find-InstalledApp -NamePattern '^Pkg Test 1' -UserSid $sid).KeyName | Should -Be 'PkgTest1', $code
            $own = @(Find-InstalledApp -NamePattern '^Pkg Test 1' -UserSid $sid -OnlyUser)
            $own.KeyName | Should -Be $code
            $folder = Join-Path -Path $env:USERPROFILE -ChildPath 'AppData\Local'
            $own[0].UninstallString | Should -Be ('"{0}\Sample\remove.exe" /from {1}' -f $folder, $env:SystemDrive)

            $search = @{ Rule = [PSCustomObject]@{ productCode = $code }; ScriptFolder = $script:Root }
            (Get-AppState @search).Present | Should -BeFalse
            # An app of the whole PC is not there because a user says so in their own list.
            (Get-AppState @search -UserSid $sid).Present | Should -BeFalse
            (Get-AppState @search -UserSid $sid -OnlyUser).Version | Should -Be '1.5'
            $search.Rule = [PSCustomObject]@{ namePattern = '^Pkg Test 2' }
            (Get-AppState @search -UserSid $sid).Present | Should -BeTrue
            (Get-AppState @search -UserSid $sid -OnlyUser).Present | Should -BeFalse
        } finally {
            $ownKey.DeleteSubKeyTree("$list\$code", $false)
            $ownKey.Dispose()
        }
    }

    It 'does not call an app missing when nobody is signed in to ask about' {
        { Find-InstalledApp -NamePattern '^Pkg Test' -OnlyUser } | Should -Throw '*Nobody is signed in*'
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

Describe 'What a user can add does not count for the whole PC' {
    BeforeAll {
        $script:HasFirewall = [bool](Get-Command -Name Get-NetFirewallRule -ErrorAction SilentlyContinue)
        if (-not $script:HasFirewall) { Set-Item -Path 'function:global:Get-NetFirewallRule' -Value { } }
    }

    AfterAll { if (-not $script:HasFirewall) { Remove-Item -Path 'function:global:Get-NetFirewallRule' } }

    It 'looks for an app in the lists of <Where>' -ForEach @(
        @{ Where = 'the whole PC'; OnlyUser = $false; Sid = '' }
        @{ Where = 'the user it belongs to'; OnlyUser = $true; Sid = 'S-1-5-21-1-1001' }
    ) {
        $script:Asked = @()
        Mock -ModuleName Packaging.Detection Get-AppListFolder { $script:Asked += "$UserSid $OnlyUser" }
        $rules = [PSCustomObject]@{ productCode = '{1}' }, [PSCustomObject]@{ namePattern = '^Sample' }
        foreach ($rule in $rules) {
            $search = @{ Rule = $rule; ScriptFolder = $script:Root; UserSid = 'S-1-5-21-1-1001'; OnlyUser = $OnlyUser }
            (Get-AppState @search).Present | Should -BeFalse
        }
        $script:Asked | Should -Be "$Sid $OnlyUser", "$Sid $OnlyUser"
    }

    It 'takes a firewall rule only when it belongs to the package' {
        Mock -ModuleName Packaging.Firewall Get-NetFirewallRule {
            [PSCustomObject]@{ Name = 'Packaging-Sample.App-B-in'; Group = 'Sample.App' }
        }
        InModuleScope Packaging.Firewall {
            $id = Get-RuleId -PackageId 'Sample.App-B' -Name 'in'
            Get-StoredRule -Id $id -PackageId 'Sample.App-B' | Should -BeNullOrEmpty
            (Get-StoredRule -Id $id -PackageId 'Sample.App').Group | Should -Be 'Sample.App'
        }
    }

    It 'takes the old key of a setting only when it holds a setting' {
        $script:Stub = '"C:\Windows\System32\reg.exe" add "HKCU\Software\Sample" /v "a" /t REG_DWORD /d 1 /f'
        Mock -ModuleName Packaging.UserSetting Test-Path { $true }
        Mock -ModuleName Packaging.UserSetting Get-Item {
            [PSCustomObject]@{} | Add-Member -MemberType ScriptMethod -Name GetValue -Value { $script:Stub } -PassThru
        }
        InModuleScope Packaging.UserSetting {
            Get-FirstSettingPath -PackageId 'Sample.App' | Should -BeLike '*Packaging.Sample.App.Setting'
        }
        $script:Stub = '"C:\Windows\System32\powershell.exe" -File "C:\Sample\shortcut.ps1"'
        InModuleScope Packaging.UserSetting {
            Get-FirstSettingPath -PackageId 'Sample.App' | Should -BeNullOrEmpty
        }
    }
}

Describe 'Packaging.Firewall' {
    BeforeAll {
        $script:Rule = [PSCustomObject]@{
            name = 'Pkg [Test] in'; direction = 'Inbound'; action = 'Block'; localPort = '49999'
        }
    }

    # Also after a test that stopped halfway, so no rule reaches the next one.
    AfterEach { Get-NetFirewallRule -Group 'Packaging.Test' -ErrorAction SilentlyContinue | Remove-NetFirewallRule }

    It 'adds a rule once, also when it runs twice, and removes only that rule' {
        Add-PackageFirewallRule -PackageId 'Packaging.Test' -Rule $script:Rule | Should -BeTrue
        Add-PackageFirewallRule -PackageId 'Packaging.Test' -Rule $script:Rule | Should -BeFalse
        $stored = @(Get-NetFirewallRule -Group 'Packaging.Test')
        $stored.Count | Should -Be 1
        ($stored[0] | Get-NetFirewallPortFilter).LocalPort | Should -Be '49999'
        Remove-PackageFirewallRule -PackageId 'Another.Test' -Name $script:Rule.name | Should -BeFalse
        Remove-PackageFirewallRule -PackageId 'Packaging.Test' -Name $script:Rule.name | Should -BeTrue
        Remove-PackageFirewallRule -PackageId 'Packaging.Test' -Name $script:Rule.name | Should -BeFalse
    }

    It 'leaves the rule of another package when both names add up to the same text' {
        $other = [PSCustomObject]@{ name = 'B-in'; direction = 'Inbound'; action = 'Block'; localPort = '49998' }
        try {
            Add-PackageFirewallRule -PackageId 'Packaging.Test' -Rule $other | Should -BeTrue
            Remove-PackageFirewallRule -PackageId 'Packaging.Test-B' -Name 'in' | Should -BeFalse
            @(Get-NetFirewallRule -Group 'Packaging.Test').Count | Should -Be 1
        } finally {
            $null = Remove-PackageFirewallRule -PackageId 'Packaging.Test' -Name 'B-in'
        }
    }

    It 'adds a rule for a program that is not there yet' {
        $rule = [PSCustomObject]@{
            name = 'Later'; direction = 'Outbound'; action = 'Block'; program = '%ProgramFiles%\Not there\sample.exe'
        }
        Add-PackageFirewallRule -PackageId 'Packaging.Test' -Rule $rule | Should -BeTrue
        $stored = Get-NetFirewallRule -Group 'Packaging.Test' | Where-Object { $_.DisplayName -eq 'Later' }
        ($stored | Get-NetFirewallApplicationFilter).Program | Should -Be "$env:ProgramFiles\Not there\sample.exe"
        Remove-PackageFirewallRule -PackageId 'Packaging.Test' -Name 'Later' | Should -BeTrue
    }

    It 'keeps a rule for each user, and removes them all without a user' {
        $names = {
            Get-NetFirewallRule -Group 'Packaging.Test' -ErrorAction SilentlyContinue | ForEach-Object { $_.Name }
        }
        foreach ($sid in 'S-1-5-21-1', 'S-1-12-1-2', 'S-1-12-1-2') {
            $null = Add-PackageFirewallRule -PackageId 'Packaging.Test' -Rule $script:Rule -UserSid $sid
        }
        @(& $names).Count | Should -Be 2
        Remove-PackageFirewallRule -PackageId 'Packaging.Test' -Name $script:Rule.name -UserSid 'S-1-5-21-1' |
            Should -BeTrue
        & $names | Should -BeLike '*-S-1-12-1-2'
        Remove-PackageFirewallRule -PackageId 'Packaging.Test' -Name $script:Rule.name | Should -BeTrue
        @(& $names).Count | Should -Be 0
    }

    It 'finds the rules that this version of the package no longer has' {
        foreach ($name in 'still', 'gone') {
            $rule = [PSCustomObject]@{ name = $name; direction = 'Inbound'; action = 'Block'; localPort = '49999' }
            foreach ($sid in '', 'S-1-5-21-1') {
                $null = Add-PackageFirewallRule -PackageId 'Packaging.Test' -Rule $rule -UserSid $sid
            }
        }
        # Somebody else's rule in the same group.
        $null = New-NetFirewallRule -Name 'Test other' -DisplayName 'other' -Group 'Packaging.Test' -Action Block
        $left = @(Get-LeftFirewallRule -PackageId 'Packaging.Test' -Keep 'still')
        ($left.Id | Sort-Object) -join ' ' |
            Should -Be 'Packaging-Packaging.Test-gone Packaging-Packaging.Test-gone-S-1-5-21-1'
        $left | ForEach-Object { Remove-ProgramFirewallRule -Id $_.Id }
        @(Get-LeftFirewallRule -PackageId 'Packaging.Test' -Keep 'still').Count | Should -Be 0
        @(Get-LeftFirewallRule -PackageId 'Packaging.Test' -Keep @()).Count | Should -Be 2
        @(Get-LeftFirewallRule -PackageId 'Packaging' -Keep @()).Count | Should -Be 0
    }

    It 'tells the program of its rule, and points it to another one' {
        $rule = [PSCustomObject]@{
            name = 'moves'; direction = 'Inbound'; action = 'Allow'; program = 'C:\Packaging test\2\sample.exe'
        }
        $own = @{ PackageId = 'Packaging.Test'; Name = 'moves' }
        Get-PackageFirewallProgram @own | Should -Be ''
        $null = Add-PackageFirewallRule -PackageId 'Packaging.Test' -Rule $rule
        Get-PackageFirewallProgram @own | Should -Be 'C:\Packaging test\2\sample.exe'
        Set-PackageFirewallProgram @own -Program 'C:\Packaging test\1\sample.exe'
        Get-PackageFirewallProgram @own | Should -Be 'C:\Packaging test\1\sample.exe'
    }

    It 'turns off, turns on and removes only what others made for exactly this program' {
        $program = 'C:\Packaging test\sample.exe'
        $rule = @{ Group = 'Packaging.Test'; Action = 'Block'; Direction = 'Inbound' }
        $null = New-NetFirewallRule @rule -Name 'Test other' -DisplayName 'other' -Program $program.ToUpperInvariant()
        $null = New-NetFirewallRule @rule -Name 'Test part' -DisplayName 'part' -Program 'C:\Packaging test\part.exe'
        $rule.Direction = 'Outbound'
        $null = New-NetFirewallRule @rule -Name 'Test out' -DisplayName 'out' -Program $program
        $own = [PSCustomObject]@{ name = 'own'; direction = 'Inbound'; action = 'Allow'; program = $program }
        $null = Add-PackageFirewallRule -PackageId 'Packaging.Test' -Rule $own
        $enabled = { (@(Get-NetFirewallRule -Group 'Packaging.Test' | Where-Object { "$($_.Enabled)" -eq 'True' } |
                        ForEach-Object { $_.DisplayName }) | Sort-Object) -join ' ' }

        $found = @(Suspend-ProgramFirewallRule -PackageId 'Packaging.Test' -Program $program -Direction Inbound)
        $found.Id | Should -Be 'Test other'
        & $enabled | Should -Be 'out own part'
        Resume-ProgramFirewallRule -Id $found[0].Id
        & $enabled | Should -Be 'other out own part'
        Remove-ProgramFirewallRule -Id $found[0].Id
        & $enabled | Should -Be 'out own part'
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

    Context 'Finding the program' {
        BeforeEach {
            $script:Folder = Join-Path $script:Root ([guid]::NewGuid())
            $null = New-Item -Path $script:Folder -ItemType Directory
            foreach ($name in 'app.exe', 'tool.exe', 'unins000.exe') {
                Set-Content -LiteralPath (Join-Path $script:Folder $name) -Value 'x'
            }
            $script:App = Join-Path $script:Folder 'app.exe'
            $script:Made = @()
        }

        AfterEach { $script:Made | Where-Object { Test-Path -LiteralPath $_ } | Remove-Item }

        BeforeAll {
            function Add-TestShortcut {
                param([string]$Name, [string]$Program, [string]$Place = 'CommonPrograms', [int]$DaysOld = 0,
                    [string]$Arguments = '')
                $path = Join-Path ([System.Environment]::GetFolderPath($Place)) "$Name.lnk"
                Save-Shortcut -Path $path -Target (Join-Path $script:Folder $Program) -Arguments $Arguments
                $script:Made += $path
                $file = Get-Item -LiteralPath $path
                $file.CreationTime = $file.LastWriteTime = (Get-Date).AddDays(-$DaysOld)
            }
        }

        It 'takes the shortcut with the app''s name, also when it is old' {
            Add-TestShortcut -Name 'Packaging Sample' -Program 'app.exe' -DaysOld 5
            Add-TestShortcut -Name 'Packaging Sample Tool' -Program 'tool.exe'
            Add-TestShortcut -Name 'Packaging Sample' -Program 'app.exe' -Place 'CommonDesktopDirectory' -Arguments '/x'
            $found = Find-AppProgram -AppName 'Packaging Sample' -Since (Get-Date).AddMinutes(-1)
            $found.Target | Should -Be $script:App
            $found.Path | Should -BeLike '*Start Menu*'
        }

        It 'takes the only program that this install added' {
            Add-TestShortcut -Name 'Packaging Other' -Program 'app.exe'
            Add-TestShortcut -Name 'Uninstall Packaging Other' -Program 'unins000.exe'
            Add-TestShortcut -Name 'Packaging Old' -Program 'tool.exe' -DaysOld 5
            (Find-AppProgram -AppName 'Packaging Sample' -Since (Get-Date).AddMinutes(-1)).Target |
                Should -Be $script:App
        }

        It 'falls back on the app''s icon' -ForEach @(@{ Text = '{0}' }, @{ Text = '"{0}",0' }) {
            $found = Find-AppProgram -AppName 'Packaging Sample' -Since (Get-Date) -Icon ($Text -f $script:App), ''
            $found.Target | Should -Be $script:App
            $found.Path | Should -Be ''
        }

        It 'does not guess between two programs' {
            Add-TestShortcut -Name 'Packaging One' -Program 'app.exe'
            Add-TestShortcut -Name 'Packaging Two' -Program 'tool.exe'
            { Find-AppProgram -AppName 'Packaging Sample' -Since (Get-Date).AddMinutes(-1) } |
                Should -Throw '*not clear*app.exe*tool.exe*'
        }

        It 'removes only the installer''s shortcut from the shared desktop' {
            Add-TestShortcut -Name 'Packaging One' -Program 'app.exe' -Place 'CommonDesktopDirectory'
            Add-TestShortcut -Name 'Packaging Kept' -Program 'app.exe' -Place 'CommonDesktopDirectory'
            Add-TestShortcut -Name 'Packaging Two' -Program 'tool.exe' -Place 'CommonDesktopDirectory'
            Remove-InstallerShortcut -Target $script:App -Keep 'Packaging Kept' | Should -Be 'Packaging One'
            @($script:Made | Where-Object { Test-Path -LiteralPath $_ }).Count | Should -Be 2
        }
    }

    It 'throws when the target is missing' {
        { Add-DesktopShortcut -Name 'Packaging Test' -Target (Join-Path $script:Root 'none.exe') } | Should -Throw
    }
}

Describe 'The version of a command at sign-in' {
    BeforeEach {
        Mock -ModuleName Packaging.Process Get-Date { [datetime]'2027-01-01 08:30:15.400' }
    }

    It 'is the time when the last one is <Case>' -ForEach @(
        @{ Case = 'missing'; Last = '' }
        @{ Case = 'older'; Last = '2026,1231,2359,59' }
        @{ Case = 'not a time'; Last = '1,0' }
    ) {
        Get-NextVersion -Last $Last | Should -Be '2027,0101,0830,15'
    }

    It 'is one second after the last one, <Case>' -ForEach @(
        @{ Case = 'twice in one second'; Last = '2027,0101,0830,15'; Next = '2027,0101,0830,16' }
        @{ Case = 'also three times'; Last = '2027,0101,0830,16'; Next = '2027,0101,0830,17' }
        @{ Case = 'after the clock went back'; Last = '2027,0101,0959,59'; Next = '2027,0101,1000,00' }
    ) {
        Get-NextVersion -Last $Last | Should -Be $Next
    }
}

Describe 'Packaging.UserShortcut' {
    BeforeAll {
        $script:Id = 'Packaging.Test'
        $script:Desktop = [System.Environment]::GetFolderPath('DesktopDirectory')

        function Install-TestShortcut {
            param([string]$Name, [string]$Program = 'notepad.exe')
            $target = Join-Path ([System.Environment]::SystemDirectory) $Program
            Save-Shortcut -Path (Initialize-UserShortcut -PackageId $script:Id) -Target $target
            Register-UserShortcut -PackageId $script:Id -Name $Name -Opens $target
            Sync-OwnDesktop -PackageId $script:Id
        }

        function Test-Desktop { param([string]$Name) Test-Path -LiteralPath (Join-Path $script:Desktop "$Name.lnk") }
    }

    BeforeEach {
        Mock -ModuleName Packaging.UserShortcut Get-CimInstance { }
        $null = Unregister-UserShortcut -PackageId $script:Id
        Sync-OwnDesktop -PackageId $script:Id
    }

    AfterAll {
        $null = Unregister-UserShortcut -PackageId $script:Id
        Sync-OwnDesktop -PackageId $script:Id
        Remove-Item -Path (Get-UserShortcutFolder -PackageId $script:Id) -Recurse -ErrorAction SilentlyContinue
        foreach ($hive in 'HKLM', 'HKCU') {
            $key = "$($hive):\SOFTWARE\Microsoft\Active Setup\Installed Components\Packaging.$script:Id"
            if (Test-Path -LiteralPath $key) { Remove-Item -LiteralPath $key -Recurse }
        }
    }

    It 'registers a command that Windows does not skip, also for the longest name' {
        Install-TestShortcut -Name 'Packaging Own'
        $key = "HKLM:\SOFTWARE\Microsoft\Active Setup\Installed Components\Packaging.$script:Id"
        $stub = (Get-Item -LiteralPath $key).GetValue('StubPath')
        $command = Get-UserShortcutCommand -PackageId $script:Id
        $stub | Should -Be ('"{0}" {1}' -f $command.FilePath, $command.Arguments)
        # The settings allow 60 characters. Windows runs a command of 259 characters and skips one of 260.
        $stub.Length + 60 - $script:Id.Length | Should -BeLessThan 260
    }

    It 'refuses a command that Windows would skip' {
        $long = 'Packaging.' + 'a' * 80
        { Register-UserShortcut -PackageId $long -Name 'Packaging Own' -Opens 'x.exe' } |
            Should -Throw '*at sign-in*shorter name*'
        "HKLM:\SOFTWARE\Microsoft\Active Setup\Installed Components\Packaging.$long" | Should -Not -Exist
    }

    It 'repairs the command of an older wrapper' {
        Install-TestShortcut -Name 'Packaging Own'
        $key = "HKLM:\SOFTWARE\Microsoft\Active Setup\Installed Components\Packaging.$script:Id"
        $right = (Get-Item -LiteralPath $key).GetValue('StubPath')
        Set-ItemProperty -LiteralPath $key -Name 'StubPath' -Value 'an old command'
        Remove-Item -LiteralPath (Join-Path (Get-UserShortcutFolder -PackageId $script:Id) 'Sync-Desktop.ps1')
        Install-TestShortcut -Name 'Packaging Own' | Should -BeTrue
        (Get-Item -LiteralPath $key).GetValue('StubPath') | Should -Be $right
        Join-Path (Get-UserShortcutFolder -PackageId $script:Id) 'Sync-Desktop.ps1' | Should -Exist
    }

    It 'adds the shortcut, and does not bring it back after the user deleted it' {
        Install-TestShortcut -Name 'Packaging Own'
        Test-Desktop -Name 'Packaging Own' | Should -BeTrue
        # A person would try again too, when Windows Explorer still has the new file open.
        Invoke-FileAction -Action { Remove-Item -LiteralPath (Join-Path $script:Desktop 'Packaging Own.lnk') }
        Install-TestShortcut -Name 'Packaging Own' | Should -BeFalse
        Test-Desktop -Name 'Packaging Own' | Should -BeFalse
        # An update with another program.
        Install-TestShortcut -Name 'Packaging Own' -Program 'cmd.exe'
        Test-Desktop -Name 'Packaging Own' | Should -BeFalse
    }

    It 'replaces the shortcut when its name changes' {
        Install-TestShortcut -Name 'Packaging Own' | Should -BeTrue
        Install-TestShortcut -Name 'Packaging New'
        Test-Desktop -Name 'Packaging Own' | Should -BeFalse
        Test-Desktop -Name 'Packaging New' | Should -BeTrue
    }

    It 'removes it on uninstall, gives it again on a new install, and cleans up' {
        Install-TestShortcut -Name 'Packaging Own'
        Unregister-UserShortcut -PackageId $script:Id | Should -BeTrue
        Unregister-UserShortcut -PackageId $script:Id | Should -BeFalse
        Sync-OwnDesktop -PackageId $script:Id
        Test-Desktop -Name 'Packaging Own' | Should -BeFalse
        Install-TestShortcut -Name 'Packaging Own'
        Test-Desktop -Name 'Packaging Own' | Should -BeTrue
        $null = Unregister-UserShortcut -PackageId $script:Id
        Sync-OwnDesktop -PackageId $script:Id
        Clear-UserShortcut -PackageId $script:Id | Should -BeTrue
        # Nothing stays behind, not even the folders around it.
        Join-Path $env:ProgramFiles 'Packaging' | Should -Not -Exist
        $command = Get-UserShortcutCommand -PackageId $script:Id
        $null = Initialize-UserShortcut -PackageId $script:Id
        $process = Start-Process -FilePath $command.FilePath -ArgumentList $command.Arguments -PassThru -Wait
        # There is nothing to do for this user.
        $process.ExitCode | Should -Be 10
        Remove-Item -LiteralPath (Join-Path (Get-UserShortcutFolder -PackageId $script:Id) 'Sync-Desktop.ps1')
        $process = Start-Process -FilePath $command.FilePath -ArgumentList $command.Arguments -PassThru -Wait
        $process.ExitCode | Should -Not -BeIn 0, 10
    }

    It 'keeps the command while other people use this PC' {
        Install-TestShortcut -Name 'Packaging Own'
        $null = Unregister-UserShortcut -PackageId $script:Id
        Mock -ModuleName Packaging.UserShortcut Get-CimInstance { [PSCustomObject]@{ SID = 'S-1-5-21-1' } }
        Clear-UserShortcut -PackageId $script:Id -DoneSid 'S-1-5-21-2' | Should -BeFalse
        Clear-UserShortcut -PackageId $script:Id -DoneSid 'S-1-5-21-1' | Should -BeTrue
    }
}

Describe 'Packaging.Copy: the PATH' {
    It 'adds a folder at the end, once' {
        Get-ChangedPath -Text '%SystemRoot%;D:\Apps;' -Folder 'D:\Tools' | Should -Be '%SystemRoot%;D:\Apps;D:\Tools'
        Get-ChangedPath -Text 'D:\Apps;d:\tools\' -Folder 'D:\Tools' | Should -Be 'D:\Apps;d:\tools\'
        Get-ChangedPath -Text '' -Folder 'D:\Tools' | Should -Be 'D:\Tools'
    }

    It 'takes out only that folder and leaves the rest as it was' {
        $text = '%SystemRoot%;D:\Tools;D:\Tools\bin;"D:\Tools"'
        Get-ChangedPath -Text $text -Folder 'D:\Tools' -Remove | Should -Be '%SystemRoot%;D:\Tools\bin'
        Get-ChangedPath -Text '%SystemRoot%;;D:\Apps' -Folder 'D:\Tools' -Remove | Should -Be '%SystemRoot%;;D:\Apps'
    }
}

Describe 'Packaging.Copy: the folder' {
    BeforeAll {
        $script:Id = 'Packaging.Test'
        $script:Folder = Join-Path $env:ProgramFiles 'Packaging Test\App'
        $script:Files = Join-Path $script:Root 'copy'
        $script:Entry = "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Packaging.$script:Id"

        $script:Aside = "HKLM:\SOFTWARE\Packaging\SetAside\$script:Id"

        function Get-PathCount {
            $text = [System.Environment]::GetEnvironmentVariable('Path', 'Machine')
            @($text.Split(';') | Where-Object { $_ -eq $script:Folder }).Count
        }

        function Install-TestProgram {
            param([string[]]$File, [string]$Folder = '%ProgramFiles%\Packaging Test\App')
            Remove-Item -LiteralPath $script:Files -Recurse -ErrorAction SilentlyContinue
            foreach ($name in $File) {
                $null = New-Item -Path (Join-Path $script:Files $name) -ItemType File -Value $name -Force
            }
            Install-AppFolder -PackageId $script:Id -Source $script:Files -File $File -Folder $Folder
        }
    }

    AfterEach {
        Remove-Item -Path (Join-Path $env:ProgramFiles 'Packaging Test*') -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath $script:Entry -Recurse -ErrorAction SilentlyContinue
    }

    It 'refuses <Path>, which is not inside Program Files' -ForEach @(
        @{ Path = '%ProgramFiles%' }, @{ Path = '%ProgramFiles%\' }, @{ Path = '' }, @{ Path = '%SystemRoot%\a' }
        @{ Path = '%ProgramFiles%\..\Windows' }, @{ Path = '%ProgramFiles%\a\..\..\Windows' }
    ) {
        { Resolve-AppFolder -Path $Path } | Should -Throw '*inside Program Files*'
    }

    It 'copies, lists the program in Windows, and removes everything' {
        Install-TestProgram -File 'sample.exe', 'data\a.txt'
        $program = Join-Path $script:Folder 'sample.exe'
        Register-CopiedApp -PackageId $script:Id -Name 'Packaging Test' -Version '1.0' -Program $program
        Join-Path $script:Folder 'data\a.txt' | Should -Exist
        (Get-CopiedApp -PackageId $script:Id).Folder | Should -Be $script:Folder
        @(Find-InstalledApp -NamePattern '^Packaging Test$').Version | Should -Be '1.0'

        Remove-AppFolder -Folder $script:Folder
        Unregister-CopiedApp -PackageId $script:Id
        # The folder around it was only there for this program.
        Join-Path $env:ProgramFiles 'Packaging Test' | Should -Not -Exist
        Get-CopiedApp -PackageId $script:Id | Should -BeNullOrEmpty
    }

    It 'replaces its own earlier version and leaves no old file' {
        Install-TestProgram -File 'sample.exe', 'old.dll'
        Install-TestProgram -File 'sample.exe', 'new.dll'
        (Get-ChildItem -LiteralPath $script:Folder).Name | Should -Be 'new.dll', 'sample.exe'
        (Get-ChildItem -LiteralPath (Split-Path $script:Folder)).Name | Should -Be 'App'
    }

    It 'moves to another folder with a new version' {
        Install-TestProgram -File 'sample.exe'
        Install-TestProgram -File 'sample.exe' -Folder '%ProgramFiles%\Packaging Test 2'
        Join-Path $env:ProgramFiles 'Packaging Test' | Should -Not -Exist
        Join-Path $env:ProgramFiles 'Packaging Test 2\sample.exe' | Should -Exist
    }

    It 'never touches a folder that somebody else made' {
        $null = New-Item -Path (Join-Path $script:Folder 'theirs.txt') -ItemType File -Force
        { Install-TestProgram -File 'sample.exe' } | Should -Throw '*this package didn''t make*'
        (Get-ChildItem -LiteralPath $script:Folder).Name | Should -Be 'theirs.txt'
    }

    Context 'moved aside for an installer' {
        BeforeEach {
            Install-TestProgram -File 'sample.exe', 'data\a.txt'
            $program = Join-Path $script:Folder 'sample.exe'
            Register-CopiedApp -PackageId $script:Id -Name 'Packaging Test' -Version '1.0' -Program $program
            $null = Update-MachinePath -Folder $script:Folder
        }

        AfterEach {
            $null = Update-MachinePath -Folder $script:Folder -Remove
            Remove-Item -LiteralPath $script:Aside -Recurse -ErrorAction SilentlyContinue
        }

        It 'is out of the way, and comes back with its entry and its place in the PATH' {
            $size = (Get-ItemProperty -LiteralPath $script:Entry).EstimatedSize
            Suspend-CopiedApp -PackageId $script:Id
            $script:Folder | Should -Not -Exist
            $script:Entry | Should -Not -Exist
            Get-PathCount | Should -Be 0
            Restore-CopiedApp -PackageId $script:Id | Should -BeTrue
            Join-Path $script:Folder 'data\a.txt' | Should -Exist
            (Get-CopiedApp -PackageId $script:Id).Version | Should -Be '1.0'
            (Get-ItemProperty -LiteralPath $script:Entry).EstimatedSize | Should -Be $size
            (Get-Item -LiteralPath $script:Entry).GetValueNames() | Should -Not -Contain 'WasInPath'
            Get-PathCount | Should -Be 1
            $script:Aside | Should -Not -Exist
            'HKLM:\SOFTWARE\Packaging\SetAside' | Should -Not -Exist
            Restore-CopiedApp -PackageId $script:Id | Should -BeFalse
        }

        It 'goes away with the folder around it' {
            Suspend-CopiedApp -PackageId $script:Id
            Remove-SuspendedApp -PackageId $script:Id | Should -BeTrue
            Join-Path $env:ProgramFiles 'Packaging Test' | Should -Not -Exist
            $script:Aside | Should -Not -Exist
            'HKLM:\SOFTWARE\Packaging\SetAside' | Should -Not -Exist
            Remove-SuspendedApp -PackageId $script:Id | Should -BeFalse
        }

        It 'leaves what other packages wrote down' {
            $other = 'HKLM:\SOFTWARE\Packaging\SetAside\Packaging.OtherTest'
            $null = New-Item -Path $other -Force
            try {
                Suspend-CopiedApp -PackageId $script:Id
                Remove-SuspendedApp -PackageId $script:Id | Should -BeTrue
                $other | Should -Exist
            } finally {
                InModuleScope Packaging.Copy { Remove-SuspendedRecord -PackageId 'Packaging.OtherTest' }
            }
            'HKLM:\SOFTWARE\Packaging\SetAside' | Should -Not -Exist
        }

        It 'stays aside when an installer left files in its folder' {
            Suspend-CopiedApp -PackageId $script:Id
            $null = New-Item -Path (Join-Path $script:Folder 'theirs.txt') -ItemType File -Force
            { Restore-CopiedApp -PackageId $script:Id } | Should -Throw '*stays in *App.packaging-aside*'
            (Get-ChildItem -LiteralPath $script:Folder).Name | Should -Be 'theirs.txt'
            "$($script:Folder).packaging-aside\sample.exe" | Should -Exist
            # The next run finds it, and removes it when the installer works then.
            Suspend-CopiedApp -PackageId $script:Id
            (Get-ChildItem -LiteralPath $script:Folder).Name | Should -Be 'theirs.txt'
            Remove-SuspendedApp -PackageId $script:Id | Should -BeTrue
            (Get-ChildItem -LiteralPath (Split-Path $script:Folder)).Name | Should -Be 'App'
        }

        It 'goes on with a run that was cut off before the folder moved' {
            Suspend-CopiedApp -PackageId $script:Id
            Move-Item -LiteralPath "$($script:Folder).packaging-aside" -Destination $script:Folder
            Suspend-CopiedApp -PackageId $script:Id
            $script:Folder | Should -Not -Exist
            Restore-CopiedApp -PackageId $script:Id | Should -BeTrue
            Join-Path $script:Folder 'sample.exe' | Should -Exist
        }

        It 'changes nothing when a file in it is open' {
            $open = [System.IO.File]::Open((Join-Path $script:Folder 'sample.exe'), 'Open', 'Read', 'None')
            try { { Suspend-CopiedApp -PackageId $script:Id } | Should -Throw } finally { $open.Dispose() }
            (Get-CopiedApp -PackageId $script:Id).Folder | Should -Be $script:Folder
            Get-PathCount | Should -Be 1
            'HKLM:\SOFTWARE\Packaging\SetAside' | Should -Not -Exist
        }
    }

    It 'keeps the old version when the new one is not complete' {
        Install-TestProgram -File 'sample.exe'
        $missing = @{ Source = $script:Files; File = 'sample.exe', 'missing.dll'; Folder = $script:Folder }
        { Install-AppFolder -PackageId $script:Id @missing } | Should -Throw
        (Get-ChildItem -LiteralPath $script:Folder).Name | Should -Be 'sample.exe'
        (Get-ChildItem -LiteralPath (Split-Path $script:Folder)).Name | Should -Be 'App'
    }
}

Describe 'Packaging.UserSetting' {
    BeforeAll {
        $script:Id = 'Packaging.Test'
        $script:Active = 'HKLM:\SOFTWARE\Microsoft\Active Setup\Installed Components\Packaging.Packaging.Test.Setting'
        $script:Own = "$script:Active.Packaging Test.Accepted"
        $script:Setting = @{ Key = 'Software\Packaging Test'; ValueName = 'Accepted'; Value = 1 }
        # The test can't write in the part of SYSTEM.
        InModuleScope Packaging.UserSetting { $script:SystemHive = 'HKCU:\Software\Packaging Test\System' }
    }

    AfterAll {
        $null = Unregister-UserSetting -PackageId $script:Id -Setting $script:Setting
        Remove-Item -Path 'HKCU:\Software\Packaging Test' -Recurse -ErrorAction SilentlyContinue
    }

    It 'refuses a command that Windows would skip' {
        $long = @{ Key = 'Software\' + 'a' * 200; ValueName = 'Accepted'; Value = 1 }
        { Register-UserSetting -PackageId $script:Id -Name 'Packaging test' -Setting $long } |
            Should -Throw '*at sign-in*too long*'
        "$script:Active*" | Should -Not -Exist
        # The longest that the settings allow, with the longest number.
        $longest = Get-UserSettingCommand -Key ('Software\' + 'a' * 150) -ValueName 'a' -Value 2147483647
        ('"{0}" {1}' -f $longest.FilePath, $longest.Arguments).Length | Should -BeLessThan 260
    }

    It 'registers a command that sets the value, and changes nothing the second time' {
        Register-UserSetting -PackageId $script:Id -Name 'Packaging test' -Setting $script:Setting
        $version = (Get-Item -LiteralPath $script:Own).GetValue('Version')
        Register-UserSetting -PackageId $script:Id -Name 'Packaging test' -Setting $script:Setting
        (Get-Item -LiteralPath $script:Own).GetValue('Version') | Should -Be $version

        $setting = $script:Setting
        $command = Get-UserSettingCommand @setting
        $arguments = @{ FilePath = $command.FilePath; ArgumentList = $command.Arguments; WindowStyle = 'Hidden' }
        (Start-Process @arguments -PassThru -Wait).ExitCode | Should -Be 0
        (Get-Item -LiteralPath 'HKCU:\Software\Packaging Test').GetValue('Accepted') | Should -Be 1
        Unregister-UserSetting -PackageId $script:Id -Setting $script:Setting | Should -BeTrue
        Unregister-UserSetting -PackageId $script:Id -Setting $script:Setting | Should -BeFalse
    }

    It 'keeps two settings of one package apart, and replaces the one of wrapper 0.7.1' {
        $other = @{ Key = 'Software\Packaging Test\Tool'; ValueName = 'Accepted'; Value = 1 }
        $null = New-Item -Path $script:Active -Force
        $command = Get-UserSettingCommand -Key 'Software\Packaging Test' -ValueName 'Accepted' -Value 1
        Set-ItemProperty -LiteralPath $script:Active -Name 'StubPath' -Value (
            '"{0}" {1}' -f $command.FilePath, $command.Arguments)
        foreach ($setting in $script:Setting, $other) {
            Register-UserSetting -PackageId $script:Id -Name 'Packaging test' -Setting $setting
        }
        $script:Active | Should -Not -Exist
        Unregister-UserSetting -PackageId $script:Id -Setting $other | Should -BeTrue
        $script:Own | Should -Exist
        Unregister-UserSetting -PackageId $script:Id -Setting $script:Setting | Should -BeTrue
    }

    It 'leaves the shortcut of a package whose own name ends in .Setting' {
        $null = New-Item -Path $script:Active -Force
        Set-ItemProperty -LiteralPath $script:Active -Name 'StubPath' -Value '"C:\Sample\powershell.exe" -File "x.ps1"'
        try {
            Register-UserSetting -PackageId $script:Id -Name 'Packaging test' -Setting $script:Setting
            Unregister-UserSetting -PackageId $script:Id -Setting $script:Setting | Should -BeTrue
            $script:Active | Should -Exist
        } finally {
            Remove-Item -LiteralPath $script:Active -Recurse
        }
    }

    It 'refuses a key that could change the command' {
        { Get-UserSettingCommand -Key 'Software\a" /f & calc' -ValueName 'a' -Value 1 } | Should -Throw
    }
}

Describe 'Packaging.UserApp' {
    BeforeAll {
        $script:Id = 'Packaging.Test'
        $script:Active = 'HKLM:\SOFTWARE\Microsoft\Active Setup\Installed Components\Packaging.Packaging.Test'
        $script:Lists = 'HKCU:\Software\Packaging Test\UserData'
        $script:Code = '{A7AB73A3-CB10-4AA5-9D38-6AEFFBDE4C91}'
        $script:Packed = '3A37BA7A01BC5AA4D983A6FEBFEDC419'
        # The test doesn't write in the list of Windows Installer itself.
        InModuleScope Packaging.UserApp -Parameters @{ Lists = $script:Lists } { $script:UserData = $Lists }
        function Add-Product {
            param([string]$Sid, [string]$Packed, [string]$Name = 'Packaging Test Part')
            $key = "$script:Lists\$Sid\Products\$Packed\InstallProperties"
            $null = New-Item -Path $key -Force
            $values = @{ DisplayName = $Name; DisplayVersion = '1.2'; Publisher = 'Sample' }
            foreach ($value in $values.Keys) { Set-ItemProperty -LiteralPath $key -Name $value -Value $values[$value] }
        }
    }

    AfterEach {
        Unregister-UserAppRemoval -PackageId $script:Id
        Remove-Item -Path 'HKCU:\Software\Packaging Test' -Recurse -ErrorAction SilentlyContinue
    }

    It 'reads a code that Windows Installer has packed' {
        InModuleScope Packaging.UserApp -Parameters @{ Packed = $script:Packed } {
            ConvertFrom-PackedCode -Packed $Packed
        } | Should -Be $script:Code
    }

    It 'finds what single users have, and leaves out what the whole PC has too' {
        $shared = '0' * 32
        Add-Product -Sid 'S-1-5-21-1' -Packed $script:Packed
        Add-Product -Sid 'S-1-5-21-2' -Packed $script:Packed
        Add-Product -Sid 'S-1-5-21-2' -Packed ('1' * 32) -Name 'Another app'
        foreach ($sid in 'S-1-5-18', 'S-1-5-21-2') { Add-Product -Sid $sid -Packed $shared }
        $found = @(Get-UserApp -NamePattern '^packaging test part$')
        ($found | ForEach-Object { "$($_.Sid) $($_.KeyName) $($_.Version)" }) |
            Should -Be "S-1-5-21-1 $script:Code 1.2", "S-1-5-21-2 $script:Code 1.2"
        @(Get-UserApp -NamePattern '^packaging test part$' -Publisher 'Other').Count | Should -Be 0
    }

    It 'finds nothing when Windows has no such list' {
        @(Get-UserApp -NamePattern '^packaging test part$' -ErrorAction Stop).Count | Should -Be 0
    }

    It 'registers a command for the next sign-in, and counts as new each time' {
        $app = [PSCustomObject]@{ Name = 'Packaging Test Part'; KeyName = $script:Code }
        Register-UserAppRemoval -PackageId $script:Id -App $app
        $entry = Get-Item -LiteralPath "$script:Active.Remove.$script:Code"
        $installer = Join-Path ([System.Environment]::SystemDirectory) 'msiexec.exe'
        $entry.GetValue('StubPath') | Should -Be "`"$installer`" /x $script:Code /qn /norestart"
        $first = $entry.GetValue('Version')
        Register-UserAppRemoval -PackageId $script:Id -App $app
        $entry = Get-Item -LiteralPath "$script:Active.Remove.$script:Code"
        $entry.GetValue('Version') | Should -Not -Be $first

        $steps = [PSCustomObject]@{ kind = 'RemoveApp' }
        $waiting = @(Get-Leftover -PackageId $script:Id -Step $steps)
        "$($waiting.Kind) $($waiting.Name) $($waiting.Module)" |
            Should -Be 'UserAppRemoval Packaging Test Part Packaging.UserApp'
        Unregister-UserAppRemoval -PackageId 'Packaging'
        "$script:Active.Remove.$script:Code" | Should -Exist
        Unregister-UserAppRemoval -PackageId $script:Id
        "$script:Active.Remove.$script:Code" | Should -Not -Exist
    }
}

Describe 'Packaging.Leftover' {
    BeforeAll {
        $script:Id = 'Packaging.Test'
        $script:Target = Join-Path ([System.Environment]::SystemDirectory) 'notepad.exe'
        $script:Uninstall = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Packaging.Packaging.Test'
        $script:Old = @{ Key = 'Software\Packaging Test'; ValueName = 'Old'; Value = 1 }
        InModuleScope Packaging.UserSetting { $script:SystemHive = 'HKCU:\Software\Packaging Test\System' }

        function Get-TestLeftover {
            # Without a step, nothing in this version has to stay.
            param([hashtable[]]$Step = @(@{ kind = 'Msi' }))
            Get-Leftover -PackageId $script:Id -Step @($Step | ForEach-Object { [PSCustomObject]$_ })
        }
    }

    AfterEach {
        $null = Remove-DesktopShortcut -Name 'Packaging Old'
        Remove-ShortcutRecord -PackageId $script:Id -Name 'Packaging Old'
        $null = Unregister-UserSetting -PackageId $script:Id -Setting $script:Old
        $active = "HKLM:\SOFTWARE\Microsoft\Active Setup\Installed Components\Packaging.$script:Id"
        foreach ($key in $script:Uninstall, $active) {
            if (Test-Path -LiteralPath $key) { Remove-Item -LiteralPath $key -Recurse }
        }
    }

    AfterAll { Remove-Item -Path 'HKCU:\Software\Packaging Test' -Recurse -ErrorAction SilentlyContinue }

    It 'finds nothing on a PC without anything of this package' {
        @(Get-TestLeftover).Count | Should -Be 0
    }

    It 'finds a shortcut on the public desktop, until it is forgotten' {
        $null = Add-DesktopShortcut -Name 'Packaging Old' -Target $script:Target
        @(Get-TestLeftover).Count | Should -Be 0
        Save-ShortcutRecord -PackageId $script:Id -Name 'Packaging Old'
        $found = Get-TestLeftover
        "$($found.Kind) $($found.Name) $($found.Module)" | Should -Be 'Shortcut Packaging Old Packaging.Shortcut'
        @(Get-TestLeftover -Step @{ kind = 'Shortcut'; name = 'Packaging Old' }).Count | Should -Be 0
        # Other names, another desktop and a step that removes it don't count as having it.
        @(Get-TestLeftover -Step @{ kind = 'Shortcut'; name = 'Packaging New' }).Count | Should -Be 1
        $eachUser = @{ kind = 'Shortcut'; name = 'Packaging Old'; desktop = 'EachUser' }
        @(Get-TestLeftover -Step $eachUser).Count | Should -Be 1
        @(Get-TestLeftover -Step @{ kind = 'Shortcut'; name = 'Packaging Old'; remove = $true }).Count | Should -Be 1
        Remove-ShortcutRecord -PackageId $script:Id -Name 'Packaging Old'
        @(Get-TestLeftover).Count | Should -Be 0
        'HKLM:\SOFTWARE\Packaging' | Should -Not -Exist
    }

    It 'knows its own shortcut from one that replaced it' {
        $null = Add-DesktopShortcut -Name 'Packaging Old' -Target $script:Target
        Test-ShortcutRecord -PackageId $script:Id -Name 'Packaging Old' | Should -BeFalse
        Save-ShortcutRecord -PackageId $script:Id -Name 'Packaging Old'
        Test-ShortcutRecord -PackageId $script:Id -Name 'Packaging Old' | Should -BeTrue
        $null = Add-DesktopShortcut -Name 'Packaging Old' -Target $script:Target -Arguments 'other'
        Test-ShortcutRecord -PackageId $script:Id -Name 'Packaging Old' | Should -BeFalse
        $null = Remove-DesktopShortcut -Name 'Packaging Old'
        Test-ShortcutRecord -PackageId $script:Id -Name 'Packaging Old' | Should -BeFalse
    }

    It 'finds the shortcut for each user, but not one that is on its way out' {
        $key = "HKLM:\SOFTWARE\Microsoft\Active Setup\Installed Components\Packaging.$script:Id"
        $null = New-Item -Path $key -Force
        Set-ItemProperty -LiteralPath $key -Name 'ShortcutMode' -Value 'Add'
        Set-ItemProperty -LiteralPath $key -Name 'ShortcutName' -Value 'Packaging Own'
        $found = Get-TestLeftover
        "$($found.Kind) $($found.Name)" | Should -Be 'UserShortcut Packaging Own'
        # Its name may change, because the same entry is used again.
        $eachUser = @{ kind = 'Shortcut'; name = 'Packaging New'; desktop = 'EachUser' }
        @(Get-TestLeftover -Step $eachUser).Count | Should -Be 0
        Set-ItemProperty -LiteralPath $key -Name 'ShortcutMode' -Value 'Remove'
        @(Get-TestLeftover).Count | Should -Be 0
    }

    It 'finds a value for every user, with what is needed to remove it' {
        $old = $script:Old
        Register-UserSetting -PackageId $script:Id -Name 'Old license' -Setting $old
        $found = Get-TestLeftover
        "$($found.Kind) $($found.Name)" | Should -Be 'UserSetting Old license'
        $same = @{ kind = 'UserSetting'; key = $old.Key; valueName = $old.ValueName }
        @(Get-TestLeftover -Step $same).Count | Should -Be 0
        $same.valueName = 'New'
        @(Get-TestLeftover -Step $same).Count | Should -Be 1
        $setting = @{ Key = $found.Key; ValueName = $found.ValueName }
        Unregister-UserSetting -PackageId $script:Id -Setting $setting | Should -BeTrue
        @(Get-TestLeftover).Count | Should -Be 0
    }

    It 'finds a copied program when this version has an installer' {
        $null = New-Item -Path $script:Uninstall -Force
        Set-ItemProperty -LiteralPath $script:Uninstall -Name 'InstallLocation' -Value 'D:\Old folder'
        $found = Get-TestLeftover
        "$($found.Kind) $($found.Name) $($found.Module)" | Should -Be 'Program D:\Old folder Packaging.Copy'
        @(Get-TestLeftover -Step @{ kind = 'Copy' }).Count | Should -Be 0
    }

    It 'finds a copied program that a run left aside' {
        $aside = "HKLM:\SOFTWARE\Packaging\SetAside\$script:Id"
        $null = New-Item -Path $aside -Force
        try {
            Set-ItemProperty -LiteralPath $aside -Name 'InstallLocation' -Value 'D:\Aside folder'
            (Get-TestLeftover).Name | Should -Be 'D:\Aside folder'
        } finally {
            Remove-Item -LiteralPath $aside -Recurse
            # The keys above it, unless something else is in them.
            foreach ($key in (Split-Path -Path $aside -Parent), 'HKLM:\SOFTWARE\Packaging') {
                $left = Get-Item -LiteralPath $key -ErrorAction SilentlyContinue
                if ($left -and $left.SubKeyCount -eq 0 -and $left.ValueCount -eq 0) { Remove-Item -LiteralPath $key }
            }
        }
    }
}

Describe 'Packaging.Presentation' {
    BeforeEach {
        $script:User = [PSCustomObject]@{ Name = 'PC\sample'; Sid = 'S-1-5-21-0' }
        $script:Answer = [PSCustomObject]@{ ExitCode = 5; TimedOut = $false; StillWorking = $false }
        Mock -ModuleName Packaging.Presentation Invoke-TimedProcessAsUser { $script:Answer }
        Mock -ModuleName Packaging.Presentation Test-Path { $true }
    }

    It 'takes <State> as <Meaning>' -ForEach @(
        @{ State = 1; Meaning = 'a locked screen'; Expected = $false }
        @{ State = 2; Meaning = 'a full-screen program'; Expected = $true }
        @{ State = 3; Meaning = 'a full-screen game'; Expected = $true }
        @{ State = 4; Meaning = 'a presentation'; Expected = $true }
        @{ State = 5; Meaning = 'the normal desktop'; Expected = $false }
        @{ State = 6; Meaning = 'the first hour of a new user'; Expected = $false }
        @{ State = 7; Meaning = 'an app from the Store'; Expected = $false }
    ) {
        $script:Answer.ExitCode = $State
        Test-Presentation -User $script:User | Should -Be $Expected
        Should -Invoke -ModuleName Packaging.Presentation Invoke-TimedProcessAsUser -Times 1 -Exactly -ParameterFilter {
            $User.Sid -eq 'S-1-5-21-0' -and (Split-Path -Path $FilePath -Leaf) -eq 'Packaging.Presentation.exe'
        }
    }

    It 'never takes a missing answer for a free user' {
        # 0 is the program's own "no answer", and the other one is Windows refusing to start it.
        foreach ($code in 0, 8, -2147023636) {
            $script:Answer.ExitCode = $code
            { Test-Presentation -User $script:User } | Should -Throw "*no answer. Code $code"
        }
        $script:Answer.ExitCode = $null
        $script:Answer.TimedOut = $true
        { Test-Presentation -User $script:User } | Should -Throw '*no answer within 30 seconds*'
        Mock -ModuleName Packaging.Presentation Test-Path { $false }
        { Test-Presentation -User $script:User } | Should -Throw '*is not in the package*'
    }

    It 'gets an answer from Windows without a window' -Skip:($env:OS -ne 'Windows_NT') {
        $program = Join-Path $script:Root 'ask.exe'
        $source = Join-Path $PSScriptRoot '..\src\Packaging.Presentation\Program.cs'
        Add-Type -Path $source -OutputAssembly $program -OutputType WindowsApplication
        $process = Start-Process -FilePath $program -Wait -PassThru
        # What it is depends on this PC and on whether somebody is signed in.
        $process.ExitCode | Should -BeIn (0..7)
    }
}

Describe 'Packaging.Ready' {
    It 'takes <Expected> as the folder of an app with "<Location>" and "<Icon>"' -ForEach @(
        @{ Location = '"D:\Apps\Sample\"'; Icon = 'E:\x\y.exe'; Expected = 'D:\Apps\Sample' }
        @{ Location = ''; Icon = '"D:\Apps\Sample\sample.exe",0'; Expected = 'D:\Apps\Sample' }
        @{ Location = ''; Icon = 'D:\Apps\Sample\sample.ico'; Expected = '' }
        @{ Location = "$env:ProgramFiles"; Icon = ''; Expected = '' }
        @{ Location = "$env:SystemDrive\"; Icon = ''; Expected = '' }
        @{ Location = "$env:SystemRoot\Installer\{0}"; Icon = ''; Expected = '' }
        @{ Location = "$env:SystemDrive\Users\sample\AppData\Local\Programs"; Icon = ''; Expected = '' }
        @{ Location = ''; Icon = ''; Expected = '' }
    ) {
        $app = [PSCustomObject]@{ InstallLocation = $Location; DisplayIcon = $Icon }
        "$(Get-AppFolder -App $app)" | Should -Be $Expected
    }

    It 'takes an app in a user''s own folder' {
        $folder = "$env:SystemDrive\Users\sample\AppData\Local\Programs\Sample"
        Get-AppFolder -App ([PSCustomObject]@{ InstallLocation = $folder; DisplayIcon = '' }) | Should -Be $folder
    }

    It 'calls <Name> a low battery: <IsLow>' -ForEach @(
        @{ Name = '29% without a charger'; Status = 1; Percent = 29; IsLow = $true }
        @{ Name = '30% without a charger'; Status = 1; Percent = 30; IsLow = $false }
        @{ Name = '5%, critical'; Status = 5; Percent = 5; IsLow = $true }
        @{ Name = '5% with a charger'; Status = 2; Percent = 5; IsLow = $false }
        @{ Name = 'one empty and one full battery'; Status = 1, 1; Percent = 5, 90; IsLow = $false }
        @{ Name = 'a PC without a battery'; Status = @(); Percent = @(); IsLow = $false }
    ) {
        $script:Batteries = @(for ($index = 0; $index -lt @($Status).Count; $index++) {
                [PSCustomObject]@{
                    BatteryStatus = @($Status)[$index]; EstimatedChargeRemaining = @($Percent)[$index]
                }
            })
        Mock -ModuleName Packaging.Ready Get-CimInstance { $script:Batteries }
        Test-LowBattery | Should -Be $IsLow
    }

    It 'reads the battery and the free space of this PC' {
        Test-LowBattery | Should -BeOfType [bool]
        $free = Get-FreeSpace -Path "$env:SystemDrive\not there"
        $free | Should -BeGreaterThan 0
        $free | Should -BeLessThan ((New-Object System.IO.DriveInfo $env:SystemDrive).TotalSize / 1MB)
    }

    It 'sees an app that listens to the microphone, and not one that stopped' {
        $sid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
        $list = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone'
        $key = "$list\NonPackaged\Packaging test $([guid]::NewGuid())"
        # Somebody may really be in a call on this PC.
        $before = Test-MicrophoneInUse -UserSid $sid
        $null = New-Item -Path $key -Force
        try {
            Set-ItemProperty -LiteralPath $key -Name 'LastUsedTimeStart' -Value 132000000000000000 -Type QWord
            Set-ItemProperty -LiteralPath $key -Name 'LastUsedTimeStop' -Value 0 -Type QWord
            Test-MicrophoneInUse -UserSid $sid | Should -BeTrue
            Set-ItemProperty -LiteralPath $key -Name 'LastUsedTimeStop' -Value 132000000000000001 -Type QWord
            Test-MicrophoneInUse -UserSid $sid | Should -Be $before
        } finally {
            Remove-Item -LiteralPath $key -Recurse -Force
        }
        Test-MicrophoneInUse -UserSid 'S-1-5-21-0-0-0-1' | Should -BeFalse
    }

    It 'says in words why Windows waits for a restart' {
        Mock -ModuleName Packaging.Ready Test-Path { $LiteralPath -like '*RebootRequired' }
        Get-RestartReason | Should -Be 'Windows Update installed something'
        Mock -ModuleName Packaging.Ready Test-Path { $LiteralPath -like '*RebootPending' }
        Get-RestartReason | Should -Be 'a part of Windows was added, removed or updated'
        Mock -ModuleName Packaging.Ready Test-Path { $false }
        Get-RestartReason | Should -BeNullOrEmpty
    }
}

Describe 'Packaging.Updater' {
    BeforeEach {
        $script:Id = "Sample.Test$([guid]::NewGuid().ToString('N').Substring(0, 8))"
        $script:Own = 'HKCU:\Software\Packaging Test'
        InModuleScope Packaging.Updater {
            $script:Machine = 'HKCU:\Software\Packaging Test'
            $script:Records = 'HKCU:\Software\Packaging Test\SOFTWARE\Packaging\Updaters'
        }
        $script:Setting = [PSCustomObject]@{ key = 'SOFTWARE\Policies\Sample\App'; name = 'Update'; value = 0 }
        $script:Key = "$script:Own\$($script:Setting.key)"
    }

    AfterEach {
        Remove-Item -LiteralPath $script:Own -Recurse -Force -ErrorAction SilentlyContinue
    }

    It 'sets a <Type> and takes it back, with the keys that are empty then' -ForEach @(
        @{ Type = 'number'; Value = 0; Kind = 'DWord' }, @{ Type = 'text'; Value = 'off'; Kind = 'String' }
    ) {
        $script:Setting.value = $Value
        Get-UpdaterState -PackageId $script:Id -Setting $script:Setting | Should -Be 'Missing'
        Set-UpdaterValue -PackageId $script:Id -Setting $script:Setting | Should -Be 'Set'
        Set-UpdaterValue -PackageId $script:Id -Setting $script:Setting | Should -Be 'Set'
        (Get-Item -LiteralPath $script:Key).GetValueKind('Update') | Should -Be $Kind
        (Get-Item -LiteralPath $script:Key).GetValue('Update') | Should -Be $Value
        Get-UpdaterState -PackageId $script:Id -Setting $script:Setting | Should -Be 'Own'
        Reset-UpdaterValue -PackageId $script:Id -Setting $script:Setting | Should -BeTrue
        Test-Path -LiteralPath "$script:Own\SOFTWARE\Policies\Sample" | Should -BeFalse
        Test-Path -LiteralPath "$script:Own\SOFTWARE\Policies" | Should -BeTrue
        Test-Path -LiteralPath "$script:Own\SOFTWARE\Packaging" | Should -BeFalse
        Reset-UpdaterValue -PackageId $script:Id -Setting $script:Setting | Should -BeFalse
    }

    It 'leaves the value <Value> of somebody else alone and calls it <State>' -ForEach @(
        @{ Value = 0; State = 'Same' }, @{ Value = 1; State = 'Other' }
    ) {
        $null = New-Item -Path $script:Key -Force
        Set-ItemProperty -LiteralPath $script:Key -Name 'Update' -Value $Value
        Set-UpdaterValue -PackageId $script:Id -Setting $script:Setting | Should -Be $State
        (Get-Item -LiteralPath $script:Key).GetValue('Update') | Should -Be $Value
        Reset-UpdaterValue -PackageId $script:Id -Setting $script:Setting | Should -BeFalse
        (Get-Item -LiteralPath $script:Key).GetValue('Update') | Should -Be $Value
    }

    It 'does not take back what somebody changed since, also after <Runs> more runs' -ForEach @(
        @{ Runs = 0 }, @{ Runs = 1 }
    ) {
        $null = Set-UpdaterValue -PackageId $script:Id -Setting $script:Setting
        Set-ItemProperty -LiteralPath $script:Key -Name 'Update' -Value 1
        for ($run = 0; $run -lt $Runs; $run++) {
            Set-UpdaterValue -PackageId $script:Id -Setting $script:Setting | Should -Be 'Other'
        }
        Reset-UpdaterValue -PackageId $script:Id -Setting $script:Setting | Should -BeFalse
        (Get-Item -LiteralPath $script:Key).GetValue('Update') | Should -Be 1
    }

    It 'replaces its own older value' {
        $null = Set-UpdaterValue -PackageId $script:Id -Setting $script:Setting
        $script:Setting.value = 2
        Set-UpdaterValue -PackageId $script:Id -Setting $script:Setting | Should -Be 'Set'
        (Get-Item -LiteralPath $script:Key).GetValue('Update') | Should -Be 2
    }

    It 'keeps the other values in the same key' {
        $null = Set-UpdaterValue -PackageId $script:Id -Setting $script:Setting
        Set-ItemProperty -LiteralPath $script:Key -Name 'More' -Value 1
        Reset-UpdaterValue -PackageId $script:Id -Setting $script:Setting | Should -BeTrue
        (Get-Item -LiteralPath $script:Key).GetValueNames() | Should -Be 'More'
    }

    It 'finds what an earlier version set and this one does not' {
        InModuleScope Packaging.Leftover {
            $script:UpdaterRecords = 'HKCU:\Software\Packaging Test\SOFTWARE\Packaging\Updaters'
        }
        $null = Set-UpdaterValue -PackageId $script:Id -Setting $script:Setting
        $main = [PSCustomObject]@{ kind = 'Msi' }
        $step = [PSCustomObject]@{ kind = 'Updater'; mode = 'TurnOff'; values = @($script:Setting) }
        $found = Get-Leftover -PackageId $script:Id -Step $main
        "$($found.Kind) $($found.Key) $($found.ValueName)" | Should -Be "Updater $($script:Setting.key) Update"
        Get-Leftover -PackageId $script:Id -Step $main, $step | Should -BeNullOrEmpty
        $step.mode = 'Check'
        (Get-Leftover -PackageId $script:Id -Step $main, $step).Kind | Should -Be 'Updater'
    }

    It 'says whether this PC is managed' {
        Test-ManagedPC | Should -BeOfType [bool]
        Mock -ModuleName Packaging.Updater Get-CimInstance { [PSCustomObject]@{ PartOfDomain = $true } }
        Test-ManagedPC | Should -BeTrue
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
