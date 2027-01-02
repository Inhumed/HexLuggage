#Requires -Version 5.1
<#
.SYNOPSIS
    The plugin Metrics: compares our packages with what other plugins found in Intune, in BMC and on lists of security
    holes.

.DESCRIPTION
    The packaging tool starts this script with one question as JSON on standard input, and reads the answer as a line of
    JSON from standard output. docs\plugins.md explains both. It reads nothing but the question and connects to
    nothing. It writes the monthly report, the dashboard and the script for a scheduled task, each in a folder that the
    person chooses.

    What nobody supplied, or what can't be compared, shows as not known. It never counts as 0 or as good.

.EXAMPLE
    packager plugin try .\Plugins\Packager.Metrics show --packages D:\TestPackages

.NOTES
    It runs as the person who uses the tool, without administrator rights.
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module -Name (Join-Path $PSScriptRoot 'Packager.Plugin.psm1') -Force
# The rest of this plugin. These files hold only functions.
. (Join-Path $PSScriptRoot 'Save-DayTotal.ps1')
. (Join-Path $PSScriptRoot 'Write-CountSchedule.ps1')
. (Join-Path $PSScriptRoot 'Measure-Trend.ps1')
. (Join-Path $PSScriptRoot 'Write-WebPage.ps1')
. (Join-Path $PSScriptRoot 'Write-MonthReport.ps1')
. (Join-Path $PSScriptRoot 'Write-Dashboard.ps1')

$script:NotKnown = 'Not known'
# These have a column also when no plugin supplies them, so that the gap shows.
$script:UsualPlaces = 'Intune', 'BMC'
$script:Counts = 'installed', 'failed', 'pending'

function Get-HiddenPlace {
    <#
    .SYNOPSIS
        Returns the deployment systems that the person who asks doesn't use, such as BMC. An older tool never says so.
    .PARAMETER Question
        What the tool asked.
    .EXAMPLE
        Get-HiddenPlace -Question $question
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][object]$Question)

    Get-Entry -Row $Question -Name 'hiddenSystems' | Where-Object { $_ }
}

function Get-Entry {
    <#
    .SYNOPSIS
        Returns one entry of a row, or nothing when the row doesn't have it.
    .PARAMETER Row
        The row.
    .PARAMETER Name
        The entry.
    .EXAMPLE
        Get-Entry -Row $row -Name 'failed'
    #>
    [CmdletBinding()]
    param([AllowNull()][object]$Row, [Parameter(Mandatory)][string]$Name)

    if ($null -eq $Row) { return }
    $entry = $Row.PSObject.Properties[$Name]
    if ($null -ne $entry) { $entry.Value }
}

function Compare-AppVersion {
    <#
    .SYNOPSIS
        Says whether a version is Older, Same or Newer than ours, or returns nothing when nobody can tell.
    .DESCRIPTION
        Only numbers with dots can be compared. 1.2 is the same as 1.2.0.0.
    .PARAMETER Version
        The version that was found.
    .PARAMETER Our
        The version that we published.
    .EXAMPLE
        Compare-AppVersion -Version '8.9.7' -Our '8.9.10'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([AllowNull()][AllowEmptyString()][string]$Version, [AllowNull()][AllowEmptyString()][string]$Our)

    $both = foreach ($text in $Version, $Our) {
        # One to four numbers with dots between them, and nothing else.
        if ($text -notmatch '^\d{1,9}(\.\d{1,9}){0,3}$') { return }
        $parts = @($text -split '\.') + '0', '0', '0'
        [version]($parts[0..3] -join '.')
    }
    if ($both[0] -lt $both[1]) { 'Older' } elseif ($both[0] -gt $both[1]) { 'Newer' } else { 'Same' }
}

