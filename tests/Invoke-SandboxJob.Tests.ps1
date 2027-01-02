#Requires -Version 5.1
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0'; MaximumVersion = '5.99.99' }
<#
.SYNOPSIS
    Tests the script that runs inside Windows Sandbox. Nothing is installed here: the package and the installer are
    mocked.
#>
BeforeAll {
    Set-StrictMode -Version Latest
    $script:Script = Join-Path $PSScriptRoot '..\src\Sandbox\Invoke-SandboxJob.ps1'
    $script:Results = Join-Path $TestDrive 'Result'
    $script:Files = Join-Path $TestDrive 'Input'
    $null = New-Item -Path $script:Results, $script:Files -ItemType Directory
    $script:Prepared = Join-Path $TestDrive 'Prepared'
    $folders = @{ InputFolder = $script:Files; ResultFolder = $script:Results; FilesFolder = $script:Prepared }
    . $script:Script -JobFolder $TestDrive @folders
    $script:InstallRoot = Join-Path $TestDrive 'Install'
}

Describe 'Invoke-SandboxJob.ps1' {
    It 'refuses to run on a real PC' {
        Mock -CommandName Stop-Computer
        & $script:Script -JobFolder $TestDrive -ResultFolder $script:Results 2> $null
        $LASTEXITCODE | Should -Be 2
        Join-Path $script:Results 'Result.json' | Should -Not -Exist
    }

    It 'finds its own folder when Windows Sandbox starts it' {
        # Started as in Packager.wsb. There is no Job.json, so it only says where it looked, and runs nothing.
        $folder = Join-Path $TestDrive 'Job'
        $results = Join-Path $TestDrive 'Started'
        $null = New-Item -Path $folder, $results -ItemType Directory
        Copy-Item -LiteralPath $script:Script -Destination $folder
        $user = $env:USERNAME
        try {
            $env:USERNAME = 'WDAGUtilityAccount'
            $file = Join-Path $folder 'Invoke-SandboxJob.ps1'
            & (Get-Process -Id $PID).Path -NoProfile -ExecutionPolicy Bypass -File $file -ResultFolder $results
        } finally {
            $env:USERNAME = $user
        }
        $LASTEXITCODE | Should -Be 2
        $result = Get-Content -LiteralPath (Join-Path $results 'Result.json') -Raw | ConvertFrom-Json
        $result.error | Should -BeLike '*Job*Job.json*'
    }
}

Describe 'Test-Package' {
    BeforeEach {
        Set-Content -LiteralPath (Join-Path $script:Files 'Package.json') -Value '{}' -Encoding ASCII
        $script:Codes = @{}
        Mock -CommandName Get-InstalledApp
        Mock -CommandName Invoke-PackageRun -MockWith {
            $code = if ($script:Codes.ContainsKey($Title)) { $script:Codes[$Title] } else { $Expected[0] }
            [PSCustomObject]@{ title = $Title; exitCode = $code; passed = $code -in $Expected }
        }
        $script:Job = [PSCustomObject]@{ type = 'Applications'; name = 'Sample.App'; actions = 'Install', 'Uninstall' }
    }

    It 'installs, detects and removes the app from the folder that BMC uses' {
        $result = Test-Package -Job $script:Job
        $result.steps.title | Should -Be @('Not there before the test', 'Dry run changes nothing', 'Install',
            'Detected after the install', 'Uninstall', 'Gone after the uninstall')
        $result.steps.passed | Should -Not -Contain $false
        Join-Path $script:InstallRoot 'Applications\Sample.App\Package.json' | Should -Exist
    }

    It 'repairs only when the package can' {
        $script:Job.actions = 'Install', 'Uninstall', 'Repair'
        (Test-Package -Job $script:Job).steps.title | Should -Contain 'Repair'
    }

    It 'goes on after exit code <Code>, which also means that it worked' -ForEach @(
        @{ Code = 1641 }, @{ Code = 1707 }, @{ Code = 3010 }
    ) {
        $script:Job.actions = 'Install', 'Uninstall', 'Repair'
        'Install', 'Repair', 'Uninstall' | ForEach-Object { $script:Codes[$_] = $Code }
        $steps = (Test-Package -Job $script:Job).steps
        ($steps | Where-Object { $_.exitCode -eq $Code }).title | Should -Be 'Install', 'Repair', 'Uninstall'
        $steps.passed | Should -Not -Contain $false
        $steps[-1].title | Should -Be 'Gone after the uninstall'
    }

    It 'stops after an install that failed' {
        $script:Codes['Install'] = 1603
        $result = Test-Package -Job $script:Job
        $result.steps[-1].title | Should -Be 'Install'
        $result.steps[-1].passed | Should -BeFalse
    }

    It 'names only the apps that are new' {
        $script:Calls = 0
        Mock -CommandName Get-InstalledApp -MockWith {
            $script:Calls++
            [PSCustomObject]@{ key = 'old'; name = 'Old'; version = '1'; publisher = '' }
            if ($script:Calls -gt 1) { [PSCustomObject]@{ key = 'new'; name = 'New'; version = '2'; publisher = '' } }
        }
        (Test-Package -Job $script:Job).apps.name | Should -Be 'New'
    }
}

