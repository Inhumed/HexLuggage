#Requires -Version 5.1
<#
.SYNOPSIS
    Turns off an app's own updater with the values that its maker documents.

.DESCRIPTION
    The values belong to the whole PC, mostly in the part of the registry that Group Policy uses too. So a value that is
    there already stays as it is. The package writes down which values it set, and takes back only those.
#>
Set-StrictMode -Version Latest

$script:Machine = 'HKLM:'
$script:Records = 'HKLM:\SOFTWARE\Packaging\Updaters'

function Get-RegistryValue {
    <#
    .SYNOPSIS
        Returns a value from the registry, or nothing when it is not there.
    .PARAMETER Path
        The key, such as HKLM:\SOFTWARE\Sample.
    .PARAMETER Name
        The name of the value.
    .EXAMPLE
        Get-RegistryValue -Path 'HKLM:\SOFTWARE\Sample' -Name 'Version'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][string]$Name)

    if (Test-Path -LiteralPath $Path) { (Get-Item -LiteralPath $Path).GetValue($Name) }
}

function Set-RegistryValue {
    <#
    .SYNOPSIS
        Writes a number or a text in the registry, and checks that it is there.
    .PARAMETER Path
        The key.
    .PARAMETER Name
        The name of the value.
    .PARAMETER Value
        The number or the text.
    .EXAMPLE
        Set-RegistryValue -Path 'HKLM:\SOFTWARE\Sample' -Name 'Update' -Value 0
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][AllowEmptyString()][object]$Value
    )

    if (-not $PSCmdlet.ShouldProcess("$Path $Name", 'Set')) { return }
    if (-not (Test-Path -LiteralPath $Path)) { $null = New-Item -Path $Path -Force -ErrorAction Stop }
    $type = if ($Value -is [string]) { 'String' } else { 'DWord' }
    $null = New-ItemProperty -LiteralPath $Path -Name $Name -Value $Value -PropertyType $type -Force -ErrorAction Stop
    if ((Get-RegistryValue -Path $Path -Name $Name) -ne $Value) { throw "$Name could not be set in $Path" }
}

function Remove-RegistryValue {
    <#
    .SYNOPSIS
        Removes a value, and the keys that are empty then. Never removes a key right below SOFTWARE or Policies.
    .PARAMETER Path
        The key.
    .PARAMETER Name
        The name of the value.
    .EXAMPLE
        Remove-RegistryValue -Path 'HKLM:\SOFTWARE\Policies\Sample\App' -Name 'Update'
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][string]$Name)

    if (-not $PSCmdlet.ShouldProcess("$Path $Name", 'Remove')) { return }
    if ((Get-Item -LiteralPath $Path).GetValueNames() -contains $Name) {
        Remove-ItemProperty -LiteralPath $Path -Name $Name -ErrorAction Stop
    }
    $level = $Path
    while ($level -notmatch '\\(SOFTWARE|Policies)$') {
        $item = Get-Item -LiteralPath $level
        if ($item.ValueCount -or $item.SubKeyCount) { break }
        Remove-Item -LiteralPath $level -ErrorAction Stop
        $level = Split-Path -Path $level -Parent
    }
}

function Set-UpdaterValue {
    <#
    .SYNOPSIS
        Sets one value that turns an updater off, unless somebody else decided about it.

    .DESCRIPTION
        Returns Set when the package set it, now or in an earlier run. Returns Same when somebody else, such as Group
        Policy, has set the same value, and Other when they set another one. Those two stay as they are.

    .PARAMETER PackageId
        The package's name.

    .PARAMETER Setting
        The key below HKLM, the name and the value.

    .EXAMPLE
        Set-UpdaterValue -PackageId 'Sample.App' -Setting $step.values[0]
    #>
    [CmdletBinding(SupportsShouldProcess)]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$PackageId, [Parameter(Mandatory)][object]$Setting)

    $state = Get-UpdaterState -PackageId $PackageId -Setting $Setting
    $record = @{ Path = "$script:Records\$PackageId"; Name = "$($Setting.key)|$($Setting.name)" }
    if ($state -in 'Same', 'Other') {
        # Somebody changed it after this package set it, so it is theirs now.
        if ($null -ne (Get-RegistryValue @record)) { Remove-RegistryValue @record }
        return $state
    }
    if (-not $PSCmdlet.ShouldProcess($Setting.name, 'Set')) { return }
    # The record first: a value without a record would stay forever.
    Set-RegistryValue @record -Value $Setting.value
    Set-RegistryValue -Path "$script:Machine\$($Setting.key)" -Name $Setting.name -Value $Setting.value
    return 'Set'
}

