#Requires -Version 5.1
<#
.SYNOPSIS
    Finds an app's program after its install, and creates and removes shortcuts on the desktop that all users share.
#>
Set-StrictMode -Version Latest

Import-Module -Name (Join-Path -Path $PSScriptRoot -ChildPath 'Packaging.Process.psm1')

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

function Get-ProgramShortcut {
    <#
    .SYNOPSIS
        Returns the shortcuts in a folder that open a program, without the ones that uninstall something.
    .PARAMETER Path
        The folder.
    .PARAMETER Recurse
        Also look in its subfolders.
    .EXAMPLE
        Get-ProgramShortcut -Path 'C:\ProgramData\Microsoft\Windows\Start Menu\Programs' -Recurse
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path, [switch]$Recurse)

    if (-not $Path -or -not (Test-Path -LiteralPath $Path)) { return }
    $shell = New-Object -ComObject WScript.Shell
    foreach ($file in Get-ChildItem -LiteralPath $Path -Filter '*.lnk' -Recurse:$Recurse) {
        $shortcut = $shell.CreateShortcut($file.FullName)
        $target = [string]$shortcut.TargetPath
        if ($target -notlike '*.exe' -or -not (Test-Path -LiteralPath $target)) { continue }
        if ("$($file.BaseName)|$(Split-Path -Path $target -Leaf)" -match '(^|\|)(unins|remove )') { continue }
        [PSCustomObject]@{
            Name = $file.BaseName; Path = $file.FullName; Target = $target
            Opens = "$target $($shortcut.Arguments)".Trim()
            # An installer that replaces a shortcut only changes the second one.
            Changed = ($file.CreationTime, $file.LastWriteTime | Measure-Object -Maximum).Maximum
        }
    }
}

function Find-AppProgram {
    <#
    .SYNOPSIS
        Finds the program that a desktop shortcut should open, wherever the app was installed. Throws when it is not
        sure.

    .DESCRIPTION
        Looks at three things and takes the first that gives exactly one program: a shortcut with the app's name in the
        Start menu or on the shared desktop, a shortcut that this install made, and the app's icon in Windows' list of
        installed apps.

    .PARAMETER AppName
        The app's name, without a version.

    .PARAMETER Since
        When this install started.

    .PARAMETER Icon
        What Windows' list of installed apps holds as the app's icon, such as "D:\Apps\sample.exe,0".

    .EXAMPLE
        Find-AppProgram -AppName 'Sample App' -Since $start -Icon $app.DisplayIcon
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$AppName,
        [Parameter(Mandatory)][datetime]$Since,
        [AllowNull()][AllowEmptyCollection()][AllowEmptyString()][string[]]$Icon
    )

    $all = @(Get-ProgramShortcut -Path ([System.Environment]::GetFolderPath('CommonPrograms')) -Recurse)
    $all += @(Get-ProgramShortcut -Path ([System.Environment]::GetFolderPath('CommonDesktopDirectory')))
    $named = @($all | Where-Object { $_.Name -eq $AppName })
    $new = @($all | Where-Object { $_.Changed -ge $Since })
    # With the app's name, only the program counts, because Chrome gives each place its own arguments. The Start menu
    # comes first in the list, because the one on the desktop may be removed.
    if (@($named | Group-Object -Property Target).Count -eq 1) { return $named[0] }
    if (@($new | Group-Object -Property Opens).Count -eq 1) { return $new[0] }

    # The icon is a path, sometimes in quotes, with or without a number after a comma.
    $programs = @($Icon | Where-Object { $_ } | ForEach-Object { ($_ -replace ',\s*-?\d+$', '').Trim(' "') } |
            Where-Object { $_ -like '*.exe' -and (Split-Path -Path $_ -Leaf) -notmatch '^(unins|setup|install)' } |
            Where-Object { $_ -notlike "$env:SystemRoot\*" -and (Test-Path -LiteralPath $_ -PathType Leaf) } |
            Sort-Object -Unique)
    if ($programs.Count -eq 1) {
        return [PSCustomObject]@{ Name = $AppName; Path = ''; Target = $programs[0]; Opens = $programs[0] }
    }
    $seen = @($named + $new | ForEach-Object { $_.Opens } | Sort-Object -Unique) -join '; '
    if (-not $seen) { $seen = 'nothing' }
    throw "The program for the shortcut is not clear. Enter it in the package. Found for '$AppName': $seen"
}