Describe 'Test-Package, the logs' {
    It 'hands over the logs of the package' {
        Mock -CommandName Get-InstalledApp
        Mock -CommandName Invoke-PackageRun -MockWith {
            [PSCustomObject]@{ title = $Title; exitCode = $Expected[0]; passed = $true }
        }
        $logs = Join-Path $script:InstallRoot 'Logs/Sample.App'
        $null = New-Item -Path $logs -ItemType Directory -Force
        Set-Content -LiteralPath (Join-Path $logs 'a.log') -Value 'x'
        $null = Test-Package -Job ([PSCustomObject]@{ type = 'Applications'; name = 'Sample.App'; actions = 'Install' })
        @(Get-ChildItem -LiteralPath (Join-Path $script:Results 'Logs') -Recurse -Filter 'a.log').Count | Should -Be 1
    }
}

Describe 'Invoke-PackageRun' {
    BeforeEach {
        Mock -CommandName Start-Process -MockWith { [PSCustomObject]@{ ExitCode = 3010 } }
        $script:Run = @{ Title = 'Install'; Folder = 'Sample App'; Action = 'Install' }
    }

    It 'makes changes only when it is told to' {
        $null = Invoke-PackageRun @script:Run -Expected 0
        Should -Invoke Start-Process -Times 1 -Exactly -ParameterFilter { $ArgumentList -notcontains '-Execute' }
        $null = Invoke-PackageRun @script:Run -Expected 0 -Execute
        Should -Invoke Start-Process -Times 1 -Exactly -ParameterFilter { $ArgumentList -contains '-Execute' }
    }

    It 'passes with any of the expected codes, and fails with another one' {
        (Invoke-PackageRun @script:Run -Expected 0, 3010).passed | Should -BeTrue
        (Invoke-PackageRun @script:Run -Expected 0, 1641).passed | Should -BeFalse
    }
}

Describe 'Get-InstalledApp' {
    It 'lists what Windows lists, from all three places' {
        Mock -CommandName Test-Path -MockWith { $true }
        Mock -CommandName Get-ChildItem -MockWith {
            foreach ($values in @{ DisplayName = 'Sample'; DisplayVersion = '1.0'; Publisher = 'Sample Inc.' },
                @{ DisplayVersion = '1.0' }, @{ DisplayName = 'Hidden part'; SystemComponent = 1 }) {
                $key = [PSCustomObject]@{ PSChildName = 'a'; Values = $values }
                $getValue = { param($Name) $this.Values[$Name] }
                $key | Add-Member -MemberType ScriptMethod -Name GetValue -Value $getValue -PassThru
            }
        }
        $apps = @(Get-InstalledApp)
        $apps.name | Should -Be 'Sample', 'Sample', 'Sample'
        $apps[0].version | Should -Be '1.0'
        $apps[0].publisher | Should -Be 'Sample Inc.'
        $apps.key | Should -Contain 'HKLM:\SOFTWARE\WOW6432Node\a'
        $apps.key | Should -Contain 'HKCU:\SOFTWARE\a'
    }

    It 'passes over a place that is not there' {
        Mock -CommandName Test-Path -MockWith { $false }
        Mock -CommandName Get-ChildItem -MockWith { throw 'It is not there' }
        Get-InstalledApp | Should -BeNullOrEmpty
    }
}

