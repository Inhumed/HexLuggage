#Requires -Version 5.1
<#
.SYNOPSIS
    Closes the two folders that BMC puts packages in, so users without administrator rights can't change a package.

.DESCRIPTION
    A package runs as SYSTEM, and every user may write in a new folder directly on the system drive. So whoever changes
    a package there can do anything on the PC.
      The install folder: SYSTEM and administrators may do everything, users may read and run.
      The closed folder:  SYSTEM and administrators may do everything, users can't even open it. For packages that
                          hold a secret.
    Neither takes permissions from the folder above it. A folder that is missing is made.

    What is in the two folders follows them. Where something still has older permissions from the folder above it, they
    are replaced by the ones that this folder has now. Permissions of its own, and who owns it, stay. So a file that a
    user made before still belongs to that user. The log names each one, and a person has to look at it: nothing is
    removed or taken over here.

    Nothing runs this by itself. Try it with -WhatIf on a test PC first. UNTESTED with BMC.

.PARAMETER InstallFolder
    The folder that BMC puts packages in. The same as in the tool's settings for BMC.

.PARAMETER ClosedFolder
    The folder for packages that users must not read. The same as in the tool's settings for BMC.

.PARAMETER LogsToKeep
    How many of this script's logs stay.

.EXAMPLE
    .\Invoke-RM.InstallFolder.ps1 -WhatIf
    Says what is open and what it would change. Changes nothing and writes no log.

.EXAMPLE
    .\Invoke-RM.InstallFolder.ps1
    Closes both folders.

.NOTES
    Exit codes: 0 both are closed, 1 something is still open, 2 could not check.
    With -WhatIf: 0 nothing to change, 1 something is open, 2 could not check.
#>
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSReviewUnusedParameter', 'LogsToKeep',
    Justification = 'Save-RemediationLog uses it.')]