function Save-Shortcut {
    <#
    .SYNOPSIS
        Creates or replaces a shortcut file. Throws when the target is not there.

    .PARAMETER Path
        Full path of the new shortcut.

    .PARAMETER Target
        The program it opens.

    .PARAMETER Arguments
        Arguments for the program.

    .PARAMETER CopyFrom
        A shortcut that the installer made. It is copied, so its icon and other details stay the same.

    .EXAMPLE
        Save-Shortcut -Path 'D:\Sample App.lnk' -Target 'D:\Apps\sample.exe'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Path,
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Target,
        [AllowNull()][AllowEmptyString()][string]$Arguments,
        [AllowNull()][AllowEmptyString()][string]$CopyFrom
    )

    if (-not (Test-Path -LiteralPath $Target -PathType Leaf)) { throw "The shortcut's target is missing: $Target" }
    if ($CopyFrom) {
        if ($CopyFrom -ne $Path) {
            Invoke-FileAction -Action { Copy-Item -LiteralPath $CopyFrom -Destination $Path -Force -ErrorAction Stop }
        }
    } else {
        $shell = New-Object -ComObject WScript.Shell
        $shortcut = $shell.CreateShortcut($Path)
        $shortcut.TargetPath = $Target
        $shortcut.Arguments = [string]$Arguments
        $shortcut.WorkingDirectory = Split-Path -Path $Target
        Invoke-FileAction -Action { $shortcut.Save() }
    }
    if (-not (Test-Path -LiteralPath $Path)) { throw "The shortcut is not there after creating it: $Path" }
}

function Add-DesktopShortcut {
    <#
    .SYNOPSIS
        Creates or replaces a shortcut on the shared desktop and returns its path.

    .PARAMETER Name
        The shortcut's name, without .lnk.

    .PARAMETER Target
        The program it opens.

    .PARAMETER Arguments
        Arguments for the program.

    .PARAMETER CopyFrom
        A shortcut to copy instead of making a new one.

    .EXAMPLE
        Add-DesktopShortcut -Name 'Sample App' -Target 'C:\Program Files\Sample\App\sample.exe'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Name,
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Target,
        [AllowNull()][AllowEmptyString()][string]$Arguments,
        [AllowNull()][AllowEmptyString()][string]$CopyFrom
    )

    $path = Get-ShortcutPath -Name $Name
    Save-Shortcut -Path $path -Target $Target -Arguments $Arguments -CopyFrom $CopyFrom
    return $path
}

function Remove-DesktopShortcut {
    <#
    .SYNOPSIS
        Removes a shortcut from the shared desktop. Returns whether there was one.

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
    Invoke-FileAction -Action { Remove-Item -LiteralPath $path -Force -ErrorAction Stop }
    return $true
}

function Remove-InstallerShortcut {
    <#
    .SYNOPSIS
        Removes the shortcuts on the shared desktop that open the same program, and returns their names.

    .PARAMETER Target
        The program.

    .PARAMETER Keep
        Name of the package's own shortcut, which stays.

    .EXAMPLE
        Remove-InstallerShortcut -Target 'C:\Program Files\Sample\App\sample.exe'
    #>
    [CmdletBinding(SupportsShouldProcess)]
    [OutputType([string])]
    param([Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Target, [AllowEmptyString()][string]$Keep = '')

    foreach ($shortcut in @(Get-ProgramShortcut -Path (
                [System.Environment]::GetFolderPath('CommonDesktopDirectory')))) {
        if ($shortcut.Target -ne $Target -or $shortcut.Name -eq $Keep) { continue }
        if (-not $PSCmdlet.ShouldProcess($shortcut.Path, 'Remove')) { continue }
        Invoke-FileAction -Action { Remove-Item -LiteralPath $shortcut.Path -Force -ErrorAction Stop }
        $shortcut.Name
    }
}

Export-ModuleMember -Function Find-AppProgram, Save-Shortcut, Add-DesktopShortcut, Remove-DesktopShortcut,
Remove-InstallerShortcut
