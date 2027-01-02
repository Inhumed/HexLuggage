#Requires -Version 5.1
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0'; MaximumVersion = '5.99.99' }
<#
.SYNOPSIS
    Pester 5 tests for the script that runs a package as SYSTEM. No task is made.
#>

BeforeAll {
    . (Join-Path $PSScriptRoot '..\tools\Invoke-PackageAsSystem.ps1')
}

Describe 'Wait-ExitCode' {
    BeforeEach {
        $script:Path = Join-Path (Get-Item -Path 'TestDrive:\').FullName "$([guid]::NewGuid()).txt"
        $script:Now = [datetime]'2027-01-01 08:00'
        $script:Waited = 0
        $script:TaskResult = 267009
        Mock Get-Date { $script:Now }
        Mock Start-Sleep { $script:Now = $script:Now.AddSeconds($Seconds); $script:Waited += $Seconds }
        Mock Get-ScheduledTaskInfo { [PSCustomObject]@{ LastTaskResult = $script:TaskResult } }
        $script:Wait = @{ ResultPath = $script:Path; TaskName = 'Sample'; TimeoutMinutes = 2 }
    }

    It 'returns <Code>' -ForEach @(@{ Code = 0 }, @{ Code = 70024 }, @{ Code = -1 }) {
        Set-Content -LiteralPath $script:Path -Value $Code -Encoding ASCII
        Wait-ExitCode @script:Wait | Should -Be $Code
    }

    It 'never takes <Name> for success' -ForEach @(
        @{ Name = 'an empty file'; Text = '' }
        @{ Name = 'an empty line'; Text = "`r`n" }
        @{ Name = 'a message'; Text = 'Access is denied 0' }
    ) {
        Set-Content -LiteralPath $script:Path -Value $Text -Encoding ASCII -NoNewline
        { Wait-ExitCode @script:Wait } | Should -Throw '*gave no exit code*'
    }

    It 'tries again when another program has the file open' {
        Set-Content -LiteralPath $script:Path -Value '3010' -Encoding ASCII
        $script:Open = [System.IO.File]::Open($script:Path, 'Open', 'Read', 'None')
        Mock Start-Sleep { $script:Waited++; if ($script:Waited -eq 2) { $script:Open.Dispose() } }
        try { Wait-ExitCode @script:Wait | Should -Be 3010 } finally { $script:Open.Dispose() }
        $script:Waited | Should -Be 2
    }

    It 'stops when the task ended and there is no file' {
        $script:TaskResult = 1
        { Wait-ExitCode @script:Wait } | Should -Throw '*no exit code could be read*Its own result: 1'
        $script:Waited | Should -Be 30
    }

    It 'stops after the time limit' {
        { Wait-ExitCode @script:Wait } | Should -Throw '*still running after 2 minutes*'
        $script:Waited | Should -BeIn 120, 121
    }
}

Describe 'Get-StartCommand' {
    BeforeAll {
        function Invoke-StartCommand {
            # Runs the text that the task would get, in this process.
            param([string]$FilePath, [string]$Arguments, [string]$ResultPath)
            $encoded = (Get-StartCommand @PSBoundParameters) -replace '^.*-EncodedCommand '
            $text = [System.Text.Encoding]::Unicode.GetString([System.Convert]::FromBase64String($encoded))
            & ([scriptblock]::Create($text))
            Get-Content -LiteralPath $ResultPath -Raw
        }
        $script:Root = (Get-Item -Path 'TestDrive:\').FullName
    }

    It 'saves the reason when the program does not start' {
        $start = @{ FilePath = 'Z:\not there.exe'; Arguments = "it's"; ResultPath = Join-Path $script:Root "a 'b.txt" }
        Invoke-StartCommand @start | Should -Not -Match '^\s*-?\d*\s*$'
    }

    It 'saves the exit code' -Skip:($env:OS -ne 'Windows_NT') {
        $start = @{ FilePath = "$env:SystemRoot\System32\cmd.exe"; Arguments = '/c exit 7' }
        (Invoke-StartCommand @start -ResultPath (Join-Path $script:Root 'code.txt')).Trim() | Should -Be '7'
    }
}