Describe 'Get-ProcessTree' {
    BeforeAll {
        # Outside Windows there is no such command, and the mock needs one to stand in for.
        if (-not (Get-Command -Name Get-CimInstance -ErrorAction Ignore)) {
            Set-Item -Path 'function:Get-CimInstance' -Value { param($ClassName, $Property) "$ClassName $Property" }
        }
    }

    It 'finds what a process started, and what that started, but nothing else' {
        Mock -CommandName Get-CimInstance -MockWith {
            # The last two name each other, as can happen when Windows uses a number again.
            foreach ($pair in @(20, 10), @(30, 20), @(40, 1), @(50, 60), @(60, 50), @(10, 30)) {
                [PSCustomObject]@{ ProcessId = $pair[0]; ParentProcessId = $pair[1] }
            }
        }
        Get-ProcessTree -Id 10 | Should -Be 10, 20, 30
        Get-ProcessTree -Id 50 | Should -Be 50, 60
    }
}

Describe 'Test-HelpText' {
    It 'sees arguments in "<Text>"' -ForEach @(
        @{ Text = '/S  installs without a window' }, @{ Text = "Usage: setup [--quiet] [--norestart]" }
        @{ Text = "Options:`r`n  -q  no window" }
    ) {
        Test-HelpText -Text $Text | Should -BeTrue
    }

    It 'sees none in "<Text>"' -ForEach @(
        @{ Text = '' }, @{ Text = 'Welcome to the setup of Sample App - Click Next' }, @{ Text = '12/31/2026' }
        @{ Text = 'See https://example.com/help' }, @{ Text = 'Extract to /usr/bin or C:/Temp' }
    ) {
        Test-HelpText -Text $Text | Should -BeFalse
    }
}

Describe 'Find-InstallerHelp' {
    BeforeEach {
        Set-Content -LiteralPath (Join-Path $script:Files 'setup.exe') -Value 'x' -Encoding ASCII
        Remove-Item -LiteralPath (Join-Path $script:InstallRoot 'Help') -Recurse -ErrorAction SilentlyContinue
    }

    It 'stops at the first answer' {
        Mock -CommandName Read-InstallerHelp -MockWith {
            [PSCustomObject]@{ argument = $Argument; text = 't'; exitCode = 0; isHelp = $Argument -eq '/help' }
        }
        $result = Find-InstallerHelp -Job ([PSCustomObject]@{ installer = 'setup.exe' })
        $result.tries.argument | Should -Be @('/?', '/help')
    }
}

Describe 'Save-Download' {
    BeforeEach {
        Set-Content -LiteralPath (Join-Path $script:Files 'get.exe') -Value 'x' -Encoding ASCII
        $script:DownloadFolder = Join-Path $TestDrive 'Download'
        Remove-Item -LiteralPath $script:DownloadFolder -Recurse -ErrorAction SilentlyContinue
        $script:ExitCode = 0
        $script:Name = 'catalog.json'
        Mock -CommandName Copy-DownloadedFile
        Mock -CommandName Start-Process -MockWith {
            if ($script:Name) { Set-Content -LiteralPath (Join-Path $script:DownloadFolder $script:Name) -Value 'x' }
            [PSCustomObject]@{ ExitCode = $script:ExitCode }
        }
        $script:Job = [PSCustomObject]@{
            installer = 'get.exe'; arguments = '--layout {folder} --quiet'; isInFiles = $false
        }
    }

    It 'starts a copy with the arguments, and hands over what it downloaded' {
        (Save-Download -Job $script:Job).error | Should -Be ''
        $wanted = "--layout $script:DownloadFolder --quiet"
        $program = Join-Path (Join-Path $script:InstallRoot 'Download') 'get.exe'
        Should -Invoke -CommandName Start-Process -Times 1 -Exactly -ParameterFilter {
            "$ArgumentList" -eq $wanted -and $FilePath -eq $program -and $Wait
        }
        Should -Invoke -CommandName Copy-DownloadedFile -Times 1 -Exactly
    }

    It 'starts a program beside the files that it needs' {
        $script:Job.isInFiles = $true
        $null = New-Item -Path $script:Prepared -ItemType Directory -Force
        'Install.xml', 'get.exe' | ForEach-Object { Set-Content -LiteralPath (Join-Path $script:Prepared $_) -Value 'x' }
        (Save-Download -Job $script:Job).error | Should -Be ''
        Join-Path $script:DownloadFolder 'Install.xml' | Should -Exist
        Should -Invoke -CommandName Start-Process -Times 1 -Exactly -ParameterFilter {
            $FilePath -eq (Join-Path $script:DownloadFolder 'get.exe') -and $WorkingDirectory -eq $script:DownloadFolder
        }
        Remove-Item -LiteralPath $script:DownloadFolder -Recurse
        $script:Name = ''
        (Save-Download -Job $script:Job).error | Should -BeLike '*downloaded nothing*'
    }

    It 'hands over nothing when the program failed' {
        $script:ExitCode = 5003
        (Save-Download -Job $script:Job).error | Should -BeLike '*returned 5003*'
        Should -Invoke -CommandName Copy-DownloadedFile -Times 0
    }

    It 'notices that nothing was downloaded' {
        $script:Name = ''
        (Save-Download -Job $script:Job).error | Should -BeLike '*downloaded nothing*'
    }
}

