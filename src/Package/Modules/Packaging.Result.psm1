#Requires -Version 5.1
<#
.SYNOPSIS
    Writes the result of one run as a small JSON file beside its log.

.DESCRIPTION
    The log collector sends these files to a shared folder, where the packaging tool counts them. So the file holds no
    name of a PC or a person, and no path.
#>
Set-StrictMode -Version Latest

$script:WindowsKey = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'

function Get-WindowsVersion {
    <#
    .SYNOPSIS
        Returns the full version of Windows, such as 10.0.26100.2314.
    .EXAMPLE
        Get-WindowsVersion
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param()

    $version = [System.Environment]::OSVersion.Version
    # The last number shows the month's update. .NET has no access to it.
    $revision = (Get-ItemProperty -Path $script:WindowsKey -ErrorAction SilentlyContinue).PSObject.Properties['UBR']
    if (-not $revision) { return "$($version.Major).$($version.Minor).$($version.Build)" }
    return "$($version.Major).$($version.Minor).$($version.Build).$($revision.Value)"
}

function Write-PackageResult {
    <#
    .SYNOPSIS
        Writes the result file and returns its path. It has the log's name, with .json at the end.
    .PARAMETER LogPath
        The log of this run.
    .PARAMETER Package
        The package's name.
    .PARAMETER Version
        The package's version. It can be empty.
    .PARAMETER Action
        Install, Uninstall or Repair.
    .PARAMETER ExitCode
        The code that the package returns.
    .PARAMETER FailedStep
        The names of the steps that failed. Empty when nothing did.
    .PARAMETER Seconds
        How long the run took.
    .PARAMETER Wrapper
        The version of the wrapper.
    .EXAMPLE
        Write-PackageResult -LogPath $log -Package 'Sample.App' -Action Install -ExitCode 0 -Seconds 3 -Wrapper '1.0.0'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$LogPath,
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Package,
        [AllowEmptyString()][string]$Version = '',
        [Parameter(Mandatory)][string]$Action,
        [Parameter(Mandatory)][int]$ExitCode,
        [AllowEmptyCollection()][string[]]$FailedStep = @(),
        [Parameter(Mandatory)][double]$Seconds,
        [Parameter(Mandatory)][string]$Wrapper
    )

    $result = [ordered]@{
        schemaVersion = 1
        package = $Package
        version = $Version
        action = $Action
        exitCode = $ExitCode
        failedStep = $FailedStep -join ', '
        seconds = [math]::Round($Seconds, 1)
        windows = Get-WindowsVersion
        time = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ', [cultureinfo]::InvariantCulture)
        wrapper = $Wrapper
    }
    $path = $LogPath -replace '\.log$', '.json'
    if ($path -eq $LogPath) { throw "The log '$LogPath' does not end in .log" }
    Set-Content -LiteralPath $path -Value (ConvertTo-Json -InputObject $result) -Encoding UTF8 -ErrorAction Stop
    return $path
}

Export-ModuleMember -Function Write-PackageResult
