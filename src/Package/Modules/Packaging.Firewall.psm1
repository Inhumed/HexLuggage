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
    .PARAMETER UserSid
        The user whose own copy of the rule it is. Empty for a rule that fits everyone.
    .EXAMPLE
        Get-RuleId -PackageId 'Sample.App' -Name 'Sample App in'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)][string]$PackageId,
        [Parameter(Mandatory)][string]$Name,
        [AllowEmptyString()][string]$UserSid = ''
    )

    if ($UserSid) { return "Packaging-$PackageId-$Name-$UserSid" }
    return "Packaging-$PackageId-$Name"
}

function Get-StoredRule {
    <#
    .SYNOPSIS
        Returns a rule from the firewall, or nothing when it is not there.
    .PARAMETER Id
        The name from Get-RuleId.
    .PARAMETER PackageId
        Only a rule of this package. The names of two packages and their rules can add up to the same text.
    .PARAMETER WithUsers
        Also the copies of this rule for single users.
    .EXAMPLE
        Get-StoredRule -Id $id
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Id, [string]$PackageId, [switch]$WithUsers)

    # A missing rule is normal here. Matching in our own code avoids * and ? in a name working as wildcards.
    $userPattern = '^' + [regex]::Escape($Id) + '-S-1-[\d-]+$'
    return Get-NetFirewallRule -PolicyStore PersistentStore |
        Where-Object { $_.Name -eq $Id -or ($WithUsers -and $_.Name -match $userPattern) } |
        Where-Object { -not $PackageId -or $_.Group -eq $PackageId }
}

function Add-PackageFirewallRule {
    <#
    .SYNOPSIS
        Creates one firewall rule and checks that it is there. An older copy of the same rule is replaced. Returns
        whether the PC did not have the rule yet.

    .PARAMETER PackageId
        The package the rule belongs to.

    .PARAMETER Rule
        The rule from Package.json: name, direction, action, and at least one of program, localPort, remotePort and
        remoteAddress. Optional: protocol (TCP unless set, when a port is given) and profile.

    .PARAMETER UserSid
        The user whose folder the program is in. Each user then has a rule of their own. Empty for a shared folder.

    .EXAMPLE
        Add-PackageFirewallRule -PackageId 'Sample.App' -Rule $rule
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param(
        [Parameter(Mandatory)][string]$PackageId,
        [Parameter(Mandatory)][object]$Rule,
        [AllowEmptyString()][string]$UserSid = ''
    )

    $id = Get-RuleId -PackageId $PackageId -Name $Rule.name -UserSid $UserSid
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

    $wasThere = Remove-PackageFirewallRule -PackageId $PackageId -Name $Rule.name -UserSid $UserSid
    $null = New-NetFirewallRule @ruleArguments
    if (-not (Get-StoredRule -Id $id -PackageId $PackageId)) {
        throw "The firewall rule '$($Rule.name)' is not there after adding it"
    }
    return -not $wasThere
}

function Remove-PackageFirewallRule {
    <#
    .SYNOPSIS
        Removes one firewall rule of a package, for one user or for everyone. Returns whether there was one.

    .PARAMETER PackageId
        The package the rule belongs to.

    .PARAMETER Name
        The rule's name from Package.json.

    .PARAMETER UserSid
        Only this user's own copy of the rule. When it is empty, the copies of all users go.

    .EXAMPLE
        Remove-PackageFirewallRule -PackageId 'Sample.App' -Name 'Sample App in'
    #>
    [CmdletBinding(SupportsShouldProcess)]
    [OutputType([bool])]
    param(
        [Parameter(Mandatory)][string]$PackageId,
        [Parameter(Mandatory)][string]$Name,
        [AllowEmptyString()][string]$UserSid = ''
    )

    $id = Get-RuleId -PackageId $PackageId -Name $Name -UserSid $UserSid
    $stored = Get-StoredRule -Id $id -PackageId $PackageId -WithUsers:(-not $UserSid)
    if (-not $stored) { return $false }
    if (-not $PSCmdlet.ShouldProcess($Name, 'Remove the firewall rule')) { return $false }
    $stored | Remove-NetFirewallRule -ErrorAction Stop
    if (Get-StoredRule -Id $id -PackageId $PackageId -WithUsers:(-not $UserSid)) {
        throw "The firewall rule '$Name' is still there after removing it"
    }
    return $true
}

function Get-PackageFirewallProgram {
    <#
    .SYNOPSIS
        Returns the program of a rule that this package made earlier, or an empty text.

    .PARAMETER PackageId
        The package the rule belongs to.

    .PARAMETER Name
        The rule's name from Package.json.

    .PARAMETER UserSid
        The user whose own copy of the rule it is. Empty for a rule that fits everyone.

    .EXAMPLE
        Get-PackageFirewallProgram -PackageId 'Sample.App' -Name 'Sample App in'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)][string]$PackageId,
        [Parameter(Mandatory)][string]$Name,
        [AllowEmptyString()][string]$UserSid = ''
    )

    $id = Get-RuleId -PackageId $PackageId -Name $Name -UserSid $UserSid
    $stored = Get-StoredRule -Id $id -PackageId $PackageId
    if (-not $stored) { return '' }
    return [string]($stored | Get-NetFirewallApplicationFilter).Program
}

