#Requires -Version 5.1
<#
.SYNOPSIS
    Puts a shortcut on each user's own desktop, where they can delete it without administrator rights.

.DESCRIPTION
    A package runs as SYSTEM, which can't safely reach other people's desktops. So it keeps one copy of the shortcut,
    of this module and of the one it needs under Program Files, and registers a command with Active Setup. Windows then
    runs that command once for each user when they sign in, as that user, also for people who are new on the PC. For the
    user who is signed in now, the package runs the same command at once.

    What a user already got is written down in their own part of the registry. So a shortcut that they deleted does not
    come back with a repair or an update.
#>
Set-StrictMode -Version Latest

Import-Module -Name (Join-Path -Path $PSScriptRoot -ChildPath 'Packaging.Process.psm1')

$script:ActiveSetup = 'SOFTWARE\Microsoft\Active Setup\Installed Components'
$script:UserKey = 'HKCU:\SOFTWARE\Packaging\Shortcuts'
$script:SyncScript = 'Sync-Desktop.ps1'
# Windows skips a longer command at sign-in without a word. 260 was measured on Windows 11 in December 2026.
$script:LongestCommand = 259

function Get-UserShortcutFolder {
    <#
    .SYNOPSIS
        Returns the folder on this PC that holds a package's shortcut. Users can read it but not change it.
    .PARAMETER PackageId
        The package's name.
    .EXAMPLE
        Get-UserShortcutFolder -PackageId 'Sample.App'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9.-]+$')][string]$PackageId)

    return Join-Path -Path $env:ProgramFiles -ChildPath "Packaging\Shortcuts\$PackageId"
}

function Get-RegistryText {
    <#
    .SYNOPSIS
        Returns a value from the registry as text, or an empty text when it is not there.
    .PARAMETER Path
        The key.
    .PARAMETER Name
        The value's name.
    .EXAMPLE
        Get-RegistryText -Path 'HKCU:\SOFTWARE\Sample' -Name 'Version'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][string]$Name)

    if (-not (Test-Path -LiteralPath $Path)) { return '' }
    return [string](Get-Item -LiteralPath $Path).GetValue($Name)
}

function Get-UserShortcutCommand {
    <#
    .SYNOPSIS
        Returns FilePath and Arguments of the command that updates one user's own desktop. Its code is 0 when the
        desktop changed, 10 when it did not, and 1 when it failed.
    .PARAMETER PackageId
        The package's name.
    .EXAMPLE
        Get-UserShortcutCommand -PackageId 'Sample.App'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$PackageId)

    # A script, because the same text in the command itself makes it too long.
    $script = Join-Path -Path (Get-UserShortcutFolder -PackageId $PackageId) -ChildPath $script:SyncScript
    $folder = Join-Path -Path ([System.Environment]::SystemDirectory) -ChildPath 'WindowsPowerShell\v1.0'
    return [PSCustomObject]@{
        FilePath = Join-Path -Path $folder -ChildPath 'powershell.exe'
        Arguments = '-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -File "{0}"' -f $script
    }
}

function Get-SignInCommand {
    <#
    .SYNOPSIS
        Returns the command as one text, as Windows needs it. Throws when Windows would skip it.
    .PARAMETER PackageId
        The package's name.
    .EXAMPLE
        Get-SignInCommand -PackageId 'Sample.App'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$PackageId)

    $command = Get-UserShortcutCommand -PackageId $PackageId
    $text = '"{0}" {1}' -f $command.FilePath, $command.Arguments
    if ($text.Length -gt $script:LongestCommand) {
        throw "Windows would skip the command for the shortcut at sign-in, because it has $($text.Length) characters " +
        "and $script:LongestCommand is the most. Give the package a shorter name than $PackageId"
    }
    return $text
}

function Write-UserShortcutEntry {
    <#
    .SYNOPSIS
        Registers what should happen on each user's desktop. Windows runs it once for every new version number.
    .PARAMETER PackageId
        The package's name.
    .PARAMETER Mode
        Add or Remove.
    .PARAMETER Name
        The shortcut's name, without .lnk.
    .PARAMETER Opens
        What the shortcut opens, to see later if that changed.
    .EXAMPLE
        Write-UserShortcutEntry -PackageId 'Sample.App' -Mode Remove -Name 'Sample App'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$PackageId,
        [Parameter(Mandatory)][ValidateSet('Add', 'Remove')][string]$Mode,
        [Parameter(Mandatory)][string]$Name,
        [string]$Opens = ''
    )

    $command = Get-SignInCommand -PackageId $PackageId
    $key = "HKLM:\$script:ActiveSetup\Packaging.$PackageId"
    if (-not (Test-Path -LiteralPath $key)) { $null = New-Item -Path $key -Force -ErrorAction Stop }
    $values = [ordered]@{
        '(default)' = "Desktop shortcut: $Name"; ShortcutMode = $Mode; ShortcutName = $Name; ShortcutOpens = $Opens
        StubPath = $command
        Version = Get-NextVersion -Last (Get-RegistryText -Path $key -Name 'Version')
    }
    foreach ($value in $values.GetEnumerator()) {
        Set-ItemProperty -LiteralPath $key -Name $value.Key -Value $value.Value -ErrorAction Stop
    }
}

