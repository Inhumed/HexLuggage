#Requires -Version 5.1
<#
.SYNOPSIS
    Creates and removes shortcuts on the desktop that all users share.
#>
Set-StrictMode -Version Latest

function Get-ShortcutPath {
    <#
    .SYNOPSIS
        Returns the full path of a shortcut on the shared desktop.
    .PARAMETER Name
        The shortcut's name, without .lnk.
    .EXAMPLE
        Get-ShortcutPath -Name 'Sample App'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Name)

    return Join-Path -Path ([System.Environment]::GetFolderPath('CommonDesktopDirectory')) -ChildPath "$Name.lnk"
}

function Add-DesktopShortcut {
    <#
    .SYNOPSIS
        Creates or replaces a shortcut and returns its path. Throws when the target is not there.

    .PARAMETER Name
        The shortcut's name, without .lnk.

    .PARAMETER Target
        The program it opens. Windows variables such as %ProgramFiles% are allowed.

    .PARAMETER Arguments
        Arguments for the program.

    .EXAMPLE
        Add-DesktopShortcut -Name 'Sample App' -Target '%ProgramFiles%\Sample\App\sample.exe'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Name,
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Target,
        [AllowNull()][AllowEmptyString()][string]$Arguments
    )

    $targetPath = [System.Environment]::ExpandEnvironmentVariables($Target)
    if (-not (Test-Path -LiteralPath $targetPath -PathType Leaf)) {
        throw "The shortcut's target is missing: $targetPath"
    }

    $path = Get-ShortcutPath -Name $Name
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($path)
    $shortcut.TargetPath = $targetPath
    $shortcut.Arguments = [string]$Arguments
    $shortcut.WorkingDirectory = Split-Path -Path $targetPath
    $shortcut.Save()
    if (-not (Test-Path -LiteralPath $path)) { throw "The shortcut is not there after creating it: $path" }
    return $path
}

function Remove-DesktopShortcut {
    <#
    .SYNOPSIS
        Removes a shortcut. Returns whether there was one.

    .PARAMETER Name
        The shortcut's name, without .lnk.

    .EXAMPLE
        Remove-DesktopShortcut -Name 'Sample App'
    #>
    [CmdletBinding(SupportsShouldProcess)]
    [OutputType([bool])]
    param([Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Name)

    $path = Get-ShortcutPath -Name $Name
    if (-not (Test-Path -LiteralPath $path)) { return $false }
    if (-not $PSCmdlet.ShouldProcess($path, 'Remove')) { return $false }
    Remove-Item -LiteralPath $path -Force -ErrorAction Stop
    return $true
}

Export-ModuleMember -Function Add-DesktopShortcut, Remove-DesktopShortcut
