#Requires -Version 5.1
<#
.SYNOPSIS
    The part of Metrics that saves the totals of each day, for the trends and the monthly report.

.DESCRIPTION
    Show-Metric.ps1 loads this file, and it does nothing by itself. The totals go to the choices that everybody shares,
    because a day that nobody counted can't be added later. They hold counts only: no name of an app, a PC or a person.

    Each source has one entry for each day:
    day:2020-01-10:holes = { "at": "2020-01-10T09:00:00Z", "all": 86, "bad": 3, "unknown": 2 }

.EXAMPLE
    . .\Save-DayTotal.ps1
#>
[CmdletBinding()]
param()

# Older numbers would say something about a day on which nobody looked.
$script:MostHoursOld = 24
$script:MonthsOfDays = 13
$script:YearsOfMonths = 5
# The tool takes 1,000 in one answer.
$script:MostChanges = 900

function ConvertTo-UtcTime {
    <#
    .SYNOPSIS
        Returns a time of the question as a time in UTC. ConvertFrom-Json gives some as text and some as a time.
    .PARAMETER Time
        The time.
    .EXAMPLE
        ConvertTo-UtcTime -Time '2020-01-02T03:04:05Z'
    #>
    [CmdletBinding()]
    [OutputType([datetime])]
    param([Parameter(Mandatory)][object]$Time)

    if ($Time -is [datetime]) { return $Time.ToUniversalTime() }
    [datetimeoffset]::Parse($Time, [cultureinfo]::InvariantCulture).UtcDateTime
}

function Get-DayName {
    <#
    .SYNOPSIS
        Returns the name that the totals of one source and day are saved under.
    .PARAMETER Day
        The day.
    .PARAMETER Source
        Such as holes, newer, runs or place:Intune.
    .EXAMPLE
        Get-DayName -Day (Get-Date) -Source 'holes'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][datetime]$Day, [Parameter(Mandatory)][string]$Source)

    "day:$($Day.ToString('yyyy-MM-dd', [cultureinfo]::InvariantCulture)):$Source"
}

function Read-DayTotal {
    <#
    .SYNOPSIS
        Returns every saved total with its day, its source and its counts.
    .PARAMETER Choice
        The choices from the question. Others than the totals are left out.
    .EXAMPLE
        Read-DayTotal -Choice $question.choices
    #>
    [CmdletBinding()]
    param([AllowNull()][object]$Choice)

    if ($null -eq $Choice) { return }
    foreach ($entry in $Choice.PSObject.Properties) {
        # day, the date, and then the source, which can hold a colon itself.
        if ($entry.Name -notmatch '^day:(\d{4}-\d\d-\d\d):(.+)$') { continue }
        [PSCustomObject]@{
            Name = $entry.Name; Source = $Matches[2]
            Day = [datetime]::ParseExact($Matches[1], 'yyyy-MM-dd', [cultureinfo]::InvariantCulture)
            Count = $entry.Value | ConvertFrom-Json
        }
    }
}

