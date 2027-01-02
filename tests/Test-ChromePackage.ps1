#Requires -Version 5.1
<#
.SYNOPSIS
    Installs and removes real Chrome with the package, on a throwaway Windows machine.

.DESCRIPTION
    Removes any Chrome that is already there, then runs the package the way BMC and Intune do: as SYSTEM, from 32-bit
    and 64-bit PowerShell. Stops at the first code that is not the expected one. Never run it on a PC someone uses.

.PARAMETER PackageFolder
    The finished Google.Chrome package folder.

.PARAMETER ThrowawayMachine
    Confirms that Chrome on this machine may be removed.

.EXAMPLE
    .\Test-ChromePackage.ps1 -PackageFolder 'D:\Test\Google.Chrome' -ThrowawayMachine
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$PackageFolder,
    [Parameter(Mandatory)][switch]$ThrowawayMachine
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Remove-ExistingChrome {
    <#
    .SYNOPSIS
        Removes a Chrome that was installed from an MSI, whatever its version.
    .EXAMPLE
        Remove-ExistingChrome
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param()

    $keys = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*',
    'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*'
    $products = Get-ItemProperty -Path $keys | Where-Object {
        $_.PSObject.Properties['DisplayName'] -and $_.DisplayName -eq 'Google Chrome' -and $_.PSChildName -like '{*}'
    }
    foreach ($product in $products) {
        if ($PSCmdlet.ShouldProcess($product.PSChildName, 'Uninstall Chrome')) {
            $msiArguments = '/x', $product.PSChildName, '/qn', '/norestart'
            $process = Start-Process -FilePath 'msiexec.exe' -ArgumentList $msiArguments -Wait -PassThru
            Write-Output "Removed the Chrome that was already here: exit code $($process.ExitCode)"
        }
    }
}

if (-not $ThrowawayMachine) { throw 'This removes Chrome. Run it only on a throwaway machine.' }

$runAsSystem = Join-Path $PSScriptRoot '..\tools\Invoke-PackageAsSystem.ps1'
Remove-ExistingChrome

$checks = @(
    @{ Name = 'Dry run'; Arguments = '-Action Install'; Expected = 70024 }
    @{ Name = 'Dry run, 32-bit'; Use32Bit = $true; Arguments = '-Action Install'; Expected = 70024 }
    @{ Name = 'Typing mistake, 32-bit'; Use32Bit = $true; Arguments = '-Action Install -Excute'; Expected = 70003 }
    @{ Name = 'Detect before'; Arguments = '-Action Detect'; Expected = 1 }
    @{ Name = 'Install, 32-bit'; Use32Bit = $true; Arguments = '-Action Install -Execute'; Expected = 0 }
    @{ Name = 'Detect after, 32-bit'; Use32Bit = $true; Arguments = '-Action Detect'; Expected = 0 }
    @{ Name = 'Install again'; Arguments = '-Action Install -Execute'; Expected = 0 }
    @{ Name = 'Uninstall'; Arguments = '-Action Uninstall -Execute'; Expected = 0 }
    @{ Name = 'Detect after uninstall'; Arguments = '-Action Detect'; Expected = 1 }
    @{ Name = 'Uninstall again'; Use32Bit = $true; Arguments = '-Action Uninstall -Execute'; Expected = 0 }
)
foreach ($check in $checks) {
    $options = @{ Arguments = $check.Arguments; Use32Bit = [bool]$check['Use32Bit'] }
    & $runAsSystem -PackageFolder $PackageFolder @options | Out-Null
    $code = $LASTEXITCODE
    Write-Output "$($check.Name): returned $code, expected $($check.Expected)"
    if ($code -ne $check.Expected) {
        Get-ChildItem -Path "$env:SystemDrive\Install\Logs\*" -Filter '*.log' -Recurse |
            Where-Object { $_.Name -notlike '*-msi*' } | Sort-Object -Property LastWriteTime |
            Select-Object -Last 1 | Get-Content
        throw "$($check.Name) returned $code instead of $($check.Expected)"
    }
}