function Get-UpdaterState {
    <#
    .SYNOPSIS
        Says who decided about a value: Missing, Own, Same (somebody else, the same value) or Other. Changes nothing.
    .PARAMETER PackageId
        The package's name.
    .PARAMETER Setting
        The key below HKLM, the name and the value.
    .EXAMPLE
        Get-UpdaterState -PackageId 'Sample.App' -Setting $step.values[0]
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$PackageId, [Parameter(Mandatory)][object]$Setting)

    $now = Get-RegistryValue -Path "$script:Machine\$($Setting.key)" -Name $Setting.name
    if ($null -eq $now) { return 'Missing' }
    $own = Get-RegistryValue -Path "$script:Records\$PackageId" -Name "$($Setting.key)|$($Setting.name)"
    if ($null -ne $own -and $own -eq $now) { return 'Own' }
    if ($now -eq $Setting.value) { return 'Same' }
    return 'Other'
}

function Reset-UpdaterValue {
    <#
    .SYNOPSIS
        Takes back a value that this package set. Returns false when it was not the package's own any more.
    .PARAMETER PackageId
        The package's name.
    .PARAMETER Setting
        The key below HKLM and the name.
    .EXAMPLE
        Reset-UpdaterValue -PackageId 'Sample.App' -Setting $step.values[0]
    #>
    [CmdletBinding(SupportsShouldProcess)]
    [OutputType([bool])]
    param([Parameter(Mandatory)][string]$PackageId, [Parameter(Mandatory)][object]$Setting)

    $record = @{ Path = "$script:Records\$PackageId"; Name = "$($Setting.key)|$($Setting.name)" }
    $value = @{ Path = "$script:Machine\$($Setting.key)"; Name = $Setting.name }
    $own = Get-RegistryValue @record
    if ($null -eq $own -or -not $PSCmdlet.ShouldProcess($Setting.name, 'Take back')) { return $false }
    $now = Get-RegistryValue @value
    $isOwn = $null -ne $now -and $now -eq $own
    if ($isOwn) { Remove-RegistryValue @value }
    Remove-RegistryValue @record
    return $isOwn
}

function Test-ManagedPC {
    <#
    .SYNOPSIS
        Says whether this PC is in a domain or in Microsoft Entra ID, or managed by a service such as Intune.
    .DESCRIPTION
        Some updaters, such as Chrome's, only obey policies on such a PC.
    .EXAMPLE
        Test-ManagedPC
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param()

    if ((Get-CimInstance -ClassName Win32_ComputerSystem -ErrorAction Stop).PartOfDomain) { return $true }
    $joined = 'HKLM:\SYSTEM\CurrentControlSet\Control\CloudDomainJoin\JoinInfo'
    if ((Test-Path -LiteralPath $joined) -and (Get-Item -LiteralPath $joined).SubKeyCount) { return $true }
    $enrolled = 'HKLM:\SOFTWARE\Microsoft\Enrollments'
    if (-not (Test-Path -LiteralPath $enrolled)) { return $false }
    # Every enrollment has a key, also old ones. Only one that is in use names its service.
    return @(Get-ChildItem -LiteralPath $enrolled | Where-Object { $_.GetValue('ProviderID') }).Count -gt 0
}

Export-ModuleMember -Function Set-UpdaterValue, Get-UpdaterState, Reset-UpdaterValue, Test-ManagedPC
