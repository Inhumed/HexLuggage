#Requires -Version 5.1
<#
.SYNOPSIS
    Reads hidden values that travel in the package, for the package's own scripts.

.DESCRIPTION
    This hides a value from a casual look. It does not protect it, because the key travels in the same package: anyone
    who can read the package can read the value. Use it only under the recorded exception (docs/decisions/0003), and
    mark both files under removeAfterRun, so they do not stay on the PC.

    The values are in Files\Secrets.json and the key is in Files\Secrets.key.

.EXAMPLE
    Import-Module -Name "$PSScriptRoot\..\Modules\Packaging.Secrets.psm1"
    $password = Get-PackageSecret -Name 'ServicePassword' -FilesFolder "$PSScriptRoot\..\Files"
    Reads one value in a hook script.
#>
Set-StrictMode -Version Latest

function New-PackageSecretKey {
    <#
    .SYNOPSIS
        Creates a new random key file, Secrets.key. Never replaces one that is there.

    .PARAMETER FilesFolder
        The package's Files folder.

    .EXAMPLE
        New-PackageSecretKey -FilesFolder 'D:\Package\Files'
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$FilesFolder)

    $path = Join-Path -Path $FilesFolder -ChildPath 'Secrets.key'
    if (Test-Path -LiteralPath $path) { throw "There is already a key: $path" }
    if (-not $PSCmdlet.ShouldProcess($path, 'Create the key')) { return }
    $bytes = New-Object -TypeName 'byte[]' -ArgumentList 32
    $random = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $random.GetBytes($bytes) } finally { $random.Dispose() }
    Set-Content -LiteralPath $path -Value ([System.Convert]::ToBase64String($bytes)) -Encoding ASCII
}

function Read-PackageSecretKey {
    <#
    .SYNOPSIS
        Returns the bytes of the key.
    .PARAMETER FilesFolder
        The package's Files folder.
    .EXAMPLE
        Read-PackageSecretKey -FilesFolder 'D:\Package\Files'
    #>
    [CmdletBinding()]
    [OutputType([byte[]])]
    param([Parameter(Mandatory)][string]$FilesFolder)

    $text = Get-Content -LiteralPath (Join-Path $FilesFolder 'Secrets.key') -Raw -ErrorAction Stop
    return [System.Convert]::FromBase64String($text.Trim())
}

function Set-PackageSecret {
    <#
    .SYNOPSIS
        Hides one value in Secrets.json, next to the values that are already there.

    .PARAMETER Name
        The name to read it by.

    .PARAMETER Value
        The value to hide.

    .PARAMETER FilesFolder
        The package's Files folder. It must hold the key from New-PackageSecretKey.

    .EXAMPLE
        Set-PackageSecret -Name 'ServicePassword' -Value (Read-Host -AsSecureString) -FilesFolder 'D:\Package\Files'
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9_.-]+$')][string]$Name,
        [Parameter(Mandatory)][securestring]$Value,
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$FilesFolder
    )

    $path = Join-Path -Path $FilesFolder -ChildPath 'Secrets.json'
    if (-not $PSCmdlet.ShouldProcess($path, "Store $Name")) { return }
    $secrets = [PSCustomObject]@{}
    if (Test-Path -LiteralPath $path) { $secrets = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json }
    $hidden = ConvertFrom-SecureString -SecureString $Value -Key (Read-PackageSecretKey -FilesFolder $FilesFolder)
    $secrets | Add-Member -NotePropertyName $Name -NotePropertyValue $hidden -Force
    $secrets | ConvertTo-Json | Set-Content -LiteralPath $path -Encoding UTF8
}

function Get-PackageSecret {
    <#
    .SYNOPSIS
        Returns one hidden value as a secure string. Throws when it is not there.

    .PARAMETER Name
        The name it was stored under.

    .PARAMETER FilesFolder
        The package's Files folder.

    .EXAMPLE
        Get-PackageSecret -Name 'ServicePassword' -FilesFolder 'D:\Package\Files'
    #>
    [CmdletBinding()]
    [OutputType([securestring])]
    param(
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Name,
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$FilesFolder
    )

    $path = Join-Path -Path $FilesFolder -ChildPath 'Secrets.json'
    $secrets = Get-Content -LiteralPath $path -Raw -ErrorAction Stop | ConvertFrom-Json
    $property = $secrets.PSObject.Properties[$Name]
    if ($null -eq $property) { throw "There is no hidden value named $Name" }
    return ConvertTo-SecureString -String $property.Value -Key (Read-PackageSecretKey -FilesFolder $FilesFolder)
}

Export-ModuleMember -Function New-PackageSecretKey, Set-PackageSecret, Get-PackageSecret
