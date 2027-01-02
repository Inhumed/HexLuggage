#Requires -Version 5.1
<#
.SYNOPSIS
    The part of Metrics that makes web pages: the monthly report and the dashboard.

.DESCRIPTION
    Show-Metric.ps1 loads this file, and it does nothing by itself. A page is one file that loads nothing from anywhere.
    Every text from a package or a plugin is encoded here, so it can't become a part of the page.

.EXAMPLE
    . .\Write-WebPage.ps1
#>
[CmdletBinding()]
param()

$script:MostPublished = 15
$script:PageStyle = @'
:root{--back:#fff;--text:#191919;--soft:#5c5c5c;--line:#c9c9c9;--bar:#8db2de;--last:#1b66bd;--warn:#8f5600}
@media screen and (prefers-color-scheme:dark){:root{--back:#1f1f1f;--text:#f2f2f2;--soft:#b8b8b8;--line:#5a5a5a;
--bar:#4f7fb5;--last:#8fc1ff;--warn:#ffc46b}}
body{margin:0;background:var(--back);color:var(--text);font:14px/1.45 "Segoe UI",Arial,sans-serif}
main{max-width:760px;margin:0 auto;padding:32px 24px}h1{font-size:28px;margin:0}h2{font-size:16px;margin:24px 0 0}
p{margin:4px 0}.soft,figcaption{color:var(--soft);font-size:12px}.tile .soft{display:block}figure{margin:0}
.warn{border:1px solid var(--warn);color:var(--warn);border-radius:4px;padding:8px 12px;margin:0 0 16px;font-weight:600}
.tiles{display:flex;flex-wrap:wrap;gap:12px;margin-top:16px}
.tile{flex:1 1 150px;border:1px solid var(--line);border-radius:4px;padding:8px 12px}
.tile b{display:block;line-height:1.3;font-size:26px}
svg{width:100%;height:auto;print-color-adjust:exact;-webkit-print-color-adjust:exact}
svg text{font-size:11px;text-anchor:middle;fill:var(--text)}svg .soft{fill:var(--soft)}
table{width:100%;border-collapse:collapse;margin-top:4px}
th,td{text-align:left;vertical-align:top;padding:4px 8px 4px 0;border-bottom:1px solid var(--line)}
th{color:var(--soft);font-size:12px;font-weight:400}
@media print{body{font-size:11px}main{padding:0;max-width:none}h1{font-size:20px}.tile b{font-size:18px}
h2{font-size:13px;margin-top:12px;break-after:avoid}.soft,figcaption,th{font-size:10px}td{padding:2px 8px 2px 0}
svg{max-height:110px}.tile{flex-basis:110px}figure,tr,.tile{break-inside:avoid}}
'@

function ConvertTo-PageText {
    <#
    .SYNOPSIS
        Encodes a text, so that it shows as it is and never works as a part of the page.
    .PARAMETER Text
        The text.
    .EXAMPLE
        ConvertTo-PageText -Text 'A & B'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(ValueFromPipeline)][AllowNull()][AllowEmptyString()][string]$Text)

    process { [Net.WebUtility]::HtmlEncode($Text) }
}

function ConvertTo-DayText {
    <#
    .SYNOPSIS
        Returns a day in words, such as January 2, 2020.
    .PARAMETER Day
        The day.
    .EXAMPLE
        ConvertTo-DayText -Day (Get-Date)
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][datetime]$Day)

    $Day.ToString('MMMM d, yyyy', [cultureinfo]::InvariantCulture)
}

function Get-TileHtml {
    <#
    .SYNOPSIS
        Returns the large numbers of a page.
    .PARAMETER Number
        Each has a title, a value and a text, as on a page of the wizard.
    .EXAMPLE
        Get-TileHtml -Number $numbers
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][hashtable[]]$Number)

    $tiles = foreach ($one in $Number) {
        '<div class="tile">{0}<b>{1}</b><span class="soft">{2}</span></div>' -f @(
            $one.title, $one.value, $one.text | ConvertTo-PageText)
    }
    "<div class=""tiles"">$(-join $tiles)</div>"
}

