#Requires -Version 5.1
<#
.SYNOPSIS
    A small plugin to start a new one from: counts packages by status and writes the counts to a CSV file.

.DESCRIPTION
    The packaging tool starts this script once for each step, with a question as JSON on standard input. The steps are
    the ones from docs\plugin-standard.md:
      Choose    Asks for the folder.
      Review    Shows what will be written and where. Nothing has happened yet.
      Work      Writes the file, checks it, and says what was done.
    Packager.Plugin.psm1 reads the question and writes the answer. The build puts it beside this script.

.EXAMPLE
    packager plugin try .\SamplePlugins\Sample.Starter count --packages D:\TestPackages

.NOTES
    It runs as the person who uses the tool, without administrator rights.
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module -Name (Join-Path $PSScriptRoot 'Packager.Plugin.psm1') -Force

function Get-StatusCount {
    <#
    .SYNOPSIS
        Counts the live packages by status.
    .PARAMETER Package
        The packages from the question.
    .EXAMPLE
        Get-StatusCount -Package $question.packages
    #>
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param([Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Package)

    $live = $Package | Where-Object { $_.isLive }
    foreach ($group in $live | Group-Object -Property status | Sort-Object -Property Name) {
        [PSCustomObject]@{ Status = $group.Name; Packages = $group.Count }
    }
}

function Get-ChoosePage {
    <#
    .SYNOPSIS
        Asks only what is needed, with an answer filled in that works.
    .PARAMETER Question
        What the tool asked.
    .EXAMPLE
        Get-ChoosePage -Question $question
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][object]$Question)

    $folder = $Question.settings.folder
    if (-not $folder) { $folder = [Environment]::GetFolderPath('MyDocuments') }
    @{
        type = 'page'; title = 'Count the packages'; button = '_Next'
        intro = 'Counts your live packages by status and writes the counts to a file for Excel.'
        fields = @(
            @{ key = 'folder'; title = 'Folder for the file'; kind = 'folder'; required = $true; value = $folder }
        )
    }
}

function Get-ReviewPage {
    <#
    .SYNOPSIS
        Shows what will happen, or says what is wrong with an entry.
    .PARAMETER Question
        What the tool asked.
    .EXAMPLE
        Get-ReviewPage -Question $question
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][object]$Question)

    $folder = $Question.answers.folder
    if (-not (Test-Path -LiteralPath $folder -PathType Container)) {
        return @{ type = 'problems'; problems = @{ folder = 'This folder is not there. Choose another one.' } }
    }
    $counts = @(Get-StatusCount -Package @($Question.packages))
    if ($counts.Count -eq 0) {
        return @{
            type = 'done'; result = 'info'; heading = 'There is nothing to count'
            text = 'No package is live yet, so no file was written.'
        }
    }
    $name = 'Package count {0:yyyyMMdd-HHmmss}.csv' -f (Get-Date)
    @{
        type = 'page'; title = 'Write this file?'; button = '_Write 1 file'
        intro = 'Nothing was written yet. Your packages stay as they are.'
        rows = @(
            @{ name = 'File'; value = $name }
            @{ name = 'Folder'; value = $folder }
            @{ name = 'Rows'; value = "$($counts.Count), one for each status" }
        )
        # Comes back with the next question, so the file is the one that was shown.
        state = @{ folder = $folder; name = $name }
    }
}

function Write-CountFile {
    <#
    .SYNOPSIS
        Writes the file that the review page showed.
    .PARAMETER Question
        What the tool asked.
    .EXAMPLE
        Write-CountFile -Question $question
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][object]$Question)

    $counts = @(Get-StatusCount -Package @($Question.packages))
    Write-PluginAnswer -Answer @{ type = 'progress'; text = "Writing $($counts.Count) rows" }
    $safeRows = $counts | ForEach-Object {
        [PSCustomObject]@{ Status = ConvertTo-SafeCell -Text $_.Status; Packages = $_.Packages }
    }
    $state = $Question.state
    Write-PluginFile -Path (Join-Path $state.folder $state.name) -Line ($safeRows | ConvertTo-Csv -NoTypeInformation)
    Write-PluginLog -Text "Wrote a file with $($counts.Count) rows"
    @{
        type = 'done'; result = 'success'; heading = 'The packages are counted'; folder = $state.folder
        text = "$($state.name) has $($counts.Count) rows."
    }
}

function Get-Answer {
    <#
    .SYNOPSIS
        Goes to the right step.
    .DESCRIPTION
        By what is there, not by the number of the step: a wrong entry asks again, and then the numbers move.
    .PARAMETER Question
        What the tool asked.
    .EXAMPLE
        Get-Answer -Question $question
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][object]$Question)

    if ($Question.state) { return Write-CountFile -Question $Question }
    if ($Question.step -gt 1) { return Get-ReviewPage -Question $Question }
    Get-ChoosePage -Question $Question
}

# The tests load the functions with a dot, and then nothing should run.
if ($MyInvocation.InvocationName -ne '.') {
    $onError = @{
        ErrorHeading = 'The packages were not counted'
        ErrorNext = 'Check that you can write in the folder and that the disk is not full, then try again.'
    }
    exit (Invoke-PluginStep -Step ${function:Get-Answer} @onError)
}
