#Requires -Version 5.1
<#
.SYNOPSIS
    Removes the file that Add-UserFile.ps1 wrote.
.EXAMPLE
    .\Remove-UserFile.ps1
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$path = Join-Path -Path $env:LOCALAPPDATA -ChildPath 'PackagingSample\signed-in-user.txt'
if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
exit 0
