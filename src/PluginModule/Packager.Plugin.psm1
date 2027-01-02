#Requires -Version 5.1
<#
    What every plugin that is a script needs: reading the question, answering, writing to the log, describing an error
    and writing a file that is either complete or not there. docs\plugin-standard.md has the rules behind it.
    The build puts a copy in the folder of each plugin, because a plugin may only use files of its own.
#>

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# A file has this ending until it is complete.
$script:Unfinished = '.packager-unfinished'

function Write-PluginAnswer {
    <#
    .SYNOPSIS
        Gives the tool one answer, as one line of JSON.
    .PARAMETER Answer
        The answer, with its type.
    .EXAMPLE
        Write-PluginAnswer -Answer @{ type = 'progress'; text = 'Writing the report' }
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][Collections.IDictionary]$Answer)

    [Console]::Out.WriteLine(($Answer | ConvertTo-Json -Compress -Depth 8))
}

function Write-PluginLog {
    <#
    .SYNOPSIS
        Writes a line to the log of the tool.
    .DESCRIPTION
        Write one for each change outside the tool, right after it happened, and for what was skipped and why. Never
        write passwords, tokens, or what files and answers hold. The tool also hides what looks like a secret.
    .PARAMETER Text
        The line.
    .PARAMETER Level
        Info, Warning or Error.
    .EXAMPLE
        Write-PluginLog -Text 'Wrote a report with 12 rows'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][AllowEmptyString()][string]$Text,
        [ValidateSet('Info', 'Warning', 'Error')][string]$Level = 'Info'
    )

    $line = $Text -replace '\s*[\r\n]+\s*', ' | '
    if ($Level -ne 'Info') { $line = "${Level}: $line" }
    [Console]::Error.WriteLine($line)
}

function Get-ErrorText {
    <#
    .SYNOPSIS
        Says in one line what went wrong, with the code that Windows gave.
    .PARAMETER ErrorRecord
        What was caught.
    .EXAMPLE
        try { Get-Item -Path $path } catch { Get-ErrorText -ErrorRecord $_ }
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][Management.Automation.ErrorRecord]$ErrorRecord)

    $cause = $ErrorRecord.Exception.GetBaseException()
    $text = $cause.Message.Trim()
    # These only say "an exception of .NET", so they help nobody: 0x8013....
    $isWindowsCode = ($cause.HResult -band 0xFFFF0000) -ne 0x80130000 -and $cause.HResult -lt 0
    if ($isWindowsCode) { $text += ' (code 0x{0:X8})' -f $cause.HResult }
    $text
}

function Write-PluginFile {
    <#
    .SYNOPSIS
        Writes a new text file that gets its name only when it is complete, and checks it.
    .DESCRIPTION
        Somebody can stop a plugin at any moment. What is unfinished then has an ending of its own, and the next file in
        that folder removes it after an hour. It never replaces a file.
    .PARAMETER Path
        The new file.
    .PARAMETER Line
        Its lines.
    .EXAMPLE
        Write-PluginFile -Path $path -Line ($rows | ConvertTo-Csv -NoTypeInformation)
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][AllowEmptyString()][string[]]$Line)

    $folder = [IO.Path]::GetDirectoryName($Path)
    Get-ChildItem -LiteralPath $folder -Filter "*$script:Unfinished" -File |
        Where-Object { $_.LastWriteTime -lt (Get-Date).AddHours(-1) } |
        Remove-Item -ErrorAction SilentlyContinue
    $unfinished = $Path + $script:Unfinished
    try {
        # With a byte order mark, because Excel needs it to read letters such as e with an accent.
        $text = ($Line -join "`r`n") + "`r`n"
        [IO.File]::WriteAllText($unfinished, $text, (New-Object -TypeName Text.UTF8Encoding -ArgumentList $true))
        if ([IO.File]::ReadAllText($unfinished) -cne $text) { throw 'The file is not complete.' }
        [IO.File]::Move($unfinished, $Path)
    } finally {
        # After a move it isn't there any more.
        if ([IO.File]::Exists($unfinished)) { [IO.File]::Delete($unfinished) }
    }
}

function ConvertTo-SafeCell {
    <#
    .SYNOPSIS
        Keeps Excel from running a text as a formula.
    .DESCRIPTION
        Names and notes come from installers and from colleagues. Excel runs a cell that starts with one of these
        signs, also in a CSV file.
    .PARAMETER Text
        The text of the cell.
    .EXAMPLE
        ConvertTo-SafeCell -Text '=1+1'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([AllowEmptyString()][AllowNull()][string]$Text)

    # Starts with = + - @, a tab or a line break.
    if ($Text -match '^[=+\-@\t\r\n]') { return "'$Text" }
    $Text
}

function Invoke-PluginStep {
    <#
    .SYNOPSIS
        Reads the question, lets the plugin answer it, and returns the exit code.
    .DESCRIPTION
        An error that nothing else handled becomes an answer with a next step, and its details go to the log.
    .PARAMETER Step
        Gets the question and returns the last answer.
    .PARAMETER ErrorHeading
        What didn't happen, such as "The report was not made".
    .PARAMETER ErrorNext
        What to do then.
    .EXAMPLE
        exit (Invoke-PluginStep -Step ${function:Get-Answer} -ErrorHeading 'It failed' -ErrorNext 'Try again.')
    #>
    [CmdletBinding()]
    [OutputType([int])]
    param(
        [Parameter(Mandatory)][scriptblock]$Step,
        [Parameter(Mandatory)][string]$ErrorHeading,
        [Parameter(Mandatory)][string]$ErrorNext
    )

    $couldNotAnswer = 2
    # The tool reads UTF-8. The console would otherwise use an older code page and lose letters.
    [Console]::OutputEncoding = New-Object -TypeName System.Text.UTF8Encoding -ArgumentList $false
    try {
        $question = [Console]::In.ReadToEnd() | ConvertFrom-Json
        if ($question.protocol -ne 1) { throw 'The tool asked in a way that this plugin does not know.' }
    } catch {
        Write-PluginLog -Level Error -Text "The question could not be read. $(Get-ErrorText -ErrorRecord $_)"
        return $couldNotAnswer
    }
    try {
        $answer = & $Step $question
        if ($answer -isnot [Collections.IDictionary]) { throw 'The plugin made no answer, or more than one.' }
    } catch {
        $text = Get-ErrorText -ErrorRecord $_
        Write-PluginLog -Level Error -Text "$text At: $($_.ScriptStackTrace)"
        $answer = @{ type = 'done'; result = 'error'; heading = $ErrorHeading; text = $text; next = $ErrorNext }
    }
    Write-PluginAnswer -Answer $answer
    0
}

Export-ModuleMember -Function Write-PluginAnswer, Write-PluginLog, Get-ErrorText, Write-PluginFile, ConvertTo-SafeCell,
Invoke-PluginStep
