#Requires -Version 5.1
<#
.SYNOPSIS
    Says whether the signed-in user presents or uses the full screen, without showing anything on the screen.
#>
Set-StrictMode -Version Latest

# What Windows calls "busy", a full-screen game and its own presentation mode. 1 is a locked screen or a screen saver,
# so nobody is disturbed. 5 and 6 are the normal desktop. 7 only says that an app from the Store runs, and not whether
# that fills the screen.
$script:PresentingStates = 2, 3, 4
$script:KnownStates = 1..7
$script:AnswerSeconds = 30

function Test-Presentation {
    <#
    .SYNOPSIS
        Says whether the signed-in user presents or uses the full screen now.
    .DESCRIPTION
        Windows only answers in the user's own session. So the small program beside this module runs there, and its exit
        code is the answer. Why a program and not a script: docs/decisions/0015 in the tool's source.
    .PARAMETER User
        The user, from Get-SignedInUser.
    .EXAMPLE
        Test-Presentation -User $user
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param([Parameter(Mandatory)][object]$User)

    $program = Join-Path -Path $PSScriptRoot -ChildPath 'Packaging.Presentation.exe'
    if (-not (Test-Path -LiteralPath $program)) { throw 'Packaging.Presentation.exe is not in the package' }
    $result = Invoke-TimedProcessAsUser -User $User -FilePath $program -TimeoutSeconds $script:AnswerSeconds
    if ($result.TimedOut) { throw "Windows gave no answer within $script:AnswerSeconds seconds" }
    # Anything else is an error of the task, such as a rule that doesn't let the program start.
    if ($result.ExitCode -notin $script:KnownStates) { throw "Windows gave no answer. Code $($result.ExitCode)" }
    return $result.ExitCode -in $script:PresentingStates
}

Export-ModuleMember -Function Test-Presentation
