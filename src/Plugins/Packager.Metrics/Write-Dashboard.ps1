#Requires -Version 5.1
<#
.SYNOPSIS
    The part of Metrics that publishes the dashboard: one web page for people without the tool.

.DESCRIPTION
    Show-Metric.ps1 loads this file, and it does nothing by itself.

.EXAMPLE
    . .\Write-Dashboard.ps1
#>
[CmdletBinding()]
param()

$script:DashboardFile = 'packages.html'
$script:DashboardKind = 'dashboard'
$script:DashboardDays = 30
# The page tells its own age, because nobody else can when the PC that publishes it is off.
$script:AgeScript = @'
<script>
(function () {
  var box = document.getElementById('old');
  var days = Math.floor((Date.now() - Number(box.getAttribute('data-made'))) / 86400000);
  if (days >= 3) {
    box.textContent = 'This page is ' + days + ' days old. Ask the packaging team why no new one came.';
    box.hidden = false;
  }
}());
</script>
'@

function Get-DashboardPage {
    <#
    .SYNOPSIS
        Asks for the folder.
    .EXAMPLE
        Get-DashboardPage
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param()

    @{
        type = 'page'; title = 'Publish the dashboard'; button = '_Publish the page'; state = @{ isShown = $true }
        intro = 'This puts one web page in a folder, for people who do not have this tool. It names the apps with ' +
        'open security holes. Everybody who can open the folder can read them, so set the rights of the folder ' +
        'first. It names no person and no PC.'
        fields = @(@{
                key = 'folder'; title = 'Folder for the page'; kind = 'folder'; required = $true
                hint = "Such as a folder on a share, but not in the Packages folder. The page is $script:DashboardFile."
            })
    }
}

function Get-DashboardProblem {
    <#
    .SYNOPSIS
        Says what is wrong with the folder. Empty when nothing is.
    .PARAMETER Folder
        Where the page goes.
    .PARAMETER PackagesFolder
        The Packages folder, which readers of the page have no business in.
    .EXAMPLE
        Get-DashboardProblem -Folder $folder -PackagesFolder $question.packagesFolder
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Folder, [Parameter(Mandatory)][string]$PackagesFolder)

    if (-not (Test-Path -LiteralPath $Folder -PathType Container)) {
        return 'This folder is not there, or not reachable.'
    }
    $ends = [IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar
    $inside = [IO.Path]::GetFullPath($Folder).TrimEnd($ends) + $ends[0]
    $packages = [IO.Path]::GetFullPath($PackagesFolder).TrimEnd($ends) + $ends[0]
    if ($inside.StartsWith($packages, [StringComparison]::OrdinalIgnoreCase)) {
        return 'This is in the Packages folder. Choose another one, so that readers need no rights there.'
    }
    $file = Join-Path $Folder $script:DashboardFile
    $mark = "content=""Packager.Metrics $script:DashboardKind"""
    if ((Test-Path -LiteralPath $file) -and -not ([IO.File]::ReadAllText($file)).Contains($mark)) {
        return "It has a $script:DashboardFile that this tool did not make. Choose another folder."
    }
    ''
}

