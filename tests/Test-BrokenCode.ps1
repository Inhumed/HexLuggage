#Requires -Version 5.1
<#
.SYNOPSIS
    Breaks a copy of the scripts on purpose, one place at a time, and lists every break that no test noticed.

.DESCRIPTION
    A test that passes with broken code proves nothing about that code. For each break this script runs the matching
    Pester tests in a process of their own. The places are found by reading the code:
      check off     the condition of an if becomes $false
      half a check  one side of an -and or -or is dropped
      shorter list  only the first entry of a list stays
    A break that nothing noticed is not always a gap: some checks give the same result either way. Look at each one.

    It works in a new folder under the temporary folder and removes that at the end. The scripts it was copied from
    are only read. But broken code can do things that the real code refuses, so run it only on a virtual machine that
    goes back to its snapshot afterwards. Needs Pester 5.7.1 or newer, an elevated window and a signed-in user.

    Exit codes: 0 the tests noticed every break, 1 some were not noticed, 2 it could not run.

.PARAMETER Name
    The scripts and modules to break. Wildcards work. The default is all that have tests.

.PARAMETER Function
    Only breaks in functions with these names. Wildcards work.

.PARAMETER MaximumBreaks
    Tries this many breaks, spread over all places. 0 tries every place, which can take hours.

.PARAMETER ReportPath
    A CSV file that gets a line for each break as soon as it was tried.

.PARAMETER List
    Only lists the places. Changes and runs nothing.

.PARAMETER ThrowawayMachine
    Confirms that this machine may be damaged.

.EXAMPLE
    .\Test-BrokenCode.ps1 -List | Group-Object Script

.EXAMPLE
    .\Test-BrokenCode.ps1 -MaximumBreaks 100 -ReportPath 'D:\Test\breaks.csv' -ThrowawayMachine

.EXAMPLE
    .\Test-BrokenCode.ps1 -Name 'Packaging.Detection' -ReportPath 'D:\Test\detection.csv' -ThrowawayMachine
#>
[CmdletBinding()]
param(
    [ValidateNotNullOrEmpty()][string[]]$Name = '*',
    [ValidateNotNullOrEmpty()][string[]]$Function = '*',
    [ValidateRange(0, 100000)][int]$MaximumBreaks = 0,
    [string]$ReportPath = '',
    [switch]$List,
    [switch]$ThrowawayMachine
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$InformationPreference = 'Continue'

function Test-Name {
    <#
    .SYNOPSIS
        Says whether a name fits one of the patterns.
    .PARAMETER Text
        The name.
    .PARAMETER Pattern
        The patterns, with wildcards.
    .EXAMPLE
        Test-Name -Text 'Invoke-Package' -Pattern 'Invoke-*', 'Packaging.*'
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param(
        [Parameter(Mandatory)][AllowEmptyString()][string]$Text,
        [Parameter(Mandatory)][string[]]$Pattern
    )

    foreach ($entry in $Pattern) { if ($Text -like $entry) { return $true } }
    return $false
}

function Get-TestedScript {
    <#
    .SYNOPSIS
        Returns each script that has tests, with its test files. The quickest test file comes first.
    .PARAMETER Root
        The folder that holds src and tests.
    .EXAMPLE
        Get-TestedScript -Root 'D:\Source'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Root)

    $source = Join-Path $Root 'src'
    $scripts = Get-ChildItem -LiteralPath $source -Recurse -File | Where-Object {
        $_.Extension -in '.ps1', '.psm1' -and $_.FullName -notmatch '[\\/](bin|obj)[\\/]'
    }
    foreach ($script in $scripts) {
        $tests = "$($script.BaseName).Tests.ps1"
        if ($script.Extension -eq '.psm1') {
            $tests = $tests, 'Packaging.Modules.Tests.ps1', 'Invoke-Package.Tests.ps1'
        }
        $found = @($tests | Where-Object { Test-Path -LiteralPath (Join-Path $Root "tests\$_") })
        if ($found.Count -eq 0) { continue }
        [PSCustomObject]@{
            Name = $script.BaseName; Path = $script.FullName.Substring($Root.Length).TrimStart('\', '/'); Tests = $found
        }
    }
}

function Get-Replacement {
    <#
    .SYNOPSIS
        Returns what one part of the code can be replaced with to break it. Most parts return nothing.
    .PARAMETER Part
        A part of the parsed script.
    .EXAMPLE
        Get-Replacement -Part $ast
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][System.Management.Automation.Language.Ast]$Part)

    if ($Part -is [System.Management.Automation.Language.IfStatementAst]) {
        foreach ($clause in $Part.Clauses) { @{ Kind = 'check off'; Place = $clause.Item1.Extent; Text = '$false' } }
    }
    if ($Part -is [System.Management.Automation.Language.BinaryExpressionAst] -and $Part.Operator -in 'And', 'Or') {
        foreach ($side in $Part.Left, $Part.Right) {
            @{ Kind = 'half a check'; Place = $Part.Extent; Text = $side.Extent.Text }
        }
    }
    if ($Part -is [System.Management.Automation.Language.ArrayLiteralAst]) {
        $others = @($Part.Elements | Where-Object {
                $_ -isnot [System.Management.Automation.Language.ConstantExpressionAst]
            })
        if ($Part.Elements.Count -gt 1 -and $others.Count -eq 0) {
            @{ Kind = 'shorter list'; Place = $Part.Extent; Text = $Part.Elements[0].Extent.Text }
        }
    }
}

