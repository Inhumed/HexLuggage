#Requires -Version 5.1
<#
.SYNOPSIS
    Says whether this is a good moment for an install: the app is closed, nobody is busy, there is room on the disk and
    Windows does not wait for a restart.
#>
Set-StrictMode -Version Latest

# Below this, a laptop that is not plugged in can switch off in the middle of an install.
$script:LowBatteryPercent = 30

function Get-AppFolder {
    <#
    .SYNOPSIS
        Returns the folders that hold an installed app and nothing else, as far as Windows' list of apps says so.
    .PARAMETER App
        The app's entries, from Find-InstalledApp.
    .EXAMPLE
        Get-AppFolder -App $apps
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][AllowNull()][AllowEmptyCollection()][object[]]$App)

    $shared = @($env:SystemRoot, $env:ProgramFiles, ${env:ProgramFiles(x86)}, $env:CommonProgramFiles,
        ${env:CommonProgramFiles(x86)}, $env:ProgramData, $env:PUBLIC | Where-Object { $_ } |
            ForEach-Object { $_.TrimEnd('\') + '\' })
    $ignoreCase = [System.StringComparison]::OrdinalIgnoreCase
    $folders = foreach ($entry in $App) {
        $folder = "$($entry.InstallLocation)".Trim(' "')
        if (-not $folder) {
            # The icon is mostly the program itself: a path, with or without a number after a comma.
            $icon = ("$($entry.DisplayIcon)" -replace ',\s*-?\d+$', '').Trim(' "')
            if ($icon -match '^(?<folder>.+)\\[^\\]+\.exe$') { $folder = $Matches.folder }
        }
        if ($folder -notmatch '^[A-Z]:\\.') { continue }
        $folder = $folder.TrimEnd('\')
        # Many apps share these folders and the ones above them, so a program in there says nothing about this app.
        $isShared = @($shared | Where-Object { $_.StartsWith("$folder\", $ignoreCase) })
        $isInWindows = "$folder\".StartsWith("$env:SystemRoot\", $ignoreCase)
        # A profile holds every app and file of its user.
        $parts = $folder.Split('\')
        $isProfile = $parts[1] -eq 'Users' -and ($parts.Count -lt 5 -or
            ($parts[3] -eq 'AppData' -and ($parts.Count -eq 5 -or $folder -like '*\AppData\Local\Programs')))
        if (-not $isShared.Count -and -not $isInWindows -and -not $isProfile) { $folder }
    }
    $folders | Sort-Object -Unique
}

function Test-LowBattery {
    <#
    .SYNOPSIS
        Says whether this PC runs on its battery, and that battery is nearly empty.
    .EXAMPLE
        Test-LowBattery
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param()

    $batteries = @(Get-CimInstance -ClassName Win32_Battery -ErrorAction Stop)
    # 1, 4 and 5 mean that it is in use: normal, low and critical. The others mean a charger or a full battery.
    $inUse = @($batteries | Where-Object { $_.BatteryStatus -in 1, 4, 5 })
    if (-not $inUse.Count -or $inUse.Count -lt $batteries.Count) { return $false }
    $highest = ($inUse | Measure-Object -Property EstimatedChargeRemaining -Maximum).Maximum
    return $null -ne $highest -and $highest -lt $script:LowBatteryPercent
}

function Test-MicrophoneInUse {
    <#
    .SYNOPSIS
        Says whether an app of this user listens to the microphone now. Never says which one.
    .DESCRIPTION
        Windows keeps a list of apps with the time when each began and stopped. Microsoft does not document it. While an
        app listens, the time when it stopped is 0.
    .PARAMETER UserSid
        The signed-in user.
    .EXAMPLE
        Test-MicrophoneInUse -UserSid $user.Sid
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param([Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$UserSid)

    $list = "Registry::HKEY_USERS\$UserSid\Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\" +
    'ConsentStore\microphone'
    if (-not (Test-Path -LiteralPath $list)) { return $false }
    # Apps from the Store are in the list itself, all others one level deeper.
    foreach ($key in Get-ChildItem -LiteralPath $list -Recurse -ErrorAction Stop) {
        $start = $key.GetValue('LastUsedTimeStart')
        if ($start -and $start -gt 0 -and $key.GetValue('LastUsedTimeStop') -eq 0) { return $true }
    }
    return $false
}

function Get-FreeSpace {
    <#
    .SYNOPSIS
        Returns how many megabytes are free on the drive of a folder, rounded down.
    .PARAMETER Path
        A full path on that drive. It does not have to exist.
    .EXAMPLE
        Get-FreeSpace -Path 'C:\Program Files'
    #>
    [CmdletBinding()]
    [OutputType([long])]
    param([Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Path)

    $drive = New-Object -TypeName System.IO.DriveInfo -ArgumentList ([System.IO.Path]::GetPathRoot($Path))
    return [long][math]::Floor($drive.AvailableFreeSpace / 1MB)
}

function Get-RestartReason {
    <#
    .SYNOPSIS
        Returns why Windows waits for a restart, in words, or nothing when it does not.
    .DESCRIPTION
        Leaves out files that are only waiting to be renamed or deleted. Browsers and updaters leave those on most PCs,
        and installs work all the same.
    .EXAMPLE
        Get-RestartReason
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param()

    $current = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion'
    if (Test-Path -LiteralPath "$current\Component Based Servicing\RebootPending") {
        'a part of Windows was added, removed or updated'
    }
    if (Test-Path -LiteralPath "$current\WindowsUpdate\Auto Update\RebootRequired") {
        'Windows Update installed something'
    }
}

Export-ModuleMember -Function Get-AppFolder, Test-LowBattery, Test-MicrophoneInUse, Get-FreeSpace,
Get-RestartReason
