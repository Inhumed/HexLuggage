#Requires -Version 5.1
<#
.SYNOPSIS
    Sets one number in every user's own part of the registry, such as "the license was accepted".

.DESCRIPTION
    A package runs as SYSTEM, which can't safely write in other people's part of the registry. So it registers a command
    with Active Setup, and Windows runs that once for each user when they sign in, as that user. The user who is signed
    in now and SYSTEM itself get the value at once.
#>
Set-StrictMode -Version Latest

Import-Module -Name (Join-Path -Path $PSScriptRoot -ChildPath 'Packaging.Process.psm1')

$script:ActiveSetup = 'HKLM:\SOFTWARE\Microsoft\Active Setup\Installed Components'
# SYSTEM's own part of the registry.
$script:SystemHive = 'Registry::HKEY_USERS\S-1-5-18'

function Get-UserSettingCommand {
    <#
    .SYNOPSIS
        Returns FilePath and Arguments of the command that sets the value for the user who runs it.
    .PARAMETER Key
        The key, without HKCU in front.
    .PARAMETER ValueName
        The name of the value.
    .PARAMETER Value
        The number.
    .EXAMPLE
        Get-UserSettingCommand -Key 'Software\Sample' -ValueName 'Accepted' -Value 1
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidatePattern('^Software(\\[A-Za-z0-9 ._-]+)+$')][string]$Key,
        [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9 ._-]+$')][string]$ValueName,
        [Parameter(Mandatory)][ValidateRange(0, 2147483647)][int]$Value
    )

    return [PSCustomObject]@{
        FilePath = Join-Path -Path ([System.Environment]::SystemDirectory) -ChildPath 'reg.exe'
        Arguments = 'add "HKCU\{0}" /v "{1}" /t REG_DWORD /d {2} /f' -f $Key, $ValueName, $Value
    }
}

function Get-UserSettingPath {
    <#
    .SYNOPSIS
        Returns where Active Setup has the command of this setting. A package can have more than one.
    .PARAMETER PackageId
        The package's name.
    .PARAMETER Setting
        The Key and ValueName.
    .EXAMPLE
        Get-UserSettingPath -PackageId 'Sample.App' -Setting $setting
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$PackageId, [Parameter(Mandatory)][hashtable]$Setting)

    $name = $Setting.Key -replace '^Software\\' -replace '\\', '-'
    return "$script:ActiveSetup\Packaging.$PackageId.Setting.$name.$($Setting.ValueName)"
}

function Register-UserSetting {
    <#
    .SYNOPSIS
        Gives the value to every user when they sign in, and to SYSTEM now.
    .PARAMETER PackageId
        The package's name.
    .PARAMETER Name
        What it is for, in plain words.
    .PARAMETER Setting
        The Key, ValueName and Value.
    .EXAMPLE
        Register-UserSetting -PackageId 'Sample.App' -Name 'License' -Setting $setting
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$PackageId,
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][hashtable]$Setting
    )

    $command = Get-UserSettingCommand @Setting
    $text = '"{0}" {1}' -f $command.FilePath, $command.Arguments
    # Windows skips a longer command at sign-in without a word. See Packaging.UserShortcut.psm1.
    if ($text.Length -gt 259) { throw "Windows would skip this command at sign-in, because it is too long: $text" }
    $path = Get-UserSettingPath -PackageId $PackageId -Setting $Setting
    if (-not (Test-Path -LiteralPath $path)) { $null = New-Item -Path $path -Force -ErrorAction Stop }
    # Without a change, the users who have it already are left alone.
    $entry = Get-Item -LiteralPath $path
    if ([string]$entry.GetValue('StubPath') -ne $text) {
        $version = Get-NextVersion -Last ([string]$entry.GetValue('Version'))
        $values = [ordered]@{ '(default)' = $Name; StubPath = $text; Version = $version }
        foreach ($value in $values.GetEnumerator()) {
            Set-ItemProperty -LiteralPath $path -Name $value.Key -Value $value.Value -ErrorAction Stop
        }
    }
    $before = Get-FirstSettingPath -PackageId $PackageId
    if ($before) { Remove-Item -LiteralPath $before -Recurse -Force -ErrorAction Stop }
    $own = "$script:SystemHive\$($Setting.Key)"
    if (-not (Test-Path -LiteralPath $own)) { $null = New-Item -Path $own -Force -ErrorAction Stop }
    $value = @{ Name = $Setting.ValueName; Value = $Setting.Value; PropertyType = 'DWord' }
    $null = New-ItemProperty -LiteralPath $own @value -Force -ErrorAction Stop
}

function Get-FirstSettingPath {
    <#
    .SYNOPSIS
        Returns the registry key that wrapper 0.7.1 used for a package's only setting, or nothing when it isn't there.
    .DESCRIPTION
        A package whose own name ends in .Setting has a shortcut under the same key, with another command.
    .PARAMETER PackageId
        The package's name.
    .EXAMPLE
        Get-FirstSettingPath -PackageId 'Sample.App'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$PackageId)

    $path = "$script:ActiveSetup\Packaging.$PackageId.Setting"
    if (-not (Test-Path -LiteralPath $path)) { return }
    if ([string](Get-Item -LiteralPath $path).GetValue('StubPath') -notlike '*\reg.exe" add "HKCU\*') { return }
    return $path
}

function Unregister-UserSetting {
    <#
    .SYNOPSIS
        Stops giving the value to users who sign in later. Returns whether it was registered. Who has it keeps it.
    .PARAMETER PackageId
        The package's name.
    .PARAMETER Setting
        The Key and ValueName.
    .EXAMPLE
        Unregister-UserSetting -PackageId 'Sample.App' -Setting $setting
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param([Parameter(Mandatory)][string]$PackageId, [Parameter(Mandatory)][hashtable]$Setting)

    $paths = (Get-UserSettingPath -PackageId $PackageId -Setting $Setting), (Get-FirstSettingPath -PackageId $PackageId)
    $found = @($paths | Where-Object { $_ -and (Test-Path -LiteralPath $_) })
    foreach ($path in $found) { Remove-Item -LiteralPath $path -Recurse -Force -ErrorAction Stop }
    return $found.Count -gt 0
}

Export-ModuleMember -Function Get-UserSettingCommand, Register-UserSetting, Unregister-UserSetting
