#Requires -Version 5.1
<#
.SYNOPSIS
    Uses one Packages folder from two PCs at the same moment, and checks that nobody's work gets lost.

.DESCRIPTION
    Start it on both PCs within five minutes of each other, once as person A and once as person B. They meet before
    each step through small files on the share, so the clocks don't matter. In each step, both change something that
    could get in the other's way. A command may be refused with a clear message. It may never say that it worked and
    lose the change, and never end with an error that the tool doesn't know.
    It installs nothing. Everything that it makes is in the folder that you give. On the PC of person A, the tool opens
    with that Packages folder afterwards, so use test PCs.

    Exit codes: 0 nothing was lost, 1 a check failed.

.PARAMETER Packager
    The command line of the tool, packager.exe.

.PARAMETER Folder
    An empty folder on a share where both can change files. Not the Packages folder that you work with.

.PARAMETER Person
    A or B. One PC is A and the other one B.

.PARAMETER Rounds
    How often the steps are repeated.

.EXAMPLE
    .\Test-SharedFolder.ps1 -Packager 'C:\Tool\packager.exe' -Folder '\\first-pc\test\shared' -Person A
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Packager,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Folder,
    [Parameter(Mandatory)][ValidateSet('A', 'B')][string]$Person,
    [ValidateRange(1, 100)][int]$Rounds = 10
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:Name = 'Sample.Shared'
$script:Other = if ($Person -eq 'A') { 'B' } else { 'A' }
$script:Packages = Join-Path $Folder 'Packages'
$script:Meet = Join-Path $Folder 'Meet'
$script:Failed = 0
$script:Refused = 0
$script:Worked = 0
# What the tool may answer when the other one was first.
$script:Refusals = ' is changing | is publishing or changing |Somebody changed these|is already published as' +
'|There is no build of|There is no package |It can become|Someone may have built it again'

function Wait-Other {
    <#
    .SYNOPSIS
        Says that this PC is at a step, and waits until the other one is there too.
    .PARAMETER Step
        The step's name. Each one is used once.
    .EXAMPLE
        Wait-Other -Step '1-notes'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Step)

    Set-Content -LiteralPath (Join-Path $script:Meet "$Step-$Person.txt") -Value 'here' -Encoding ASCII
    $theirs = Join-Path $script:Meet "$Step-$script:Other.txt"
    $end = (Get-Date).AddMinutes(5)
    while (-not (Test-Path -LiteralPath $theirs)) {
        if ((Get-Date) -gt $end) { throw "The other PC did not come to step $Step within 5 minutes." }
        Start-Sleep -Milliseconds 50
    }
}

function Invoke-Packager {
    <#
    .SYNOPSIS
        Runs the tool and returns its exit code and what it said.
    .PARAMETER Arguments
        The arguments, without the Packages folder.
    .EXAMPLE
        Invoke-Packager -Arguments 'list'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string[]]$Arguments)

    # Windows PowerShell 5.1 turns what a program writes as an error into an error of its own.
    $ErrorActionPreference = 'Continue'
    $text = (& $Packager @Arguments --packages $script:Packages 2>&1 | ForEach-Object { "$_" }) -join "`n"
    [PSCustomObject]@{ Code = $LASTEXITCODE; Text = $text }
}

function Write-Check {
    <#
    .SYNOPSIS
        Prints one check and counts it when it failed.
    .PARAMETER Name
        What should be true.
    .PARAMETER IsRight
        Whether it is.
    .PARAMETER Detail
        What was found, when it is not.
    .EXAMPLE
        Write-Check -Name 'No file stays behind' -IsRight $true
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Name, [Parameter(Mandatory)][bool]$IsRight, [string]$Detail)

    if ($IsRight) { return }
    $script:Failed++
    Write-Output "FAIL  $Name`n      $Detail"
}

