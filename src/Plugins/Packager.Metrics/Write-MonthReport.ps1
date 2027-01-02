#Requires -Version 5.1
<#
.SYNOPSIS
    The part of Metrics that writes the monthly report: one web page for a manager or an audit.

.DESCRIPTION
    Show-Metric.ps1 loads this file, and it does nothing by itself.

.EXAMPLE
    . .\Write-MonthReport.ps1
#>
[CmdletBinding()]
param()

$script:MostHoles = 10
# A report is often made in the first days after its month. The list of security holes then has its own day above it.
$script:DaysAfterMonth = 7

function Get-MonthPage {
    <#
    .SYNOPSIS
        Asks for the month and the folder.
    .PARAMETER Question
        What the tool asked.
    .PARAMETER Now
        The time to count the months back from.
    .EXAMPLE
        Get-MonthPage -Question $question
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][object]$Question, [datetime]$Now = (Get-Date))

    $first = [datetime]::new($Now.Year, $Now.Month, 1)
    $months = @(for ($back = 0; $back -lt $script:TrendMonths; $back++) {
            $first.AddMonths(-$back).ToString('yyyy-MM', [cultureinfo]::InvariantCulture)
        })
    @{
        type = 'page'; title = 'Monthly report'; button = '_Write the report'; state = @{ isShown = $true }
        intro = 'You get one web page that opens in every browser. Print it there to save it as a PDF. It names the ' +
        'apps with open security holes, so send it only to people who may know them. It names no person and no PC.'
        fields = @(
            @{
                key = 'month'; title = 'Month'; kind = 'choice'; choices = $months
                # In the first days of a month, people want the month that just ended.
                value = if ($Now.Day -le $script:DaysAfterMonth) { $months[1] } else { $months[0] }
            }
            @{
                key = 'folder'; title = 'Folder for the report'; kind = 'folder'; required = $true
                # In quotes, because [string] makes null of a command that gave nothing, and the tool refuses that.
                value = "$(Get-Entry -Row (Get-Entry -Row $Question -Name 'answers') -Name 'folder')"
            }
        )
    }
}

function Get-MonthHtml {
    <#
    .SYNOPSIS
        Returns the whole report as a web page.
    .PARAMETER Question
        What the tool asked.
    .PARAMETER Month
        The first day of the month.
    .PARAMETER Now
        The time when it is made.
    .EXAMPLE
        Get-MonthHtml -Question $question -Month '2020-01-01'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][object]$Question, [Parameter(Mandatory)][datetime]$Month, [datetime]$Now = (Get-Date))

    $end = $Month.AddMonths(1)
    $name = $Month.ToString('MMMM yyyy', [cultureinfo]::InvariantCulture)
    $page = Get-TrendPage -Question $Question -Now $Month
    $months = @(Get-MonthTotal -Question $Question -LastMonth $Month -Months 2)
    $versions = @(Get-PublishedVersion -Package @($Question.packages) -From $Month -To $end)
    $new = @($versions | Where-Object { $_.IsNew }).Count
    $places = @($months.Total | ForEach-Object { $_.Keys } | Where-Object { $_ -like 'place:*' } | Sort-Object -Unique)
    # Without any place, the gap shows for Intune, unless this person doesn't use it.
    if ($places.Count -eq 0 -and 'Intune' -notin @(Get-HiddenPlace -Question $Question)) { $places = @('place:Intune') }
    $numbers = @(
        $page.numbers
        foreach ($place in $places) {
            Get-TrendNumber -Title "$($place.Substring(6)) has an older one" -Month $months -Source $place
        }
        @{
            title = 'Published'; value = [string]$versions.Count
            text = "New apps: $new. Updates: $($versions.Count - $new). The month before: $(
                if ($null -eq $months[0].Published) { 'not known' } else { $months[0].Published })."
        }
    )
    $sources = @($months[-1].Total.Values | Where-Object { $_.Source -ne 'runs' } | Sort-Object -Property Source |
            ForEach-Object {
                $title = switch ($_.Source) {
                    'holes' { 'Security holes' }
                    'newer' { 'Newer versions' }
                    default { $_ -replace '^place:', '' }
                }
                "$title $(ConvertTo-DayText -Day $_.Day)"
            })
    $counted = if ($sources.Count -gt 0) { "Last counts of the month: $($sources -join '; ')." } else {
        'Nobody saved a count in this month.'
    }
    # Others read the report, and they can't know what its maker hides.
    $leftOut = @($months | ForEach-Object { $_.LeftOut } | Sort-Object -Unique)
    if ($leftOut.Count -gt 0) {
        $counted += " Counted but not shown, because the maker of this report hides it: $($leftOut -join ' and ')."
    }
    $body = @(
        "<h1>Software packages, $name</h1>"
        "<p><b>Internal:</b> it names apps with open security holes. Made on $(ConvertTo-DayText -Day $Now).</p>"
        Get-TileHtml -Number $numbers
        $page.charts | Where-Object { $_.title -ne 'Published versions' } | ForEach-Object { Get-ChartHtml -Chart $_ }
        Get-HoleHtml -Question $Question -Most $script:MostHoles -From $Month -To $end.AddDays($script:DaysAfterMonth)
        Get-PublishedHtml -Title "Published in $name" -Version $versions
        "<p class=""soft"">$(ConvertTo-PageText -Text $counted) Published versions come from our own records.</p>"
    )
    Get-PageHtml -Title "Software packages, $name" -Body $body -Kind 'report'
}

function Get-MonthAnswer {
    <#
    .SYNOPSIS
        Shows the page, and then writes the report.
    .PARAMETER Question
        What the tool asked.
    .PARAMETER Now
        The time when it is made.
    .EXAMPLE
        Get-MonthAnswer -Question $question
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][object]$Question, [datetime]$Now = (Get-Date))

    if (-not (Get-Entry -Row $Question -Name 'state')) { return Get-MonthPage -Question $Question -Now $Now }
    $answers = $Question.answers
    if (-not (Test-Path -LiteralPath $answers.folder -PathType Container)) {
        return @{ type = 'problems'; problems = @{ folder = 'This folder is not there. Choose another one.' } }
    }
    $month = [datetime]::ParseExact($answers.month, 'yyyy-MM', [cultureinfo]::InvariantCulture)
    $html = Get-MonthHtml -Question $Question -Month $month -Now $Now
    $file = 'Packages {0}, made {1:yyyyMMdd-HHmmss}.html' -f $answers.month, $Now
    Write-PluginFile -Path (Join-Path $answers.folder $file) -Line $html
    Write-PluginLog -Text "Wrote $file in $($answers.folder)"
    @{
        type = 'done'; result = 'success'; heading = 'The report is ready'; folder = $answers.folder
        text = "$file names apps with open security holes, so think about who can open this folder."
    }
}
