#Requires -Version 5.1
<#
.SYNOPSIS
    The part of Metrics that puts the saved totals together by month, and shows them on the page Trends.

.DESCRIPTION
    Show-Metric.ps1 loads this file, and it does nothing by itself. A month that nobody counted has no number, and it
    never counts as 0.

.EXAMPLE
    . .\Measure-Trend.ps1
#>
[CmdletBinding()]
param()

$script:TrendMonths = 12

function Get-MonthTotal {
    <#
    .SYNOPSIS
        Returns one entry for each month, the oldest first: the last count of each source, and what was published.
        LeftOut names the deployment systems that were counted, but that the person who asks has hidden.
    .PARAMETER Question
        What the tool asked.
    .PARAMETER LastMonth
        Any time in the last month to show.
    .PARAMETER Months
        How many months.
    .EXAMPLE
        Get-MonthTotal -Question $question -LastMonth (Get-Date)
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][object]$Question,
        [Parameter(Mandatory)][datetime]$LastMonth,
        [int]$Months = $script:TrendMonths
    )

    $hidden = @(Get-HiddenPlace -Question $Question | ForEach-Object { "place:$_" })
    $saved = @(Read-DayTotal -Choice (Get-Entry -Row $Question -Name 'choices'))
    # A published version has its time of publishing in madeAt. A build that nobody published has no id.
    $published = @(foreach ($version in $Question.packages | Where-Object { $_.id }) {
            [PSCustomObject]@{ At = (ConvertTo-UtcTime -Time $version.madeAt).ToLocalTime(); Version = $version }
        })
    $first = $published | Sort-Object -Property At | Select-Object -First 1
    $current = [datetime]::new($LastMonth.Year, $LastMonth.Month, 1)
    for ($back = $Months - 1; $back -ge 0; $back--) {
        $start = $current.AddMonths(-$back)
        $end = $start.AddMonths(1)
        $last = @{}
        $saved | Where-Object { $_.Day -ge $start -and $_.Day -lt $end } | Sort-Object -Property Day |
            ForEach-Object { $last[$_.Source] = $_ }
        $leftOut = @($last.Keys | Where-Object { $_ -in $hidden } | Sort-Object)
        foreach ($source in $leftOut) { $last.Remove($source) }
        [PSCustomObject]@{
            Month = $start; Total = $last; LeftOut = @($leftOut | ForEach-Object { $_ -replace '^place:', '' })
            # Before the first package there was nothing to count. Without the else, Windows PowerShell 5.1 writes {}
            # into the answer and not null.
            Published = if ($first -and $first.At -lt $end) {
                @($published | Where-Object { $_.At -ge $start -and $_.At -lt $end }).Count
            } else { $null }
        }
    }
}

function Get-TrendNumber {
    <#
    .SYNOPSIS
        Returns the newest count of a source, compared with the month before, as a large number on the page.
    .PARAMETER Title
        What to call it.
    .PARAMETER Month
        The months, from Get-MonthTotal.
    .PARAMETER Source
        Such as holes or newer.
    .EXAMPLE
        Get-TrendNumber -Title 'Known security holes' -Month $months -Source 'holes'
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param(
        [Parameter(Mandatory)][string]$Title,
        [Parameter(Mandatory)][object[]]$Month,
        [Parameter(Mandatory)][string]$Source
    )

    $now = $Month[-1].Total[$Source]
    if (-not $now) { return @{ title = $Title; value = $script:NotKnown; text = 'Nobody saved a count this month.' } }
    $text = "Of $($now.Count.all) packages, counted $($now.Day.ToString('MMMM d', [cultureinfo]::InvariantCulture))."
    if ($now.Count.unknown) { $text += " Not known: $($now.Count.unknown)." }
    $before = if ($Month.Count -gt 1) { $Month[-2].Total[$Source] }
    if ($before) {
        $change = $now.Count.bad - $before.Count.bad
        $day = $before.Day.ToString('MMMM d', [cultureinfo]::InvariantCulture)
        $text += if ($change -eq 0) { " The same as on $day." }
        else { " $([math]::Abs($change)) $(if ($change -lt 0) { 'fewer' } else { 'more' }) than on $day." }
    }
    @{ title = $Title; value = [string]$now.Count.bad; text = $text }
}