function Initialize-UserShortcut {
    <#
    .SYNOPSIS
        Makes the package's folder on this PC, and returns the path where its shortcut must be saved.

    .PARAMETER PackageId
        The package's name.

    .EXAMPLE
        $path = Initialize-UserShortcut -PackageId 'Sample.App'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$PackageId)

    $folder = Get-UserShortcutFolder -PackageId $PackageId
    $null = New-Item -Path $folder -ItemType Directory -Force -ErrorAction Stop
    foreach ($module in 'Packaging.UserShortcut.psm1', 'Packaging.Process.psm1') {
        $source = Join-Path -Path $PSScriptRoot -ChildPath $module
        Invoke-FileAction -Action { Copy-Item -LiteralPath $source -Destination $folder -Force -ErrorAction Stop }
    }
    # The folder has the package's name, so the script needs no arguments.
    $lines = @(
        '# Windows runs this once for each user at sign-in, after a package added or removed its desktop shortcut.'
        "`$ErrorActionPreference = 'Stop'"
        "Import-Module -Name (Join-Path `$PSScriptRoot 'Packaging.UserShortcut.psm1')"
        'if (-not (Sync-OwnDesktop -PackageId (Split-Path $PSScriptRoot -Leaf))) { exit 10 }'
    )
    $script = Join-Path -Path $folder -ChildPath $script:SyncScript
    Set-Content -LiteralPath $script -Value $lines -Encoding UTF8 -ErrorAction Stop
    # One fixed file name here, so a new shortcut name leaves nothing behind.
    return Join-Path -Path $folder -ChildPath 'Shortcut.lnk'
}

function Register-UserShortcut {
    <#
    .SYNOPSIS
        Gives the saved shortcut to every user. Changes nothing for them when they already got the same one.

    .PARAMETER PackageId
        The package's name.

    .PARAMETER Name
        The shortcut's name, without .lnk.

    .PARAMETER Opens
        The program and arguments that the shortcut opens.

    .EXAMPLE
        Register-UserShortcut -PackageId 'Sample.App' -Name 'Sample App' -Opens 'D:\Apps\sample.exe'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$PackageId,
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Name,
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Opens
    )

    $key = "HKLM:\$script:ActiveSetup\Packaging.$PackageId"
    $isSame = (Get-RegistryText -Path $key -Name 'ShortcutMode') -eq 'Add' -and
    (Get-RegistryText -Path $key -Name 'ShortcutName') -eq $Name -and
    (Get-RegistryText -Path $key -Name 'ShortcutOpens') -eq $Opens -and
    # Different after wrappers before 0.6.1, whose command Windows skipped.
    (Get-RegistryText -Path $key -Name 'StubPath') -eq (Get-SignInCommand -PackageId $PackageId)
    if (-not $isSame) { Write-UserShortcutEntry -PackageId $PackageId -Mode Add -Name $Name -Opens $Opens }
}

function Unregister-UserShortcut {
    <#
    .SYNOPSIS
        Makes every user lose the shortcut at their next sign-in. Returns whether there was one.

    .PARAMETER PackageId
        The package's name.

    .EXAMPLE
        Unregister-UserShortcut -PackageId 'Sample.App'
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param([Parameter(Mandatory)][string]$PackageId)

    $key = "HKLM:\$script:ActiveSetup\Packaging.$PackageId"
    if ((Get-RegistryText -Path $key -Name 'ShortcutMode') -ne 'Add') { return $false }
    $name = Get-RegistryText -Path $key -Name 'ShortcutName'
    # The script may be missing, when an older wrapper installed the app.
    $file = Initialize-UserShortcut -PackageId $PackageId
    Write-UserShortcutEntry -PackageId $PackageId -Mode Remove -Name $name
    if (Test-Path -LiteralPath $file) {
        Invoke-FileAction -Action { Remove-Item -LiteralPath $file -Force -ErrorAction Stop }
    }
    return $true
}

