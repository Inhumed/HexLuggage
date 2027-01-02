#Requires -Version 5.1
<#
.SYNOPSIS
    Finds what an earlier version of a package gave the PC and this version doesn't have any more.

.DESCRIPTION
    Without this, a shortcut that a new version no longer has would stay after the uninstall too, because no version of
    the package knows about it. Most things can be found by the package's name. A shortcut on the public desktop
    can't, so the package writes down in the registry which ones it made.

    This module only looks. The modules that added something also remove it.
#>
Set-StrictMode -Version Latest

$script:Records = 'HKLM:\SOFTWARE\Packaging\Shortcuts'
# Packaging.Updater.psm1 writes here. Each value is called after the key and the name that the package set.
$script:UpdaterRecords = 'HKLM:\SOFTWARE\Packaging\Updaters'
$script:ActiveSetup = 'HKLM:\SOFTWARE\Microsoft\Active Setup\Installed Components'
# Packaging.Copy.psm1 writes here while the program waits in another folder. A run that was cut off leaves it there.
$script:SetAside = 'HKLM:\SOFTWARE\Packaging\SetAside'
$script:AppList = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall'
# The command of Packaging.UserSetting.psm1: reg.exe add, then the key and the value's name, both in quotes.
$script:SettingCommand = 'reg\.exe" add "HKCU\\(?<key>[^"]+)" /v "(?<name>[^"]+)"'

function Get-SharedShortcutPath {
    <#
    .SYNOPSIS
        Returns where a shortcut with this name is on the public desktop.
    .PARAMETER Name
        The shortcut's name, without .lnk.
    .EXAMPLE
        Get-SharedShortcutPath -Name 'Sample App'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Name)

    return Join-Path -Path ([System.Environment]::GetFolderPath('CommonDesktopDirectory')) -ChildPath "$Name.lnk"
}

function Save-ShortcutRecord {
    <#
    .SYNOPSIS
        Writes down that this package made a shortcut on the public desktop, and what the file looks like.
    .PARAMETER PackageId
        The package's name.
    .PARAMETER Name
        The shortcut's name, without .lnk.
    .EXAMPLE
        Save-ShortcutRecord -PackageId 'Sample.App' -Name 'Sample App'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$PackageId, [Parameter(Mandatory)][string]$Name)

    $key = "$script:Records\$PackageId"
    if (-not (Test-Path -LiteralPath $key)) { $null = New-Item -Path $key -Force -ErrorAction Stop }
    $hash = (Get-FileHash -LiteralPath (Get-SharedShortcutPath -Name $Name) -ErrorAction Stop).Hash
    $null = New-ItemProperty -LiteralPath $key -Name $Name -Value $hash -Force -ErrorAction Stop
}

function Test-ShortcutRecord {
    <#
    .SYNOPSIS
        Says whether the shortcut on the public desktop is still the file that this package made.
    .PARAMETER PackageId
        The package's name.
    .PARAMETER Name
        The shortcut's name, without .lnk.
    .EXAMPLE
        Test-ShortcutRecord -PackageId 'Sample.App' -Name 'Sample App'
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param([Parameter(Mandatory)][string]$PackageId, [Parameter(Mandatory)][string]$Name)

    $key = "$script:Records\$PackageId"
    $path = Get-SharedShortcutPath -Name $Name
    if (-not (Test-Path -LiteralPath $key) -or -not (Test-Path -LiteralPath $path)) { return $false }
    return (Get-Item -LiteralPath $key).GetValue($Name) -eq (Get-FileHash -LiteralPath $path).Hash
}

function Remove-ShortcutRecord {
    <#
    .SYNOPSIS
        Forgets a shortcut on the public desktop, and takes along the keys that are empty then.
    .PARAMETER PackageId
        The package's name.
    .PARAMETER Name
        The shortcut's name, without .lnk.
    .EXAMPLE
        Remove-ShortcutRecord -PackageId 'Sample.App' -Name 'Sample App'
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)][string]$PackageId, [Parameter(Mandatory)][string]$Name)

    $key = "$script:Records\$PackageId"
    if (-not (Test-Path -LiteralPath $key)) { return }
    if (-not $PSCmdlet.ShouldProcess($Name, 'Forget')) { return }
    if ((Get-Item -LiteralPath $key).GetValueNames() -contains $Name) {
        Remove-ItemProperty -LiteralPath $key -Name $Name -ErrorAction Stop
    }
    foreach ($level in $key, $script:Records, (Split-Path -Path $script:Records -Parent)) {
        $item = Get-Item -LiteralPath $level
        if ($item.ValueCount -or $item.SubKeyCount) { break }
        Remove-Item -LiteralPath $level -ErrorAction Stop
    }
}

function Get-RegisteredSetting {
    <#
    .SYNOPSIS
        Returns the values that this package gives to every user at sign-in.
    .PARAMETER PackageId
        The package's name.
    .EXAMPLE
        Get-RegisteredSetting -PackageId 'Sample.App'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$PackageId)

    if (-not (Test-Path -LiteralPath $script:ActiveSetup)) { return }
    $own = "Packaging.$PackageId.Setting"
    foreach ($entry in Get-ChildItem -LiteralPath $script:ActiveSetup) {
        # Wrapper 0.7.1 used the name without anything after it.
        if ($entry.PSChildName -ne $own -and $entry.PSChildName -notlike "$own.*") { continue }
        # A package whose own name ends like this has a shortcut there, with another command.
        if ([string]$entry.GetValue('StubPath') -notmatch $script:SettingCommand) { continue }
        [PSCustomObject]@{
            Kind = 'UserSetting'; Name = [string]$entry.GetValue(''); Module = 'Packaging.UserSetting'
            Key = $Matches['key']; ValueName = $Matches['name']
        }
    }
}