[CmdletBinding(SupportsShouldProcess)]
param(
    [ValidateNotNullOrEmpty()][string]$InstallFolder = "$env:SystemDrive\Install",
    [ValidateNotNullOrEmpty()][string]$ClosedFolder = "$env:ProgramFiles\InstallClosed",
    [ValidateRange(1, 500)][int]$LogsToKeep = 50
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:AppName = 'InstallFolder'
$script:Action = 'Invoke'
$script:StartedAt = Get-Date
$script:Lines = @()
$script:MostItemsInLog = 200

$script:System = 'S-1-5-18'
$script:Administrators = 'S-1-5-32-544'
$script:Users = 'S-1-5-32-545'
# Stands for whoever makes a new file. Only that file's own list says who that was.
$script:CreatorOwner = 'S-1-3-0'
# Windows Update and Windows' own installers.
$script:TrustedInstaller = 'S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464'
# Write or add files, add folders, the two kinds of attributes, delete inside, delete, change permissions, take
# ownership, and the two general rights that include them.
$script:CanChange = 0
foreach ($right in 0x2, 0x4, 0x10, 0x100, 0x40, 0x10000, 0x40000, 0x80000, 0x10000000, 0x40000000) {
    $script:CanChange = $script:CanChange -bor $right
}
# Read or list, and the three general rights that include it.
$script:CanRead = 0x1 -bor 0x10000000 -bor 0x20000000 -bor [int]::MinValue

#region What the folders are now
function Test-Administrator {
    <#
    .SYNOPSIS
        Says whether this runs with administrator rights. SYSTEM has them too.
    .EXAMPLE
        Test-Administrator
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param()

    $identity = [System.Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object -TypeName System.Security.Principal.WindowsPrincipal -ArgumentList $identity
    return $principal.IsInRole([System.Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-FolderAbove {
    <#
    .SYNOPSIS
        Returns every folder above a path, up to the drive.
    .PARAMETER Path
        The full path.
    .EXAMPLE
        Get-FolderAbove -Path 'D:\Company\Install'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Path)

    $above = Split-Path -Path $Path -Parent
    while ($above) {
        $above
        $above = Split-Path -Path $above -Parent
    }
}

function Assert-FolderChoice {
    <#
    .SYNOPSIS
        Throws when a folder is not one that may be closed, such as a drive or one of Windows' own folders.
    .PARAMETER Path
        The folder.
    .PARAMETER Other
        The other of the two folders. Neither may be in the other.
    .EXAMPLE
        Assert-FolderChoice -Path 'D:\Install' -Other 'D:\InstallClosed'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][string]$Other)

    # A drive, a backslash and at least one name, without what Windows would read as another folder.
    if ($Path -notmatch '^[A-Za-z]:(\\[^\\/:*?"<>|]+)+$' -or $Path -match '\\\.{1,2}(\\|$)') {
        throw "Use the full path of a folder on this PC: $Path"
    }
    if ($Path -eq $Other -or $Path -in @(Get-FolderAbove -Path $Other)) {
        throw "Use two folders that are not in each other: $Path and $Other"
    }
    # Not these, and nothing that holds them.
    $ofWindows = @($env:SystemRoot, $env:ProgramFiles, ${env:ProgramFiles(x86)}, $env:ProgramData
        "$env:SystemDrive\Users") | Where-Object { $_ }
    foreach ($folder in $ofWindows) {
        if ($Path -eq $folder -or $Path -in @(Get-FolderAbove -Path $folder)) {
            throw "This folder belongs to Windows and stays as it is: $Path"
        }
    }
    $above = @(Get-FolderAbove -Path $Path)
    foreach ($folder in $env:SystemRoot, "$env:SystemDrive\Users") {
        if ($folder -in $above) { throw "Use a folder outside $($folder): $Path" }
    }
}

function Get-Link {
    <#
    .SYNOPSIS
        Returns the first link in a path, or nothing. A link leads to another folder than the path says.
    .PARAMETER Path
        The full path.
    .EXAMPLE
        Get-Link -Path 'D:\Install'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Path)

    foreach ($folder in @($Path) + @(Get-FolderAbove -Path $Path)) {
        if (-not (Test-Path -LiteralPath $folder)) { continue }
        if ([System.IO.File]::GetAttributes($folder) -band [System.IO.FileAttributes]::ReparsePoint) { return $folder }
    }
}

function Get-AccessList {
    <#
    .SYNOPSIS
        Returns who owns a file or folder, and who may do what with it: Owner, and Rules with Sid, Rights, FromAbove
        and OnlyInside, for a rule that counts for what is made in a folder and not for the folder itself.
    .PARAMETER Path
        The file or folder.
    .EXAMPLE
        Get-AccessList -Path 'D:\Install'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path)

    $type = [System.Security.Principal.SecurityIdentifier]
    $list = Get-Acl -LiteralPath $Path
    $rules = foreach ($rule in $list.GetAccessRules($true, $true, $type)) {
        if ($rule.AccessControlType -ne 'Allow') { continue }
        $onlyInside = $rule.PropagationFlags -band [System.Security.AccessControl.PropagationFlags]::InheritOnly
        [PSCustomObject]@{
            Sid = $rule.IdentityReference.Value; Rights = [int]$rule.FileSystemRights; OnlyInside = [bool]$onlyInside
            FromAbove = $rule.IsInherited
        }
    }
    return [PSCustomObject]@{ Owner = $list.GetOwner($type).Value; Rules = @($rules) }
}

function Get-AccountName {
    <#
    .SYNOPSIS
        Returns an account's name, or its number when Windows doesn't know the name. A person is never named.
    .PARAMETER Sid
        The account's number.
    .EXAMPLE
        Get-AccountName -Sid 'S-1-5-32-545'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Sid)

    # Accounts of this PC and of a domain. The log is for everybody who can read the folder.
    if ($Sid -like 'S-1-5-21-*' -or $Sid -like 'S-1-12-1-*') { return 'an account of a person or a group' }
    try {
        $account = New-Object -TypeName System.Security.Principal.SecurityIdentifier -ArgumentList $Sid
        return $account.Translate([System.Security.Principal.NTAccount]).Value
    } catch {
        return $Sid
    }
}

