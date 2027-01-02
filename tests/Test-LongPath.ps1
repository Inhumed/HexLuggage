#Requires -Version 5.1
<#
.SYNOPSIS
    Proves that the C# tool builds packages past 260 characters, whatever the PC's long path setting is.

.DESCRIPTION
    Changes LongPathsEnabled in the registry and makes a network share, then puts both back. Run it only on a throwaway
    Windows machine, with administrator rights.

.PARAMETER ToolFolder
    Folder with packager.exe.

.PARAMETER InstallerPath
    A small MSI to build packages from.

.PARAMETER WorkFolder
    Folder for the test files.

.PARAMETER ThrowawayMachine
    Confirms that this machine may be changed.

.EXAMPLE
    .\Test-LongPath.ps1 -ToolFolder '.\out' -InstallerPath '.\sample.msi' -WorkFolder 'D:\Test' -ThrowawayMachine
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$ToolFolder,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$InstallerPath,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$WorkFolder,
    [Parameter(Mandatory)][switch]$ThrowawayMachine
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (-not $ThrowawayMachine) { throw 'This changes a Windows setting. Run it only on a throwaway machine.' }

function Test-LongBuild {
    <#
    .SYNOPSIS
        Builds a package from an installer folder past 260 characters into a Packages folder past 260 characters.
    .PARAMETER Tool
        Full path of packager.exe.
    .PARAMETER Installer
        A small MSI to build from.
    .PARAMETER Root
        Where both folders are made, as the tool should see it.
    .EXAMPLE
        Test-LongBuild -Tool 'D:\Packager\packager.exe' -Installer 'D:\sample.msi' -Root 'D:\Test\1'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Tool,
        [Parameter(Mandatory)][string]$Installer,
        [Parameter(Mandatory)][string]$Root
    )

    $deep = $Root + ('\folder-with-a-long-name-to-fill-the-path' * 7)
    $prefix = '\\?\'
    if ($deep.StartsWith('\\')) { $prefixed = '\\?\UNC' + $deep.Substring(1) } else { $prefixed = "$prefix$deep" }
    $null = [System.IO.Directory]::CreateDirectory("$prefixed\installer\data")
    [System.IO.File]::Copy($Installer, "$prefixed\installer\sample.msi")
    [System.IO.File]::WriteAllText("$prefixed\installer\data\file.txt", 'text')
    & $Tool folder "$deep\Packages" --create | Out-Null
    if ($LASTEXITCODE) { throw "The Packages folder could not be made: $LASTEXITCODE" }
    & $Tool build "$deep\installer" --packages "$deep\Packages" --name Long.Path | Out-Null
    if ($LASTEXITCODE) { throw "The build returned $LASTEXITCODE" }
    $package = 'Packages\Generated\Applications\Long.Path\Build\Long.Path'
    & $Tool check "$deep\$package"
    if ($LASTEXITCODE) { throw "The check returned $LASTEXITCODE" }
    $copy = "$package\Files\data\file.txt"
    if ([System.IO.File]::ReadAllText("$prefixed\$copy") -ne 'text') { throw 'The copy is not the same' }
    Write-Output "PASS  built with a path of $("$deep\$copy".Length) characters under $Root"
}

$tool = Join-Path $ToolFolder 'packager.exe'
$key = 'HKLM:\SYSTEM\CurrentControlSet\Control\FileSystem'
$before = (Get-ItemProperty -Path $key).LongPathsEnabled
Write-Output "LongPathsEnabled was $before"
$null = New-Item -Path $WorkFolder -ItemType Directory -Force
try {
    foreach ($setting in 1, 0) {
        Set-ItemProperty -Path $key -Name 'LongPathsEnabled' -Value $setting
        Write-Output "With LongPathsEnabled $setting"
        $folder = Join-Path $WorkFolder "setting-$setting"
        Test-LongBuild -Tool $tool -Installer $InstallerPath -Root $folder
    }
    $null = New-SmbShare -Name 'packaging-test' -Path $WorkFolder -FullAccess 'Everyone'
    Test-LongBuild -Tool $tool -Installer $InstallerPath -Root '\\localhost\packaging-test\share'
} finally {
    Set-ItemProperty -Path $key -Name 'LongPathsEnabled' -Value $before
    Get-SmbShare -Name 'packaging-test' -ErrorAction SilentlyContinue | Remove-SmbShare -Force
}