function Get-WaitingRemoval {
    <#
    .SYNOPSIS
        Returns the apps that an uninstall of this package still takes away from users who sign in later.
    .PARAMETER PackageId
        The package's name.
    .EXAMPLE
        Get-WaitingRemoval -PackageId 'Sample.App'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$PackageId)

    if (-not (Test-Path -LiteralPath $script:ActiveSetup)) { return }
    foreach ($entry in Get-ChildItem -LiteralPath $script:ActiveSetup) {
        if ($entry.PSChildName -notlike "Packaging.$PackageId.Remove.{*}") { continue }
        [PSCustomObject]@{
            Kind = 'UserAppRemoval'; Name = [string]$entry.GetValue(''); Module = 'Packaging.UserApp'
        }
    }
}

function Get-SetUpdaterValue {
    <#
    .SYNOPSIS
        Returns the values that this package set to turn off an app's own updater.
    .PARAMETER PackageId
        The package's name.
    .EXAMPLE
        Get-SetUpdaterValue -PackageId 'Sample.App'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$PackageId)

    $records = "$script:UpdaterRecords\$PackageId"
    if (-not (Test-Path -LiteralPath $records)) { return }
    foreach ($record in (Get-Item -LiteralPath $records).GetValueNames()) {
        $key, $name = $record -split '\|', 2
        [PSCustomObject]@{
            Kind = 'Updater'; Name = $name; Module = 'Packaging.Updater'; Key = $key; ValueName = $name
        }
    }
}

function Get-Leftover {
    <#
    .SYNOPSIS
        Returns what earlier versions of this package gave the PC, without the things that this version has too.

    .DESCRIPTION
        Each result has a Kind (Program, Shortcut, UserShortcut, UserSetting, UserAppRemoval or Updater), a Name, and
        the Module that removes it.

    .PARAMETER PackageId
        The package's name.

    .PARAMETER Step
        The steps in this version's Package.json.

    .EXAMPLE
        Get-Leftover -PackageId 'Sample.App' -Step $settings.steps
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$PackageId, [Parameter(Mandatory)][object[]]$Step)

    # A step with remove takes a shortcut away, so it doesn't count as having one.
    $shortcuts = @($Step | Where-Object {
            $_.kind -eq 'Shortcut' -and -not ($_.PSObject.Properties['remove'] -and $_.remove)
        })
    $forEachUser = @($shortcuts | Where-Object {
            $_.PSObject.Properties['desktop'] -and $_.desktop -eq 'EachUser'
        })
    $shared = @($shortcuts | Where-Object { $_ -notin $forEachUser } | ForEach-Object { $_.name })
    $settings = @($Step | Where-Object { $_.kind -eq 'UserSetting' } | ForEach-Object { "$($_.key)|$($_.valueName)" })

    $program = "$script:AppList\Packaging.$PackageId", "$script:SetAside\$PackageId" |
        Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if ($program -and @($Step | Where-Object { $_.kind -eq 'Copy' }).Count -eq 0) {
        $folder = [string](Get-Item -LiteralPath $program).GetValue('InstallLocation')
        [PSCustomObject]@{ Kind = 'Program'; Name = $folder; Module = 'Packaging.Copy' }
    }
    $records = "$script:Records\$PackageId"
    if (Test-Path -LiteralPath $records) {
        foreach ($name in (Get-Item -LiteralPath $records).GetValueNames()) {
            if ($name -in $shared) { continue }
            [PSCustomObject]@{ Kind = 'Shortcut'; Name = $name; Module = 'Packaging.Shortcut' }
        }
    }
    $entry = "$script:ActiveSetup\Packaging.$PackageId"
    if ($forEachUser.Count -eq 0 -and (Test-Path -LiteralPath $entry)) {
        $item = Get-Item -LiteralPath $entry
        # With Remove, an uninstall is still waiting for other users to sign in.
        if ($item.GetValue('ShortcutMode') -eq 'Add') {
            $name = [string]$item.GetValue('ShortcutName')
            [PSCustomObject]@{ Kind = 'UserShortcut'; Name = $name; Module = 'Packaging.UserShortcut' }
        }
    }
    Get-RegisteredSetting -PackageId $PackageId | Where-Object { "$($_.Key)|$($_.ValueName)" -notin $settings }
    Get-WaitingRemoval -PackageId $PackageId
    # With the mode Check the package decides nothing, so what it set before goes.
    $updaters = @($Step | Where-Object { $_.kind -eq 'Updater' -and $_.mode -eq 'TurnOff' } | ForEach-Object {
            $_.values | ForEach-Object { "$($_.key)|$($_.name)" }
        })
    Get-SetUpdaterValue -PackageId $PackageId | Where-Object { "$($_.Key)|$($_.ValueName)" -notin $updaters }
}

Export-ModuleMember -Function Save-ShortcutRecord, Test-ShortcutRecord, Remove-ShortcutRecord, Get-Leftover