function Get-OpenReason {
    <#
    .SYNOPSIS
        Says in words who else than SYSTEM and administrators can change a file or folder, or read it. Returns an empty
        text when nobody can.
    .DESCRIPTION
        An owner counts as well, because Windows lets every owner change the permissions.
    .PARAMETER Path
        The file or folder.
    .PARAMETER Hidden
        Reading counts too.
    .PARAMETER OnlyOwn
        Leaves out what comes from the folder above it.
    .EXAMPLE
        Get-OpenReason -Path 'D:\InstallClosed' -Hidden
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Path, [switch]$Hidden, [switch]$OnlyOwn)

    $access = Get-AccessList -Path $Path
    $rules = @($access.Rules | Where-Object {
            -not ($OnlyOwn -and $_.FromAbove) -and
            $_.Sid -notin $script:System, $script:Administrators, $script:TrustedInstaller -and
            -not ($_.OnlyInside -and $_.Sid -eq $script:CreatorOwner)
        })
    $reasons = @()
    if ($access.Owner -notin $script:System, $script:Administrators, $script:TrustedInstaller) {
        $reasons += "$(Get-AccountName -Sid $access.Owner) owns it"
    }
    $change = @($rules | Where-Object { $_.Rights -band $script:CanChange } | ForEach-Object { $_.Sid } |
            Sort-Object -Unique | ForEach-Object { Get-AccountName -Sid $_ } | Sort-Object -Unique)
    if ($change.Count) { $reasons += "$($change -join ' and ') can change it" }
    if ($Hidden -and -not $change.Count) {
        $read = @($rules | Where-Object { $_.Rights -band $script:CanRead } | ForEach-Object { $_.Sid } |
                Sort-Object -Unique | ForEach-Object { Get-AccountName -Sid $_ } | Sort-Object -Unique)
        if ($read.Count) { $reasons += "$($read -join ' and ') can read it" }
    }
    return $reasons -join ', and '
}

function Get-FolderProblem {
    <#
    .SYNOPSIS
        Says what is wrong with one of the two folders, without what is in it. Returns an empty text when it is closed.
    .PARAMETER Path
        The folder.
    .PARAMETER Hidden
        Users must not read it either.
    .EXAMPLE
        Get-FolderProblem -Path 'D:\Install'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Path, [switch]$Hidden)

    $link = Get-Link -Path $Path
    # Changing it would change the folder that the link leads to.
    if ($link) { throw "$link is a link to another folder. Somebody has to look at it." }
    if (-not (Test-Path -LiteralPath $Path)) { return 'it is missing' }
    if (-not (Test-Path -LiteralPath $Path -PathType Container)) { throw "$Path is a file, and not a folder." }
    return Get-OpenReason -Path $Path -Hidden:$Hidden
}

#endregion

#region The change
function Get-ClosedRight {
    <#
    .SYNOPSIS
        Returns permissions for a folder: SYSTEM and administrators may do everything, and users read or nothing.
    .PARAMETER Hidden
        Users get nothing.
    .EXAMPLE
        Get-ClosedRight -Hidden
    #>
    [CmdletBinding()]
    param([switch]$Hidden)

    $security = New-Object -TypeName System.Security.AccessControl.DirectorySecurity
    # Nothing from the folder above.
    $security.SetAccessRuleProtection($true, $false)
    $rights = @{ $script:System = 'FullControl'; $script:Administrators = 'FullControl' }
    if (-not $Hidden) { $rights[$script:Users] = 'ReadAndExecute' }
    foreach ($sid in $rights.Keys) {
        $account = New-Object -TypeName System.Security.Principal.SecurityIdentifier -ArgumentList $sid
        $rule = New-Object -TypeName System.Security.AccessControl.FileSystemAccessRule -ArgumentList @(
            $account, $rights[$sid], 'ContainerInherit, ObjectInherit', 'None', 'Allow')
        $security.AddAccessRule($rule)
        if ($sid -eq $script:Administrators) { $security.SetOwner($account) }
    }
    return $security
}

function Set-ClosedRight {
    <#
    .SYNOPSIS
        Makes one of the two folders with its permissions, or gives them to the one that is there.
    .PARAMETER Path
        The folder.
    .PARAMETER Hidden
        Users get nothing.
    .EXAMPLE
        Set-ClosedRight -Path 'D:\Install'
    #>
    [Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseShouldProcessForStateChangingFunctions', '',
        Justification = 'Close-Folder asks.')]
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path, [switch]$Hidden)

    $security = Get-ClosedRight -Hidden:$Hidden
    if (-not (Test-Path -LiteralPath $Path)) {
        # It has the permissions from its first moment.
        $null = [System.IO.Directory]::CreateDirectory($Path, $security)
        return
    }
    $stream = Open-Holder -Folder $Path
    try {
        $link = Get-Link -Path $Path
        if ($link) { throw "$link is a link to another folder. Somebody has to look at it." }
        (Get-Item -LiteralPath $Path -Force).SetAccessControl($security)
    } finally {
        $stream.Dispose()
    }
}