function Get-AgeText {
    <#
    .SYNOPSIS
        Says in words how long ago something was.
    .PARAMETER Time
        When it was.
    .PARAMETER Now
        The time to compare with.
    .EXAMPLE
        Get-AgeText -Time '2020-01-02T03:04:05Z'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][object]$Time, [datetime]$Now = (Get-Date))

    $at = if ($Time -is [datetime]) { $Time.ToUniversalTime() } else {
        [datetimeoffset]::Parse($Time, [cultureinfo]::InvariantCulture).UtcDateTime
    }
    $age = $Now.ToUniversalTime() - $at
    $number, $unit = if ($age.TotalDays -ge 1) { [int][math]::Floor($age.TotalDays), 'day' }
    elseif ($age.TotalHours -ge 1) { [int][math]::Floor($age.TotalHours), 'hour' }
    else { [int][math]::Max(0, [math]::Floor($age.TotalMinutes)), 'minute' }
    '{0} {1}{2} ago' -f $number, $unit, $(if ($number -ne 1) { 's' })
}

function Get-PackageState {
    <#
    .SYNOPSIS
        Returns one entry for each package, with its live version and the build that waits.
    .PARAMETER Package
        Every version of every package, from the question.
    .EXAMPLE
        Get-PackageState -Package $question.packages
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Package)

    foreach ($group in $Package | Group-Object -Property { "$($_.type)/$($_.name)" }) {
        $live = $group.Group | Where-Object { $_.isLive } | Select-Object -First 1
        $build = $group.Group | Where-Object { -not $_.id } | Select-Object -First 1
        # A package with only past versions was taken out of use.
        if (-not $live -and -not $build) { continue }
        [PSCustomObject]@{
            Key = $group.Name; Name = $group.Group[0].name; Live = $live; Build = $build
            IsInUse = $null -ne $live -and $live.status -ne 'Legacy'
        }
    }
}

function Get-PlaceState {
    <#
    .SYNOPSIS
        Compares one package with one place, such as Intune.
    .PARAMETER Package
        The package, from Get-PackageState.
    .PARAMETER Row
        What the place has for this package. It can have several apps for one package, or none.
    .EXAMPLE
        Get-PlaceState -Package $package -Row $rows
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][object]$Package,
        [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Row
    )

    $our = if ($Package.Live) { $Package.Live.version } else { '' }
    $state = @{ Text = ''; Tag = ''; Detail = ''; Installed = $null; Failed = $null; Pending = $null }
    if ($Row.Count -eq 0) {
        $state.Text = 'Not there'
        if ($Package.IsInUse) { $state.Tag = 'missing' }
        return [PSCustomObject]$state
    }
    foreach ($count in $script:Counts) {
        $known = @($Row | ForEach-Object { Get-Entry -Row $_ -Name $count })
        # A sum without one of the apps would look complete.
        if ($known.Count -eq $Row.Count) { $state[$count] = ($known | Measure-Object -Sum).Sum }
    }
    $versions = @($Row | ForEach-Object { "$(Get-Entry -Row $_ -Name 'version')" })
    $state.Text = @($versions | ForEach-Object { if ($_) { $_ } else { $script:NotKnown } } |
            Select-Object -Unique) -join ', '
    $results = @(foreach ($version in $versions) {
            $result = Compare-AppVersion -Version $version -Our $our
            if ($result) { $result } else { 'Unclear' }
        })
    if ($Package.IsInUse) {
        # One app with our version is enough, because an older one can be kept beside it on purpose.
        $isCurrent = @($results | Where-Object { $_ -in 'Same', 'Newer' }).Count -gt 0
        if (-not $isCurrent) { $state.Tag = if ($results -contains 'Unclear') { 'unclear' } else { 'behind' } }
    }
    $state.Detail = @(foreach ($app in $Row) {
            $version = "$(Get-Entry -Row $app -Name 'version')"
            "$($app.externalName) $(if ($version) { $version } else { '(version not known)' })"
        }) -join '; '
    [PSCustomObject]$state
}

