#Requires -Version 5.1
<#
.SYNOPSIS
    Puts the organization's settings file in place after the install, and removes it after the uninstall.
.DESCRIPTION
    The package starts this script as SYSTEM and nobody sees it, so it never asks anything.
    It returns 0 when all went well. Any other code is a failure, which the package reports as 70021.
.PARAMETER Action
    Install or Uninstall. The package fills it in.
.PARAMETER FilesFolder
    The folder in the package that holds app-settings.json. The package fills it in.
.PARAMETER SettingFolder
    Where the settings file goes on the PC.
.EXAMPLE
    .\Set-AppSetting.ps1 -Action Install -FilesFolder '.\Files' -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [string]$Action = $env:PACKAGING_ACTION,
    [string]$FilesFolder = $env:PACKAGING_FILES,
    [string]$SettingFolder = (Join-Path -Path $env:ProgramData -ChildPath 'Sample App')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$settingFile = Join-Path -Path $SettingFolder -ChildPath 'app-settings.json'
try {
    if ($Action -eq 'Install') {
        $source = Join-Path -Path $FilesFolder -ChildPath 'app-settings.json'
        if (-not (Test-Path -LiteralPath $source)) { throw "The package has no file $source" }
        if ($PSCmdlet.ShouldProcess($settingFile, 'Copy the settings file')) {
            $null = New-Item -Path $SettingFolder -ItemType Directory -Force
            Copy-Item -LiteralPath $source -Destination $settingFile -Force
            if (-not (Test-Path -LiteralPath $settingFile)) { throw "The file $settingFile is not there after the copy" }
            Write-Output "Copied the settings file to $settingFile"
        }
    } elseif ($Action -eq 'Uninstall') {
        if ((Test-Path -LiteralPath $settingFile) -and $PSCmdlet.ShouldProcess($settingFile, 'Remove the settings file')) {
            Remove-Item -LiteralPath $settingFile -Force
            Write-Output "Removed $settingFile"
        }
    } else {
        throw "This script only knows Install and Uninstall, not '$Action'"
    }
    exit 0
} catch {
    Write-Output "Failed: $($_.Exception.Message)"
    exit 1
}
