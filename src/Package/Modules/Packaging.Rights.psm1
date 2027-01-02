#Requires -Version 5.1
<#
.SYNOPSIS
    Finds files and folders that people without administrator rights can change, and makes a folder that they can't.

.DESCRIPTION
    A package runs as SYSTEM. Whoever can change its files, or the place where it writes, can make SYSTEM do things for
    them. Windows lets every user write in a new folder directly on the system drive, so this is not rare.
#>
Set-StrictMode -Version Latest

$script:System = 'S-1-5-18'
$script:Administrators = 'S-1-5-32-544'
$script:Users = 'S-1-5-32-545'
# Stands for whoever makes a new file. Only that file's own list says who that was.
$script:CreatorOwner = 'S-1-3-0'
# Windows Update and Windows' own installers. It owns most of System32.
$script:TrustedInstaller = 'S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464'
# The folder above a package has one of these names.
$script:PackageTypes = 'Applications', 'Dependencies', 'Tools', 'Configurations', 'Fixes', 'Provisioning'
# Delete, change permissions, take ownership, and the two general rights that include them.
$script:TakeOver = 0x10000 -bor 0x40000 -bor 0x80000 -bor 0x10000000 -bor 0x40000000
$script:DeleteInside = 0x40
# Write or add files, add to files or add folders, and change the two kinds of attributes.
$script:Write = 0x2 -bor 0x4 -bor 0x10 -bor 0x100

function Get-OwnSid {
    <#
    .SYNOPSIS
        Returns the account that runs this.
    .EXAMPLE
        Get-OwnSid
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param()

    return [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
}

function Get-AccountName {
    <#
    .SYNOPSIS
        Returns an account's name, or its number when Windows doesn't know the name.
    .PARAMETER Sid
        The account's number.
    .EXAMPLE
        Get-AccountName -Sid 'S-1-5-32-545'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Sid)

    try {
        $account = New-Object -TypeName System.Security.Principal.SecurityIdentifier -ArgumentList $Sid
        return $account.Translate([System.Security.Principal.NTAccount]).Value
    } catch {
        return $Sid
    }
}

function Get-AccessList {
    <#
    .SYNOPSIS
        Returns who owns a file or folder, and who may do what with it: Owner, and Rules with Sid, Rights and
        OnlyInside, for a rule that counts for what is made in a folder and not for the folder itself.
    .PARAMETER Path
        The file or folder.
    .EXAMPLE
        Get-AccessList -Path 'D:\Package'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path)

    $type = [System.Security.Principal.SecurityIdentifier]
    $list = Get-Acl -LiteralPath $Path -ErrorAction Stop
    $rules = foreach ($rule in $list.GetAccessRules($true, $true, $type)) {
        if ($rule.AccessControlType -ne 'Allow') { continue }
        $onlyInside = $rule.PropagationFlags -band [System.Security.AccessControl.PropagationFlags]::InheritOnly
        [PSCustomObject]@{
            Sid = $rule.IdentityReference.Value; Rights = [int]$rule.FileSystemRights; OnlyInside = [bool]$onlyInside
        }
    }
    return [PSCustomObject]@{ Owner = $list.GetOwner($type).Value; Rules = @($rules) }
}

function Get-OtherWriter {
    <#
    .SYNOPSIS
        Returns the accounts that can change a file or folder, without SYSTEM, administrators and the account that runs
        this.
    .DESCRIPTION
        An owner counts too, because Windows lets every owner change the permissions. A rule that forbids something is
        not looked at, so an account can be in the answer that Windows would stop. The tool's check of its folder with
        plugins (FolderGuard) has the same rules, but does not trust the account that runs it.
    .PARAMETER Path
        The file or folder.
    .PARAMETER OnlyReplace
        Only who can remove or rename it. New files in a folder higher up do no harm.
    .EXAMPLE
        Get-OtherWriter -Path 'D:\Package'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Path, [switch]$OnlyReplace)

    $rights = $script:TakeOver -bor $script:DeleteInside
    if (-not $OnlyReplace) { $rights = $rights -bor $script:Write }
    $trusted = $script:System, $script:Administrators, $script:TrustedInstaller, (Get-OwnSid)
    $access = Get-AccessList -Path $Path
    $rules = $access.Rules | Where-Object {
        $_.Rights -band $rights -and -not ($_.OnlyInside -and ($OnlyReplace -or $_.Sid -eq $script:CreatorOwner))
    }
    $found = @($access.Owner) + @($rules | ForEach-Object { $_.Sid })
    $found | Where-Object { $_ -notin $trusted } | Sort-Object -Unique
}

function Get-ParentFolder {
    <#
    .SYNOPSIS
        Returns every folder above a path, up to the drive.
    .PARAMETER Path
        The full path.
    .EXAMPLE
        Get-ParentFolder -Path 'D:\Install\Logs'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Path)

    $parent = Split-Path -Path $Path -Parent
    while ($parent) {
        $parent
        $parent = Split-Path -Path $parent -Parent
    }
}

