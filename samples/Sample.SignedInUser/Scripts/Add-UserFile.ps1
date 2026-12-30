#Requires -Version 5.1
<#
.SYNOPSIS
    Writes the name of the account it runs as into the signed-in user's AppData folder.
.EXAMPLE
    .\Add-UserFile.ps1
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$folder = Join-Path -Path $env:LOCALAPPDATA -ChildPath 'PackagingSample'
$null = New-Item -Path $folder -ItemType Directory -Force
$account = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
Set-Content -LiteralPath (Join-Path $folder 'signed-in-user.txt') -Value "Written by $account" -Encoding UTF8
exit 0
