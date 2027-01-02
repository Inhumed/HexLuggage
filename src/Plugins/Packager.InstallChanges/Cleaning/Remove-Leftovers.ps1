#Requires -Version 5.1
<#
.SYNOPSIS
    Removes what the uninstall of an app leaves behind. Use it as your own script after the uninstall.

.DESCRIPTION
    The plugin "What an installer changes" suggested this list, from one run in Windows Sandbox. It only has things with
    the name of the app. Read every line before you use it: on a real PC, something here can belong to another app too.
    Something that is not there is fine.

.EXAMPLE
    .\Remove-Leftovers.ps1 -WhatIf

.NOTES
    Exit codes: 0 all is gone, 1 something could not be removed.
#>
[CmdletBinding(SupportsShouldProcess)]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$services = @(
    '{service}'
)
$tasks = @(
    '{task}'
)
$folders = @(
    '{folder}'
)
$keys = @(
    '{key}'
)

$failed = 0
foreach ($name in $services) {
    if (-not (Get-Service -Name $name -ErrorAction SilentlyContinue)) { continue }
    if (-not $PSCmdlet.ShouldProcess($name, 'Remove the service')) { continue }
    Stop-Service -Name $name -Force -ErrorAction SilentlyContinue
    # Windows PowerShell 5.1 has no command that removes a service.
    & "$env:SystemRoot\System32\sc.exe" delete $name
    if ($LASTEXITCODE -ne 0) {
        Write-Warning "Windows could not remove the service $name. Code $LASTEXITCODE"
        $failed++
    }
}
foreach ($path in $tasks) {
    # Such as \Maker\Task, where \Maker\ is the folder.
    $start = $path.LastIndexOf('\') + 1
    $where = @{ TaskName = $path.Substring($start); TaskPath = $path.Substring(0, $start) }
    if (-not (Get-ScheduledTask @where -ErrorAction SilentlyContinue)) { continue }
    if (-not $PSCmdlet.ShouldProcess($path, 'Remove the scheduled task')) { continue }
    try { Unregister-ScheduledTask @where -Confirm:$false } catch {
        Write-Warning "The scheduled task $path is still there. $($_.Exception.Message)"
        $failed++
    }
}
foreach ($path in $folders + $keys) {
    if (-not (Test-Path -LiteralPath $path)) { continue }
    if (-not $PSCmdlet.ShouldProcess($path, 'Remove with everything in it')) { continue }
    try { Remove-Item -LiteralPath $path -Recurse -Force } catch {
        Write-Warning "$path is still there, or a part of it. $($_.Exception.Message)"
        $failed++
    }
}
if ($failed -gt 0) { exit 1 }
exit 0