Describe 'Invoke-JobProgram' {
    BeforeEach {
        $folder = Join-Path $TestDrive 'Program'
        $null = New-Item -Path $folder -ItemType Directory -Force
        'Look.exe', 'Look.exe.config' | ForEach-Object { Set-Content -LiteralPath (Join-Path $folder $_) -Value 'x' }
        $script:ProgramFolder = Join-Path $TestDrive 'Copied'
        $script:ExitCode = 0
        Mock -CommandName Start-Process -MockWith {
            Set-Content -LiteralPath $RedirectStandardError -Value 'Error: no disk'
            $process = [PSCustomObject]@{ ExitCode = $script:ExitCode; Handle = 1 }
            $process | Add-Member -MemberType ScriptMethod -Name WaitForExit -Value { } -PassThru
        }
        $script:Job = [PSCustomObject]@{ program = 'Look.exe' }
    }

    It 'starts a copy that SYSTEM can start too, and tells it the folders' {
        (Invoke-JobProgram -Job $script:Job).error | Should -Be ''
        Join-Path $script:ProgramFolder 'Look.exe.config' | Should -Exist
        $wanted = "`"$(Join-Path $TestDrive 'Job.json')`" `"$script:Files`" `"$script:Results`""
        Should -Invoke -CommandName Start-Process -Times 1 -Exactly -ParameterFilter {
            $FilePath -eq (Join-Path $script:ProgramFolder 'Look.exe') -and -not $Wait -and
            "$ArgumentList" -eq $wanted
        }
    }

    It 'says why the program stopped' {
        $script:ExitCode = 2
        (Invoke-JobProgram -Job $script:Job).error | Should -BeLike 'Look.exe stopped*exit code 2. Error: no disk'
    }
}

Describe 'Copy-DownloadedFile' {
    It 'takes robocopy code <Code> as <Meaning>' -ForEach @(
        @{ Code = 1; Meaning = 'copied' }, @{ Code = 3; Meaning = 'copied' }, @{ Code = 8; Meaning = 'failed' }
    ) {
        # A mock can't set the exit code of a program, so this function stands in for it.
        Set-Item -Path 'function:robocopy.exe' -Value { $global:LASTEXITCODE = $script:RobocopyCode }
        $script:RobocopyCode = $Code
        try {
            if ($Meaning -eq 'failed') { { Copy-DownloadedFile } | Should -Throw '*returned 8*' }
            else { { Copy-DownloadedFile } | Should -Not -Throw }
        } finally {
            Remove-Item -Path 'function:robocopy.exe'
        }
    }
}

Describe 'Write-Result' {
    It 'writes what the tool reads' {
        Write-Result -Result @{ error = ''; steps = @([PSCustomObject]@{ title = 'Install'; exitCode = 0 }) }
        $written = Get-Content -LiteralPath (Join-Path $script:Results 'Result.json') -Raw | ConvertFrom-Json
        $written.steps[0].title | Should -Be 'Install'
        Join-Path $script:Results 'Result.json.new' | Should -Not -Exist
    }
}
