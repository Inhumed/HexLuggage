#Requires -Version 5.1
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0'; MaximumVersion = '5.99.99' }
<#
.SYNOPSIS
    Pester 5 tests for the log collector's script on the PCs, and for the result file that a package writes.
#>

BeforeAll {
    $script:Script = Join-Path $PSScriptRoot '..\src\Plugins\Packager.LogCollector\Collector\Send-PackageResult.ps1'
    . $script:Script
    Import-Module -Force -Name (Join-Path $PSScriptRoot '..\src\Package\Modules\Packaging.Result.psm1')
    if (-not (Get-Command -Name Get-CimInstance -ErrorAction SilentlyContinue)) {
        function Get-CimInstance { [CmdletBinding()] param($ClassName, $Filter) $ClassName, $Filter }
    }
    $script:Root = (Get-Item -Path 'TestDrive:\').FullName
    $script:OldName = $env:COMPUTERNAME
    $env:COMPUTERNAME = 'SAMPLE-PC-01'

    function New-SampleRun {
        param([string]$Name = 'Sample.App', [string]$Id = '20270101_093000', [int]$ExitCode = 0, [string[]]$Line)
        $folder = Join-Path $script:Logs $Name
        $null = New-Item -Path $folder -ItemType Directory -Force
        $log = Join-Path $folder "$Name-HL-Install-$Id.log"
        Set-Content -LiteralPath $log -Value $Line -Encoding UTF8
        $run = @{
            LogPath = $log; Package = $Name; Version = '1.2'; Action = 'Install'; ExitCode = $ExitCode
            FailedStep = @(if ($ExitCode) { 'Main' }); Seconds = 12.34; Wrapper = '0.19.0'
        }
        Write-PackageResult @run
    }
    function Get-Collection {
        $own = Join-Path $script:Share 'SAMPLE-PC-01'
        foreach ($folder in Get-ChildItem -LiteralPath $own | Where-Object { $_.PSIsContainer }) {
            (Get-Content -LiteralPath (Join-Path $folder.FullName 'Results.json') -Raw | ConvertFrom-Json).results
        }
    }
    function Invoke-Send {
        param([int]$Days = 30)
        Send-PackageResult -ResultFolder $script:Share -LogRoot $script:Logs -Days $Days 6>$null
    }
}

AfterAll { $env:COMPUTERNAME = $script:OldName }

Describe 'The result file of a package' {
    BeforeEach {
        $script:Logs = Join-Path $script:Root "logs-$([guid]::NewGuid())"
    }

    It 'lies beside the log, with what happened and no name or path' {
        $path = New-SampleRun -ExitCode 1603 -Line 'x'
        $path | Should -BeLike '*Sample.App-HL-Install-20270101_093000.json'
        $read = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
        $read.exitCode | Should -Be 1603
        $read.failedStep | Should -Be 'Main'
        $read.seconds | Should -Be 12.3
        $read.PSObject.Properties.Name -join ' ' | Should -Be (
            'schemaVersion package version action exitCode failedStep seconds windows time wrapper')
    }

    It 'never writes over something that is no log' {
        { Write-PackageResult -LogPath 'D:\x.txt' -Package 'a' -Action Install -ExitCode 0 -Seconds 1 -Wrapper '1' } |
            Should -Throw '*does not end in .log*'
    }
}

Describe 'Hide-PersonalText' {
    It 'hides <Hidden>' -ForEach @(
        @{ Text = 'Copied to C:\Users\jsample\AppData\x'; Hidden = 'jsample'; Kept = '\AppData\x' }
        @{ Text = 'Folder "C:\Users\John Sample\Desktop" is open'; Hidden = 'John Sample'; Kept = '\Desktop" is open' }
        @{ Text = 'In C:\Users\jsample: denied'; Hidden = 'jsample'; Kept = ': denied' }
        @{ Text = 'Ran from \\files01\software$\App\setup.exe'; Hidden = 'files01'; Kept = '\App\setup.exe' }
        @{ Text = 'Ran from \\files01\software$\App'; Hidden = 'software$'; Kept = '\App' }
        @{ Text = 'See https://intern.example.com/app'; Hidden = 'intern.example.com'; Kept = '/app' }
        @{ Text = 'Mail john.sample@example.com now'; Hidden = 'john.sample'; Kept = 'now' }
        @{ Text = 'For S-1-5-21-1-2-3-1001 only'; Hidden = '1001'; Kept = 'only' }
        @{ Text = 'For S-1-12-1-11-22-33-44 only'; Hidden = '33'; Kept = 'only' }
        @{ Text = 'Card 00-11-22-AA-BB-CC off'; Hidden = 'AA-BB'; Kept = 'off' }
        @{ Text = 'At fe80::1c2b:3d4e here'; Hidden = 'fe80'; Kept = 'here' }
        @{ Text = 'At 10.1.2.3, no answer'; Hidden = '10.1.2.3'; Kept = 'no answer' }
        @{ Text = 'Server 203.0.113.7 is gone'; Hidden = '203.0.113.7'; Kept = 'is gone' }
        @{ Text = 'Account TESTNET\jsample, left'; Hidden = 'jsample'; Kept = 'left' }
        @{ Text = 'Account TESTNET\jsample, left'; Hidden = 'TESTNET'; Kept = 'left' }
        @{ Text = 'On sample-pc-01 it failed'; Hidden = 'sample-pc-01'; Kept = 'it failed' }
    ) {
        $clean = Hide-PersonalText -Text $Text -Name 'SAMPLE-PC-01', 'jsample', 'TESTNET'
        $clean | Should -Not -BeLike "*$Hidden*"
        $clean | Should -BeLike "*$Kept"
    }

    It 'leaves <_> as it is' -ForEach @(
        'The app is present, version 10.1.2.3 (found)'
        'Windows 10.0.26100.2314 at 10:20:30'
        'Put on C:\Users\Public\Desktop\Sample.lnk'
        'For S-1-5-18 in \\?\C:\Sample'
        'Product {01234567-89AB-CDEF-0123-456789ABCDEF} returned 1603'
        'A resample of jsamples'
    ) {
        Hide-PersonalText -Text $_ -Name 'jsample' | Should -Be $_
    }

    It 'cuts a very long line' {
        (Hide-PersonalText -Text ('x' * 900)).Length | Should -Be 503
    }
}

Describe 'Get-PersonalName' {
    It 'finds people, the PC and its domain, and leaves out what every PC has' {
        Mock Get-CimInstance {
            switch ($ClassName) {
                'Win32_UserProfile' {
                    [PSCustomObject]@{ Special = $false; LocalPath = 'C:\Users\jsample'; SID = 'no sid' }
                    [PSCustomObject]@{ Special = $false; LocalPath = 'C:\Users\Administrator'; SID = 'no sid' }
                    [PSCustomObject]@{ Special = $true; LocalPath = 'C:\Windows\x\systemprofile'; SID = 'no sid' }
                }
                'Win32_UserAccount' { 'John Sample', '' | ForEach-Object { [PSCustomObject]@{ FullName = $_ } } }
                'Win32_ComputerSystem' { [PSCustomObject]@{ Domain = 'testnet.example.com' } }
            }
        }
        Mock Get-ItemProperty { [PSCustomObject]@{ LastLoggedOnUser = 'NT AUTHORITY\tester' } }
        Mock Split-Path { ($Path -split '\\')[-1] }
        $names = @(Get-PersonalName)
        $names[0] | Should -Be 'testnet.example.com'
        ($names | Sort-Object) -join ' ' | Should -Be (
            'John Sample jsample SAMPLE-PC-01 tester testnet testnet.example.com')
    }
}

Describe 'Send-PackageResult' {
    BeforeEach {
        $id = [guid]::NewGuid()
        $script:Logs = Join-Path $script:Root "logs-$id"
        $script:Share = Join-Path $script:Root "share-$id"
        $null = New-Item -Path (Join-Path $script:Logs 'Packager.ResultCollector'), $script:Share -ItemType Directory
        Mock Get-PersonalName { 'SAMPLE-PC-01', 'jsample' }
    }

    It 'sends only the lines around an error, cleaned' {
        $null = New-SampleRun -ExitCode 1603 -Line @(
            '2027-01-01 09:30:00 [Info] [Invoke-Package] Start on SAMPLE-PC-01'
            '2027-01-01 09:30:00 [Info] [Invoke-Package] one'
            '2027-01-01 09:30:00 [Info] [Invoke-Package] two'
            'a line in another form'
            '2027-01-01 09:30:00 [Info] [Invoke-Package] three in C:\Users\jsample\x'
            '2027-01-01 09:30:01 [Error] [Invoke-Package] Failed for jsample'
            '2027-01-01 09:30:01 [Info] [Invoke-Package] after'
            '2027-01-01 09:30:01 [Info] [Invoke-Package] not any more')
        Invoke-Send | Should -Be 0
        $sent = @(Get-Collection)
        $sent.Count | Should -Be 1
        $sent[0].lines.Count | Should -Be 5
        $sent[0].lines[0] | Should -BeLike '*one'
        $sent[0].lines[3] | Should -BeLike '*Failed for (name)'
        $file = Get-ChildItem -LiteralPath $script:Share -Recurse -Filter 'Results.json'
        $text = Get-Content -LiteralPath $file.FullName -Raw
        $text | Should -Not -Match 'jsample|SAMPLE-PC'
        $file.Directory.Name | Should -Match '^\d{4}-\d\d-\d\d_\d{6}$'
    }

    It 'takes only the error number and the action from the log of Windows Installer' {
        $path = New-SampleRun -ExitCode 1603 -Line 'x'
        Set-Content -LiteralPath ($path -replace '\.json$', '-msi.log') -Encoding Unicode -Value @(
            'Property(C): LICENSEKEY = AAAA-BBBB', 'Action ended 9:30:00: Before. Return value 1.'
            'Error 1920. Service Sample failed to start.', 'Aktion beendet um 9:30:01: StartServices. Wert 3.'
            'Action ended 9:30:01: InstallFinalize. Return value 3.')
        $null = Invoke-Send
        $sent = Get-Collection
        $sent.installerError | Should -Be '1920'
        $sent.installerAction | Should -Be 'StartServices'
        ConvertTo-Json $sent | Should -Not -Match 'AAAA'
    }

    It 'sends nothing twice, and still says that the PC reports' {
        $null = New-SampleRun -Line 'x'
        Invoke-Send | Should -Be 0
        $seen = Join-Path $script:Share 'SAMPLE-PC-01/LastSeen.txt'
        Remove-Item -LiteralPath $seen
        Invoke-Send | Should -Be 0
        @(Get-Collection).Count | Should -Be 1
        (Get-Collection).PSObject.Properties.Name | Should -Not -Contain 'lines'
        Get-Content -LiteralPath $seen | Should -Match '^\d{4}-.*Z$'
    }

    It 'sends it the next time when the shared folder was away' {
        $null = New-SampleRun -Line 'x'
        $there = $script:Share
        $script:Share = Join-Path $script:Root 'away'
        { Invoke-Send } | Should -Throw "*can't be reached*"
        $script:Share = $there
        Invoke-Send | Should -Be 0
        @(Get-Collection).Count | Should -Be 1
    }

    It 'leaves a half collection behind when writing fails, and sends all of it again' {
        $null = New-SampleRun -Line 'x'
        Mock Rename-Item { throw 'The network is gone' }
        { Invoke-Send } | Should -Throw '*network is gone*'
        @(Get-SentList -Path (Join-Path $script:Logs 'Packager.ResultCollector/Sent.txt')).Count | Should -Be 0
        (Get-ChildItem -LiteralPath (Join-Path $script:Share 'SAMPLE-PC-01')).Name | Should -BeLike '*.part'
    }

    It 'leaves out a file with <Key> <Value>, and sends the others' -ForEach @(
        @{ Key = 'package'; Value = 'two words' }
        @{ Key = 'version'; Value = 'a\b' }
        @{ Key = 'action'; Value = 'Read' }
        @{ Key = 'exitCode'; Value = 'x' }
        @{ Key = 'windows'; Value = 'SAMPLE' }
        @{ Key = 'wrapper'; Value = '' }
    ) {
        $path = New-SampleRun -Name 'Sample.Bad' -Line 'x'
        $null = New-SampleRun -Line 'x'
        $data = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
        $data.$Key = $Value
        Set-Content -LiteralPath $path -Value (ConvertTo-Json $data)
        Invoke-Send | Should -Be 1
        (Get-Collection).package | Should -Be 'Sample.App'
        # It may still be written, so it gets another try for a day.
        Invoke-Send | Should -Be 1
        (Get-Item -LiteralPath $path).LastWriteTime = (Get-Date).AddDays(-2)
        Invoke-Send | Should -Be 1
        Invoke-Send | Should -Be 0
    }

    It 'reads no link' {
        # Get-Item has a parameter with the name Path, so the filter needs another one.
        $linked = New-SampleRun -ExitCode 5 -Line 'x'
        Mock Get-Item {
            [PSCustomObject]@{ PSIsContainer = $false; Length = 5; Attributes = [IO.FileAttributes]::ReparsePoint }
        } -ParameterFilter { $LiteralPath -eq $linked }
        Invoke-Send | Should -Be 1
        @(Get-Collection).Count | Should -Be 0
    }

    It 'leaves out what is older than the days' {
        $path = New-SampleRun -Line 'x'
        (Get-Item -LiteralPath $path).LastWriteTime = (Get-Date).AddDays(-31)
        Invoke-Send | Should -Be 0
        @(Get-Collection).Count | Should -Be 0
        Invoke-Send -Days 40 | Should -Be 0
        @(Get-Collection).Count | Should -Be 1
    }

    It 'sends at most so many at once, and the rest the next time' {
        $script:MostResults = 2
        1..3 | ForEach-Object { $null = New-SampleRun -Id "20270101_09300$_" -Line 'x' }
        Mock Get-Date { '2027-01-04_093000' } -ParameterFilter { $Format -eq 'yyyy-MM-dd_HHmmss' }
        $null = Invoke-Send
        @(Get-Collection).Count | Should -Be 2
        Mock Get-Date { '2027-01-05_093000' } -ParameterFilter { $Format -eq 'yyyy-MM-dd_HHmmss' }
        $null = Invoke-Send
        @(Get-Collection).Count | Should -Be 3
        $script:MostResults = 200
    }
}

Describe 'Get-RightArgument' {
    BeforeAll {
        . (Join-Path $PSScriptRoot '..\src\Plugins\Packager.LogCollector\Collector\Set-ResultFolderRight.ps1')
    }

    It 'lets a PC only make a folder, and not look around' {
        $arguments = Get-RightArgument -Path 'D:\x y' -Computers 'SAMPLE\PCs' -Readers 'SAMPLE\Team'
        $arguments[0..2] | Should -Be 'D:\x y', '/inheritance:r', '/grant:r'
        $pcs = $arguments | Where-Object { $_ -like 'SAMPLE\PCs:*' }
        # No OI or CI, so it is not inherited. RD would list the folder.
        $pcs | Should -Be 'SAMPLE\PCs:(X,RA,REA,RC,S,AD)'
        $arguments | Should -Contain '*S-1-3-0:(OI)(CI)(IO)M'
        $arguments | Should -Contain 'SAMPLE\Team:(OI)(CI)M'
    }
}

Describe 'The whole script' {
    It 'returns 2 and says why when the shared folder is missing, and keeps 50 logs' {
        $logs = Join-Path $script:Root 'whole'
        $own = New-Item -Path (Join-Path $logs 'Packager.ResultCollector') -ItemType Directory
        1..55 | ForEach-Object {
            $name = 'Packager.ResultCollector-HL-Send-20200101_0000{0:00}.log' -f $_
            $null = New-Item -Path (Join-Path $own.FullName $name) -ItemType File
        }
        $shell = (Get-Command -Name 'powershell.exe', 'pwsh' -ErrorAction SilentlyContinue)[0].Source
        $null = & $shell -NoProfile -File $script:Script -ResultFolder (Join-Path $script:Root 'none') -LogRoot $logs
        $LASTEXITCODE | Should -Be 2
        $left = @(Get-ChildItem -LiteralPath $own.FullName | Sort-Object -Property Name)
        $left.Count | Should -Be 50
        $text = Get-Content -LiteralPath $left[-1].FullName -Raw
        $text | Should -Match "\[Error\].*can't be reached"
        $text | Should -Match 'End: exit code 2'
    }
}
