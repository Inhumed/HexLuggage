#Requires -Version 5.1
<#
.SYNOPSIS
    Makes the scheduled task "Package news" for you, which sends news about packages on workdays.

.DESCRIPTION
    The plugin News by email wrote this file. Run it once, without administrator rights. Run it again after the
    packaging tool moved to another folder, or for another time.

    The task runs under your account while you are signed in, so no password is stored. To take it back:
    Unregister-ScheduledTask -TaskName 'Package news'

.PARAMETER Tool
    The full path of packager.exe.

.PARAMETER Time
    When it starts, such as 07:30.

.PARAMETER First
    What packager.exe does before the message, so that the numbers are new.

.EXAMPLE
    .\Register-PackageNews.ps1 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [ValidateNotNullOrEmpty()][string]$Tool = '{tool}',
    [ValidatePattern('^\d\d[:]\d\d$')][string]$Time = '{time}',
    [string[]]$First = @('{first}')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $Tool -PathType Leaf)) { throw "packager.exe is not there: $Tool" }

# It never asks for a sign-in by itself. When Windows needs one, the run ends with an error in the tool's log.
$send = 'plugin run Packager.Notifications send --answer signIn=Stop --yes'
$actions = foreach ($command in @($First) + $send) { New-ScheduledTaskAction -Execute $Tool -Argument $command }
$workdays = 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday'
$task = @{
    TaskName = 'Package news'
    Description = 'Sends one email when something about the packages needs attention.'
    Action = $actions
    Trigger = New-ScheduledTaskTrigger -Weekly -DaysOfWeek $workdays -At $Time
    # Only while this person is signed in, because Windows can't use their account otherwise.
    Principal = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive
    Settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -ExecutionTimeLimit (New-TimeSpan -Hours 2)
}
if ($PSCmdlet.ShouldProcess($task.TaskName, "Make the scheduled task at $Time on workdays")) {
    $made = Register-ScheduledTask @task -Force
    [PSCustomObject]@{ Name = $made.TaskName; State = $made.State; Time = $Time; Steps = @($actions).Count }
}
