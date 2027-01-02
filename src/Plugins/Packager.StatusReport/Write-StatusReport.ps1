#Requires -Version 5.1
<#
.SYNOPSIS
    The plugin Status report: writes a list of packages to a CSV or HTML file.

.DESCRIPTION
    The packaging tool starts this script, once for each step. It gives one question as JSON on standard input, and
    reads the answers as lines of JSON from standard output. docs\plugins.md explains both.
      Step 1    Shows a page that asks for the folder, the kind of file and what to include.
      Step 2    Writes the file and says where it is.
    It reads nothing but the question, connects to nothing, and never replaces a file. Packager.Plugin.psm1 reads the
    question and writes the answer. The build puts it beside this script.

.EXAMPLE
    packager plugin try .\Plugins\Packager.StatusReport all --packages D:\TestPackages --yes

.NOTES
    It runs as the person who uses the tool, without administrator rights.
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module -Name (Join-Path $PSScriptRoot 'Packager.Plugin.psm1') -Force

function Get-DefaultFolder {
    <#
    .SYNOPSIS
        Returns the folder from the settings, or else this person's Documents folder.
    .PARAMETER Settings
        The plugin's settings from the question.
    .EXAMPLE
        Get-DefaultFolder -Settings $question.settings
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][object]$Settings)

    if ($Settings.folder) { return $Settings.folder }
    [Environment]::GetFolderPath('MyDocuments')
}

function Get-ReportPage {
    <#
    .SYNOPSIS
        Makes the page that asks how the report should be.
    .PARAMETER Question
        What the tool asked.
    .EXAMPLE
        Get-ReportPage -Question $question
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][object]$Question)

    $fields = @(
        @{
            key = 'folder'; title = 'Folder for the report'; kind = 'folder'; required = $true
            value = Get-DefaultFolder -Settings $Question.settings
        }
        @{
            key = 'format'; title = 'Kind of file'; kind = 'choice'; choices = @('CSV, for Excel', 'HTML, to read')
            value = 'CSV, for Excel'
        }
    )
    if ($Question.action -eq 'all') {
        $fields += @{
            key = 'past'; title = 'Include past versions'; kind = 'yesno'; value = 'no'
            hint = 'The versions in Archive that are not live any more.'
        }
    }
    @{
        type = 'page'; title = $Question.settings.title; button = '_Make the report'; fields = $fields
        intro = 'Writes the packages with their status to a new file. The packages themselves stay as they are.'
    }
}

function Get-ReportRow {
    <#
    .SYNOPSIS
        Turns the packages from the question into the rows of the report.
    .PARAMETER Package
        The packages.
    .PARAMETER IncludePast
        Also lists the published versions that are not live.
    .PARAMETER Hidden
        The deployment systems whose warnings the tool left out. The title of the last column names them, because others
        read the report and can't know what its maker hides.
    .EXAMPLE
        Get-ReportRow -Package $question.packages
    #>
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param([Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Package, [switch]$IncludePast, [string[]]$Hidden)

    $attention = if ($Hidden) { "Attention, without $($Hidden -join ' and ')" } else { 'Attention' }
    # A build has no version id. It is not published yet, so it isn't a past version.
    $wanted = $Package | Where-Object { $IncludePast -or $_.isLive -or -not $_.id }
    foreach ($entry in $wanted | Sort-Object -Property name, madeAt) {
        [PSCustomObject]@{
            Package = $entry.name
            App = $entry.app
            Version = $entry.version
            Build = $entry.id
            Type = $entry.type
            Status = $entry.status
            Date = ([datetime]$entry.madeAt).ToLocalTime().ToString('yyyy-MM-dd HH:mm')
            By = $entry.publishedBy
            Note = $entry.note
            $attention = $entry.attention -join ' '
        }
    }
}

function Export-CsvReport {
    <#
    .SYNOPSIS
        Writes the rows to a CSV file that Excel opens well.
    .PARAMETER Row
        The rows from Get-ReportRow.
    .PARAMETER Path
        The new file.
    .EXAMPLE
        Export-CsvReport -Row $rows -Path $path
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][object[]]$Row, [Parameter(Mandatory)][string]$Path)

    $safeRows = foreach ($entry in $Row) {
        $cells = [ordered]@{}
        foreach ($cell in $entry.PSObject.Properties) { $cells[$cell.Name] = ConvertTo-SafeCell -Text $cell.Value }
        [PSCustomObject]$cells
    }
    Write-PluginFile -Path $Path -Line ($safeRows | ConvertTo-Csv -NoTypeInformation)
}

