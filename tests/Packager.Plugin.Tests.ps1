#Requires -Version 5.1
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0' }

BeforeAll {
    Import-Module -Name (Join-Path $PSScriptRoot '..\src\PluginModule\Packager.Plugin.psm1') -Force
    Import-Module -Name (Join-Path $PSScriptRoot 'Plugin.Helpers.psm1') -Force
    $script:Module = Join-Path $PSScriptRoot '..\src\PluginModule\Packager.Plugin.psm1'

    function Write-SampleStep {
        param([string]$Body)
        $path = Join-Path $TestDrive "$([guid]::NewGuid()).ps1"
        $line = "exit (Invoke-PluginStep -ErrorHeading 'It was not done' -ErrorNext 'Try again.' -Step { $Body })"
        Set-Content -LiteralPath $path -Value "Import-Module '$script:Module'", $line
        $path
    }
}

AfterAll { Remove-Module -Name Packager.Plugin, Plugin.Helpers }

Describe 'Write-PluginFile' {
    BeforeEach {
        $script:Folder = Join-Path $TestDrive ([guid]::NewGuid())
        $null = New-Item -Path $script:Folder -ItemType Directory
        $script:File = Join-Path $script:Folder 'Sample.csv'
    }

    It 'writes every line, also letters that need more than one byte' {
        $text = 'caf' + [char]0xE9
        Write-PluginFile -Path $script:File -Line $text, "two`nlines", ''
        $bytes = [IO.File]::ReadAllBytes($script:File)
        $bytes[0..2] | Should -Be @(0xEF, 0xBB, 0xBF) -Because 'Excel needs the mark'
        [IO.File]::ReadAllText($script:File) | Should -BeExactly "$text`r`ntwo`nlines`r`n`r`n"
        @(Get-ChildItem -LiteralPath $script:Folder).Count | Should -Be 1
    }

    It 'never replaces a file, and leaves nothing unfinished then' {
        Set-Content -LiteralPath $script:File -Value 'old'
        { Write-PluginFile -Path $script:File -Line 'new' } | Should -Throw
        Get-Content -LiteralPath $script:File | Should -Be 'old'
        @(Get-ChildItem -LiteralPath $script:Folder).Count | Should -Be 1
    }

    It 'removes what a stopped run left behind, but not what another one may still write' {
        $old = Join-Path $script:Folder 'Old.csv.packager-unfinished'
        $new = Join-Path $script:Folder 'New.csv.packager-unfinished'
        Set-Content -LiteralPath $old, $new -Value 'half'
        (Get-Item -LiteralPath $old).LastWriteTime = (Get-Date).AddHours(-2)
        Write-PluginFile -Path $script:File -Line 'x'
        Test-Path -LiteralPath $old | Should -BeFalse
        Test-Path -LiteralPath $new | Should -BeTrue
    }
}

Describe 'Get-ErrorText' {
    It 'gives the code of Windows, and none that .NET made up' {
        $denied = New-Object -TypeName UnauthorizedAccessException -ArgumentList 'Access is denied.'
        $text = try { throw $denied } catch { Get-ErrorText -ErrorRecord $_ }
        $text | Should -Be 'Access is denied. (code 0x80070005)'
        $own = try { throw 'Only this' } catch { Get-ErrorText -ErrorRecord $_ }
        $own | Should -Be 'Only this'
    }
}

Describe 'ConvertTo-SafeCell' {
    It 'puts a quote before <_>' -ForEach '=1+1', '+1', '-1', '@SUM(A1)' {
        ConvertTo-SafeCell -Text $_ | Should -Be "'$_"
    }

    It 'leaves other text as it is' { ConvertTo-SafeCell -Text 'a=b' | Should -Be 'a=b' }
}

Describe 'Invoke-PluginStep' {
    It 'gives the answer and ends with 0' {
        $script = Write-SampleStep -Body 'param($q) Write-PluginLog "Did it"; @{ type = "done"; heading = $q.action }'
        $run = Invoke-PluginScript -Path $script -Question @{ protocol = 1; action = ('caf' + [char]0xE9) }
        $run.Answers.Count | Should -Be 1
        $run.Answers[0].heading | Should -Be ('caf' + [char]0xE9)
        $run.Log.Trim() | Should -Be 'Did it'
        $run.ExitCode | Should -Be 0
    }

    It 'turns an error into an answer with a next step, and writes where it was to the log' {
        $step = Write-SampleStep -Body 'throw "Broken`non purpose"'
        $run = Invoke-PluginScript -Path $step -Question @{ protocol = 1 }
        $run.Answers[0].result | Should -Be 'error'
        $run.Answers[0].heading | Should -Be 'It was not done'
        $run.Answers[0].text | Should -Match 'Broken'
        $run.Answers[0].next | Should -Be 'Try again.'
        $run.Log.Trim() | Should -Match '^Error: Broken \| on purpose At: '
        $run.ExitCode | Should -Be 0 -Because 'the tool reads the answer'
    }

    It 'says so when the plugin makes <Name>' -ForEach @(
        @{ Name = 'no answer'; Body = '$null' }
        @{ Name = 'text beside its answer'; Body = '"leak"; @{ type = "done"; heading = "x" }' }
    ) {
        $run = Invoke-PluginScript -Path (Write-SampleStep -Body $Body) -Question @{ protocol = 1 }
        $run.Answers.Count | Should -Be 1
        $run.Answers[0].text | Should -Match 'no answer, or more than one'
    }

    It 'ends with 2 when it gets <Name>' -ForEach @(
        @{ Name = 'no question'; Question = 'this is not JSON' }
        @{ Name = 'a newer protocol'; Question = '{"protocol":2}' }
    ) {
        $run = Invoke-PluginScript -Path (Write-SampleStep -Body '@{}') -Question $Question
        $run.Answers | Should -BeNullOrEmpty
        $run.Log | Should -Match '^Error: The question could not be read'
        $run.ExitCode | Should -Be 2
    }
}