function Get-OpenPlace {
    <#
    .SYNOPSIS
        Returns the files and folders that people without administrator rights can change: Path and Accounts.

    .PARAMETER Folder
        The folder that only administrators should be able to change. The folders above it are looked at too, because
        whoever can rename one of them can put another in its place.

    .PARAMETER Inside
        Files and folders in it to look at, as full paths.

    .EXAMPLE
        Get-OpenPlace -Folder 'D:\Package' -Inside 'D:\Package\Package.json'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Folder,
        [AllowNull()][AllowEmptyCollection()][string[]]$Inside
    )

    $above = @(Get-ParentFolder -Path $Folder)
    foreach ($path in @($above[($above.Count - 1)..0]) + $Folder + $Inside | Where-Object { $_ }) {
        $accounts = @(Get-OtherWriter -Path $path -OnlyReplace:($path -in $above))
        if (-not $accounts.Count) { continue }
        [PSCustomObject]@{ Path = $path; Accounts = @($accounts | ForEach-Object { Get-AccountName -Sid $_ }) }
    }
}

function Get-FolderLink {
    <#
    .SYNOPSIS
        Returns the first link in a path, or nothing. A link leads to another folder than the path says.
    .PARAMETER Path
        The full path of a folder.
    .EXAMPLE
        Get-FolderLink -Path 'D:\Install\Logs'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Path)

    foreach ($folder in @($Path) + @(Get-ParentFolder -Path $Path)) {
        if (-not (Test-Path -LiteralPath $folder)) { continue }
        $attributes = [System.IO.File]::GetAttributes($folder)
        if ($attributes -band [System.IO.FileAttributes]::ReparsePoint) { return $folder }
    }
}

function Get-ProtectedRight {
    <#
    .SYNOPSIS
        Returns permissions for a folder: SYSTEM and administrators may do everything, users may read.
    .EXAMPLE
        Get-ProtectedRight
    #>
    [CmdletBinding()]
    param()

    $security = New-Object -TypeName System.Security.AccessControl.DirectorySecurity
    # Nothing from the folder above.
    $security.SetAccessRuleProtection($true, $false)
    $rights = @{
        $script:System = 'FullControl'; $script:Administrators = 'FullControl'; $script:Users = 'ReadAndExecute'
    }
    foreach ($sid in $rights.Keys) {
        $account = New-Object -TypeName System.Security.Principal.SecurityIdentifier -ArgumentList $sid
        $rule = New-Object -TypeName System.Security.AccessControl.FileSystemAccessRule -ArgumentList @(
            $account, $rights[$sid], 'ContainerInherit, ObjectInherit', 'None', 'Allow')
        $security.AddAccessRule($rule)
        if ($sid -eq $script:Administrators) { $security.SetOwner($account) }
    }
    return $security
}

function Set-ProtectedRight {
    <#
    .SYNOPSIS
        Gives a folder that exists the protected permissions, and administrators as its owner.
    .PARAMETER Path
        The folder.
    .EXAMPLE
        Set-ProtectedRight -Path 'D:\Install'
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)][string]$Path)

    if (-not $PSCmdlet.ShouldProcess($Path, 'Change the permissions')) { return }
    (Get-Item -LiteralPath $Path -Force).SetAccessControl((Get-ProtectedRight))
}

function New-ProtectedFolder {
    <#
    .SYNOPSIS
        Makes a folder that has the protected permissions from its first moment. Does nothing when it exists.
    .PARAMETER Path
        The folder.
    .EXAMPLE
        New-ProtectedFolder -Path 'D:\Install\Logs\Sample.App'
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)][string]$Path)

    if (-not $PSCmdlet.ShouldProcess($Path, 'Create')) { return }
    $null = [System.IO.Directory]::CreateDirectory($Path, (Get-ProtectedRight))
}

function Assert-ProtectedFolder {
    <#
    .SYNOPSIS
        Throws when a folder is reached through a link, or when others than administrators can change it.
    .PARAMETER Path
        The folder.
    .EXAMPLE
        Assert-ProtectedFolder -Path 'D:\Install\Logs\Sample.App'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path)

    $link = Get-FolderLink -Path $Path
    if ($link) { throw "This is a link to another folder: $link." }
    $others = @(Get-OtherWriter -Path $Path | ForEach-Object { Get-AccountName -Sid $_ })
    if ($others.Count) { throw "$($others -join ', ') can change $Path." }
}