function Invoke-Step {
    <#
    .SYNOPSIS
        Runs one command at the same moment as the other PC, and checks how it ended.
    .PARAMETER Step
        The step's name.
    .PARAMETER Arguments
        What this PC does.
    .PARAMETER Show
        The command that shows what was saved.
    .PARAMETER Expected
        What it must show when our command worked. With | for what the other one may have saved after us.
    .EXAMPLE
        Invoke-Step -Step '1-notes' -Arguments 'details', 'Sample.Shared', '--note', 'A 1'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Step, [Parameter(Mandatory)][string[]]$Arguments, [string[]]$Show,
        [string]$Expected
    )

    Wait-Other -Step $Step
    $result = Invoke-Packager -Arguments $Arguments
    Wait-Other -Step "$Step-done"
    if ($result.Code -eq 0) {
        $script:Worked++
    } else {
        $script:Refused++
        Write-Check -Name "$Step is refused with a clear message" -Detail $result.Text -IsRight (
            $result.Text -match $script:Refusals)
    }
    if ($Show -and $result.Code -eq 0) {
        $shown = Invoke-Packager -Arguments $Show
        Write-Check -Name "$Step is still there" -IsRight ($shown.Text -match $Expected) -Detail (
            "Expected $Expected in:`n$($shown.Text)")
    }
    Wait-Other -Step "$Step-checked"
}

function Get-BuildArgument {
    <#
    .SYNOPSIS
        Returns the arguments of a build that differs from every other one.
    .PARAMETER Minutes
        The time limit, which makes the difference.
    .EXAMPLE
        Get-BuildArgument -Minutes 5
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][int]$Minutes)

    'build', (Join-Path $Folder 'setup.exe'), '--name', $script:Name, '--app-name', 'Sample Shared',
    '--app-version', '1.0', '--install-arguments', '/S', '--timeout', "$Minutes", '--replace'
}

function Initialize-Test {
    <#
    .SYNOPSIS
        Person A makes the Packages folder, with one published package. Person B waits for it.
    .EXAMPLE
        Initialize-Test
    #>
    [CmdletBinding()]
    param()

    $null = New-Item -ItemType Directory -Path $script:Meet -Force
    if ($Person -eq 'A') {
        if (Test-Path -LiteralPath $script:Packages) { throw "Choose an empty folder. This one was used: $Folder" }
        # In this way, each version of the tool makes the folder in its own form.
        $null = & $Packager folder $script:Packages --create
        if ($LASTEXITCODE) { throw "The Packages folder could not be made: $script:Packages" }
        # Any program does, because nothing is installed.
        Copy-Item -LiteralPath (Join-Path $env:SystemRoot 'System32\where.exe') -Destination (
            Join-Path $Folder 'setup.exe')
        foreach ($arguments in (Get-BuildArgument -Minutes 1), @('publish', $script:Name)) {
            $result = Invoke-Packager -Arguments $arguments
            if ($result.Code) { throw "The first package could not be made: $($result.Text)" }
        }
    }
    Wait-Other -Step 'ready'
}

function Invoke-Save {
    <#
    .SYNOPSIS
        The steps of one round in which both save something: notes, settings and answers.
    .PARAMETER Round
        The number of the round.
    .EXAMPLE
        Invoke-Save -Round 1
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][int]$Round)

    $mine = "$Person-$Round."
    # Both change the same text, so the second one may have replaced the first one's.
    $notes = @{
        Arguments = 'details', $script:Name, '--note', $mine; Show = 'details', $script:Name
        Expected = "[AB]-$Round\."
    }
    Invoke-Step -Step "$Round-notes" @notes

    # Each changes another entry of the same file, so both have to be there.
    $field = @{ A = 'owner'; B = 'categories' }[$Person]
    $everybody = @{
        Arguments = 'intune-defaults', '--set', "$field=$mine"; Show = @('intune-defaults')
        Expected = [regex]::Escape($mine)
    }
    Invoke-Step -Step "$Round-defaults" @everybody

    $own = @{
        Arguments = 'intune-settings', $script:Name, '--set', "$field=$mine"
        Show = 'intune-settings', $script:Name; Expected = [regex]::Escape($mine)
    }
    Invoke-Step -Step "$Round-answers" @own

    $template = 'template', 'save', $script:Name, '--name', 'Shared', '--replace'
    Invoke-Step -Step "$Round-template" -Arguments $template -Show 'template', 'list' -Expected 'Shared'
}