function Open-Holder {
    <#
    .SYNOPSIS
        Opens a new file in a folder and returns it. While it is open, nobody can put a link in the place of the folder.
        The file goes away when it is closed.
    .PARAMETER Folder
        The folder.
    .EXAMPLE
        Open-Holder -Folder 'D:\Install'
    #>
    [CmdletBinding()]
    [OutputType([System.IO.FileStream])]
    param([Parameter(Mandatory)][string]$Folder)

    $holder = Join-Path -Path $Folder -ChildPath "$([guid]::NewGuid().ToString('N')).tmp"
    return [System.IO.FileStream]::new($holder, [System.IO.FileMode]::CreateNew,
        [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None, 1, [System.IO.FileOptions]::DeleteOnClose)
}

function Update-InheritedRight {
    <#
    .SYNOPSIS
        Gives a file or folder the permissions that the folder above it has now. Its own ones and its owner stay.
    .DESCRIPTION
        Windows enters the permissions of a folder in everything below it, once. What was moved there from elsewhere, or
        what Windows could not reach at that moment, keeps the old ones, and Windows still says that they come from the
        folder.
    .PARAMETER Path
        The file or folder.
    .EXAMPLE
        Update-InheritedRight -Path 'D:\Install\Applications'
    #>
    [Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseShouldProcessForStateChangingFunctions', '',
        Justification = 'Close-Folder asks.')]
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path)

    $item = Get-Item -LiteralPath $Path -Force
    $stream = if ($item.PSIsContainer) { Open-Holder -Folder $Path }
    try {
        $link = Get-Link -Path $Path
        if ($link) { throw "$link is a link. Somebody has to look at it." }
        $security = $item.GetAccessControl('Access')
        # The first call takes out what came from the folder. The second lets Windows enter what the folder has now.
        $security.SetAccessRuleProtection($true, $false)
        $security.SetAccessRuleProtection($false, $false)
        $item.SetAccessControl($security)
    } finally {
        if ($stream) { $stream.Dispose() }
    }
}

function Update-OpenItem {
    <#
    .SYNOPSIS
        Looks at everything in a folder. Returns what is open to others, as Path, Reason and Followed. Does not go into
        links.
    .DESCRIPTION
        Followed means that it had old permissions from the folder above it, and got the new ones. Reason is then empty,
        unless it is still open for another reason, such as a user who owns it.
    .PARAMETER Folder
        The folder.
    .PARAMETER Hidden
        Reading counts too.
    .PARAMETER IsOpen
        The folder itself is still open, so nothing in it is changed.
    .PARAMETER Preview
        Changes nothing. Followed then means that it would. In an open folder only what an item has of its own counts.
    .EXAMPLE
        Update-OpenItem -Folder 'D:\Install'
    #>
    [Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseShouldProcessForStateChangingFunctions', '',
        Justification = 'Close-Folder asks.')]
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Folder, [switch]$Hidden, [switch]$IsOpen, [switch]$Preview)

    $waiting = New-Object -TypeName System.Collections.Generic.Queue[object]
    $waiting.Enqueue(@{ Path = $Folder; IsOpen = [bool]$IsOpen })
    while ($waiting.Count) {
        $current = $waiting.Dequeue()
        try {
            $items = @(Get-ChildItem -LiteralPath $current.Path -Force)
        } catch {
            $reason = "could not look into it: $($_.Exception.Message)"
            [PSCustomObject]@{ Path = $current.Path; Reason = $reason; Followed = $false }
            continue
        }
        $how = @{
            Hidden = $Hidden; IsOpen = $current.IsOpen; Preview = $Preview; OnlyOwn = $Preview -and $IsOpen
        }
        foreach ($item in $items) {
            $isLink = [bool]($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint)
            $state = [PSCustomObject]@{ Path = $item.FullName; Reason = 'it is a link'; Followed = $false }
            if (-not $isLink) {
                $state = Update-OneItem -Path $item.FullName @how
            }
            if ($state.Reason -or $state.Followed) { $state }
            if ($item.PSIsContainer -and -not $isLink) {
                # In a folder that somebody else can change, they could put a link in the place of what we look at.
                $isStillOpen = $current.IsOpen -or [bool]$state.Reason
                $waiting.Enqueue(@{ Path = $item.FullName; IsOpen = $isStillOpen })
            }
        }
    }
}