function Get-ChartHtml {
    <#
    .SYNOPSIS
        Draws a chart with a bar for each month. A month without a number says so, and gets no bar.
    .PARAMETER Chart
        A chart as on the page Trends.
    .EXAMPLE
        Get-ChartHtml -Chart $page.charts[0]
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][hashtable]$Chart)

    $step = 60
    $highest = ($Chart.bars | ForEach-Object { $_.value } | Measure-Object -Maximum).Maximum
    # All can be 0, and then nothing may be divided by it.
    if (-not $highest) { $highest = 1 }
    $number = 0
    $shapes = foreach ($bar in $Chart.bars) {
        $middle = $number * $step + $step / 2
        $number++
        if ($null -eq $bar.value) {
            "<text class=""soft"" x=""$middle"" y=""95"">Not<tspan x=""$middle"" dy=""13""> known</tspan></text>"
        } else {
            $height = [int](90 * $bar.value / $highest)
            $color = if ($number -eq $Chart.bars.Count) { 'last' } else { 'bar' }
            "<rect x=""$($middle - 14)"" y=""$(112 - $height)"" width=""28"" height=""$height"" " +
            "fill=""var(--$color)""/>"
            "<text x=""$middle"" y=""$(108 - $height)"">$($bar.value)</text>"
        }
        "<text class=""soft"" x=""$middle"" y=""128"">$(ConvertTo-PageText -Text $bar.title)</text>"
    }
    $width = $step * $Chart.bars.Count
    # For people who can't see the chart.
    $words = @($Chart.bars | ForEach-Object {
            "$($_.title) $(if ($null -eq $_.value) { 'not known' } else { $_.value })"
        }) -join ', '
    "<h2>$(ConvertTo-PageText -Text $Chart.title)</h2><figure>" +
    "<figcaption>$(ConvertTo-PageText -Text $Chart.text)</figcaption>" +
    "<svg viewBox=""0 0 $width 132"" role=""img"" aria-label=""$(ConvertTo-PageText -Text $words)"">$(-join $shapes)" +
    "<line x1=""0"" x2=""$width"" y1=""112"" y2=""112"" stroke=""var(--soft)""/></svg></figure>"
}

function Get-TableHtml {
    <#
    .SYNOPSIS
        Returns a table.
    .PARAMETER Title
        The names of the columns.
    .PARAMETER Row
        For each row, its texts in an object with the property Cells.
    .EXAMPLE
        Get-TableHtml -Title 'App', 'Version' -Row $rows
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string[]]$Title, [Parameter(Mandatory)][object[]]$Row)

    $head = -join ($Title | ForEach-Object { "<th scope=""col"">$(ConvertTo-PageText -Text $_)</th>" })
    $lines = foreach ($one in $Row) {
        "<tr>$(-join ($one.Cells | ForEach-Object { "<td>$(ConvertTo-PageText -Text $_)</td>" }))</tr>"
    }
    "<table><tr>$head</tr>$(-join $lines)</table>"
}

function Get-HoleHtml {
    <#
    .SYNOPSIS
        Returns the list of packages with open security holes, the worst one first, with the day of the lookup.
    .PARAMETER Question
        What the tool asked. It has the last lookup that was made in this person's profile.
    .PARAMETER Most
        How many packages to list. The others are counted.
    .PARAMETER From
        Leaves the list out when the lookup is from before this day.
    .PARAMETER To
        Leaves the list out when the lookup is from this day or later.
    .EXAMPLE
        Get-HoleHtml -Question $question -Most 10
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)][object]$Question, [int]$Most = [int]::MaxValue,
        [datetime]$From = [datetime]::MinValue, [datetime]$To = [datetime]::MaxValue
    )

    $heading = '<h2>Apps with open security holes</h2>'
    # The same one that the totals count.
    $supply = $Question.data | Where-Object { $_.format -eq 'vulnerability' } |
        Sort-Object -Property { ConvertTo-UtcTime -Time $_.takenAt } | Select-Object -Last 1
    if (-not $supply) { return "$heading<p>Not known. Nobody looked them up on the PC that made this page.</p>" }
    $at = (ConvertTo-UtcTime -Time $supply.takenAt).ToLocalTime()
    if ($at -lt $From -or $at -ge $To) {
        return "$heading<p>Not listed. The last lookup is from $(ConvertTo-DayText -Day $at), " +
        'and the saved totals have no names of apps.</p>'
    }
    $unknown = 0
    $found = @(foreach ($package in Get-PackageState -Package @($Question.packages) | Where-Object { $_.IsInUse }) {
            $state = Get-HoleState -Package $package -Row @($supply.rows | Where-Object { $_.package -eq $package.Key })
            if ($state.Tag -eq 'unchecked') { $unknown++ }
            if ($state.Tag -ne 'holes') { continue }
            $more = if ($state.Total -gt 1) { " and $($state.Total - 1) more" }
            [PSCustomObject]@{
                Order = $state.Order; App = $package.Live.app
                Cells = @(
                    $package.Live.app, $package.Live.version
                    "$($state.Severity)$(if ($state.IsAttacked) { ', attacked' })", "$($state.Cve)$more"
                    $(if ($state.FixedIn) { $state.FixedIn } else { 'Not known' })
                )
            }
        })
    $text = "<p class=""soft"">Looked up on $(ConvertTo-DayText -Day $at). Packages not known: $unknown. " +
    'The last column fixes the worst one. None found is no promise that an app is safe.</p>'
    if ($found.Count -eq 0) { return "$heading$text<p>None found.</p>" }
    $shown = @($found | Sort-Object -Property Order, App | Select-Object -First $Most)
    $rest = if ($found.Count -gt $shown.Count) { "<p>And $($found.Count - $shown.Count) more apps.</p>" }
    $titles = 'App', 'Our version', 'Worst one', 'CVE', 'Fixed in'
    "$heading$text$(Get-TableHtml -Title $titles -Row $shown)$rest"
}

