#Requires -Version 5.1
<#
.SYNOPSIS
    Makes the scheduled task "Package totals" for you, which saves the totals of the packages every day.

.DESCRIPTION
    The plugin Metrics wrote this file. Run it once, without administrator rights. Run it again after the
    packaging tool moved to another folder, or for another time.

    The task runs under your account while you are signed in, so no password is stored. To take it back:
    Unregister-ScheduledTask -TaskName 'Package totals'

.PARAMETER Tool
    The full path of packager.exe.

.PARAMETER Time
    When it starts, such as 07:30.

.PARAMETER First
    What packager.exe does first, so that the numbers are new.

.PARAMETER Last
    What it does after the totals are saved, such as publishing the dashboard.

.EXAMPLE
    .\Register-PackageCount.ps1 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [ValidateNotNullOrEmpty()][string]$Tool = '{tool}',
    [ValidatePattern('^\d\d[:]\d\d$')][string]$Time = '{time}',
    [string[]]$First = @('{first}'),
    [string[]]$Last = @('{last}')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $Tool -PathType Leaf)) { throw "packager.exe is not there: $Tool" }

# When one of the first steps fails, the others still run, and its totals stay empty for that day.
$save = 'plugin run Packager.Metrics save --yes'
$commands = @($First) + $save + @($Last)
$actions = foreach ($command in $commands) { New-ScheduledTaskAction -Execute $Tool -Argument $command }
$task = @{
    TaskName = 'Package totals'
    Description = 'Saves how many packages are outdated or have known security holes.'
    Action = $actions
    Trigger = New-ScheduledTaskTrigger -Daily -At $Time
    # Only while this person is signed in, because Windows can't use their account otherwise.
    Principal = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive
    Settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -ExecutionTimeLimit (New-TimeSpan -Hours 2)
}
if ($PSCmdlet.ShouldProcess($task.TaskName, "Make the scheduled task at $Time every day")) {
    $made = Register-ScheduledTask @task -Force
    [PSCustomObject]@{ Name = $made.TaskName; State = $made.State; Time = $Time; Steps = @($actions).Count }
}
