#Requires -Version 5.1
<#
.SYNOPSIS
    Puts a test package together from a sample folder and an installer.

.DESCRIPTION
    Copies the wrapper, the modules this package needs, the sample and the installers into one folder, then writes
    the hash of every file into Package.json. It never changes an installer. The C# command line replaces this script
    in build step 3.

.PARAMETER InstallerPath
    The installers to package. Every file that the sample's Package.json uses must be here or in the sample.

.PARAMETER SampleFolder
    Folder with Package.json, README.md and CHANGELOG.md, and optionally Files and Scripts. Its name becomes the
    package folder's name. Without it, the sample for Google Chrome.

.PARAMETER WrapperFolder
    Folder with Invoke-Package.ps1 and Modules. Without it, the one in this repository.

.PARAMETER OutputFolder
    Where the package folder is created. A package folder that is already there is never overwritten.

.EXAMPLE
    .\New-TestPackage.ps1 -InstallerPath 'D:\Downloads\googlechromestandaloneenterprise64.msi' -OutputFolder 'D:\Test'
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [ValidateNotNullOrEmpty()][string[]]$InstallerPath = @(),
    [string]$SampleFolder,
    [string]$WrapperFolder,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$OutputFolder
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Not as default values: with powershell.exe -File, Windows PowerShell 5.1 fills in $PSScriptRoot only after those.
if (-not $SampleFolder) { $SampleFolder = Join-Path $PSScriptRoot '..\samples\Google.Chrome' }
if (-not $WrapperFolder) { $WrapperFolder = Join-Path $PSScriptRoot '..\src\Package' }

function Get-FileHashList {
    <#
    .SYNOPSIS
        Returns relative path and SHA-256 hash for every file in a package, except Package.json itself.

    .PARAMETER PackageFolder
        The package folder.

    .EXAMPLE
        Get-FileHashList -PackageFolder 'D:\Test\Sample.App'
    #>
    [CmdletBinding()]
    [OutputType([System.Collections.Specialized.OrderedDictionary])]
    param([Parameter(Mandatory)][string]$PackageFolder)

    $root = (Get-Item -LiteralPath $PackageFolder).FullName
    $hashes = [ordered]@{}
    $files = Get-ChildItem -LiteralPath $root -Recurse | Where-Object { -not $_.PSIsContainer } | Sort-Object FullName
    foreach ($file in $files) {
        $relativePath = $file.FullName.Substring($root.Length + 1)
        if ($relativePath -ne 'Package.json') {
            $hashes[$relativePath] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
        }
    }
    return $hashes
}

function New-TestPackage {
    <#
    .SYNOPSIS
        Creates the package folder and returns its path, file count and who signed the installer.

    .PARAMETER InstallerPath
        The installers to package.

    .PARAMETER SampleFolder
        The sample to start from.

    .PARAMETER WrapperFolder
        Folder with the wrapper and its modules.

    .PARAMETER OutputFolder
        Where the package folder is created.

    .EXAMPLE
        New-TestPackage @packageArguments
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [AllowEmptyCollection()][string[]]$InstallerPath = @(),
        [Parameter(Mandatory)][string]$SampleFolder,
        [Parameter(Mandatory)][string]$WrapperFolder,
        [Parameter(Mandatory)][string]$OutputFolder
    )

    $sample = Get-Item -LiteralPath $SampleFolder
    Import-Module -Name (Join-Path $WrapperFolder 'Modules\Packaging.Settings.psm1') -Force
    $settings = Get-Content -LiteralPath (Join-Path $sample.FullName 'Package.json') -Raw -Encoding UTF8 |
        ConvertFrom-Json
    $problem = Get-SettingProblem -Setting $settings
    if ($problem) { throw "The sample's Package.json is not valid: $problem" }
    $package = Join-Path -Path $OutputFolder -ChildPath $sample.Name
    if (Test-Path -LiteralPath $package) { throw "The package folder is already there: $package" }
    Assert-StepFile -Setting $settings -SampleFolder $sample.FullName -InstallerPath $InstallerPath
    if (-not $PSCmdlet.ShouldProcess($package, 'Create the package folder')) { return }

    $files = Join-Path $package 'Files'
    $null = New-Item -Path $files, (Join-Path $package 'Modules') -ItemType Directory -Force
    foreach ($name in 'README.md', 'CHANGELOG.md', 'Files', 'Scripts') {
        $path = Join-Path $sample.FullName $name
        if (Test-Path -LiteralPath $path) { Copy-Item -LiteralPath $path -Destination $package -Recurse -Force }
    }
    foreach ($path in $InstallerPath) { Copy-Item -LiteralPath $path -Destination $files }
    Copy-PackageCode -WrapperFolder $WrapperFolder -PackageFolder $package -Setting $settings

    $settings.files = [PSCustomObject](Get-FileHashList -PackageFolder $package)
    $settings | ConvertTo-Json -Depth 8 |
        Set-Content -LiteralPath (Join-Path $package 'Package.json') -Encoding UTF8

    return [PSCustomObject]@{
        PackageFolder = $package
        FileCount = @($settings.files.PSObject.Properties).Count
        InstallerSigner = @($InstallerPath | ForEach-Object { Get-SignerText -Path $_ }) -join '; '
    }
}

