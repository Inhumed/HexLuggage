#Requires -Version 5.1
<#
.SYNOPSIS
    The part of Metrics that writes a script for a scheduled task, which saves the totals every day.

.DESCRIPTION
    Show-Metric.ps1 loads this file, and it does nothing by itself. The person reads the script and starts it, so this
    plugin makes no task.

.EXAMPLE
    . .\Write-CountSchedule.ps1
#>
[CmdletBinding()]
param()

$script:ScheduleFile = 'Register-PackageCount.ps1'
$script:FirstCommands = [ordered]@{
    newer = 'plugin run Packager.VersionCheck check --yes'
    holes = 'plugin run Packager.CveLookup lookup --yes'
    # It never asks for a sign-in by itself. When Windows needs one, this step fails and the others go on.
    intune = 'plugin run Packager.HexHerald read --answer signIn=Stop --yes'
    runs = 'plugin run Packager.LogCollector count --yes'
}

function Get-SchedulePage {
    <#
    .SYNOPSIS
        Asks when the task starts, what it does first, and where the script goes.
    .PARAMETER Question
        What the tool asked.
    .EXAMPLE
        Get-SchedulePage -Question $question
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][object]$Question)

    $usesIntune = 'Intune' -notin @(Get-HiddenPlace -Question $Question)

    @{
        type = 'page'; title = 'Save the totals every day'; button = '_Write the script'; state = @{ isShown = $true }
        intro = 'You get a small script that makes a scheduled task in Windows. The task gets new numbers and saves ' +
        'their totals. It runs under your account, so your password is stored nowhere. One person in the team is ' +
        'enough.'
        fields = @(
            @{
                key = 'tool'; title = 'packager.exe of this tool'; kind = 'file'; required = $true
                hint = 'It is beside PackagerWizard.exe.'
            }
            @{
                key = 'time'; title = 'Time'; value = '12:00'; required = $true
                hint = 'Your PC has to be on, with you signed in. If not, the task runs as soon as it can.'
            }
            @{
                key = 'newer'; title = 'Look for newer versions first'; kind = 'yesno'; value = 'yes'
                hint = 'Needs the plugin Version check.'
            }
            @{
                key = 'holes'; title = 'Look for security holes first'; kind = 'yesno'; value = 'yes'
                hint = 'Needs the plugin CVE lookup.'
            }
            if ($usesIntune) {
                @{
                    key = 'intune'; title = 'Read the apps in Intune first'; kind = 'yesno'; value = 'no'
                    hint = 'Needs the plugin HexHerald with its registration.'
                }
            }
            @{
                key = 'runs'; title = 'Count the package results first'; kind = 'yesno'; value = 'no'
                hint = 'Needs the plugin Log collector with its shared folder.'
            }
            @{
                key = 'dashboard'; title = 'Publish the dashboard in'; kind = 'folder'
                hint = 'Optional. Everybody who can open this folder sees which apps have security holes, so set its ' +
                'rights first.'
            }
            @{ key = 'folder'; title = 'Put the script in'; kind = 'folder'; required = $true }
        )
    }
}

function Get-ScheduleProblem {
    <#
    .SYNOPSIS
        Returns what is wrong with the answers, by field. Empty when nothing is.
    .PARAMETER Answers
        What the person entered.
    .EXAMPLE
        Get-ScheduleProblem -Answers $question.answers
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][object]$Answers)

    $problems = @{}
    $isTool = (Split-Path -Path $Answers.tool -Leaf) -eq 'packager.exe'
    if (-not $isTool -or -not (Test-Path -LiteralPath $Answers.tool -PathType Leaf)) {
        $problems.tool = 'Choose packager.exe in the folder of this tool.'
    }
    if ($Answers.dashboard -and -not (Test-Path -LiteralPath $Answers.dashboard -PathType Container)) {
        $problems.dashboard = 'This folder is not there.'
    }
    # Hours from 0 to 23, and minutes.
    if ($Answers.time -notmatch '^([01]?\d|2[0-3]):[0-5]\d$') { $problems.time = 'Enter a time such as 7:30 or 16:00.' }
    if (-not (Test-Path -LiteralPath $Answers.folder -PathType Container)) {
        $problems.folder = 'This folder is not there.'
    } elseif (Test-Path -LiteralPath (Join-Path $Answers.folder $script:ScheduleFile)) {
        $problems.folder = "It already has a file $script:ScheduleFile. Choose another one."
    }
    $problems
}

function Get-ScheduleAnswer {
    <#
    .SYNOPSIS
        Shows the page, and then writes the script.
    .PARAMETER Question
        What the tool asked.
    .EXAMPLE
        Get-ScheduleAnswer -Question $question
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][object]$Question)

    if (-not (Get-Entry -Row $Question -Name 'state')) { return Get-SchedulePage -Question $Question }
    $answers = $Question.answers
    $problems = Get-ScheduleProblem -Answers $answers
    if ($problems.Count -gt 0) { return @{ type = 'problems'; problems = $problems } }

    # The page doesn't ask about a hidden system.
    $chosen = @($script:FirstCommands.Keys | Where-Object { (Get-Entry -Row $answers -Name $_) -eq 'yes' })
    $first = @($chosen | ForEach-Object { "'$($script:FirstCommands[$_])'" })
    $last = if ($answers.dashboard) {
        # A backslash before the quote would hide the quote from the program. The dot is this folder itself.
        $place = $answers.dashboard -replace '\\$', '\.'
        "'plugin run Packager.Metrics dashboard --answer ""folder=$($place.Replace("'", "''"))"" --yes'"
    }
    $time = $answers.time.PadLeft(5, '0')
    $template = [IO.File]::ReadAllText((Join-Path $PSScriptRoot "Schedule\$script:ScheduleFile"))
    # A single quote in a path would end the text in the script.
    $text = $template.Replace('{tool}', $answers.tool.Replace("'", "''")).Replace('{time}', $time).Replace(
        "'{first}'", $first -join ', ').Replace("'{last}'", [string]$last)
    $target = Join-Path $answers.folder $script:ScheduleFile
    Write-PluginFile -Path $target -Line ($text.TrimEnd() -split '\r?\n')
    Write-PluginLog -Text "Wrote $target"
    @{
        type = 'done'; result = 'success'; heading = 'The script is ready'; folder = $answers.folder
        text = "It makes the task ""Package totals"" in Windows, for you alone. The task runs every day at $time " +
        'while you are signed in, and a black window shows while it runs.'
        next = "Read $script:ScheduleFile, and run it in PowerShell without administrator rights."
    }
}