function Get-TrendPage {
    <#
    .SYNOPSIS
        Returns the page Trends: the last 12 months as charts, and as a table with how many packages there were.
    .PARAMETER Question
        What the tool asked.
    .PARAMETER Now
        The time to count the months back from.
    .EXAMPLE
        Get-TrendPage -Question $question
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][object]$Question, [datetime]$Now = (Get-Date))

    $months = @(Get-MonthTotal -Question $Question -LastMonth $Now)
    $sources = [ordered]@{ holes = 'Known security holes'; newer = 'Newer version out' }
    $counted = $months | ForEach-Object { $_.Total.Keys }
    foreach ($source in $counted | Where-Object { $_ -like 'place:*' } | Sort-Object -Unique) {
        $sources[$source] = "Behind in $($source.Substring(6))"
    }
    $name = { param($Month) $Month.Month.ToString('MMM', [cultureinfo]::InvariantCulture) }
    $texts = @{
        holes = 'Packages whose live version has one, at the last count of each month.'
        newer = 'Packages with a newer version than our live one, at the last count of each month.'
    }
    $charts = @(foreach ($source in 'holes', 'newer') {
            if (-not ($months | Where-Object { $_.Total[$source] })) { continue }
            @{
                title = $sources[$source]; kind = 'days'; text = "$($texts[$source]) $(Get-SizeText $months $source)"
                bars = @($months | ForEach-Object {
                        $count = if ($_.Total[$source]) { $_.Total[$source].Count.bad } else { $null }
                        @{ title = & $name $_; value = $count }
                    })
            }
        }
        @{
            title = 'Published versions'; kind = 'days'; text = 'New apps, updates and rebuilt versions in each month.'
            bars = @($months | ForEach-Object { @{ title = & $name $_; value = $_.Published } })
        })
    @{
        type = 'page'; title = 'Trends'; charts = $charts; table = Get-TrendTable -Month $months -Source $sources
        intro = "The last $script:TrendMonths months, from the totals that were saved in the Packages folder. A " +
        'month without a count says "Not known". Save a count with Save today''s totals, or every day with the ' +
        'scheduled task.'
        numbers = @(
            Get-TrendNumber -Title 'Known security holes' -Month $months -Source 'holes'
            Get-TrendNumber -Title 'Newer version out' -Month $months -Source 'newer'
        )
    }
}

function Get-TrendTable {
    <#
    .SYNOPSIS
        Returns the table with the newest month first. Each count has the number of packages beside it.
    .PARAMETER Month
        The months, from Get-MonthTotal.
    .PARAMETER Source
        The sources with a column, and what to call each.
    .EXAMPLE
        Get-TrendTable -Month $months -Source $sources
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][object[]]$Month, [Parameter(Mandatory)][Collections.IDictionary]$Source)

    $keys = @($Source.Keys)
    $columns = @(
        @{ key = 'month'; title = 'Month' }
        for ($number = 0; $number -lt $keys.Count; $number++) {
            @{ key = "source$number"; title = $Source[$keys[$number]] }
        }
        @{ key = 'published'; title = 'Published' }
    )
    $rows = @(foreach ($one in $Month[($Month.Count - 1)..0]) {
            $cells = @{
                month = $one.Month.ToString('yyyy-MM', [cultureinfo]::InvariantCulture)
                published = if ($null -eq $one.Published) { $script:NotKnown } else { [string]$one.Published }
            }
            for ($number = 0; $number -lt $keys.Count; $number++) {
                $total = $one.Total[$keys[$number]]
                $cells["source$number"] = if ($total) { "$($total.Count.bad) of $($total.Count.all)" } else {
                    $script:NotKnown
                }
            }
            @{ cells = $cells }
        })
    @{ columns = $columns; rows = $rows }
}

function Get-SizeText {
    <#
    .SYNOPSIS
        Says how many packages were counted, because 5 of 20 is worse than 5 of 90.
    .PARAMETER Month
        The months, from Get-MonthTotal.
    .PARAMETER Source
        Such as holes or newer.
    .EXAMPLE
        Get-SizeText -Month $months -Source 'holes'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][object[]]$Month, [Parameter(Mandatory)][string]$Source)

    $counted = @($Month | Where-Object { $_.Total[$Source] })
    $sizes = @($counted[0], $counted[-1] | ForEach-Object { $_.Total[$Source].Count.all })
    $names = @($counted[0], $counted[-1] | ForEach-Object {
            $_.Month.ToString('MMMM', [cultureinfo]::InvariantCulture)
        })
    if ($counted.Count -eq 1) { return "There were $($sizes[0]) packages in $($names[0])." }
    "There were $($sizes[0]) packages in $($names[0]) and $($sizes[1]) in $($names[1])."
}