function Assert-StepFile {
    <#
    .SYNOPSIS
        Throws unless every file that a step uses is in the sample or among the installers.

    .PARAMETER Setting
        The sample's settings.

    .PARAMETER SampleFolder
        The sample to start from.

    .PARAMETER InstallerPath
        The installers to package.

    .EXAMPLE
        Assert-StepFile -Setting $settings -SampleFolder '.\Sample.App' -InstallerPath '.\sample.msi'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][object]$Setting,
        [Parameter(Mandatory)][string]$SampleFolder,
        [AllowEmptyCollection()][string[]]$InstallerPath = @()
    )

    $names = @($InstallerPath | ForEach-Object { 'Files\' + (Split-Path -Path $_ -Leaf) })
    foreach ($step in $Setting.steps) {
        $needed = @($step.actions | ForEach-Object { Get-StepFile -Step $step -Action $_ } | Sort-Object -Unique)
        foreach ($file in $needed) {
            if ($names -notcontains $file -and -not (Test-Path -LiteralPath (Join-Path $SampleFolder $file))) {
                throw "The sample expects $file, which is not in the sample or among the installers"
            }
        }
    }
}

function Copy-PackageCode {
    <#
    .SYNOPSIS
        Copies the wrapper and the modules that a package needs.

    .PARAMETER WrapperFolder
        Folder with the wrapper and its modules.

    .PARAMETER PackageFolder
        The new package folder. It must have a Modules folder.

    .PARAMETER Setting
        The package's settings.

    .EXAMPLE
        Copy-PackageCode -WrapperFolder '.\src\Package' -PackageFolder 'D:\Test\Sample.App' -Setting $settings
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$WrapperFolder,
        [Parameter(Mandatory)][string]$PackageFolder,
        [Parameter(Mandatory)][object]$Setting
    )

    Copy-Item -LiteralPath (Join-Path $WrapperFolder 'Invoke-Package.ps1') -Destination $PackageFolder
    $modules = 'Packaging.Rights', 'Packaging.Logging', 'Packaging.Settings', 'Packaging.Process',
    'Packaging.Detection', 'Packaging.Firewall', 'Packaging.Leftover', 'Packaging.Result'
    $modules += @(Get-NeededModule -Setting $Setting)
    if (Test-Path -LiteralPath (Join-Path $PackageFolder 'Files\Secrets.json')) { $modules += 'Packaging.Secrets' }
    foreach ($module in $modules) {
        $path = Join-Path $WrapperFolder "Modules\$module.psm1"
        Copy-Item -LiteralPath $path -Destination (Join-Path $PackageFolder 'Modules')
    }
}

function Get-SignerText {
    <#
    .SYNOPSIS
        Says who signed a file and whether Windows accepts the signature.

    .PARAMETER Path
        The file.

    .EXAMPLE
        Get-SignerText -Path 'D:\Downloads\sample.msi'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Path)

    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    if (-not $signature.SignerCertificate) { return 'not signed' }
    return "$($signature.SignerCertificate.Subject) ($($signature.Status))"
}

# Run only when executed, not when dot-sourced by tests.
if ($MyInvocation.InvocationName -ne '.') {
    try {
        $packageArguments = @{
            InstallerPath = $InstallerPath; SampleFolder = $SampleFolder
            WrapperFolder = $WrapperFolder; OutputFolder = $OutputFolder
        }
        New-TestPackage @packageArguments
        exit 0
    } catch {
        Write-Error -Message $_.Exception.Message -ErrorAction Continue
        exit 2
    }
}