function Invoke-Change {
    <#
    .SYNOPSIS
        The steps of one round in which both change the package itself: build, publish, go back and the status.
    .PARAMETER Round
        The number of the round.
    .EXAMPLE
        Invoke-Change -Round 1
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][int]$Round)

    # Each build of the whole test has another time limit. The same build can't be published twice.
    $minutes = 4 * $Round + @{ A = 0; B = 1 }[$Person]
    $build = Get-BuildArgument -Minutes $minutes
    Invoke-Step -Step "$Round-build" -Arguments $build

    $publish = 'publish', $script:Name, '--note', "round $Round"
    $again = Get-BuildArgument -Minutes (4 * $Round + 2)
    Invoke-Step -Step "$Round-build-publish" -Arguments @{ A = $again; B = $publish }[$Person]

    $back = 'rollback', $script:Name, '--to', '1.0-b1'
    Invoke-Step -Step "$Round-publish-back" -Arguments @{ A = $publish; B = $back }[$Person]

    $status = 'status', $script:Name, '--to', 'Validated'
    Invoke-Step -Step "$Round-back-status" -Arguments @{ A = $back; B = $status }[$Person]
}

function Invoke-Ending {
    <#
    .SYNOPSIS
        Person B ends the tool while it saves. Person A saves too, and must not have to wait for a lock that stayed.
    .PARAMETER Round
        The number of the round.
    .EXAMPLE
        Invoke-Ending -Round 1
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][int]$Round)

    Wait-Other -Step "$Round-ending"
    $save = 'details', $script:Name, '--latest-version', "1.$Round", '--packages', "`"$script:Packages`""
    if ($Person -eq 'B') {
        foreach ($wait in 100, 250, 400, 550, 700) {
            $ours = Start-Process -FilePath $Packager -ArgumentList $save -PassThru -WindowStyle Hidden
            Start-Sleep -Milliseconds $wait
            if (-not $ours.HasExited) { Stop-Process -InputObject $ours -Force -ErrorAction SilentlyContinue }
        }
    }
    # Person B has ended all of them by now.
    Wait-Other -Step "$Round-ending-done"
    Invoke-Step -Step "$Round-after-ending" -Arguments 'intune-defaults', '--set', "scopeTags=$Person $Round"
    if ($Person -eq 'A') {
        $result = Invoke-Packager -Arguments 'details', $script:Name, '--instructions', "after $Round"
        Write-Check -Name "$Round saves after the other one was ended" -IsRight ($result.Code -eq 0) -Detail (
            $result.Text)
    }
    Wait-Other -Step "$Round-ending-checked"
}

function Test-Result {
    <#
    .SYNOPSIS
        Checks the Packages folder after everything: no damage, and nothing left behind.
    .EXAMPLE
        Test-Result
    #>
    [CmdletBinding()]
    param()

    $left = @(Get-ChildItem -LiteralPath $script:Packages -Recurse -Force |
            Where-Object { $_.Name -match '\.(lock|new|old)$' } | ForEach-Object { $_.FullName })
    Write-Check -Name 'No file of a save stays behind' -IsRight ($left.Count -eq 0) -Detail ($left -join "`n")

    $list = Invoke-Packager -Arguments 'list'
    Write-Check -Name 'The list finds no problem' -IsRight ($list.Code -eq 0) -Detail $list.Text
    $versions = Invoke-Packager -Arguments 'list', $script:Name
    Write-Check -Name 'Every version can be listed' -IsRight ($versions.Code -eq 0) -Detail $versions.Text

    $live = Join-Path $script:Packages "Built\Applications\$script:Name\Current\$script:Name"
    $text = (& $Packager check $live 2>&1 | ForEach-Object { "$_" }) -join "`n"
    Write-Check -Name 'The live package is complete and unchanged' -IsRight ($LASTEXITCODE -eq 0) -Detail $text
}

Initialize-Test
foreach ($round in 1..$Rounds) {
    Invoke-Save -Round $round
    Invoke-Change -Round $round
    Invoke-Ending -Round $round
    Write-Output "Round $round of $Rounds is done."
}
Test-Result
Wait-Other -Step 'end'
Write-Output ("Person ${Person}: $script:Worked commands worked, $script:Refused were refused, " +
    "$script:Failed checks failed.")
if ($script:Failed) { exit 1 }
exit 0