function Update-OneItem {
    <#
    .SYNOPSIS
        Looks at one file or folder for Update-OpenItem, and lets it follow the folder above it when it doesn't.
    .PARAMETER Path
        The file or folder.
    .PARAMETER Hidden
        Reading counts too.
    .PARAMETER IsOpen
        The folder above it is still open.
    .PARAMETER Preview
        Changes nothing.
    .PARAMETER OnlyOwn
        Leaves out what comes from the folder above it.
    .EXAMPLE
        Update-OneItem -Path 'D:\Install\Applications'
    #>
    [Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseShouldProcessForStateChangingFunctions', '',
        Justification = 'Close-Folder asks.')]
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path, [switch]$Hidden, [switch]$IsOpen, [switch]$Preview, [switch]$OnlyOwn)

    $state = [PSCustomObject]@{ Path = $Path; Reason = ''; Followed = $false }
    try {
        $own = Get-OpenReason -Path $Path -Hidden:$Hidden -OnlyOwn
        $state.Reason = if ($OnlyOwn) { $own } else { Get-OpenReason -Path $Path -Hidden:$Hidden }
        # The same text means that nothing of it comes from the folder.
        if ($IsOpen -or $state.Reason -eq $own) { return $state }
        if ($Preview) {
            $state.Reason = $own
        } else {
            Update-InheritedRight -Path $Path
            $state.Reason = Get-OpenReason -Path $Path -Hidden:$Hidden
        }
        $state.Followed = $state.Reason -eq $own
    } catch {
        $state.Reason = "could not check or change it: $($_.Exception.Message)"
    }
    return $state
}

function Close-Folder {
    <#
    .SYNOPSIS
        Checks one of the two folders and what is in it, closes what is open, and checks again. Returns Path, Problem
        (what is still wrong with the folder), Changed, Followed (how many items got the folder's permissions, or would
        with -WhatIf), and Items (what is still open in it).
    .PARAMETER Path
        The folder.
    .PARAMETER Hidden
        Users must not read it either.
    .EXAMPLE
        Close-Folder -Path 'D:\Install'
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)][string]$Path, [switch]$Hidden)

    $result = [PSCustomObject]@{ Path = $Path; Problem = ''; Changed = $false; Followed = 0; Items = @() }
    $problem = Get-FolderProblem -Path $Path -Hidden:$Hidden
    if ($problem) {
        $now = if ($Hidden) { 'only administrators can open it' } else { 'only administrators can change it' }
        if ($PSCmdlet.ShouldProcess($Path, 'Close')) {
            try {
                Set-ClosedRight -Path $Path -Hidden:$Hidden
                $result.Problem = Get-FolderProblem -Path $Path -Hidden:$Hidden
            } catch {
                $result.Problem = $_.Exception.Message
            }
            $result.Changed = -not $result.Problem
            if ($result.Changed) { Write-RemediationLog "$($Path): before, $problem. Now, $now" -Level Success }
        } else {
            $result.Problem = $problem
            Write-RemediationLog "$($Path): $problem. Would change that, so $now" -Level Warning
        }
        if ($result.Problem -and -not $WhatIfPreference) {
            Write-RemediationLog "$Path is not closed: $($result.Problem)" -Level Error
        }
    }
    if (-not (Test-Path -LiteralPath $Path)) { return $result }
    # While the folder is open, nearly everything in it is open too. What matters then is what would stay open.
    $found = @(Update-OpenItem -Folder $Path -Hidden:$Hidden -IsOpen:([bool]$result.Problem) -Preview:$WhatIfPreference)
    $result.Items = @($found | Where-Object { $_.Reason })
    $result.Followed = @($found | Where-Object { $_.Followed }).Count
    if ($result.Followed) {
        $what = if ($WhatIfPreference) { 'They would get' } else { 'Now they have' }
        $level = if ($WhatIfPreference) { 'Warning' } else { 'Success' }
        $message = "$Path`: $($result.Followed) files or folders in it had older permissions from above. $what its own"
        Write-RemediationLog $message -Level $level
        if (-not $WhatIfPreference) { $result.Changed = $true }
    }
    foreach ($item in $result.Items | Select-Object -First $script:MostItemsInLog) {
        Write-RemediationLog "Look at this: $($item.Path), because $($item.Reason)" -Level Warning
    }
    $more = $result.Items.Count - $script:MostItemsInLog
    if ($more -gt 0) { Write-RemediationLog "And $more more in $Path" -Level Warning }
    return $result
}
#endregion