function Set-PackageFirewallProgram {
    <#
    .SYNOPSIS
        Points a rule of this package to another program, such as the older version after an update that failed.

    .PARAMETER PackageId
        The package the rule belongs to.

    .PARAMETER Name
        The rule's name from Package.json.

    .PARAMETER Program
        Full path of the program.

    .PARAMETER UserSid
        The user whose own copy of the rule it is. Empty for a rule that fits everyone.

    .EXAMPLE
        Set-PackageFirewallProgram -PackageId 'Sample.App' -Name 'Sample App in' -Program 'C:\Apps\1.0\sample.exe'
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Mandatory)][string]$PackageId,
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$Program,
        [AllowEmptyString()][string]$UserSid = ''
    )

    if (-not $PSCmdlet.ShouldProcess($Name, "Point the firewall rule to $Program")) { return }
    $id = Get-RuleId -PackageId $PackageId -Name $Name -UserSid $UserSid
    Get-StoredRule -Id $id -PackageId $PackageId |
        Set-NetFirewallRule -Program $Program -ErrorAction Stop
}

function Suspend-ProgramFirewallRule {
    <#
    .SYNOPSIS
        Turns off the rules that others made for exactly this program, and returns them.

    .DESCRIPTION
        Windows makes such rules when somebody answers its question about a program that listens. For a user without
        administrator rights they always block, and a rule that blocks wins over one that allows. They are only turned
        off, so they can come back. Rules from a policy and rules of the same package stay as they are.

    .PARAMETER PackageId
        The package that has its own rule for the program.

    .PARAMETER Program
        Full path of the program.

    .PARAMETER Direction
        Inbound or Outbound.

    .EXAMPLE
        Suspend-ProgramFirewallRule -PackageId 'Sample.App' -Program 'C:\Apps\sample.exe' -Direction Inbound
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$PackageId,
        [Parameter(Mandatory)][string]$Program,
        [Parameter(Mandatory)][ValidateSet('Inbound', 'Outbound')][string]$Direction
    )

    $path = [System.Environment]::ExpandEnvironmentVariables($Program)
    $own = "Packaging-$PackageId-"
    # All filters at once, because asking for the filter of each rule takes minutes on some PCs.
    $filters = @(Get-NetFirewallApplicationFilter -PolicyStore PersistentStore | Where-Object {
            $_.Program -and [System.Environment]::ExpandEnvironmentVariables($_.Program) -eq $path
        })
    foreach ($filter in $filters) {
        $filter | Get-NetFirewallRule | Where-Object {
            -not $_.Name.StartsWith($own) -and "$($_.Direction)" -eq $Direction -and "$($_.Enabled)" -eq 'True'
        } | ForEach-Object {
            $_ | Disable-NetFirewallRule -ErrorAction Stop
            [PSCustomObject]@{ Id = $_.Name; Name = $_.DisplayName }
        }
    }
}

function Get-LeftFirewallRule {
    <#
    .SYNOPSIS
        Returns the rules that an earlier version of this package made and that this one doesn't have.

    .PARAMETER PackageId
        The package. Only rules that it made itself are returned.

    .PARAMETER Keep
        The names of the rules in this version. A user's own copy of such a rule stays too.

    .EXAMPLE
        Get-LeftFirewallRule -PackageId 'Sample.App' -Keep 'Sample App in'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$PackageId,
        [Parameter(Mandatory)][AllowEmptyCollection()][string[]]$Keep
    )

    $own = "Packaging-$PackageId-"
    $kept = @($Keep | ForEach-Object { Get-RuleId -PackageId $PackageId -Name $_ })
    $userPart = '-S-1-[\d-]+$'
    # Asked for without a group, because Windows reports an error when a group has no rules.
    Get-NetFirewallRule -PolicyStore PersistentStore -ErrorAction Stop | Where-Object {
        $_.Group -eq $PackageId -and $_.Name.StartsWith($own, [System.StringComparison]::OrdinalIgnoreCase) -and
        $_.Name -notin $kept -and ($_.Name -replace $userPart) -notin $kept
    } | ForEach-Object { [PSCustomObject]@{ Id = $_.Name; Name = $_.DisplayName } }
}

function Resume-ProgramFirewallRule {
    <#
    .SYNOPSIS
        Turns a rule on again that Suspend-ProgramFirewallRule turned off.

    .PARAMETER Id
        The id that it returned.

    .EXAMPLE
        Resume-ProgramFirewallRule -Id $rule.Id
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Id)

    Get-StoredRule -Id $Id | Enable-NetFirewallRule -ErrorAction Stop
}

function Remove-ProgramFirewallRule {
    <#
    .SYNOPSIS
        Removes the rule with this id.

    .PARAMETER Id
        The id from Suspend-ProgramFirewallRule or Get-LeftFirewallRule.

    .EXAMPLE
        Remove-ProgramFirewallRule -Id $rule.Id
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)][string]$Id)

    if (-not $PSCmdlet.ShouldProcess($Id, 'Remove the firewall rule')) { return }
    Get-StoredRule -Id $Id | Remove-NetFirewallRule -ErrorAction Stop
}

Export-ModuleMember -Function @(
    'Add-PackageFirewallRule', 'Remove-PackageFirewallRule', 'Get-PackageFirewallProgram',
    'Set-PackageFirewallProgram', 'Suspend-ProgramFirewallRule', 'Resume-ProgramFirewallRule',
    'Remove-ProgramFirewallRule', 'Get-LeftFirewallRule'
)
