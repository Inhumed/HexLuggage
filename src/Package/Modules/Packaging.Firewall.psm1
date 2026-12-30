#Requires -Version 5.1
<#
.SYNOPSIS
    Adds and removes the firewall rules of a package.
#>
Set-StrictMode -Version Latest

function Get-RuleId {
    <#
    .SYNOPSIS
        Returns the name Windows stores a rule under. It holds the package, so another package's rule is never touched.
    .PARAMETER PackageId
        The package.
    .PARAMETER Name
        The rule's name from Package.json.
    .EXAMPLE
        Get-RuleId -PackageId 'Sample.App' -Name 'Sample App in'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$PackageId, [Parameter(Mandatory)][string]$Name)

    return "Packaging-$PackageId-$Name"
}

function Get-StoredRule {
    <#
    .SYNOPSIS
        Returns a rule from the firewall, or nothing when it is not there.
    .PARAMETER Id
        The name from Get-RuleId.
    .EXAMPLE
        Get-StoredRule -Id $id
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Id)

    # A missing rule is normal here. Matching in our own code avoids * and ? in a name working as wildcards.
    return Get-NetFirewallRule -PolicyStore PersistentStore | Where-Object { $_.Name -eq $Id }
}

function Add-PackageFirewallRule {
    <#
    .SYNOPSIS
        Creates one firewall rule and checks that it is there. An older copy of the same rule is replaced.

    .PARAMETER PackageId
        The package the rule belongs to.

    .PARAMETER Rule
        The rule from Package.json: name, direction, action, and at least one of program, localPort, remotePort and
        remoteAddress. Optional: protocol (TCP unless set, when a port is given) and profile.

    .EXAMPLE
        Add-PackageFirewallRule -PackageId 'Sample.App' -Rule $rule
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$PackageId, [Parameter(Mandatory)][object]$Rule)

    $id = Get-RuleId -PackageId $PackageId -Name $Rule.name
    $ruleArguments = @{
        Name = $id; DisplayName = $Rule.name; Group = $PackageId
        Direction = $Rule.direction; Action = $Rule.action; ErrorAction = 'Stop'
    }
    $optional = @{
        program = 'Program'; localPort = 'LocalPort'; remotePort = 'RemotePort'; remoteAddress = 'RemoteAddress'
        protocol = 'Protocol'; profile = 'Profile'
    }
    foreach ($name in $optional.Keys) {
        $property = $Rule.PSObject.Properties[$name]
        if ($null -ne $property -and $property.Value) { $ruleArguments[$optional[$name]] = $property.Value }
    }
    if ($ruleArguments.ContainsKey('Program')) {
        $ruleArguments.Program = [System.Environment]::ExpandEnvironmentVariables($ruleArguments.Program)
    }
    $hasPort = $ruleArguments.ContainsKey('LocalPort') -or $ruleArguments.ContainsKey('RemotePort')
    if ($hasPort -and -not $ruleArguments.ContainsKey('Protocol')) { $ruleArguments.Protocol = 'TCP' }

    $null = Remove-PackageFirewallRule -PackageId $PackageId -Name $Rule.name
    $null = New-NetFirewallRule @ruleArguments
    if (-not (Get-StoredRule -Id $id)) { throw "The firewall rule '$($Rule.name)' is not there after adding it" }
}

function Remove-PackageFirewallRule {
    <#
    .SYNOPSIS
        Removes one firewall rule of a package. Returns whether there was one.

    .PARAMETER PackageId
        The package the rule belongs to.

    .PARAMETER Name
        The rule's name from Package.json.

    .EXAMPLE
        Remove-PackageFirewallRule -PackageId 'Sample.App' -Name 'Sample App in'
    #>
    [CmdletBinding(SupportsShouldProcess)]
    [OutputType([bool])]
    param([Parameter(Mandatory)][string]$PackageId, [Parameter(Mandatory)][string]$Name)

    $id = Get-RuleId -PackageId $PackageId -Name $Name
    $stored = Get-StoredRule -Id $id
    if (-not $stored) { return $false }
    if (-not $PSCmdlet.ShouldProcess($Name, 'Remove the firewall rule')) { return $false }
    $stored | Remove-NetFirewallRule -ErrorAction Stop
    if (Get-StoredRule -Id $id) { throw "The firewall rule '$Name' is still there after removing it" }
    return $true
}

Export-ModuleMember -Function Add-PackageFirewallRule, Remove-PackageFirewallRule