function Clear-UserShortcut {
    <#
    .SYNOPSIS
        Removes the command and its files when nobody else on this PC still needs them. Returns whether it did.

    .PARAMETER PackageId
        The package's name.

    .PARAMETER DoneSid
        The user whose desktop is already clean.

    .EXAMPLE
        Clear-UserShortcut -PackageId 'Sample.App' -DoneSid $user.Sid
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param([Parameter(Mandatory)][string]$PackageId, [AllowEmptyString()][string]$DoneSid = '')

    $others = @(Get-CimInstance -ClassName Win32_UserProfile -Filter 'Special = FALSE' |
            Where-Object { $_.SID -ne $DoneSid })
    if ($others.Count -gt 0) { return $false }
    Remove-Item -LiteralPath "HKLM:\$script:ActiveSetup\Packaging.$PackageId" -Recurse -Force -ErrorAction Stop
    $folder = Get-UserShortcutFolder -PackageId $PackageId
    Invoke-FileAction -Action { Remove-Item -LiteralPath $folder -Recurse -Force -ErrorAction Stop }
    # The two folders around it are only there for shortcuts, so the last one takes them along.
    foreach ($level in 1, 2) {
        $folder = Split-Path -Path $folder -Parent
        if (@(Get-ChildItem -LiteralPath $folder -Force).Count) { break }
        Invoke-FileAction -Action { Remove-Item -LiteralPath $folder -Force -ErrorAction Stop }
    }
    return $true
}

function Sync-OwnDesktop {
    <#
    .SYNOPSIS
        Adds or removes the shortcut on the desktop of the user who runs this, once for each change. Returns whether
        the desktop changed.

    .PARAMETER PackageId
        The package's name.

    .EXAMPLE
        Sync-OwnDesktop -PackageId 'Sample.App'
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param([Parameter(Mandatory)][string]$PackageId)

    $key = "HKLM:\$script:ActiveSetup\Packaging.$PackageId"
    $own = "$script:UserKey\$PackageId"
    $version = Get-RegistryText -Path $key -Name 'Version'
    if (-not $version -or (Get-RegistryText -Path $own -Name 'Version') -eq $version) { return $false }
    $name = Get-RegistryText -Path $key -Name 'ShortcutName'
    $isAdd = (Get-RegistryText -Path $key -Name 'ShortcutMode') -eq 'Add'

    # Windows gives the real folder, also when OneDrive or a policy moved it.
    $desktop = [System.Environment]::GetFolderPath('DesktopDirectory')
    if (-not $desktop) { throw 'Windows does not say where this desktop is' }
    $oldName = Get-RegistryText -Path $own -Name 'ShortcutName'
    $isDeleted = $false
    $isChanged = $false
    if ($oldName) {
        $oldPath = Join-Path -Path $desktop -ChildPath "$oldName.lnk"
        $isDeleted = -not (Test-Path -LiteralPath $oldPath)
        if (-not $isDeleted) {
            Invoke-FileAction -Action { Remove-Item -LiteralPath $oldPath -Force -ErrorAction Stop }
            $isChanged = $true
        }
    }
    if ($isAdd) {
        if (-not $isDeleted) {
            $source = Join-Path -Path (Get-UserShortcutFolder -PackageId $PackageId) -ChildPath 'Shortcut.lnk'
            $path = Join-Path -Path $desktop -ChildPath "$name.lnk"
            Invoke-FileAction -Action { Copy-Item -LiteralPath $source -Destination $path -Force -ErrorAction Stop }
            $isChanged = $true
        }
        if (-not (Test-Path -LiteralPath $own)) { $null = New-Item -Path $own -Force -ErrorAction Stop }
        Set-ItemProperty -LiteralPath $own -Name 'ShortcutName' -Value $name -ErrorAction Stop
        Set-ItemProperty -LiteralPath $own -Name 'Version' -Value $version -ErrorAction Stop
    } elseif (Test-Path -LiteralPath $own) {
        Remove-Item -LiteralPath $own -Recurse -Force -ErrorAction Stop
    }

    # Tells Windows that this user is done, so it does not run again at the next sign-in.
    $done = "HKCU:\$script:ActiveSetup\Packaging.$PackageId"
    if (-not (Test-Path -LiteralPath $done)) { $null = New-Item -Path $done -Force -ErrorAction Stop }
    Set-ItemProperty -LiteralPath $done -Name 'Version' -Value $version -ErrorAction Stop
    return $isChanged
}

Export-ModuleMember -Function Get-UserShortcutFolder, Get-UserShortcutCommand, Initialize-UserShortcut,
Register-UserShortcut, Unregister-UserShortcut, Clear-UserShortcut, Sync-OwnDesktop