function Get-PublishedVersion {
    <#
    .SYNOPSIS
        Returns what was published in a time, the newest first, and whether it was the first version of its app.
    .PARAMETER Package
        Every version of every package, from the question.
    .PARAMETER From
        The first moment.
    .PARAMETER To
        The first moment after it.
    .EXAMPLE
        Get-PublishedVersion -Package $question.packages -From $start -To $end
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Package,
        [Parameter(Mandatory)][datetime]$From, [Parameter(Mandatory)][datetime]$To
    )

    $all = foreach ($group in $Package | Where-Object { $_.id } | Group-Object -Property { "$($_.type)/$($_.name)" }) {
        $isFirst = $true
        foreach ($version in $group.Group | Sort-Object -Property { ConvertTo-UtcTime -Time $_.madeAt }) {
            [PSCustomObject]@{
                At = (ConvertTo-UtcTime -Time $version.madeAt).ToLocalTime(); App = $version.app
                Version = $version.version; IsNew = $isFirst
            }
            $isFirst = $false
        }
    }
    $all | Where-Object { $_.At -ge $From -and $_.At -lt $To } |
        Sort-Object -Property @{ Expression = 'At'; Descending = $true }, App
}

function Get-PublishedHtml {
    <#
    .SYNOPSIS
        Returns the list of what was published.
    .PARAMETER Title
        The heading.
    .PARAMETER Version
        From Get-PublishedVersion.
    .EXAMPLE
        Get-PublishedHtml -Title 'Published in May' -Version $versions
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Title, [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Version)

    $heading = "<h2>$(ConvertTo-PageText -Text $Title)</h2>"
    if ($Version.Count -eq 0) { return "$heading<p>Nothing.</p>" }
    $rows = foreach ($one in $Version | Select-Object -First $script:MostPublished) {
        $what = if ($one.IsNew) { 'New app' } else { 'Update' }
        [PSCustomObject]@{ Cells = @($one.App, $one.Version, $what, (ConvertTo-DayText -Day $one.At)) }
    }
    $rest = $Version.Count - $script:MostPublished
    "$heading$(Get-TableHtml -Title 'App', 'Version', 'What', 'When' -Row @($rows))" +
    $(if ($rest -gt 0) { "<p>And $rest more versions.</p>" })
}

function Get-PageHtml {
    <#
    .SYNOPSIS
        Puts a whole page together.
    .PARAMETER Title
        The title.
    .PARAMETER Body
        The parts of the page, already encoded.
    .PARAMETER Kind
        What it is, so that the tool knows its own file again.
    .EXAMPLE
        Get-PageHtml -Title 'Packages' -Body $parts -Kind 'report'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)][string]$Title, [Parameter(Mandatory)][string[]]$Body, [Parameter(Mandatory)][string]$Kind
    )

    $safeTitle = ConvertTo-PageText -Text $Title
    # The page may load nothing and send nothing. Its own style and its one script are in the file.
    $rules = "default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; base-uri 'none'; " +
    "form-action 'none'"
    @(
        '<!DOCTYPE html>'
        '<html lang="en"><head><meta charset="utf-8">'
        "<meta http-equiv=""Content-Security-Policy"" content=""$rules"">"
        "<meta name=""generator"" content=""Packager.Metrics $Kind"">"
        '<meta name="viewport" content="width=device-width"><meta name="robots" content="noindex">'
        "<title>$safeTitle</title><style>$script:PageStyle</style></head><body><main>"
        $Body
        '</main></body></html>'
    ) -join "`r`n"
}
