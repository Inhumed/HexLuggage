#Requires -Version 5.1
<#
.SYNOPSIS
    Runs the C# and Pester tests from the zip with the tests, on a test PC. Changes only temporary folders.

.DESCRIPTION
    The zip has this script beside the folders csharp and tests. Pester 5.7.1 or newer has to be installed for the
    Pester tests. The version that comes with Windows is too old, and is never used.
    Start it in an elevated window, at the desktop of a signed-in user. Without administrator rights about 50 Pester
    tests fail, and the script says so.

    Exit codes: 0 all tests passed, 1 a test failed, 2 a part of the tests could not run or was skipped.

.EXAMPLE
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Invoke-PackedTests.ps1
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$oldestPester = [version]'5.7.1'

$user = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
$isElevated = $user.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

$folder = Join-Path -Path $PSScriptRoot -ChildPath 'csharp'
& (Join-Path $folder 'xunit.console.exe') (Join-Path $folder 'Packaging.Core.Tests.dll') -nologo -noshadow
$hasFailed = $LASTEXITCODE -ne 0
Write-Output "C# tests: exit code $LASTEXITCODE."

$pester = Get-Module -Name Pester -ListAvailable | Where-Object { $_.Version -ge $oldestPester } |
    Sort-Object -Property Version -Descending | Select-Object -First 1
if ($null -eq $pester) {
    Write-Output "Pester tests: not run, because Pester $oldestPester or newer is not installed."
    exit 2
}
$pester | Import-Module
$options = @{ Path = Join-Path -Path $PSScriptRoot -ChildPath 'tests'; Output = 'Detailed'; PassThru = $true }
$result = Invoke-Pester @options
$counts = "$($result.PassedCount) passed, $($result.FailedCount) failed, $($result.SkippedCount) skipped"
Write-Output "Pester $($pester.Version) tests: $counts."
foreach ($test in $result.Skipped) { Write-Output "SKIPPED, so not tested: $($test.ExpandedPath)" }
if ($result.SkippedCount -gt 0) {
    Write-Output 'A skipped test says why above. Run it again where it can, such as at a signed-in desktop.'
}
if ($result.FailedCount -gt 0 -and -not $isElevated) {
    Write-Output 'This window has no administrator rights, which many of the Pester tests need. Run it again elevated.'
}
if ($hasFailed -or $result.Result -ne 'Passed') { exit 1 }
# A part that was not tested must not look like a part that passed.
if ($result.SkippedCount -gt 0) { exit 2 }
exit 0