function Initialize-ProtectedFolder {
    <#
    .SYNOPSIS
        Makes a folder that only SYSTEM and administrators can change, or protects the one that is there. Returns
        where it put a folder that it did not trust, if any.

    .DESCRIPTION
        A link, or a folder that somebody else made, is renamed and not used: its owner could take the permissions back.
        The folders above it keep their permissions, and get the usual ones when they are missing.

    .PARAMETER Path
        The full path of the folder.

    .EXAMPLE
        Initialize-ProtectedFolder -Path 'D:\Install\Logs\Sample.App'
    #>
    [CmdletBinding(SupportsShouldProcess)]
    [OutputType([string])]
    param([Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Path)

    if (-not $PSCmdlet.ShouldProcess($Path, 'Protect')) { return }
    $parent = Split-Path -Path $Path -Parent
    $link = Get-FolderLink -Path $parent
    if ($link) { throw "This is a link to another folder: $link." }
    $null = New-Item -Path $parent -ItemType Directory -Force -ErrorAction Stop

    $aside = ''
    if (Test-Path -LiteralPath $Path) {
        $trusted = $script:System, $script:Administrators, (Get-OwnSid)
        if ((Get-FolderLink -Path $Path) -or (Get-AccessList -Path $Path).Owner -notin $trusted) {
            $aside = "$Path.not-trusted-$([guid]::NewGuid().ToString('N').Substring(0, 8))"
            [System.IO.Directory]::Move($Path, $aside)
        } elseif (@(Get-OtherWriter -Path $Path).Count) {
            Set-ProtectedRight -Path $Path
        }
    }
    New-ProtectedFolder -Path $Path
    Assert-ProtectedFolder -Path $Path
    return $aside
}

function Get-InstallRoot {
    <#
    .SYNOPSIS
        Returns the folder that holds the packages on this PC, such as C:\Install, or nothing when the package is not in
        one.
    .DESCRIPTION
        Only for <folder>\<type>\<package>, and never one of Windows' own folders, so a package that somebody starts
        elsewhere by hand does not change the permissions there.
    .PARAMETER PackageFolder
        The package folder.
    .EXAMPLE
        Get-InstallRoot -PackageFolder 'C:\Install\Applications\Sample.App'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$PackageFolder)

    $above = @(Get-ParentFolder -Path $PackageFolder)
    # The type's folder, the folder we look for, and at least the drive.
    if ($above.Count -lt 3 -or (Split-Path -Path $above[0] -Leaf) -notin $script:PackageTypes) { return }
    $root = $above[1]
    $windowsFolders = @($env:SystemRoot, $env:ProgramFiles, ${env:ProgramFiles(x86)}, $env:ProgramData
        if ($env:PUBLIC) { Split-Path -Path $env:PUBLIC -Parent }) | Where-Object { $_ }
    foreach ($folder in @($root) + @(Get-ParentFolder -Path $root)) {
        if ($folder -in $windowsFolders) { return }
    }
    return $root
}

function Protect-InstallRoot {
    <#
    .SYNOPSIS
        Lets only SYSTEM and administrators change the folder that holds the packages. Returns the folder when it
        changed its permissions.

    .DESCRIPTION
        What is in the folder inherits the new permissions. What somebody else made there still belongs to them, so look
        at the package again afterwards.

    .PARAMETER PackageFolder
        The package folder.

    .EXAMPLE
        Protect-InstallRoot -PackageFolder 'C:\Install\Applications\Sample.App'
    #>
    [CmdletBinding(SupportsShouldProcess)]
    [OutputType([string])]
    param([Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$PackageFolder)

    $root = Get-InstallRoot -PackageFolder $PackageFolder
    if (-not $root -or -not @(Get-OtherWriter -Path $root).Count) { return }
    $link = Get-FolderLink -Path $root
    if ($link) { throw "This is a link to another folder: $link." }
    if (-not $PSCmdlet.ShouldProcess($root, 'Protect')) { return }
    Set-ProtectedRight -Path $root
    Assert-ProtectedFolder -Path $root
    return $root
}

function Protect-SecretFile {
    <#
    .SYNOPSIS
        Lets only SYSTEM and administrators read or change a file.
    .DESCRIPTION
        Whoever read it before may have kept a copy, and a program that has it open can go on reading.
    .PARAMETER Path
        The file.
    .EXAMPLE
        Protect-SecretFile -Path 'D:\Package\Files\credentials.xml'
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Path)

    if (-not $PSCmdlet.ShouldProcess($Path, 'Change the permissions')) { return }
    $security = New-Object -TypeName System.Security.AccessControl.FileSecurity
    # Nothing from the folder.
    $security.SetAccessRuleProtection($true, $false)
    foreach ($sid in $script:System, $script:Administrators) {
        $account = New-Object -TypeName System.Security.Principal.SecurityIdentifier -ArgumentList $sid
        $rule = New-Object -TypeName System.Security.AccessControl.FileSystemAccessRule -ArgumentList @(
            $account, 'FullControl', 'Allow')
        $security.AddAccessRule($rule)
        if ($sid -eq $script:Administrators) { $security.SetOwner($account) }
    }
    # While the file is open, nobody can put a link in the place of a folder above it.
    $stream = New-Object -TypeName System.IO.FileStream -ArgumentList $Path, 'Open', 'Read', 'ReadWrite'
    try {
        $link = Get-FolderLink -Path $Path
        if ($link) { throw "This is a link to somewhere else: $link." }
        (Get-Item -LiteralPath $Path -Force).SetAccessControl($security)
    } finally {
        $stream.Dispose()
    }
}

Export-ModuleMember -Function Get-OpenPlace, Initialize-ProtectedFolder, Assert-ProtectedFolder
Export-ModuleMember -Function Protect-InstallRoot, Protect-SecretFile
