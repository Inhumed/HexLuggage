#Requires -Version 5.1
<#
.SYNOPSIS
    Asks winget's public list for apps, for the plugin Version check.

.DESCRIPTION
    CheckVersions.exe starts this script with questions as JSON on standard input. It writes one line of JSON for each
    question to standard output, in the same order, and a last line with the time of the list that winget used. It
    uses the copy of Microsoft's module in the plugin's folder, never one that is installed on the PC, and only
    winget's own list, never the Microsoft Store.

    It ends with 0 when each question has an answer, also when that answer is a problem, and with 2 when winget can't
    be used at all.

.EXAMPLE
    '{ "questions": [ { "id": "Sample.App" } ] }' | .\Find-WingetApp.ps1

.NOTES
    It installs nothing and changes no setting of winget.
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module -Name (Join-Path $PSScriptRoot 'Packager.Plugin.psm1') -Force

$script:Source = 'winget'

function Get-QuestionText {
    <#
    .SYNOPSIS
        Returns one entry of a question, or nothing when it isn't there.
    .PARAMETER Question
        The question.
    .PARAMETER Name
        The entry.
    .EXAMPLE
        Get-QuestionText -Question $question -Name 'id'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][object]$Question, [Parameter(Mandatory)][string]$Name)

    $entry = $Question.PSObject.Properties[$Name]
    if ($null -ne $entry) { [string]$entry.Value }
}

function Find-AnswerApp {
    <#
    .SYNOPSIS
        Finds the apps for one question: the one with this exact name in the list, and those with these words.
    .PARAMETER Question
        The question, with id, words or both.
    .EXAMPLE
        Find-AnswerApp -Question ([PSCustomObject]@{ id = 'Sample.App' })
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][object]$Question)

    # More than a person wants to choose from. The plugin shows the best ones.
    $most = 50
    $id = Get-QuestionText -Question $Question -Name 'id'
    $words = Get-QuestionText -Question $Question -Name 'words'
    if ($id) { Find-WinGetPackage -Id $id -MatchOption EqualsCaseInsensitive -Source $script:Source }
    if ($words) {
        Find-WinGetPackage -Name $words -MatchOption ContainsCaseInsensitive -Source $script:Source -Count $most
    }
}

function Get-WingetAnswer {
    <#
    .SYNOPSIS
        Answers one question. What goes wrong becomes part of the answer, so that the other questions go on.
    .PARAMETER Question
        The question.
    .EXAMPLE
        Get-WingetAnswer -Question ([PSCustomObject]@{ id = 'Sample.App' })
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][object]$Question)

    try {
        $apps = @(foreach ($app in Find-AnswerApp -Question $Question) {
                @{ id = [string]$app.Id; name = [string]$app.Name; version = [string]$app.Version }
            })
        @{ apps = $apps; problem = '' }
    } catch {
        $problem = Get-ErrorText -ErrorRecord $_
        # An older winget can't tell this newer module why it has no list. Then only the failed question is left.
        if ($problem -like '*IConnectResult2*') {
            Write-PluginLog -Level Warning -Text "winget has no list: $problem"
            $problem = 'winget could not get its list. The winget on this PC is too old to say why.'
        }
        # winget's own codes: the list is missing, it can't be opened, and none of the lists can be opened.
        if ($problem -match '0x8A1500(0F|45|4B)') {
            $problem = "winget could not get its list. winget's code for this is $($Matches[0])."
        }
        @{ apps = @(); problem = $problem }
    }
}

function Get-WingetListTime {
    <#
    .SYNOPSIS
        Returns when the list was made that winget has on this PC, as text in UTC, or nothing when that is not known.
    .DESCRIPTION
        winget answers from its saved list when it can't get a new one, and says nothing about that. Windows keeps the
        list as a package of the user, and its version is the time when Microsoft made it: 2020.102.304.5 is the 2nd of
        January 2020, 03:04.
    .EXAMPLE
        Get-WingetListTime
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param()

    try {
        $versions = @(Get-AppxPackage -Name 'Microsoft.Winget.Source' | ForEach-Object { [version]$_.Version })
        if ($versions.Count -eq 0) { return '' }
        $newest = ($versions | Sort-Object)[-1]
        $digits = '{0:d4}{1:d4}{2:d4}' -f $newest.Major, $newest.Minor, $newest.Build
        $time = [datetime]::ParseExact($digits, 'yyyyMMddHHmm', [Globalization.CultureInfo]::InvariantCulture)
        $time.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", [Globalization.CultureInfo]::InvariantCulture)
    } catch {
        Write-PluginLog -Level Warning -Text "The age of winget's list is not known: $(Get-ErrorText -ErrorRecord $_)"
        ''
    }
}

function Invoke-WingetQuestion {
    <#
    .SYNOPSIS
        Answers every question, and returns the exit code.
    .PARAMETER Text
        The questions as JSON.
    .PARAMETER Module
        Microsoft's module for winget.
    .EXAMPLE
        Invoke-WingetQuestion -Text '{ "questions": [] }' -Module .\Microsoft.WinGet.Client\Microsoft.WinGet.Client.psd1
    #>
    [CmdletBinding()]
    [OutputType([int])]
    param([Parameter(Mandatory)][string]$Text, [Parameter(Mandatory)][string]$Module)

    $couldNotAnswer = 2
    try {
        $questions = @((ConvertFrom-Json -InputObject $Text).questions)
        Import-Module -Name $Module
    } catch {
        Write-PluginLog -Level Error -Text "winget can't be used: $(Get-ErrorText -ErrorRecord $_)"
        return $couldNotAnswer
    }
    foreach ($question in $questions) {
        $line = ConvertTo-Json -InputObject (Get-WingetAnswer -Question $question) -Depth 4 -Compress
        # Only ASCII, so that the code page of the PC doesn't matter.
        $line = [regex]::Replace($line, '[^\x00-\x7f]', { '\u{0:x4}' -f [int][char]$args[0].Value })
        [Console]::Out.WriteLine($line)
    }
    # Only now, because winget gets a new list with the first question.
    [Console]::Out.WriteLine('{"listTime":"' + (Get-WingetListTime) + '"}')
    0
}

# The tests load the functions with a dot, and then nothing should run.
if ($MyInvocation.InvocationName -ne '.') {
    $module = Join-Path $PSScriptRoot 'Microsoft.WinGet.Client\Microsoft.WinGet.Client.psd1'
    exit (Invoke-WingetQuestion -Text ([Console]::In.ReadToEnd()) -Module $module)
}