function Export-HtmlReport {
    <#
    .SYNOPSIS
        Writes the rows to a web page that needs no other file.
    .PARAMETER Row
        The rows from Get-ReportRow.
    .PARAMETER Path
        The new file.
    .PARAMETER Title
        The title at the top.
    .EXAMPLE
        Export-HtmlReport -Row $rows -Path $path -Title 'Package status'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][object[]]$Row,
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$Title
    )

    $safeTitle = [Net.WebUtility]::HtmlEncode($Title)
    $style = 'body{font-family:Segoe UI,sans-serif;margin:24px}table{border-collapse:collapse}'
    $style += 'th,td{text-align:left;vertical-align:top;padding:6px 12px;border-bottom:1px solid #ccc}'
    $head = "<meta charset=""utf-8""><title>$safeTitle</title><style>$style</style>"
    $made = (Get-Date).ToString('yyyy-MM-dd HH:mm')
    # ConvertTo-Html encodes the cells itself, but nothing else.
    $html = $Row | ConvertTo-Html -Head $head -PreContent "<h1>$safeTitle</h1><p>Made on $made</p>"
    Write-PluginFile -Path $Path -Line $html
}

function Invoke-Report {
    <#
    .SYNOPSIS
        Writes the report and returns the last answer for the tool.
    .PARAMETER Question
        What the tool asked, with the entries of the page.
    .EXAMPLE
        Invoke-Report -Question $question
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][object]$Question)

    $answers = $Question.answers
    if (-not (Test-Path -LiteralPath $answers.folder -PathType Container)) {
        return @{ type = 'problems'; problems = @{ folder = 'This folder is not there. Choose another one.' } }
    }
    $includePast = $Question.action -eq 'selected' -or $answers.past -eq 'yes'
    # An older tool doesn't send this.
    $hidden = @(if ($Question.PSObject.Properties['hiddenSystems']) { $Question.hiddenSystems })
    $rows = @(Get-ReportRow -Package @($Question.packages) -IncludePast:$includePast -Hidden $hidden)
    if ($rows.Count -eq 0) {
        return @{
            type = 'done'; result = 'info'; heading = 'There is nothing to report'
            text = 'No package was made yet, so no file was written.'
        }
    }
    Write-PluginAnswer -Answer @{ type = 'progress'; text = "Writing $($rows.Count) rows" }

    $title = $Question.settings.title
    $safeName = $title.Split([IO.Path]::GetInvalidFileNameChars()) -join '-'
    $isHtml = $answers.format -like 'HTML*'
    $extension = if ($isHtml) { 'html' } else { 'csv' }
    $name = '{0} {1:yyyyMMdd-HHmmss}.{2}' -f $safeName, (Get-Date), $extension
    $path = Join-Path $answers.folder $name
    if ($isHtml) {
        Export-HtmlReport -Row $rows -Path $path -Title $title
    } else {
        Export-CsvReport -Row $rows -Path $path
    }

    Write-PluginLog -Text "Wrote $name with $($rows.Count) rows in $($answers.folder)"

    $waiting = @($rows | Where-Object { $_.PSObject.Properties.Value[-1] }).Count
    $leftOut = if ($hidden.Count -gt 0) {
        " Warnings about $($hidden -join ' and ') are left out, as you chose in the tool."
    }
    @{
        type = 'done'; result = 'success'; heading = 'The report is ready'; folder = $answers.folder
        text = "$name has $($rows.Count) rows. $waiting of them need attention.$leftOut"
    }
}

function Get-Answer {
    <#
    .SYNOPSIS
        Shows the page first, and makes the report after that.
    .PARAMETER Question
        What the tool asked.
    .EXAMPLE
        Get-Answer -Question $question
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][object]$Question)

    if ($Question.step -eq 1) { return Get-ReportPage -Question $Question }
    Invoke-Report -Question $Question
}

# The tests load the functions with a dot, and then nothing should run.
if ($MyInvocation.InvocationName -ne '.') {
    $onError = @{
        ErrorHeading = 'The report was not made'
        ErrorNext = 'Check that you can write in the folder and that the disk is not full, or choose another folder.'
    }
    exit (Invoke-PluginStep -Step ${function:Get-Answer} @onError)
}