#region The log
function Write-RemediationLog {
    <#
    .SYNOPSIS
        Keeps one line for the log. It is written at the end, because the log's folder may still be open now.
    .PARAMETER Message
        What happened.
    .PARAMETER Level
        Info, Success, Warning or Error.
    .EXAMPLE
        Write-RemediationLog 'Both folders are closed' -Level Success
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Message,
        [ValidateSet('Info', 'Success', 'Warning', 'Error')][string]$Level = 'Info'
    )

    $time = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
    $script:Lines += "$time [$Level] [$script:Action-RM.$script:AppName] $($Message -replace '\s+', ' ')"
}

function Initialize-LogFolder {
    <#
    .SYNOPSIS
        Makes the folder for the logs in one of the two folders and returns it. Throws when a user could change it.
    .PARAMETER Top
        One of the two folders.
    .EXAMPLE
        Initialize-LogFolder -Top 'D:\Install'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Top)

    $folder = $Top
    # From the top down, so each new folder is made in one that was looked at.
    foreach ($name in '', 'Logs', 'Remediations', $script:AppName) {
        if ($name) { $folder = Join-Path -Path $folder -ChildPath $name }
        if ($name -and -not (Test-Path -LiteralPath $folder)) { $null = New-Item -Path $folder -ItemType Directory }
        $problem = Get-FolderProblem -Path $folder
        if ($problem) { throw "$($folder): $problem" }
    }
    return $folder
}

function Get-LogFolder {
    <#
    .SYNOPSIS
        Returns the folder for the logs. It is in the closed folder when a user could change the usual one.
    .EXAMPLE
        Get-LogFolder
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param()

    try {
        return Initialize-LogFolder -Top $InstallFolder
    } catch {
        $message = "The log is here, because the usual folder is not safe. $($_.Exception.Message)"
        Write-RemediationLog $message -Level Warning
        return Initialize-LogFolder -Top $ClosedFolder
    }
}

function Save-RemediationLog {
    <#
    .SYNOPSIS
        Writes the log and removes this script's oldest ones. Returns an empty text, or why there is no log.
    .EXAMPLE
        Save-RemediationLog
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param()

    try {
        $folder = Get-LogFolder
        $name = '{0}-RM-{1}-{2:yyyyMMdd_HHmmss}.log' -f $script:AppName, $script:Action, $script:StartedAt
        $script:Lines | Set-Content -LiteralPath (Join-Path -Path $folder -ChildPath $name) -Encoding UTF8
        # Only this script's own logs: app name, RM, action, then the date and time.
        $ownLogPattern = "^$script:AppName-RM-$script:Action-\d{8}_\d{6}\.log$"
        Get-ChildItem -LiteralPath $folder | Where-Object { $_.Name -match $ownLogPattern } |
            Sort-Object -Property Name -Descending | Select-Object -Skip $LogsToKeep | Remove-Item -Force
        return ''
    } catch {
        return $_.Exception.Message
    }
}

function Complete-Run {
    <#
    .SYNOPSIS
        Writes the log when there is something in it, and returns the exit code with the one-line summary.
    .PARAMETER ExitCode
        The code.
    .PARAMETER Result
        Healthy, Fixed, Not fixed, Preview or Check failed.
    .PARAMETER Detail
        One sentence about it.
    .PARAMETER NoLog
        Writes no log.
    .EXAMPLE
        Complete-Run -ExitCode 0 -Result 'Healthy' -Detail 'Both folders are closed.' -NoLog
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][int]$ExitCode,
        [Parameter(Mandatory)][string]$Result,
        [Parameter(Mandatory)][string]$Detail,
        [switch]$NoLog
    )

    $summary = "RM.$script:AppName | $script:Action | $Result | $Detail" -replace '\s+', ' '
    if ($summary.Length -gt 500) { $summary = $summary.Substring(0, 500) }
    if (-not $NoLog) {
        $seconds = [int]((Get-Date) - $script:StartedAt).TotalSeconds
        $level = if ($ExitCode -eq 0) { 'Success' } else { 'Warning' }
        Write-RemediationLog "$Result. $Detail Exit code $ExitCode, $seconds seconds" -Level $level
        $problem = Save-RemediationLog
        if ($problem) { $summary += " | Log could not be written: $problem" }
    }
    [PSCustomObject]@{ ExitCode = $ExitCode; Summary = $summary }
}
#endregion