function Get-CodeBreak {
    <#
    .SYNOPSIS
        Finds the places in one script that can be broken, from top to bottom.
    .PARAMETER Script
        What Get-TestedScript returned.
    .PARAMETER Root
        The folder that holds src and tests.
    .EXAMPLE
        Get-CodeBreak -Script $script -Root 'D:\Source'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][object]$Script, [Parameter(Mandatory)][string]$Root)

    $tokens = $null
    $parseErrors = $null
    $path = Join-Path $Root $Script.Path
    $code = [System.Management.Automation.Language.Parser]::ParseFile($path, [ref]$tokens, [ref]$parseErrors)
    $found = foreach ($part in $code.FindAll({ $true }, $true)) {
        $owner = $part
        while ($owner -and $owner -isnot [System.Management.Automation.Language.FunctionDefinitionAst]) {
            $owner = $owner.Parent
        }
        foreach ($new in Get-Replacement -Part $part) {
            [PSCustomObject]@{
                Script = $Script.Name; Line = $new.Place.StartLineNumber
                Function = $(if ($owner) { $owner.Name } else { '' }); Kind = $new.Kind
                Before = $new.Place.Text -replace '\s+', ' '; After = $new.Text -replace '\s+', ' '
                Path = $Script.Path; Start = $new.Place.StartOffset; End = $new.Place.EndOffset; Text = $new.Text
                Tests = $Script.Tests
            }
        }
    }
    $found | Sort-Object -Property Start, End, Kind
}

function Invoke-TestFile {
    <#
    .SYNOPSIS
        Runs one test file in a process of its own. Returns Passed, Failed or Time limit.
    .PARAMETER Path
        The test file.
    .PARAMETER TimeoutSeconds
        How long it may take. Broken code can wait for ever.
    .EXAMPLE
        Invoke-TestFile -Path 'D:\Copy\tests\Invoke-Package.Tests.ps1' -TimeoutSeconds 300
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][int]$TimeoutSeconds)

    # One failed test is enough to know that the break was noticed.
    $command = '$ProgressPreference = "SilentlyContinue"; Import-Module Pester -MinimumVersion 5.7.1; ' +
    '$options = New-PesterConfiguration; $options.Run.Path = $env:BROKEN_CODE_TEST; $options.Run.PassThru = $true; ' +
    '$options.Run.SkipRemainingOnFailure = "Run"; $options.Output.Verbosity = "None"; ' +
    'if ((Invoke-Pester -Configuration $options).Result -eq "Passed") { exit 10 }; exit 11'
    $start = New-Object -TypeName System.Diagnostics.ProcessStartInfo
    $start.FileName = (Get-Process -Id $PID).Path
    $start.Arguments = '-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand ' +
    [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.EnvironmentVariables['BROKEN_CODE_TEST'] = $Path
    $process = [System.Diagnostics.Process]::Start($start)
    try {
        # Both have to be read, or a process that writes a lot waits for ever.
        $null = $process.StandardOutput.ReadToEndAsync()
        $null = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
            $process.Kill()
            return 'Time limit'
        }
        if ($process.ExitCode -eq 10) { return 'Passed' }
        return 'Failed'
    } finally {
        $process.Dispose()
    }
}

function Test-CodeBreak {
    <#
    .SYNOPSIS
        Breaks one place in the copy, runs the tests, and repairs the place again. Returns the test that noticed it.
    .PARAMETER Break
        What Get-CodeBreak returned.
    .PARAMETER Copy
        The folder with the copy of src and tests.
    .PARAMETER TimeLimit
        How many seconds each test file may take, by its name.
    .EXAMPLE
        Test-CodeBreak -Break $break -Copy $copy -TimeLimit $limits
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)][object]$Break,
        [Parameter(Mandatory)][string]$Copy,
        [Parameter(Mandatory)][hashtable]$TimeLimit
    )

    $file = Join-Path $Copy $Break.Path
    $whole = [IO.File]::ReadAllBytes($file)
    # The parser doesn't count the mark at the start of the file, and neither does this.
    $text = [IO.File]::ReadAllText($file)
    # The brackets keep the rest of the line together.
    $new = if ($Break.Kind -eq 'half a check') { "($($Break.Text))" } else { $Break.Text }
    try {
        [IO.File]::WriteAllText($file, $text.Substring(0, $Break.Start) + $new + $text.Substring($Break.End))
        foreach ($test in $Break.Tests) {
            $path = Join-Path $Copy "tests\$test"
            if ((Invoke-TestFile -Path $path -TimeoutSeconds $TimeLimit[$test]) -ne 'Passed') { return $test }
        }
        return ''
    } finally {
        [IO.File]::WriteAllBytes($file, $whole)
    }
}