function Get-LatestNumber {
    <#
    .SYNOPSIS
        Returns the newest saved count of a source with its day, as a large number on the page.
    .PARAMETER Title
        What to call it.
    .PARAMETER Total
        The saved totals, from Read-DayTotal.
    .PARAMETER Source
        Such as holes or newer.
    .EXAMPLE
        Get-LatestNumber -Title 'Known security holes' -Total $saved -Source 'holes'
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param(
        [Parameter(Mandatory)][string]$Title,
        [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Total,
        [Parameter(Mandatory)][string]$Source
    )

    $last = $Total | Where-Object { $_.Source -eq $Source } | Sort-Object -Property Day | Select-Object -Last 1
    if (-not $last) { return @{ title = $Title; value = $script:NotKnown; text = 'Nobody saved a count yet.' } }
    $text = "Of $($last.Count.all) packages, counted $(ConvertTo-DayText -Day $last.Day)."
    if ($last.Count.unknown) { $text += " Not known: $($last.Count.unknown)." }
    @{ title = $Title; value = [string]$last.Count.bad; text = $text }
}

function Get-DashboardHtml {
    <#
    .SYNOPSIS
        Returns the whole dashboard as a web page.
    .PARAMETER Question
        What the tool asked.
    .PARAMETER Now
        The time when it is made.
    .EXAMPLE
        Get-DashboardHtml -Question $question
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][object]$Question, [datetime]$Now = (Get-Date))

    $saved = @(Read-DayTotal -Choice (Get-Entry -Row $Question -Name 'choices'))
    $packages = @($Question.packages)
    $first = $Now.AddDays(-$script:DashboardDays)
    $versions = @(Get-PublishedVersion -Package $packages -From $first -To $Now.AddDays(1))
    $numbers = @(
        @{
            title = 'Packages in use'; text = 'Live, without the ones marked as legacy.'
            value = [string]@(Get-PackageState -Package $packages | Where-Object { $_.IsInUse }).Count
        }
        Get-LatestNumber -Title 'Newer version out' -Total $saved -Source 'newer'
        Get-LatestNumber -Title 'Known security holes' -Total $saved -Source 'holes'
        @{
            title = 'Published'; value = [string]$versions.Count
            text = "New apps and updates in the last $script:DashboardDays days."
        }
    )
    $charts = (Get-TrendPage -Question $Question -Now $Now).charts | Where-Object { $_.title -ne 'Published versions' }
    $made = ([datetimeoffset]$Now).ToUnixTimeMilliseconds()
    $time = $Now.ToString('h:mm tt', [cultureinfo]::InvariantCulture)
    $body = @(
        "<p class=""warn"" id=""old"" role=""status"" data-made=""$made"" hidden></p>"
        '<h1>Software packages</h1>'
        "<p><b>Made on $(ConvertTo-DayText -Day $Now) at $time.</b> A new page comes about once a day.</p>"
        '<p><b>Internal:</b> it names apps with open security holes.</p>'
        Get-TileHtml -Number $numbers
        $charts | ForEach-Object { Get-ChartHtml -Chart $_ }
        Get-HoleHtml -Question $Question
        Get-PublishedHtml -Title 'Published lately' -Version $versions
        $script:AgeScript
    )
    Get-PageHtml -Title 'Software packages' -Body $body -Kind $script:DashboardKind
}

function Publish-PageFile {
    <#
    .SYNOPSIS
        Writes the page, or puts a new one in the place of the old one.
    .DESCRIPTION
        The new page is complete before the old one goes, so readers never see half of it. When it can't take the
        place, the old one comes back.
    .PARAMETER Path
        The page.
    .PARAMETER Html
        What is in it.
    .EXAMPLE
        Publish-PageFile -Path $file -Html $html
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][string]$Html)

    if (-not [IO.File]::Exists($Path)) { Write-PluginFile -Path $Path -Line $Html; return }
    $start = [IO.Path]::Combine([IO.Path]::GetDirectoryName($Path), "packages-$([guid]::NewGuid().ToString('N'))")
    $next = "$start.new"
    $old = "$start.old"
    try {
        Write-PluginFile -Path $next -Line $Html
        # File.Replace would do this in one step, but on a share it is denied to people with the right Change.
        [IO.File]::Move($Path, $old)
        try { [IO.File]::Move($next, $Path) } catch { [IO.File]::Move($old, $Path); throw }
    } finally {
        if ([IO.File]::Exists($next)) { [IO.File]::Delete($next) }
    }
    # Somebody can have an old one open. Then it goes the next time. 32 signs are the name that it got above.
    Get-ChildItem -LiteralPath ([IO.Path]::GetDirectoryName($Path)) -Filter 'packages-*.old' |
        Where-Object { $_.Name -match '^packages-[0-9a-f]{32}\.old$' } | Remove-Item -ErrorAction SilentlyContinue
}

function Get-DashboardAnswer {
    <#
    .SYNOPSIS
        Shows the page, and then publishes the dashboard.
    .PARAMETER Question
        What the tool asked.
    .PARAMETER Now
        The time when it is made.
    .EXAMPLE
        Get-DashboardAnswer -Question $question
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][object]$Question, [datetime]$Now = (Get-Date))

    if (-not (Get-Entry -Row $Question -Name 'state')) { return Get-DashboardPage }
    $folder = $Question.answers.folder
    $problem = Get-DashboardProblem -Folder $folder -PackagesFolder $Question.packagesFolder
    if ($problem) { return @{ type = 'problems'; problems = @{ folder = $problem } } }

    $html = Get-DashboardHtml -Question $Question -Now $Now
    try { Publish-PageFile -Path (Join-Path $folder $script:DashboardFile) -Html $html } catch {
        $text = Get-ErrorText -ErrorRecord $_
        Write-PluginLog -Level Error -Text "$text At: $($_.ScriptStackTrace)"
        return @{
            type = 'done'; result = 'error'; heading = 'The dashboard was not published'; text = $text
            next = "An older page stays as it was. Check that you can change files in $folder, and try again."
        }
    }
    Write-PluginLog -Text "Published the dashboard in $folder"
    @{
        type = 'done'; result = 'success'; heading = 'The dashboard is published'; folder = $folder
        text = "Readers open $script:DashboardFile. It names apps with open security holes, so check who can open " +
        'this folder.'
    }
}
