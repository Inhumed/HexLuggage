#Requires -Version 5.1
<#
.SYNOPSIS
    A sample plugin that supplies numbers for the page Metrics. All of them are made up.

.DESCRIPTION
    Start with a copy of it to write a plugin that supplies real ones. The formats are in docs\plugins.md. The packages
    take turns: one is fine, one is behind, one fails on some PCs, and one is missing.

.EXAMPLE
    packager plugin try .\SamplePlugins\Sample.Numbers intune --packages D:\TestPackages
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module -Name (Join-Path $PSScriptRoot 'Packager.Plugin.psm1') -Force

function Get-SampleDeployment {
    <#
    .SYNOPSIS
        Makes up what Intune has of each package.
    .PARAMETER Package
        The live packages.
    .EXAMPLE
        Get-SampleDeployment -Package $live
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Package)

    for ($number = 0; $number -lt $Package.Count; $number++) {
        $entry = $Package[$number]
        $turn = $number % 4
        # No row at all means that Intune doesn't have the package.
        if ($turn -eq 3) { continue }
        @{
            package = "$($entry.type)/$($entry.name)"; externalId = "made-up-$number"
            externalName = "$($entry.app) (made up)"; version = if ($turn -eq 1) { '0.1' } else { $entry.version }
            assigned = $true; installed = 118 - 9 * $turn; failed = if ($turn -eq 2) { 9 } else { 0 }; pending = $turn
        }
    }
}

function Get-SampleHole {
    <#
    .SYNOPSIS
        Makes up security holes for each package.
    .PARAMETER Package
        The live packages.
    .EXAMPLE
        Get-SampleHole -Package $live
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Package)

    for ($number = 0; $number -lt $Package.Count; $number++) {
        $entry = $Package[$number]
        $row = @{
            package = "$($entry.type)/$($entry.name)"; version = $entry.version; publishedId = $entry.id
            result = ('None found', 'Affected', 'Not linked', 'Affected')[$number % 4]
        }
        if ($row.result -eq 'Affected') {
            # Real numbers never have so many zeros.
            $row.cve = 'CVE-2020-000{0}' -f ($number % 10)
            $row.attacked = $number % 4 -eq 1
            $row.severity = if ($row.attacked) { 'High' } else { 'Medium' }
            $row.basis = 'nothing, it is made up'
            $row.fixedIn = '999.0'
        }
        $row
    }
}

function Get-Answer {
    <#
    .SYNOPSIS
        Supplies the numbers that the action is about.
    .PARAMETER Question
        What the tool asked.
    .EXAMPLE
        Get-Answer -Question $question
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][object]$Question)

    $live = @($Question.packages | Where-Object { $_.isLive })
    $data = if ($Question.action -eq 'intune') {
        @{ format = 'deployment'; place = 'Intune'; rows = @(Get-SampleDeployment -Package $live) }
    } else {
        @{ format = 'vulnerability'; place = 'Made-up list'; rows = @(Get-SampleHole -Package $live) }
    }
    Write-PluginLog -Text "Made up $($data.rows.Count) rows"
    @{
        type = 'done'; result = 'success'; heading = 'The made-up numbers are ready'; data = $data
        text = "$($data.rows.Count) rows about $($live.Count) live packages. Nothing in them is true."
        next = 'Open Metrics in the menu Plugins.'
    }
}

# The tests load the functions with a dot, and then nothing should run.
if ($MyInvocation.InvocationName -ne '.') {
    $onError = @{ ErrorHeading = 'No numbers were made up'; ErrorNext = 'The log says why. Send it to the maker.' }
    exit (Invoke-PluginStep -Step ${function:Get-Answer} @onError)
}