function Get-HoleState {
    <#
    .SYNOPSIS
        Says what is known about security holes in the live version of a package.
    .PARAMETER Package
        The package, from Get-PackageState.
    .PARAMETER Row
        The rows for this package.
    .EXAMPLE
        Get-HoleState -Package $package -Row $rows
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][object]$Package,
        [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Row
    )

    $state = @{
        Text = $script:NotKnown; Tag = 'unchecked'; IsAttacked = $false; FixedIn = ''; Detail = ''
        Severity = ''; Cve = ''; Total = 0; Order = 0
    }
    if (-not $Package.Live) { $state.Text = ''; $state.Tag = ''; return [PSCustomObject]$state }
    # An answer about another version says nothing about this one.
    $own = @($Row | Where-Object { $_.publishedId -eq $Package.Live.id })
    if ($own.Count -eq 0) {
        if ($Row.Count -gt 0) { $state.Detail = "Security holes were looked up for $($Row[0].version) only." }
        return [PSCustomObject]$state
    }
    $order = 'Critical', 'High', 'Medium', 'Low', 'None', 'Unknown'
    $affected = @($own | Where-Object { $_.result -eq 'Affected' } | Sort-Object -Property @(
            @{ Expression = { -not $_.attacked } }, @{ Expression = { $order.IndexOf([string]$_.severity) } }, 'cve'))
    if ($affected.Count -eq 0) {
        $isUnclear = @($own | Where-Object { $_.result -eq 'Check by hand' }).Count -gt 0
        $state.Text = if ($isUnclear) { 'Check by hand' } else { $own[0].result }
        if ($state.Text -eq 'None found') {
            $state.Tag = ''
            $state.Detail = 'No known security hole names this version. That is no promise that it is safe.'
        }
        return [PSCustomObject]$state
    }
    $worst = $affected[0]
    $state.Tag = 'holes'
    $state.IsAttacked = [bool]$worst.attacked
    $state.FixedIn = "$(Get-Entry -Row $worst -Name 'fixedIn')"
    $state.Text = "$($worst.severity)$(if ($worst.attacked) { ', attacked' }), $($worst.cve)"
    $state.Severity = [string]$worst.severity
    $state.Cve = [string]$worst.cve
    # Attacked ones come first, and then the most severe.
    $state.Order = $order.IndexOf($state.Severity) + $(if ($worst.attacked) { 0 } else { $order.Count })
    $total = Get-Entry -Row $worst -Name 'total'
    $state.Total = if ($null -ne $total) { [int]$total } else { $affected.Count }
    $state.Detail = @(
        "Worst security hole: $($worst.cve), $($worst.severity), from $($worst.basis)."
        if ($worst.attacked) { 'It is attacked in real life.' }
        if ($state.FixedIn) { "Version $($state.FixedIn) fixes it." } else { 'No version that fixes it is known.' }
        "Known for this version: $($state.Total)."
    ) -join ' '
    [PSCustomObject]$state
}

function Get-RunState {
    <#
    .SYNOPSIS
        Sums up what the package returned on the PCs: a text, how many runs failed, and the details.
    .PARAMETER Row
        The rows about runs for this package.
    .EXAMPLE
        Get-RunState -Row $rows
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Row)

    if ($Row.Count -eq 0) { return [PSCustomObject]@{ Text = 'No runs'; Failed = 0; Detail = '' } }
    $all = ($Row | Measure-Object -Property runs -Sum).Sum
    $bad = @($Row | Where-Object { $_.isFailure })
    $failed = if ($bad.Count -gt 0) { ($bad | Measure-Object -Property runs -Sum).Sum } else { 0 }
    $codes = @($bad | Group-Object -Property exitCode | ForEach-Object {
            [PSCustomObject]@{ Code = $_.Name; Runs = ($_.Group | Measure-Object -Property runs -Sum).Sum }
        } | Sort-Object -Property Runs -Descending | Select-Object -First 5 | ForEach-Object {
            "code $($_.Code) $($_.Runs) times"
        }) -join ', '
    $detail = if ($failed) { "On the PCs, $failed of $all runs failed: $codes." }
    [PSCustomObject]@{ Text = "$failed of $all"; Failed = $failed; Detail = $detail }
}

