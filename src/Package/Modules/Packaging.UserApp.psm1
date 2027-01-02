#Requires -Version 5.1
<#
.SYNOPSIS
    Finds and removes apps that Windows Installer put there for one user only.

.DESCRIPTION
    Some apps install a part of themselves the first time that somebody opens them, such as the meeting add-in of
    Microsoft Teams. Windows can list that part for the whole PC. But only the user it belongs to can remove it, and
    SYSTEM gets 1605: not installed.

    So the package removes it as the user who is signed in. For everybody else it registers the command with Active
    Setup, and Windows runs that once for each user when they sign in, as that user.
#>
Set-StrictMode -Version Latest

Import-Module -Name (Join-Path -Path $PSScriptRoot -ChildPath 'Packaging.Process.psm1')

$script:ActiveSetup = 'HKLM:\SOFTWARE\Microsoft\Active Setup\Installed Components'
# Windows Installer's own list: one key for each account, and in it one for each product.
$script:UserData = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\UserData'
# What is installed for the whole PC belongs to SYSTEM there.
$script:WholePc = 'S-1-5-18'

function ConvertFrom-PackedCode {
    <#
    .SYNOPSIS
        Returns the product code that Windows Installer writes without dashes, and with its characters in another order.
    .PARAMETER Packed
        The 32 characters from the registry.
    .EXAMPLE
        ConvertFrom-PackedCode -Packed '3A37BA7A01BC5AA4D983A6FEBFEDC419'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][ValidatePattern('^[0-9A-Fa-f]{32}$')][string]$Packed)

    # The first three parts are written backwards, and after them every two characters are swapped.
    $text = ''
    $start = 0
    foreach ($length in 8, 4, 4, 2, 2, 2, 2, 2, 2, 2, 2) {
        $part = $Packed.Substring($start, $length).ToCharArray()
        [array]::Reverse($part)
        $text += -join $part
        $start += $length
    }
    return ([guid]$text).ToString('B').ToUpperInvariant()
}

function Get-UserApp {
    <#
    .SYNOPSIS
        Returns the apps with a matching name that Windows Installer has for single users, whoever is signed in.

    .DESCRIPTION
        Leaves out a product that is also there for the whole PC. Then its code means that one.

    .PARAMETER NamePattern
        Regular expression for the name. Upper and lower case count as the same.

    .PARAMETER Publisher
        Only apps from exactly this publisher.

    .EXAMPLE
        Get-UserApp -NamePattern '^Sample Part$'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$NamePattern,
        [AllowNull()][AllowEmptyString()][string]$Publisher
    )

    if (-not (Test-Path -LiteralPath $script:UserData)) { return }
    foreach ($account in Get-ChildItem -LiteralPath $script:UserData) {
        $sid = $account.PSChildName
        $products = "$script:UserData\$sid\Products"
        if (-not (Test-Path -LiteralPath $products)) { continue }
        foreach ($product in Get-ChildItem -LiteralPath $products) {
            $packed = $product.PSChildName
            $path = "$products\$packed\InstallProperties"
            if ($packed -notmatch '^[0-9A-Fa-f]{32}$' -or -not (Test-Path -LiteralPath $path)) { continue }
            $facts = Get-Item -LiteralPath $path
            $name = [string]$facts.GetValue('DisplayName')
            if (-not $name -or $name -notmatch $NamePattern) { continue }
            if ($Publisher -and [string]$facts.GetValue('Publisher') -ne $Publisher) { continue }
            # This also leaves out SYSTEM's own entries.
            if (Test-Path -LiteralPath "$script:UserData\$script:WholePc\Products\$packed") { continue }
            [PSCustomObject]@{
                Name = $name; Version = [string]$facts.GetValue('DisplayVersion'); IsMsi = $true
                KeyName = ConvertFrom-PackedCode -Packed $packed; Sid = $sid
            }
        }
    }
}

function Register-UserAppRemoval {
    <#
    .SYNOPSIS
        Makes every user lose an app that is only there for them, at their next sign-in.
    .PARAMETER PackageId
        The package's name.
    .PARAMETER App
        The app, from Get-UserApp.
    .EXAMPLE
        Register-UserAppRemoval -PackageId 'Sample.App' -App $app
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$PackageId, [Parameter(Mandatory)][object]$App)

    $path = "$script:ActiveSetup\Packaging.$PackageId.Remove.$($App.KeyName)"
    if (-not (Test-Path -LiteralPath $path)) { $null = New-Item -Path $path -Force -ErrorAction Stop }
    $installer = Join-Path -Path ([System.Environment]::SystemDirectory) -ChildPath 'msiexec.exe'
    $values = [ordered]@{
        '(default)' = $App.Name
        StubPath = '"{0}" /x {1} /qn /norestart' -f $installer, $App.KeyName
        # Somebody who did this after an earlier uninstall can have the app again, so it counts as new each time.
        Version = Get-NextVersion -Last ([string](Get-Item -LiteralPath $path).GetValue('Version'))
    }
    foreach ($value in $values.GetEnumerator()) {
        Set-ItemProperty -LiteralPath $path -Name $value.Key -Value $value.Value -ErrorAction Stop
    }
}

function Unregister-UserAppRemoval {
    <#
    .SYNOPSIS
        Calls off what Register-UserAppRemoval registered, because the package installs the app again.
    .PARAMETER PackageId
        The package's name.
    .EXAMPLE
        Unregister-UserAppRemoval -PackageId 'Sample.App'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$PackageId)

    if (-not (Test-Path -LiteralPath $script:ActiveSetup)) { return }
    foreach ($entry in Get-ChildItem -LiteralPath $script:ActiveSetup) {
        if ($entry.PSChildName -notlike "Packaging.$PackageId.Remove.{*}") { continue }
        Remove-Item -LiteralPath "$script:ActiveSetup\$($entry.PSChildName)" -Recurse -Force -ErrorAction Stop
    }
}

Export-ModuleMember -Function Get-UserApp, Register-UserAppRemoval, Unregister-UserAppRemoval
