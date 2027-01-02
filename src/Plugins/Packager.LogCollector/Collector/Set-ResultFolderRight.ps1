#Requires -Version 5.1
<#
.SYNOPSIS
    Sets the rights on the shared folder for the results of packages.

.DESCRIPTION
    Run it once, as an administrator, on the server that holds the folder. It replaces the rights that the folder has.

    Each PC may make a folder there and change what is in its own one. It can't list or read the others. The readers may
    read and delete everything. Exit codes: 0 done, 2 not done.

.PARAMETER Path
    The folder, as the server itself reaches it.

.PARAMETER Computers
    The group that the PCs are in.

.PARAMETER Readers
    The group of people who read the results.

.EXAMPLE
    .\Set-ResultFolderRight.ps1 -Path 'D:\PackageResults' -Computers 'SAMPLE\PCs' -Readers 'SAMPLE\Packagers' -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param([string]$Path, [string]$Computers, [string]$Readers)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-RightArgument {
    <#
    .SYNOPSIS
        Returns the arguments for icacls.
    .PARAMETER Path
        The folder.
    .PARAMETER Computers
        The group that the PCs are in.
    .PARAMETER Readers
        The group of people who read the results.
    .EXAMPLE
        Get-RightArgument -Path 'D:\PackageResults' -Computers 'SAMPLE\PCs' -Readers 'SAMPLE\Packagers'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$Computers,
        [Parameter(Mandatory)][string]$Readers
    )

    $Path
    # Takes away what the folder inherits, so that no wider group stays.
    '/inheritance:r'
    '/grant:r'
    # SYSTEM and Administrators, by number, because their names differ with the language of Windows.
    '*S-1-5-18:(OI)(CI)F'
    '*S-1-5-32-544:(OI)(CI)F'
    "${Readers}:(OI)(CI)M"
    # Only for the folder itself: go through it, read its attributes and make a folder in it. No list of its content.
    "${Computers}:(X,RA,REA,RC,S,AD)"
    # Whoever makes a folder may change what is in it. That is the account of the PC.
    '*S-1-3-0:(OI)(CI)(IO)M'
}

# The tests load the function with a dot, and then nothing should run.
if ($MyInvocation.InvocationName -ne '.') {
    try {
        foreach ($name in 'Path', 'Computers', 'Readers') {
            if (-not (Get-Variable -Name $name -ValueOnly)) { throw "The argument -$name is missing" }
        }
        if (-not (Test-Path -LiteralPath $Path -PathType Container)) { throw "There is no folder '$Path'" }
        $arguments = @(Get-RightArgument -Path $Path -Computers $Computers -Readers $Readers)
        if ($PSCmdlet.ShouldProcess($Path, "icacls $($arguments -join ' ')")) {
            & "$env:SystemRoot\System32\icacls.exe" $arguments
            if ($LASTEXITCODE -ne 0) { throw "icacls returned $LASTEXITCODE. Check the rights first" }
            # Shows what it is now, so that it can be compared.
            & "$env:SystemRoot\System32\icacls.exe" $Path
        }
        exit 0
    } catch {
        Write-Warning $_.Exception.Message
        exit 2
    }
}