function Measure-Test {
    <#
    .SYNOPSIS
        Runs each test file with the code as it is, and returns how many seconds it may take later.
    .PARAMETER Copy
        The folder with the copy of src and tests.
    .PARAMETER Test
        The names of the test files.
    .EXAMPLE
        Measure-Test -Copy $copy -Test 'Invoke-Package.Tests.ps1'
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][string]$Copy, [Parameter(Mandatory)][string[]]$Test)

    $limits = @{}
    foreach ($name in $Test) {
        $started = Get-Date
        $result = Invoke-TestFile -Path (Join-Path $Copy "tests\$name") -TimeoutSeconds 1800
        if ($result -ne 'Passed') { throw "$name must pass with the code as it is, and it says: $result" }
        $seconds = ((Get-Date) - $started).TotalSeconds
        $limits[$name] = [int][math]::Max(60, $seconds * 4)
        Write-Information ('{0} passes in {1:0} seconds with the code as it is.' -f $name, $seconds)
    }
    $limits
}

$copy = ''
try {
    $root = Split-Path -Path $PSScriptRoot -Parent
    $scripts = Get-TestedScript -Root $root | Where-Object { Test-Name -Text $_.Name -Pattern $Name }
    $breaks = @($scripts | ForEach-Object { Get-CodeBreak -Script $_ -Root $root } |
            Where-Object { Test-Name -Text $_.Function -Pattern $Function })
    if ($breaks.Count -eq 0) { throw 'There is nothing to break with this name.' }
    if ($MaximumBreaks -gt 0 -and $breaks.Count -gt $MaximumBreaks) {
        $all = $breaks
        $breaks = @(0..($MaximumBreaks - 1) | ForEach-Object {
                $all[[int][math]::Floor($_ * $all.Count / $MaximumBreaks)]
            })
    }
    $columns = 'Script', 'Line', 'Function', 'Kind', 'Before', 'After'
    if ($List) {
        $breaks | Select-Object -Property $columns
        exit 0
    }
    if (-not $ThrowawayMachine) { throw 'Broken code can damage a PC. Run it only on a throwaway machine.' }

    $copy = Join-Path ([IO.Path]::GetTempPath()) ('broken-code-' + [guid]::NewGuid().ToString('N'))
    $null = New-Item -Path $copy -ItemType Directory
    # Some tests use these too.
    'src', 'tests', 'tools', 'samples' | ForEach-Object { Join-Path $root $_ } |
        Where-Object { Test-Path -LiteralPath $_ } |
        ForEach-Object { Copy-Item -LiteralPath $_ -Destination $copy -Recurse }
    $limits = Measure-Test -Copy $copy -Test @($breaks | ForEach-Object { $_.Tests } | Select-Object -Unique)

    $missed = @(for ($index = 0; $index -lt $breaks.Count; $index++) {
            $break = $breaks[$index]
            $noticedBy = Test-CodeBreak -Break $break -Copy $copy -TimeLimit $limits
            $line = $break | Select-Object -Property ($columns + @{ Name = 'NoticedBy'; Expression = { $noticedBy } })
            if ($ReportPath) { $line | Export-Csv -LiteralPath $ReportPath -Append -NoTypeInformation -Encoding UTF8 }
            $state = if ($noticedBy) { 'noticed' } else { "NOT NOTICED: $($break.Before) => $($break.After)" }
            $place = "$($break.Script), line $($break.Line), $($break.Kind)"
            Write-Information "$($index + 1) of $($breaks.Count): $place, $state"
            if (-not $noticedBy) { $line }
        })
    Write-Information "$($breaks.Count) breaks, $($breaks.Count - $missed.Count) noticed, $($missed.Count) not noticed."
    $missed | Select-Object -Property $columns
    exit [int]($missed.Count -gt 0)
} catch {
    Write-Warning "It could not run: $($_.Exception.Message)"
    exit 2
} finally {
    if ($copy -and (Test-Path -LiteralPath $copy)) { Remove-Item -LiteralPath $copy -Recurse -Force }
}