function Invoke-CheckAndFix {
    <#
    .SYNOPSIS
        Checks both folders, closes what is open, checks again, and returns the exit code and the summary.
    .EXAMPLE
        Invoke-CheckAndFix -WhatIf
    #>
    [CmdletBinding(SupportsShouldProcess)]
    [OutputType([string], [PSCustomObject], [object[]])]
    param()

    if ([Environment]::Is64BitOperatingSystem -and -not [Environment]::Is64BitProcess) {
        throw 'Use the 64-bit PowerShell. The 32-bit one has another folder for programs.'
    }
    if (-not (Test-Administrator)) { throw 'Administrator rights are needed.' }
    Assert-FolderChoice -Path $InstallFolder -Other $ClosedFolder
    Assert-FolderChoice -Path $ClosedFolder -Other $InstallFolder

    $version = $PSVersionTable.PSVersion
    Write-RemediationLog "Started on $([Environment]::MachineName) as $([Environment]::UserName), PowerShell $version"
    Write-RemediationLog "Install folder '$InstallFolder', closed folder '$ClosedFolder'"
    # Each one counts for itself, so a problem with the first does not leave the second open.
    $results = @(foreach ($folder in @{ Path = $InstallFolder }, @{ Path = $ClosedFolder; Hidden = $true }) {
            try {
                Close-Folder @folder
            } catch {
                Write-RemediationLog "$($folder.Path): $($_.Exception.Message)" -Level Error
                [PSCustomObject]@{
                    Path = $folder.Path; Problem = $_.Exception.Message; Changed = $false; Followed = 0; Items = @()
                }
            }
        })
    $open = @($results | Where-Object { $_.Problem } | ForEach-Object { "$($_.Path): $($_.Problem)" })
    $items = ($results | ForEach-Object { $_.Items.Count } | Measure-Object -Sum).Sum
    $followed = ($results | ForEach-Object { $_.Followed } | Measure-Object -Sum).Sum
    $detail = (@($open) + @(
            if ($WhatIfPreference -and $followed) { "$followed files or folders in them have older permissions." }
            if ($items) { "$items files or folders in them need somebody to look at them." })) -join ' '
    if (-not $detail) { $detail = 'Both folders are closed.' }

    if ($WhatIfPreference) {
        $script:Lines
        $isDone = -not $open.Count -and -not $items -and -not $followed
        return Complete-Run -ExitCode ([int](-not $isDone)) -Result 'Preview' -Detail $detail -NoLog
    }
    if ($open.Count -or $items) { return Complete-Run -ExitCode 1 -Result 'Not fixed' -Detail $detail }
    if (@($results | Where-Object { $_.Changed }).Count) {
        return Complete-Run -ExitCode 0 -Result 'Fixed' -Detail $detail
    }
    return Complete-Run -ExitCode 0 -Result 'Healthy' -Detail $detail -NoLog
}

# Run only when executed, not when dot-sourced by tests.
if ($MyInvocation.InvocationName -ne '.') {
    $InstallFolder = $InstallFolder.TrimEnd('\')
    $ClosedFolder = $ClosedFolder.TrimEnd('\')
    try {
        $output = @(Invoke-CheckAndFix)
    } catch {
        # No log: without rights or with a wrong folder there is no safe place for it.
        $output = @(Complete-Run -ExitCode 2 -Result 'Check failed' -Detail $_.Exception.Message -NoLog)
    }
    $output[0..($output.Count - 1)] | ForEach-Object { if ($_ -is [string]) { $_ } else { $_.Summary } }
    exit $output[-1].ExitCode
}