function Get-RunChart {
    <#
    .SYNOPSIS
        Returns the chart with the failed runs for each day, up to the day when they were counted.
    .PARAMETER Row
        All rows about runs.
    .PARAMETER LastDay
        The day when they were counted.
    .PARAMETER Days
        How many days.
    .EXAMPLE
        Get-RunChart -Row $rows -LastDay (Get-Date)
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param(
        [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Row,
        [Parameter(Mandatory)][datetime]$LastDay,
        [int]$Days = 14
    )

    $byDay = @{}
    foreach ($entry in $Row | Where-Object { $_.isFailure }) { $byDay[$entry.day] += [int]$entry.runs }
    $bars = for ($back = $Days - 1; $back -ge 0; $back--) {
        $day = $LastDay.Date.AddDays(-$back)
        $key = $day.ToString('yyyy-MM-dd', [cultureinfo]::InvariantCulture)
        @{ title = [string]$day.Day; value = [int]$byDay[$key] }
    }
    @{
        title = 'Failed runs for each day'; kind = 'days'; bars = @($bars)
        text = "The $Days days up to the last count, by day of the month. Also of packages that are not in this list."
    }
}

function Get-MetricRow {
    <#
    .SYNOPSIS
        Returns a row of the table for one package, and where it belongs in the order.
    .PARAMETER Package
        The package, from Get-PackageState.
    .PARAMETER Place
        The names of the places with a column.
    .PARAMETER Deployment
        For each place that was supplied, its rows by package.
    .PARAMETER Hole
        The rows about security holes by package. Nothing when no plugin supplies them.
    .PARAMETER Run
        The rows about runs by package. Nothing when no plugin supplies them.
    .EXAMPLE
        Get-MetricRow -Package $package -Place 'Intune' -Deployment @{} -Hole $null
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param(
        [Parameter(Mandatory)][object]$Package,
        [Parameter(Mandatory)][AllowEmptyCollection()][string[]]$Place,
        [Parameter(Mandatory)][hashtable]$Deployment,
        [AllowNull()][hashtable]$Hole,
        [AllowNull()][hashtable]$Run
    )

    $cells = @{ package = $Package.Name; version = if ($Package.Live) { $Package.Live.version } else { '' } }
    $tags = New-Object -TypeName System.Collections.Generic.List[string]
    $details = New-Object -TypeName System.Collections.Generic.List[string]
    $sums = @{}
    # A whole number here would make PowerShell round each share to one.
    $share = [double]0
    for ($number = 0; $number -lt $Place.Count; $number++) {
        $name = $Place[$number]
        if (-not $Deployment.ContainsKey($name)) { $cells["place$number"] = $script:NotKnown; continue }
        $state = Get-PlaceState -Package $Package -Row @($Deployment[$name][$Package.Key] | Where-Object { $_ })
        $cells["place$number"] = $state.Text
        if ($state.Tag) { $tags.Add($state.Tag) }
        if ($state.Detail) { $details.Add("${name}: $($state.Detail).") }
        foreach ($count in $script:Counts) {
            if ($null -ne $state.$count) { $sums[$count] = [long]$sums[$count] + $state.$count }
        }
        if ($state.Failed -gt 0) {
            $tags.Add('failing')
            if ($null -eq $state.Installed -or $null -eq $state.Pending) {
                # A share of the failed ones alone would always be all of them.
                $details.Add("$name reports $($state.Failed) failed. Of how many PCs is not known.")
                continue
            }
            $all = $state.Failed + $state.Installed + $state.Pending
            $share = [math]::Max($share, $state.Failed / $all)
            $details.Add("$name reports $($state.Failed) failed of $all PCs ($('{0:p0}' -f ($state.Failed / $all))).")
        }
    }
    # Without any place there are no columns for these.
    foreach ($count in $script:Counts | Where-Object { $Place.Count -gt 0 }) {
        $cells[$count] = if ($sums.ContainsKey($count)) { [string]$sums[$count] } else { $script:NotKnown }
    }

    $holes = [PSCustomObject]@{ Text = $script:NotKnown; Tag = ''; IsAttacked = $false; FixedIn = ''; Detail = '' }
    if ($null -ne $Hole) {
        $holes = Get-HoleState -Package $Package -Row @($Hole[$Package.Key] | Where-Object { $_ })
    }
    $cells.hole = $holes.Text
    $cells.fixedIn = $holes.FixedIn
    if ($holes.Tag) { $tags.Add($holes.Tag) }
    if ($holes.Detail) { $details.Add($holes.Detail) }

    if ($null -ne $Run) {
        $runs = Get-RunState -Row @($Run[$Package.Key] | Where-Object { $_ })
        $cells.runs = $runs.Text
        if ($runs.Detail) { $details.Add($runs.Detail) }
        if ($runs.Failed -gt 0) { $tags.Add('runs') }
    }

    if ($Package.Build) {
        $cells.waiting = "$($Package.Build.version) is built"
        $details.Add("Version $($Package.Build.version) is built, but not published.")
        $tags.Add('waiting')
    } elseif ($Package.Live.status -eq 'Published') {
        $cells.waiting = 'Not validated'
        $details.Add('The live version is published, but nobody has validated it.')
        $tags.Add('waiting')
    }

    $isKnown = @($cells.Values | Where-Object { $_ -eq $script:NotKnown }).Count -eq 0
    $problems = @($tags | Where-Object { $_ -ne 'unchecked' })
    $state = if ($holes.IsAttacked) { 'error' } elseif ($problems.Count -gt 0) { 'warning' }
    elseif ($isKnown -and $tags.Count -eq 0 -and $holes.Text -eq 'None found') { 'success' } else { 'info' }
    @{
        row = @{
            cells = $cells; state = $state; tags = [string[]]@($tags | Select-Object -Unique)
            detail = $details -join "`n"
        }
        # The most urgent first: attacked, other holes, failing by share of PCs, and then the rest.
        order = if ($holes.IsAttacked) { 4 } elseif ($tags -contains 'holes') { 3 } elseif ($share) { 1 + $share }
        elseif ($problems.Count -gt 0) { 1 } else { 0 }
    }
}

function Get-MetricNumber {
    <#
    .SYNOPSIS
        Returns one of the numbers on top of the page.
    .PARAMETER Title
        Its title.
    .PARAMETER Text
        What it counts.
    .PARAMETER Tag
        The tag of the rows that it counts.
    .PARAMETER Row
        The rows of the table.
    .PARAMETER Missing
        What was not supplied. With everything missing, the number is not known.
    .PARAMETER IsKnown
        Whether anything was supplied for it.
    .PARAMETER UnclearTag
        The tag of rows that nobody could check or compare.
    .EXAMPLE
        Get-MetricNumber -Title 'Waiting' -Text 'Built, but not published' -Tag 'waiting' -Row $rows -IsKnown $true
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param(
        [Parameter(Mandatory)][string]$Title,
        [Parameter(Mandatory)][string]$Text,
        [Parameter(Mandatory)][string]$Tag,
        [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Row,
        [AllowEmptyCollection()][string[]]$Missing = @(),
        [Parameter(Mandatory)][bool]$IsKnown,
        [string]$UnclearTag = ''
    )

    $gap = if ($Missing.Count -gt 0) { " $($Missing -join ' and ') not known." }
    if (-not $IsKnown) {
        return @{ title = $Title; value = $script:NotKnown; text = "$Text. No plugin supplies it yet." }
    }
    $unclear = if ($UnclearTag) { @($Row | Where-Object { $_.tags -contains $UnclearTag }).Count } else { 0 }
    if ($unclear -gt 0) { $gap = " $unclear not known.$gap" }
    $found = @($Row | Where-Object { $_.tags -contains $Tag }).Count
    @{ title = $Title; value = [string]$found; text = "$Text.$gap"; tag = $Tag }
}

function Get-MetricPage {
    <#
    .SYNOPSIS
        Makes the page: the numbers on top, how old each source is, and the table.
    .PARAMETER Question
        What the tool asked.
    .PARAMETER Now
        The time to tell the age of the sources by.
    .EXAMPLE
        Get-MetricPage -Question $question
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][object]$Question, [datetime]$Now = (Get-Date))

    $hidden = @(Get-HiddenPlace -Question $Question)
    $usual = @($script:UsualPlaces | Where-Object { $_ -notin $hidden })
    $deployment = @{}
    $hole = $null
    $run = $null
    $allRuns = @()
    $countedAt = $null
    $sources = New-Object -TypeName System.Collections.Generic.List[hashtable]
    # The newest versions are only for the totals of the day. Version check has a page of its own for them.
    foreach ($supply in $Question.data | Where-Object { $_.format -ne 'availableVersion' } |
            Sort-Object -Property format, place) {
        if ($supply.format -eq 'deployment' -and $supply.place -in $hidden) { continue }
        $byPackage = @{}
        foreach ($row in @($supply.rows | Where-Object { $_.package })) {
            $byPackage[$row.package] = @($byPackage[$row.package] | Where-Object { $_ }) + $row
        }
        if ($supply.format -eq 'deployment') {
            # Two plugins can know the same place. The newer answer counts.
            if ($deployment.ContainsKey($supply.place) -and $supply.takenAt -lt $deployment[$supply.place].takenAt) {
                continue
            }
            $deployment[$supply.place] = $byPackage
            $deployment[$supply.place].takenAt = $supply.takenAt
        } elseif ($supply.format -eq 'runResult') {
            # Two plugins that count the same runs would double them. The newer answer counts.
            if ($null -ne $run -and $supply.takenAt -lt $countedAt) { continue }
            $run = $byPackage
            $allRuns = @($supply.rows)
            $countedAt = $supply.takenAt
        } else {
            if ($null -eq $hole) { $hole = @{} }
            foreach ($key in $byPackage.Keys) {
                $hole[$key] = @($hole[$key] | Where-Object { $_ }) + $byPackage[$key]
            }
        }
        $sources.Add(@{
                name = if ($supply.format -eq 'vulnerability') { "Holes: $($supply.place)" } else { $supply.place }
                value = "$(Get-AgeText -Time $supply.takenAt -Now $Now), from $($supply.supplierName) " +
                "$($supply.supplierVersion)"
            })
    }
    $missing = @($usual | Where-Object { -not $deployment.ContainsKey($_) })
    foreach ($name in $missing) {
        $sources.Add(@{ name = $name; value = "$script:NotKnown. No plugin supplies it yet." })
    }
    if ($null -eq $hole) {
        $sources.Add(@{ name = 'Security holes'; value = "$script:NotKnown. No plugin supplies them yet." })
    }
    if ($null -eq $run) {
        $sources.Add(@{ name = 'Package results'; value = "$script:NotKnown. No plugin supplies them yet." })
    }

    $others = @($deployment.Keys | Where-Object { $_ -notin $usual } | Sort-Object)
    $places = $usual + $others
    $hasPlace = $places.Count -gt 0
    $common = @{ Place = $places; Deployment = $deployment; Hole = $hole; Run = $run }
    $made = @(Get-PackageState -Package @($Question.packages) | ForEach-Object { Get-MetricRow -Package $_ @common } |
            Sort-Object -Property @{ Expression = { $_.order }; Descending = $true },
            @{ Expression = { $_.row.cells.package } })
    $rows = @($made | ForEach-Object { $_.row })

    $columns = @(
        @{ key = 'package'; title = 'Package' }
        @{ key = 'version'; title = 'Our version'; kind = 'version' }
        for ($number = 0; $number -lt $places.Count; $number++) {
            @{ key = "place$number"; title = "In $($places[$number])"; kind = 'version' }
        }
        if ($hasPlace) {
            @{ key = 'installed'; title = 'Installed'; kind = 'number' }
            @{ key = 'failed'; title = 'Failed'; kind = 'number' }
            @{ key = 'pending'; title = 'Pending'; kind = 'number' }
        }
        if ($null -ne $run) { @{ key = 'runs'; title = 'Failed runs'; kind = 'number' } }
        @{ key = 'hole'; title = 'Worst security hole' }
        @{ key = 'fixedIn'; title = 'Fixed in'; kind = 'version' }
        @{ key = 'waiting'; title = 'Waiting in the wizard' }
    )
    $there = @{ Row = $rows; Missing = $missing; IsKnown = $deployment.Count -gt 0 }
    $behind = @{
        Title = 'Behind'; Text = 'An older version than ours is there'; Tag = 'behind'; UnclearTag = 'unclear'
    }
    $absent = @{ Title = 'Not there yet'; Text = 'We published it, but it is missing there'; Tag = 'missing' }
    $failing = @{ Title = 'Failing'; Text = 'At least one PC reports a failed install'; Tag = 'failing' }
    $holes = @{
        Title = 'Known security holes'; Text = 'Our live version is affected'; Tag = 'holes'; Row = $rows
        IsKnown = $null -ne $hole; UnclearTag = 'unchecked'
    }
    $waiting = @{
        Title = 'Waiting in the wizard'; Text = 'Built but not published, or not validated'; Tag = 'waiting'
        Row = $rows; IsKnown = $true
    }
    $page = @{
        type = 'page'; title = 'Metrics'
        intro = 'Your packages, compared with what other plugins found last. Choose a number to see only its ' +
        'packages. Nothing refreshes by itself: start the plugin that supplies a source to get newer numbers.'
        numbers = @(
            if ($hasPlace) {
                Get-MetricNumber @behind @there
                Get-MetricNumber @absent @there
                Get-MetricNumber @failing @there
            }
            Get-MetricNumber @holes
            Get-MetricNumber @waiting
        )
        rows = $sources.ToArray()
        table = @{ columns = $columns; rows = $rows }
    }
    if ($null -ne $run) {
        $bad = @($allRuns | Where-Object { $_.isFailure })
        $sum = if ($bad.Count -gt 0) { ($bad | Measure-Object -Property runs -Sum).Sum } else { 0 }
        $unknown = @($bad | Where-Object { -not $_.package })
        $text = 'Installs, uninstalls and repairs that failed on the PCs.'
        if ($unknown.Count -gt 0) {
            $text += " $(($unknown | Measure-Object -Property runs -Sum).Sum) are of packages not in this list."
        }
        $page.numbers += @{ title = 'Failed runs'; value = [string]$sum; text = $text; tag = 'runs' }
        $last = if ($countedAt -is [datetime]) { $countedAt.ToLocalTime() } else {
            [datetimeoffset]::Parse($countedAt, [cultureinfo]::InvariantCulture).LocalDateTime
        }
        $page.charts = @(Get-RunChart -Row $allRuns -LastDay $last)
    }
    $page
}

# The tests load the functions with a dot, and then nothing should run.
if ($MyInvocation.InvocationName -ne '.') {
    $onError = @{
        ErrorHeading = 'The metrics could not be counted'
        ErrorNext = 'Start the plugins that supply the numbers again, and then this page. If it stays, send the log.'
    }
    $step = {
        param($Question)
        switch ([string](Get-Entry -Row $Question -Name 'action')) {
            'trends' { Get-TrendPage -Question $Question }
            'report' { Get-MonthAnswer -Question $Question }
            'dashboard' { Get-DashboardAnswer -Question $Question }
            'save' { Get-SaveAnswer -Question $Question }
            'schedule' { Get-ScheduleAnswer -Question $Question }
            default { Get-MetricPage -Question $Question }
        }
    }
    exit (Invoke-PluginStep -Step $step @onError)
}
