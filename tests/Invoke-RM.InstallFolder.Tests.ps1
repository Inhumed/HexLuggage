#Requires -Version 5.1
<#
.SYNOPSIS
    Tests the script that closes the two folders that BMC puts packages in, in folders of the test only.
.DESCRIPTION
    Most tests use a list of permissions that stands in for the real one. The last ones change real permissions, and
    need Windows and administrator rights.
#>
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseDeclaredVarsMoreThanAssignments', '',
    Justification = 'The functions of the script read them.')]
param()

BeforeAll {
    Set-StrictMode -Version Latest
    $script:Script = Join-Path $PSScriptRoot '..\src\Bmc\InstallFolder\Invoke-RM.InstallFolder.ps1'
    . $script:Script
    $script:System = 'S-1-5-18'
    $script:SignedIn = 'S-1-5-11'
    $script:ReadRight = 0x1200A9
    $script:ChangeRight = 0x1301BF

    function Get-Rule {
        param([string]$Sid, [int]$Rights, [switch]$OnlyInside, [switch]$FromAbove)
        [PSCustomObject]@{
            Sid = $Sid; Rights = $Rights; OnlyInside = [bool]$OnlyInside; FromAbove = [bool]$FromAbove
        }
    }
}

Describe 'Invoke-RM.InstallFolder' {
    BeforeEach {
        $script:Root = Join-Path $TestDrive ([guid]::NewGuid())
        $InstallFolder = Join-Path $script:Root 'Install'
        $ClosedFolder = Join-Path $script:Root 'InstallClosed'
        $null = New-Item -Path $script:Root -ItemType Directory
        $script:Lines = @()
    }

    Context 'which folders it takes' {
        It 'refuses <Path>, because <Because>' -Skip:($env:OS -ne 'Windows_NT') -ForEach @(
            @{ Path = 'C:\'; Because = 'it is a drive'; Message = 'Use the full path*' }
            @{ Path = 'Install'; Because = 'it is not a full path'; Message = 'Use the full path*' }
            @{ Path = '\\server\share\Install'; Because = 'it is not on this PC'; Message = 'Use the full path*' }
            @{ Path = 'C:\Install\..\Windows'; Because = 'it leads elsewhere'; Message = 'Use the full path*' }
            @{ Path = 'X:\Closed'; Because = 'it is the other one'; Message = 'Use two folders*' }
            @{ Path = $env:SystemRoot; Because = 'it is Windows'; Message = 'This folder belongs to Windows*' }
            @{ Path = $env:ProgramFiles; Because = 'programs are in it'; Message = 'This folder belongs to Windows*' }
            @{ Path = "$env:SystemRoot\Temp\Install"; Because = 'it is in Windows'; Message = 'Use a folder outside*' }
            @{ Path = "$env:SystemDrive\Users\Public"; Because = 'it is of users'; Message = 'Use a folder outside*' }
        ) {
            { Assert-FolderChoice -Path $Path -Other 'X:\Closed' } | Should -Throw $Message
        }

        It 'refuses one folder in the other' -Skip:($env:OS -ne 'Windows_NT') {
            { Assert-FolderChoice -Path 'X:\Install' -Other 'X:\Install\Closed' } | Should -Throw 'Use two folders*'
        }

        It 'takes the usual ones' -Skip:($env:OS -ne 'Windows_NT') {
            Assert-FolderChoice -Path 'C:\Install' -Other "$env:ProgramFiles\InstallClosed"
            Assert-FolderChoice -Path "$env:ProgramFiles\InstallClosed" -Other 'C:\Install'
        }
    }

    Context 'with a list that stands in for the permissions' {
        BeforeEach {
            $script:Lists = @{}
            # What a new folder on the system drive has, until something closes it. What is in it follows.
            $script:OpenRule = Get-Rule -Sid $script:SignedIn -Rights $script:ChangeRight -FromAbove
            $script:Closed = @{}
            Mock Assert-FolderChoice { }
            Mock Test-Administrator { $true }
            Mock Get-AccountName { "<$Sid>" }
            Mock Get-AccessList {
                if ($script:Lists.ContainsKey($Path)) { return $script:Lists[$Path] }
                $slash = [IO.Path]::DirectorySeparatorChar
                $top = @($script:Closed.Keys | Where-Object { "$Path$slash".StartsWith("$_$slash") })
                $rules = if (-not $top.Count) { $script:OpenRule } elseif (-not $script:Closed[$top[0]]) {
                    Get-Rule -Sid 'S-1-5-32-545' -Rights $script:ReadRight -FromAbove
                }
                [PSCustomObject]@{ Owner = $script:System; Rules = @($rules) }
            }
            Mock Set-ClosedRight {
                $null = New-Item -Path $Path -ItemType Directory -Force
                $script:Closed[$Path] = [bool]$Hidden
            }
            # Takes the rules from above out of an item's list, so the closed folder above counts again.
            Mock Update-InheritedRight {
                $left = $script:Lists[$Path]
                $left.Rules = @($left.Rules | Where-Object { -not $_.FromAbove })
            }
            function Get-Log {
                param([string]$Top = $InstallFolder)
                $folder = Join-Path $Top 'Logs/Remediations/InstallFolder'
                if (Test-Path -LiteralPath $folder) { Get-ChildItem -LiteralPath $folder | Get-Content }
            }
        }

        It 'makes both folders when they are missing' {
            $run = Invoke-CheckAndFix
            $run.ExitCode | Should -Be 0
            $run.Summary | Should -Be 'RM.InstallFolder | Invoke | Fixed | Both folders are closed.'
            $script:Closed[$InstallFolder] | Should -BeFalse
            $script:Closed[$ClosedFolder] | Should -BeTrue
            (Get-Log) -match 'InstallClosed: before, it is missing. Now, only administrators can open it' |
                Should -Not -BeNullOrEmpty
        }

        It 'closes a folder that users can change, and says who' {
            $null = New-Item -Path (Join-Path $InstallFolder 'Applications/Sample.App') -ItemType Directory
            (Invoke-CheckAndFix).ExitCode | Should -Be 0
            (Get-Log) -match 'before, <S-1-5-11> can change it. Now, only administrators can change it' |
                Should -Not -BeNullOrEmpty
        }

        It 'leaves closed folders alone, and writes no log' {
            $null = New-Item -Path $InstallFolder, $ClosedFolder -ItemType Directory
            $script:Closed = @{ $InstallFolder = $false; $ClosedFolder = $true }
            (Invoke-CheckAndFix).Summary | Should -Be 'RM.InstallFolder | Invoke | Healthy | Both folders are closed.'
            Should -Invoke Set-ClosedRight -Times 0 -Exactly
            Get-Log | Should -BeNullOrEmpty
        }

        It 'closes the second folder when users can read it' {
            $null = New-Item -Path $InstallFolder, $ClosedFolder -ItemType Directory
            $script:Closed = @{ $InstallFolder = $false; $ClosedFolder = $false }
            (Invoke-CheckAndFix).ExitCode | Should -Be 0
            Should -Invoke Set-ClosedRight -Times 1 -Exactly -ParameterFilter { $Path -eq $ClosedFolder -and $Hidden }
            (Get-Log) -match 'before, <S-1-5-32-545> can read it' | Should -Not -BeNullOrEmpty
        }

        It 'changes nothing with -WhatIf, and says with 1 that something is open' {
            $null = New-Item -Path $InstallFolder -ItemType Directory
            $output = @(Invoke-CheckAndFix -WhatIf)
            $output[-1].ExitCode | Should -Be 1
            $output -match 'Would change that, so only administrators can change it' | Should -Not -BeNullOrEmpty
            Should -Invoke Set-ClosedRight -Times 0 -Exactly
            @(Get-ChildItem -LiteralPath $script:Root -Recurse).Count | Should -Be 1
        }

        It 'says with 0 and -WhatIf that both are closed' {
            $null = New-Item -Path $InstallFolder, $ClosedFolder -ItemType Directory
            $script:Closed = @{ $InstallFolder = $false; $ClosedFolder = $true }
            @(Invoke-CheckAndFix -WhatIf)[-1].ExitCode | Should -Be 0
        }

        It 'names a file that a user made, and does not say that all is well<How>' -ForEach @(
            @{ How = ''; WhatIf = $false }, @{ How = ', also with -WhatIf'; WhatIf = $true }
        ) {
            $file = Join-Path $InstallFolder 'Applications/Sample.App/theirs.ps1'
            $null = New-Item -Path $file -ItemType File -Force
            $script:Lists[$file] = [PSCustomObject]@{ Owner = 'S-1-5-21-1-1001'; Rules = @($script:OpenRule) }
            $output = @(Invoke-CheckAndFix -WhatIf:$WhatIf)
            $output[-1].ExitCode | Should -Be 1
            $output[-1].Summary | Should -BeLike '*1 files or folders in them need somebody to look at them.*'
            $lines = @($script:Lines -match 'Look at this')
            $lines.Count | Should -Be 1
            $lines[0] | Should -BeLike '*theirs.ps1, because <S-1-5-21-1-1001> owns it*'
            Test-Path -LiteralPath $file | Should -BeTrue
        }

        It 'names a folder in it that keeps permissions of its own' {
            $folder = Join-Path $InstallFolder 'Tools'
            $null = New-Item -Path $folder -ItemType Directory -Force
            $script:Lists[$folder] = [PSCustomObject]@{
                Owner = $script:System; Rules = @(Get-Rule -Sid $script:SignedIn -Rights $script:ChangeRight)
            }
            (Invoke-CheckAndFix).ExitCode | Should -Be 1
            @($script:Lines -match 'Look at this.*Tools, because <S-1-5-11> can change it').Count | Should -Be 1
        }

        It 'lets follow what kept older permissions, also when the folder was closed before' {
            $null = New-Item -Path $InstallFolder, $ClosedFolder -ItemType Directory
            $script:Closed = @{ $InstallFolder = $false; $ClosedFolder = $true }
            $file = Join-Path $InstallFolder 'Applications/Sample.App/Package.json'
            $null = New-Item -Path $file -ItemType File -Force
            foreach ($path in (Join-Path $InstallFolder 'Applications'), $file) {
                $script:Lists[$path] = [PSCustomObject]@{ Owner = $script:System; Rules = @($script:OpenRule) }
            }
            $run = Invoke-CheckAndFix
            $run.Summary | Should -Be 'RM.InstallFolder | Invoke | Fixed | Both folders are closed.'
            $run.ExitCode | Should -Be 0
            (Get-Log) -match '2 files or folders in it had older permissions' | Should -Not -BeNullOrEmpty
            Should -Invoke Set-ClosedRight -Times 0 -Exactly
            Should -Invoke Update-InheritedRight -Times 2 -Exactly
            (Invoke-CheckAndFix).Summary | Should -BeLike '* | Healthy | *'
        }

        It 'says with 1 and -WhatIf that something would follow, and changes nothing' {
            $null = New-Item -Path $InstallFolder, $ClosedFolder -ItemType Directory
            $script:Closed = @{ $InstallFolder = $false; $ClosedFolder = $true }
            $folder = (New-Item -Path (Join-Path $InstallFolder 'Applications') -ItemType Directory).FullName
            $script:Lists[$folder] = [PSCustomObject]@{ Owner = $script:System; Rules = @($script:OpenRule) }
            $output = @(Invoke-CheckAndFix -WhatIf)
            $output[-1].ExitCode | Should -Be 1
            $output[-1].Summary | Should -BeLike '*1 files or folders in them have older permissions.'
            Should -Invoke Update-InheritedRight -Times 0 -Exactly
        }

        It 'leaves alone what is in a folder that a user owns, and names both' {
            $folder = Join-Path $InstallFolder 'Applications'
            $file = Join-Path $folder 'theirs.ps1'
            $null = New-Item -Path $file -ItemType File -Force
            $script:Lists[$folder] = [PSCustomObject]@{ Owner = 'S-1-5-21-1-1001'; Rules = @() }
            $script:Lists[$file] = [PSCustomObject]@{ Owner = $script:System; Rules = @($script:OpenRule) }
            (Invoke-CheckAndFix).ExitCode | Should -Be 1
            Should -Invoke Update-InheritedRight -Times 0 -Exactly
            @($script:Lines -match 'Look at this.*theirs.ps1, because <S-1-5-11> can change it').Count | Should -Be 1
        }

        It 'names what it could not change' {
            $folder = Join-Path $InstallFolder 'Applications'
            $null = New-Item -Path $folder -ItemType Directory -Force
            $script:Lists[$folder] = [PSCustomObject]@{ Owner = $script:System; Rules = @($script:OpenRule) }
            Mock Update-InheritedRight { throw 'the disk is full' }
            (Invoke-CheckAndFix).ExitCode | Should -Be 1
            @($script:Lines -match 'Look at this.*Applications, because .*the disk is full').Count | Should -Be 1
        }

        It 'does not go into a link, and names it' {
            $target = (New-Item -Path (Join-Path $script:Root 'elsewhere') -ItemType Directory).FullName
            $file = (New-Item -Path (Join-Path $target 'inside.txt') -ItemType File).FullName
            $null = New-Item -Path $InstallFolder -ItemType Directory
            $type = if ($env:OS -eq 'Windows_NT') { 'Junction' } else { 'SymbolicLink' }
            $null = New-Item -Path (Join-Path $InstallFolder 'link') -ItemType $type -Value $target
            (Invoke-CheckAndFix).ExitCode | Should -Be 1
            @($script:Lines -match 'Look at this.*link, because it is a link').Count | Should -Be 1
            Should -Invoke Get-AccessList -Times 0 -Exactly -ParameterFilter { $Path -like '*inside.txt' }
            Test-Path -LiteralPath $file | Should -BeTrue
        }

        It 'changes nothing when the folder itself is a link, and still closes the other one' {
            $target = (New-Item -Path (Join-Path $script:Root 'elsewhere') -ItemType Directory).FullName
            $type = if ($env:OS -eq 'Windows_NT') { 'Junction' } else { 'SymbolicLink' }
            $null = New-Item -Path $InstallFolder -ItemType $type -Value $target
            $run = Invoke-CheckAndFix
            $run.ExitCode | Should -Be 1
            $run.Summary | Should -BeLike '*Not fixed*Install is a link to another folder*'
            Should -Invoke Set-ClosedRight -Times 0 -Exactly -ParameterFilter { $Path -eq $InstallFolder }
            $script:Closed[$ClosedFolder] | Should -BeTrue
            # The usual place for the log is behind the link.
            @(Get-ChildItem -LiteralPath $target).Count | Should -Be 0
            Get-Log -Top $ClosedFolder | Should -Not -BeNullOrEmpty
        }

        It 'puts the log in the closed folder when a user made the folder for logs' {
            $logs = Join-Path $InstallFolder 'Logs'
            $null = New-Item -Path $logs -ItemType Directory
            $script:Lists[$logs] = [PSCustomObject]@{ Owner = 'S-1-5-21-1-1001'; Rules = @() }
            (Invoke-CheckAndFix).ExitCode | Should -Be 1
            Get-Log | Should -BeNullOrEmpty
            (Get-Log -Top $ClosedFolder) -match 'because the usual folder is not safe' | Should -Not -BeNullOrEmpty
        }

        It 'says so when the change did not help' {
            Mock Set-ClosedRight { $null = New-Item -Path $Path -ItemType Directory -Force }
            $run = Invoke-CheckAndFix
            $run.ExitCode | Should -Be 1
            $run.Summary | Should -BeLike '*Not fixed*Install: <S-1-5-11> can change it*'
        }

        It 'keeps its newest logs, and no others'' files' {
            $LogsToKeep = 2
            $folder = Join-Path $InstallFolder 'Logs/Remediations/InstallFolder'
            $null = New-Item -Path $folder -ItemType Directory
            foreach ($day in 1..3) {
                $name = "InstallFolder-RM-Invoke-2026010$($day)_120000.log"
                Set-Content -LiteralPath (Join-Path $folder $name) -Value 'x'
            }
            Set-Content -LiteralPath (Join-Path $folder 'notes.log') -Value 'x'
            (Invoke-CheckAndFix).ExitCode | Should -Be 0
            $left = @(Get-ChildItem -LiteralPath $folder | ForEach-Object { $_.Name })
            $left.Count | Should -Be 3
            $left | Should -Contain 'notes.log'
            $left | Should -Contain 'InstallFolder-RM-Invoke-20260103_120000.log'
        }

        It 'needs administrator rights' {
            Mock Test-Administrator { $false }
            { Invoke-CheckAndFix } | Should -Throw 'Administrator rights are needed.'
            Should -Invoke Set-ClosedRight -Times 0 -Exactly
        }
    }

    It 'does not name a person' {
        Get-AccountName -Sid 'S-1-5-21-1-2-3-1001' | Should -Be 'an account of a person or a group'
        Get-AccountName -Sid 'S-1-12-1-1-2-3-4' | Should -Be 'an account of a person or a group'
    }

    # These change real permissions, in a folder of the test only.
    Context 'with real permissions' -Skip:($env:OS -ne 'Windows_NT' -or -not ([Security.Principal.WindowsPrincipal](
                [Security.Principal.WindowsIdentity]::GetCurrent())).IsInRole('Administrators')) {
        BeforeEach {
            # A test runs in the folder of a user, which the script refuses.
            Mock Assert-FolderChoice { }
            # What Windows gives a new folder directly on the system drive.
            & icacls.exe $script:Root /grant '*S-1-5-11:(OI)(CI)M' | Out-Null
            $script:Package = Join-Path $InstallFolder 'Applications\Sample.App'
            $null = New-Item -Path (Join-Path $script:Package 'Package.json') -ItemType File -Force
            & icacls.exe $InstallFolder /setowner '*S-1-5-32-544' /T | Out-Null
        }

        It 'closes both folders, with everything in them' {
            (Invoke-CheckAndFix).ExitCode | Should -Be 0
            $file = Join-Path $script:Package 'Package.json'
            Get-OpenReason -Path $file | Should -BeNullOrEmpty
            Get-OpenReason -Path $file -Hidden | Should -BeLike '* can read it'
            $secret = Join-Path $ClosedFolder 'secret.txt'
            Set-Content -LiteralPath $secret -Value 'x'
            Get-OpenReason -Path $secret -Hidden | Should -BeNullOrEmpty
            (Get-Acl -LiteralPath $InstallFolder).AreAccessRulesProtected | Should -BeTrue
            (Get-Acl -LiteralPath $ClosedFolder).AreAccessRulesProtected | Should -BeTrue
            @(Get-ChildItem -LiteralPath $InstallFolder -Filter '*.tmp').Count | Should -Be 0
            # Nothing to do any more.
            (Invoke-CheckAndFix).Summary | Should -BeLike '* | Healthy | *'
        }

        It 'closes a package that was moved there from an open folder, and keeps permissions of its own' {
            (Invoke-CheckAndFix).ExitCode | Should -Be 0
            # Windows moves the old permissions along, and still says that they come from the folder above.
            $open = Join-Path $script:Root 'Moved.App'
            $file = Join-Path $open 'Files\setup.exe'
            $null = New-Item -Path $file -ItemType File -Force
            & icacls.exe $file /grant '*S-1-5-19:(R)' | Out-Null
            & icacls.exe $open /setowner '*S-1-5-32-544' /T | Out-Null
            [System.IO.Directory]::Move($open, (Join-Path $InstallFolder 'Applications\Moved.App'))
            $file = Join-Path $InstallFolder 'Applications\Moved.App\Files\setup.exe'
            Get-OpenReason -Path $file | Should -Not -BeNullOrEmpty
            (Invoke-CheckAndFix).Summary | Should -BeLike '* | Fixed | Both folders are closed.'
            Get-OpenReason -Path $file | Should -BeNullOrEmpty
            Get-OpenReason -Path (Split-Path -Path $file) | Should -BeNullOrEmpty
            @((Get-AccessList -Path $file).Rules | Where-Object { $_.Sid -eq 'S-1-5-19' }).Count | Should -Be 1
            @(Get-ChildItem -LiteralPath $InstallFolder -Filter '*.tmp' -Recurse).Count | Should -Be 0
            (Invoke-CheckAndFix).Summary | Should -BeLike '* | Healthy | *'
        }

        It 'names a file that a user owns' {
            $file = Join-Path $script:Package 'theirs.ps1'
            Set-Content -LiteralPath $file -Value 'x'
            & icacls.exe $file /setowner '*S-1-5-32-545' | Out-Null
            (Invoke-CheckAndFix).ExitCode | Should -Be 1
            @($script:Lines -match 'Look at this.*theirs.ps1').Count | Should -Be 1
        }

        It 'changes nothing with -WhatIf' {
            $before = (Get-Acl -LiteralPath $InstallFolder).Sddl
            @(Invoke-CheckAndFix -WhatIf)[-1].ExitCode | Should -Be 1
            (Get-Acl -LiteralPath $InstallFolder).Sddl | Should -Be $before
            Test-Path -LiteralPath $ClosedFolder | Should -BeFalse
        }
    }
}