function Measure-Deployment {
    <#
    .SYNOPSIS
        Counts for one place, such as Intune, where it is behind our version and where the app is missing.
    .PARAMETER Package
        The packages in use, from Get-PackageState.
    .PARAMETER Row
        What the place has.
    .EXAMPLE
        Measure-Deployment -Package $inUse -Row $supply.rows
    #>
    [CmdletBinding()]
    [OutputType([Collections.Specialized.OrderedDictionary])]
    param(
        [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Package,
        [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Row
    )

    $tags = @(foreach ($one in $Package) {
            (Get-PlaceState -Package $one -Row @($Row | Where-Object { $_.package -eq $one.Key })).Tag
        })
    [ordered]@{
        all = $Package.Count; bad = @($tags -eq 'behind').Count; unknown = @($tags -eq 'unclear').Count
        missing = @($tags -eq 'missing').Count
    }
}

function Measure-Hole {
    <#
    .SYNOPSIS
        Counts the packages whose live version has a known security hole, and how severe the worst one is.
    .PARAMETER Package
        The packages in use, from Get-PackageState.
    .PARAMETER Row
        What the list of security holes says.
    .EXAMPLE
        Measure-Hole -Package $inUse -Row $supply.rows
    #>
    [CmdletBinding()]
    [OutputType([Collections.Specialized.OrderedDictionary])]
    param(
        [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Package,
        [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Row
    )

    $states = @(foreach ($one in $Package) {
            Get-HoleState -Package $one -Row @($Row | Where-Object { $_.package -eq $one.Key })
        })
    $bad = @($states | Where-Object { $_.Tag -eq 'holes' })
    [ordered]@{
        all = $Package.Count; bad = $bad.Count; unknown = @($states | Where-Object { $_.Tag -eq 'unchecked' }).Count
        critical = @($bad | Where-Object { $_.Text -like 'Critical*' }).Count
        high = @($bad | Where-Object { $_.Text -like 'High*' }).Count
        attacked = @($bad | Where-Object { $_.IsAttacked }).Count
    }
}

function Measure-NewerVersion {
    <#
    .SYNOPSIS
        Counts the packages with a newer version out than our live one.
    .PARAMETER Package
        The packages in use, from Get-PackageState.
    .PARAMETER Row
        The newest version of each package, where one was found.
    .EXAMPLE
        Measure-NewerVersion -Package $inUse -Row $supply.rows
    #>
    [CmdletBinding()]
    [OutputType([Collections.Specialized.OrderedDictionary])]
    param(
        [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Package,
        [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Row
    )

    $results = @(foreach ($one in $Package) {
            $found = $Row | Where-Object { $_.package -eq $one.Key } | Select-Object -First 1
            $result = Compare-AppVersion -Version (Get-Entry -Row $found -Name 'version') -Our $one.Live.version
            if ($result) { $result } else { 'Unclear' }
        })
    [ordered]@{
        all = $Package.Count; bad = @($results -eq 'Newer').Count; unknown = @($results -eq 'Unclear').Count
    }
}

function Get-SupplyTotal {
    <#
    .SYNOPSIS
        Returns the totals of one source: the name of the source, a text for people, and the counts.
    .PARAMETER Supply
        What one plugin supplied.
    .PARAMETER Package
        The packages in use, from Get-PackageState.
    .EXAMPLE
        Get-SupplyTotal -Supply $question.data[0] -Package $inUse
    #>
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param(
        [Parameter(Mandatory)][object]$Supply,
        [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Package
    )

    $these = @{ Package = $Package; Row = @($Supply.rows | Where-Object { $_ }) }
    $source, $title, $word, $count = switch ($Supply.format) {
        'deployment' {
            "place:$($Supply.place)", $Supply.place, 'have an older version there', (Measure-Deployment @these)
        }
        'vulnerability' { 'holes', 'Security holes', 'have a known security hole', (Measure-Hole @these) }
        'availableVersion' { 'newer', 'Newer versions', 'have a newer version out', (Measure-NewerVersion @these) }
        default { return }
    }
    $text = "$($count.bad) of $($count.all) packages $word"
    if ($count['missing']) { $text += ", $($count.missing) are missing there" }
    if ($count.unknown) { $text += ", $($count.unknown) not known" }
    [PSCustomObject]@{ Source = $source; Title = $title; Text = $text; Count = $count }
}

function Get-RunTotal {
    <#
    .SYNOPSIS
        Returns the runs and the failed runs of each day, from the results of packages on the PCs.
    .PARAMETER Row
        The rows about runs.
    .EXAMPLE
        Get-RunTotal -Row $supply.rows
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Row)

    foreach ($day in $Row | Group-Object -Property day) {
        $bad = @($day.Group | Where-Object { $_.isFailure })
        [PSCustomObject]@{
            Day = [datetime]::ParseExact($day.Name, 'yyyy-MM-dd', [cultureinfo]::InvariantCulture)
            Count = [ordered]@{
                all = [long]($day.Group | Measure-Object -Property runs -Sum).Sum
                bad = if ($bad.Count -gt 0) { [long]($bad | Measure-Object -Property runs -Sum).Sum } else { 0 }
            }
        }
    }
}

function Get-RunChange {
    <#
    .SYNOPSIS
        Returns the days with more runs than were saved, as the changes to save.
    .PARAMETER Row
        The rows about runs.
    .PARAMETER Saved
        The saved totals by their name.
    .PARAMETER Now
        The time to tell the age of a day by.
    .EXAMPLE
        Get-RunChange -Row $supply.rows -Saved @{}
    #>
    [CmdletBinding()]
    [OutputType([Collections.Specialized.OrderedDictionary])]
    param(
        [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Row,
        [Parameter(Mandatory)][hashtable]$Saved,
        [datetime]$Now = (Get-Date)
    )

    $changes = [ordered]@{}
    $limit = $Now.Date.AddMonths(-$script:MonthsOfDays)
    foreach ($day in Get-RunTotal -Row $Row | Where-Object { $_.Day -ge $limit }) {
        $name = Get-DayName -Day $day.Day -Source 'runs'
        # Results are deleted after a while. What is left of a day then must not replace the whole day.
        if ($Saved[$name] -and $Saved[$name].Count.all -ge $day.Count.all) { continue }
        $changes[$name] = $day.Count | ConvertTo-Json -Compress
    }
    $changes
}

function Get-OldTotal {
    <#
    .SYNOPSIS
        Returns the names of totals that are not kept any longer.
    .DESCRIPTION
        Each day stays for 13 months. Before that, only the last day of each month that was counted stays, for 5 years.
    .PARAMETER Total
        The saved totals, from Read-DayTotal.
    .PARAMETER Now
        The time to tell the age by.
    .EXAMPLE
        Get-OldTotal -Total $saved
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Total, [datetime]$Now = (Get-Date))

    # Whole months, so that the last day of a month is known before its other days go.
    $firstOfMonth = $Now.Date.AddDays(1 - $Now.Day)
    $firstDay = $firstOfMonth.AddMonths(-$script:MonthsOfDays)
    $firstMonth = $firstOfMonth.AddYears(-$script:YearsOfMonths)
    $old = $Total | Where-Object { $_.Day -lt $firstDay }
    foreach ($month in $old | Group-Object -Property Source, { $_.Day.ToString('yyyy-MM') }) {
        $last = $month.Group | Sort-Object -Property Day | Select-Object -Last 1
        $month.Group | Where-Object { $_.Name -ne $last.Name -or $_.Day -lt $firstMonth } |
            ForEach-Object { $_.Name }
    }
}

function Get-TotalPlan {
    <#
    .SYNOPSIS
        Says for each source whether its totals can be saved, and lists what changes.
    .PARAMETER Question
        What the tool asked.
    .PARAMETER Now
        The time to tell the age of the sources by.
    .EXAMPLE
        Get-TotalPlan -Question $question
    #>
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param([Parameter(Mandatory)][object]$Question, [datetime]$Now = (Get-Date))

    $inUse = @(Get-PackageState -Package @($Question.packages) | Where-Object { $_.IsInUse })
    $saved = @{}
    Read-DayTotal -Choice (Get-Entry -Row $Question -Name 'choices') | ForEach-Object { $saved[$_.Name] = $_ }
    $changes = [ordered]@{}
    $rows = New-Object -TypeName System.Collections.Generic.List[hashtable]
    $skipped = New-Object -TypeName System.Collections.Generic.List[string]
    $done = @{}
    # The newest answer about a source comes first, and only that one counts.
    foreach ($supply in $Question.data | Sort-Object -Property { ConvertTo-UtcTime -Time $_.takenAt } -Descending) {
        $at = ConvertTo-UtcTime -Time $supply.takenAt
        $stamp = $at.ToString('yyyy-MM-ddTHH:mm:ssZ', [cultureinfo]::InvariantCulture)
        $age = Get-AgeText -Time $supply.takenAt -Now $Now
        if ($supply.format -eq 'runResult') {
            if ($done['runs']) { continue }
            $done['runs'] = $true
            $days = Get-RunChange -Row @($supply.rows) -Saved $saved -Now $Now
            foreach ($name in $days.Keys) { $changes[$name] = $days[$name] }
            $rows.Add(@{ name = 'Failed runs'; value = "$($days.Count) days are new or have more runs" })
            continue
        }
        $total = Get-SupplyTotal -Supply $supply -Package $inUse
        if (-not $total -or $done[$total.Source]) { continue }
        $done[$total.Source] = $true
        $name = Get-DayName -Day $at.ToLocalTime() -Source $total.Source
        if ($saved[$name] -and (ConvertTo-UtcTime -Time $saved[$name].Count.at) -ge $at) {
            $rows.Add(@{ name = $total.Title; value = "Saved already, counted $age" })
        } elseif (($Now.ToUniversalTime() - $at).TotalHours -gt $script:MostHoursOld) {
            $rows.Add(@{ name = $total.Title; value = "Too old to save, counted $age. Start $($supply.supplierName)." })
            $skipped.Add($total.Title)
        } else {
            $total.Count.Insert(0, 'at', $stamp)
            $changes[$name] = $total.Count | ConvertTo-Json -Compress
            $rows.Add(@{ name = $total.Title; value = "$($total.Text), counted $age" })
        }
    }
    foreach ($name in Get-OldTotal -Total @($saved.Values) -Now $Now) {
        # An empty text removes an entry. What doesn't fit goes the next time.
        if ($changes.Count -lt $script:MostChanges) { $changes[$name] = '' }
    }
    [PSCustomObject]@{ Changes = $changes; Rows = $rows.ToArray(); Skipped = $skipped.ToArray() }
}

function Get-SaveAnswer {
    <#
    .SYNOPSIS
        Shows the totals first, and saves them after the button.
    .PARAMETER Question
        What the tool asked.
    .PARAMETER Now
        The time to tell the age of the sources by.
    .EXAMPLE
        Get-SaveAnswer -Question $question
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][object]$Question, [datetime]$Now = (Get-Date))

    $plan = Get-TotalPlan -Question $Question -Now $Now
    $new = @($plan.Changes.Values | Where-Object { $_ }).Count
    $first = 'Start Version check, CVE lookup or HexHerald first, and then this again within a day.'
    if ($plan.Rows.Count -eq 0) {
        return @{
            type = 'done'; result = 'warning'; heading = 'There is nothing to save'; next = $first
            text = 'No plugin supplied numbers on this PC yet.'
        }
    }
    if (-not (Get-Entry -Row $Question -Name 'state') -and $plan.Changes.Count -gt 0) {
        return @{
            type = 'page'; title = "Save today's totals"; button = '_Save the totals'; rows = $plan.Rows
            state = @{ isShown = $true }
            intro = 'Everybody who can open the Packages folder can see these counts. They name no app, no PC and no ' +
            'person. The trends and the monthly report need them, and a day that nobody counted stays empty.'
        }
    }
    $text = @($plan.Rows | ForEach-Object { "$($_.name): $($_.value)" }) -join "`n"
    $answer = @{ type = 'done'; result = 'success'; text = $text }
    $answer.heading = if ($new -gt 0) { 'The totals are saved' } else { 'Nothing is new since the last time' }
    if ($plan.Skipped.Count -gt 0) {
        $answer.result = 'warning'
        $answer.next = $first
        if ($new -eq 0) { $answer.heading = 'Nothing was saved' }
    }
    if ($plan.Changes.Count -gt 0) { $answer.choices = $plan.Changes }
    $answer
}
