#Requires -Version 5.1
<#
.SYNOPSIS
    Installs, uninstalls, repairs or detects the app in this package folder, as described in Package.json.

.DESCRIPTION
    This file is the same in every package. It shows what it would do and changes nothing unless -Execute is given.
    It returns one exit code; the package README lists what each one means.

    Files marked removeAfterRun are removed from the package folder at the end of every run with -Execute that got
    past the checks of the command, the administrator rights and the lock, whether it worked or failed. They stay when
    the run changed nothing and has to be tried again later, because the next try needs them.

.PARAMETER Action
    Install, Uninstall, Repair or Detect.

.PARAMETER Execute
    Makes the changes. Without it, every action but Detect is a dry run that returns 70024.

.PARAMETER LogRoot
    Folder that holds one log folder per package. The default is Install\Logs on the Windows system drive.

.PARAMETER InstallPath
    Installs the app in this folder instead of its usual one. Only for Install, and only when the package supports it.

.PARAMETER InstallerArguments
    Extra arguments for the main installer, on top of those in the package. Only for Install. An MSI takes NAME=value.
    Put a space in front when the text starts with a dash. Never pass a password: the command line is not private.

.PARAMETER DesktopShortcut
    Also creates the desktop shortcut that this package only adds on request. Only for Install. Uninstall removes the
    shortcut without this argument.

.PARAMETER UnknownArgument
    Collects anything else on the command line, so a typing mistake returns 70003.

.EXAMPLE
    powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File Invoke-Package.ps1 -Action Install
    Dry run: checks the package and logs what it would do.

.EXAMPLE
    powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File Invoke-Package.ps1 -Action Install -Execute
    Installs the app.

.EXAMPLE
    .\Invoke-Package.ps1 -Action Install -Execute -InstallPath 'D:\Apps\Sample' -InstallerArguments 'LANG=1033'
    Installs the app in another folder, with one extra MSI property.
#>
# No validation attributes here: they would end the script with code 1 before it can return 70003.
[CmdletBinding(PositionalBinding = $false)]
param(
    [string]$Action = '',
    [switch]$Execute,
    [string]$LogRoot = "$env:SystemDrive\Install\Logs",
    [string]$InstallPath = '',
    [string]$InstallerArguments = '',
    [switch]$DesktopShortcut,
    [Parameter(ValueFromRemainingArguments)][string[]]$UnknownArgument
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:WrapperVersion = '0.22.2'
# These are in every package. The others are loaded when a step in Package.json needs them. The firewall is always
# needed, because an earlier version of the package may have left rules that this one no longer has.
$script:ModuleNames = 'Packaging.Rights', 'Packaging.Logging', 'Packaging.Settings', 'Packaging.Process',
'Packaging.Detection', 'Packaging.Firewall', 'Packaging.Leftover', 'Packaging.Result'
$script:ChangeActions = 'Install', 'Uninstall', 'Repair'
# The app was not touched, and the same package can work later: another install, nobody signed in, the app is open,
# somebody is busy, a full disk, or a restart first.
$script:TryAgainCodes = 1618, 70022, 70027, 70029, 70030, 70031
$script:DetectionWaitSeconds = 30
# Some uninstallers return at once and keep working for a while.
$script:RemovalWaitSeconds = 300
# How often a package that waits for an open app looks again.
$script:WaitCheckSeconds = 60

function Get-PackageError {
    <#
    .SYNOPSIS
        Returns an error to throw that carries the wrapper's exit code.
    .PARAMETER ExitCode
        The code the wrapper should return.
    .PARAMETER Message
        What went wrong.
    .EXAMPLE
        throw (Get-PackageError -ExitCode 70010 -Message 'File missing')
    #>
    [CmdletBinding()]
    [OutputType([System.InvalidOperationException])]
    param([Parameter(Mandatory)][int]$ExitCode, [Parameter(Mandatory)][string]$Message)

    $packageError = New-Object -TypeName System.InvalidOperationException -ArgumentList $Message
    $packageError.Data['ExitCode'] = $ExitCode
    return $packageError
}

function Read-PackageSetting {
    <#
    .SYNOPSIS
        Reads and checks Package.json.
    .PARAMETER PackageFolder
        The folder that holds it.
    .EXAMPLE
        Read-PackageSetting -PackageFolder 'D:\Package'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$PackageFolder)

    try {
        $path = Join-Path -Path $PackageFolder -ChildPath 'Package.json'
        $settings = Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json
    } catch {
        throw (Get-PackageError -ExitCode 70001 -Message "Package.json could not be read: $($_.Exception.Message)")
    }

    $problem = Get-SettingProblem -Setting $settings
    if ($problem) { throw (Get-PackageError -ExitCode 70001 -Message "Package.json is not valid: $problem") }
    return $settings
}

function Write-PathLength {
    <#
    .SYNOPSIS
        Logs where the package runs from and how long its longest file path is there.
    .PARAMETER PackageFolder
        The package folder.
    .EXAMPLE
        Write-PathLength -PackageFolder 'D:\Package'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$PackageFolder)

    $files = Get-ChildItem -LiteralPath $PackageFolder -Recurse -Force | Where-Object { -not $_.PSIsContainer }
    $longest = ($files | ForEach-Object { $_.FullName.Length } | Measure-Object -Maximum).Maximum
    Write-PackageLog -Message "Package folder: $PackageFolder. Longest file path: $longest characters"
}

function Test-Administrator {
    <#
    .SYNOPSIS
        Says whether this run has administrator rights.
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

function Get-OpenText {
    <#
    .SYNOPSIS
        Describes in words who can change what, and returns an empty text when only administrators can.
    .PARAMETER Folder
        The folder.
    .PARAMETER Inside
        Files and folders in it.
    .EXAMPLE
        Get-OpenText -Folder 'D:\Package'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Folder, [string[]]$Inside)

    $places = @(Get-OpenPlace -Folder $Folder -Inside $Inside)
    if (-not $places.Count) { return '' }
    $text = "$($places[0].Accounts -join ', ') can change $($places[0].Path)"
    if ($places.Count -gt 1) { $text += " and $($places.Count - 1) more places" }
    return $text
}

function Assert-PackageRight {
    <#
    .SYNOPSIS
        Warns when somebody without administrator rights can change the package, which runs with them.
    .DESCRIPTION
        With openFolder in Package.json set to Stop, the run ends with 70032 instead. With Protect, it first closes the
        folder that holds the packages, and ends with 70032 when that was not enough. This finds an open door, and not
        whether somebody went through it: a package that was changed can leave out this check.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Assert-PackageRight -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run)

    # Without administrator rights, the package can do no more than the user who changed it.
    if (-not (Test-Administrator)) { return }
    $message = Get-PackageOpenText -PackageFolder $Run.PackageFolder
    if (-not $message) { return }
    $checks = Get-SettingValue -Setting $Run.Setting -Name 'checks'
    $mode = Get-SettingValue -Setting $checks -Name 'openFolder'
    if ($mode -eq 'Protect' -and $Run.Execute) {
        Write-PackageLog -Level Warning -Message $message
        try {
            $folder = Protect-InstallRoot -PackageFolder $Run.PackageFolder
            if ($folder) { Write-PackageLog -Message "From now on, only administrators can change $folder" }
            $message = Get-PackageOpenText -PackageFolder $Run.PackageFolder
        } catch {
            $message = "The folder that holds the packages could not be protected: $($_.Exception.Message)"
        }
        if (-not $message) { return }
    }
    if ($mode -eq 'Stop' -or ($mode -eq 'Protect' -and $Run.Execute)) {
        throw (Get-PackageError -ExitCode 70032 -Message "The app was not touched. $message")
    }
    Write-PackageLog -Level Warning -Message $message
}

function Get-PackageOpenText {
    <#
    .SYNOPSIS
        Says in words who without administrator rights can change the package, or that this could not be checked.
        Returns an empty text when only administrators can.
    .PARAMETER PackageFolder
        The package folder.
    .EXAMPLE
        Get-PackageOpenText -PackageFolder 'D:\Package'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$PackageFolder)

    try {
        # A hash in Package.json protects what is deeper in Files.
        $inside = @(Get-ChildItem -LiteralPath $PackageFolder -Force | ForEach-Object { $_.FullName })
        foreach ($name in 'Modules', 'Scripts') {
            $folder = Join-Path -Path $PackageFolder -ChildPath $name
            if (-not (Test-Path -LiteralPath $folder)) { continue }
            $inside += @(Get-ChildItem -LiteralPath $folder -Force | ForEach-Object { $_.FullName })
        }
        $problem = Get-OpenText -Folder $PackageFolder -Inside $inside
    } catch {
        return "Could not check who can change this package: $($_.Exception.Message)"
    }
    if (-not $problem) { return '' }
    return "People without administrator rights can change this package: $problem"
}

function Write-ProgramRight {
    <#
    .SYNOPSIS
        Warns when somebody without administrator rights can change a program that is about to run with them.
    .PARAMETER Path
        The program. One in the package was looked at before.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Write-ProgramRight -Path 'D:\Apps\uninstall.exe' -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][hashtable]$Run)

    if ($Path.StartsWith("$($Run.PackageFolder)\", [System.StringComparison]::OrdinalIgnoreCase)) { return }
    try {
        $problem = Get-OpenText -Folder (Split-Path -Path $Path -Parent) -Inside $Path
        if (-not $problem) { return }
        $message = "People without administrator rights can change this program: $problem"
    } catch {
        $message = "Could not check who can change $Path. $($_.Exception.Message)"
    }
    Write-PackageLog -Level Warning -Message $message
}

function Enter-PackageLock {
    <#
    .SYNOPSIS
        Takes the lock that stops one package from running twice at once. Stops with 70007 when it is held.
    .PARAMETER PackageId
        The package the lock is for.
    .EXAMPLE
        $lock = Enter-PackageLock -PackageId 'Sample.App'
    #>
    [CmdletBinding()]
    [OutputType([System.Threading.Mutex])]
    param([Parameter(Mandatory)][string]$PackageId)

    $message = "Another run of $PackageId is in progress"
    try {
        $lock = New-Object -TypeName System.Threading.Mutex -ArgumentList $false, "Global\Packaging-$PackageId"
    } catch [System.UnauthorizedAccessException] {
        # The other run belongs to an account whose lock this one may not open.
        throw (Get-PackageError -ExitCode 70007 -Message $message)
    }

    try {
        $isFree = $lock.WaitOne(0)
    } catch [System.Threading.AbandonedMutexException] {
        # The last run ended without letting go, so the lock is ours now.
        $isFree = $true
    }
    if (-not $isFree) {
        $lock.Dispose()
        throw (Get-PackageError -ExitCode 70007 -Message $message)
    }
    return $lock
}

function Import-PackagingModule {
    <#
    .SYNOPSIS
        Loads modules that ship in the package. Stops with 70010 when one is missing.
    .PARAMETER PackageFolder
        The package folder.
    .PARAMETER Name
        The modules to load.
    .EXAMPLE
        Import-PackagingModule -PackageFolder 'D:\Package' -Name 'Packaging.Logging'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$PackageFolder, [AllowNull()][AllowEmptyCollection()][string[]]$Name)

    foreach ($module in $Name) {
        $path = Join-Path -Path $PackageFolder -ChildPath "Modules\$module.psm1"
        try {
            Import-Module -Name $path -Force
        } catch {
            $message = "Module $module could not be loaded: $($_.Exception.Message)"
            throw (Get-PackageError -ExitCode 70010 -Message $message)
        }
    }
}

function Get-CurrentState {
    <#
    .SYNOPSIS
        Runs detection, and returns whether the app is there.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Get-CurrentState -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run)

    # Windows only tells an administrator which apps in Store format it has ready.
    $storeRules = @($Run.Setting.detection | Where-Object { Get-SettingValue -Setting $_ -Name 'provisionedApp' })
    if ($storeRules.Count -and -not (Test-Administrator)) {
        $message = 'Only an administrator can see whether Windows has this app in Store format ready for every user'
        throw (Get-PackageError -ExitCode 70005 -Message $message)
    }
    $scripts = Join-Path -Path $Run.PackageFolder -ChildPath 'Scripts'
    $search = @{ UserSid = $Run.UserSid; OnlyUser = $Run.OnlyUser }
    return Get-AppState -Rule @($Run.Setting.detection) -ScriptFolder $scripts @search
}

function Get-StateText {
    <#
    .SYNOPSIS
        Describes a detection result in words.
    .PARAMETER State
        The result from detection.
    .EXAMPLE
        Get-StateText -State $state
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][object]$State)

    $version = ''
    if ($State.Version) { $version = ", version $($State.Version)" }
    if (-not $State.Present) { return "the app is not present$version ($($State.Detail))" }
    return "the app is present$version ($($State.Detail))"
}

function Get-RunStep {
    <#
    .SYNOPSIS
        Returns the steps for this run's action at one point of the run, in order.
    .PARAMETER Run
        The details of this run.
    .PARAMETER When
        Before, Main or After.
    .EXAMPLE
        Get-RunStep -Run $run -When Main
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run, [string[]]$When = @('Before', 'Main', 'After'))

    foreach ($step in $Run.Setting.steps) {
        if ($step.actions -notcontains $Run.Action -or $step.when -notin $When) { continue }
        # Uninstall always cleans up, because nothing on the PC says whether the shortcut was asked for.
        $isOnRequest = (Get-SettingValue -Setting $step -Name 'onRequest') -eq $true
        if ($isOnRequest -and $Run.Action -ne 'Uninstall' -and -not $Run.DesktopShortcut) { continue }
        $step
    }
}

function Assert-ShortcutArgument {
    <#
    .SYNOPSIS
        Stops with 70003 when -DesktopShortcut can't be used here.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Assert-ShortcutArgument -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run)

    if (-not $Run.DesktopShortcut) { return }
    $problem = ''
    if ($Run.Action -ne 'Install') {
        $problem = '-DesktopShortcut only works with -Action Install'
    } else {
        $shortcuts = @(Get-RunStep -Run $Run | Where-Object {
                $_.kind -eq 'Shortcut' -and (Get-SettingValue -Setting $_ -Name 'remove') -ne $true
            })
        # Only the package knows which program the shortcut should open.
        if ($shortcuts.Count -eq 0) { $problem = 'This package has no desktop shortcut to add' }
    }
    if ($problem) { throw (Get-PackageError -ExitCode 70003 -Message $problem) }
    Write-PackageLog -Message 'At run time: a desktop shortcut was asked for'
}

function Assert-RunTimeArgument {
    <#
    .SYNOPSIS
        Stops with 70003 when an argument that was given at run time can't be used here.
    .PARAMETER Run
        The details of this run. The checked MSI properties are added to it.
    .EXAMPLE
        Assert-RunTimeArgument -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run)

    Assert-ShortcutArgument -Run $Run
    if (-not $Run.InstallPath -and -not $Run.InstallerArguments) { return }
    $problem = ''
    $steps = @(Get-RunStep -Run $Run -When Main)
    $folderSettings = @{ Msi = 'installFolderProperty'; Exe = 'installFolderArgument' }
    if ($Run.Action -ne 'Install') {
        $problem = '-InstallPath and -InstallerArguments only work with -Action Install'
    } elseif ($steps.Count -ne 1 -or $steps[0].kind -notin 'Msi', 'Exe') {
        $problem = '-InstallPath and -InstallerArguments need a package with one main installer'
    } elseif ($Run.InstallPath) {
        # A drive, then a folder: no quotes, wildcards, slashes the wrong way or steps up to a parent folder.
        if ($Run.InstallPath -notmatch '^[A-Za-z]:\\[^"<>|*?/:]+$' -or $Run.InstallPath -match '(^|\\)\.\.(\\|$)') {
            $problem = '-InstallPath must be a full folder path on a drive'
        } elseif (-not (Get-SettingValue -Setting $steps[0] -Name $folderSettings[$steps[0].kind])) {
            $problem = 'This package does not support -InstallPath'
        }
    }
    if (-not $problem -and $Run.InstallerArguments) {
        if ($steps[0].kind -eq 'Msi') {
            try {
                $Run.Property = ConvertTo-MsiProperty -Text $Run.InstallerArguments
            } catch {
                $problem = $_.Exception.Message
            }
        } else {
            $problem = Get-ArgumentProblem -Text $Run.InstallerArguments
        }
    }
    if ($problem) { throw (Get-PackageError -ExitCode 70003 -Message $problem) }
    Write-PackageLog -Message "At run time: InstallPath='$($Run.InstallPath)', arguments='$($Run.InstallerArguments)'"
}

function Assert-PackageFile {
    <#
    .SYNOPSIS
        Stops with 70010 unless every file this action needs is listed, present and unchanged.
    .DESCRIPTION
        A secret file that an earlier run removed may be missing when this action does not need it.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Assert-PackageFile -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run)

    $needed = @(Get-RunStep -Run $Run | ForEach-Object { Get-StepFile -Step $_ -Action $Run.Action })
    $needed += @($Run.Setting.detection | ForEach-Object { Get-SettingValue -Setting $_ -Name 'script' } |
            Where-Object { $_ } | ForEach-Object { "Scripts\$_" })
    $secrets = @(Get-SettingList -Setting $Run.Setting -Name 'removeAfterRun')
    $needed += @($secrets | Where-Object { $_.neededFor -contains $Run.Action } | ForEach-Object { $_.file })
    $mayBeGone = @($secrets | ForEach-Object { $_.file } | Where-Object { $_ -notin $needed })

    $listed = @($Run.Setting.files.PSObject.Properties)
    foreach ($entry in $listed) {
        if (-not (Test-RelativePath -Path $entry.Name)) {
            throw (Get-PackageError -ExitCode 70001 -Message "A listed file is outside the package: $($entry.Name)")
        }
        $path = Join-Path -Path $Run.PackageFolder -ChildPath $entry.Name
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
            if ($entry.Name -in $mayBeGone) {
                Write-PackageLog -Message "Not here, and not needed for $($Run.Action): $($entry.Name)"
                continue
            }
            throw (Get-PackageError -ExitCode 70010 -Message "Package file missing: $($entry.Name)")
        }
        if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $entry.Value) {
            throw (Get-PackageError -ExitCode 70010 -Message "Package file changed since it was built: $($entry.Name)")
        }
    }

    foreach ($file in $needed) {
        if (@($listed | ForEach-Object { $_.Name }) -notcontains $file) {
            throw (Get-PackageError -ExitCode 70010 -Message "No hash is listed for $file")
        }
    }
    Write-PackageLog -Message "Checked $($listed.Count) package files: all as expected"
}

function Set-RunUser {
    <#
    .SYNOPSIS
        Finds the signed-in user when this run needs one. Stops with 70022 when nobody is signed in.
    .DESCRIPTION
        Every action of an app that installs as the signed-in user needs that user, also Detect: without them nothing
        says whether the app is there.
    .PARAMETER Run
        The details of this run. The user is added to it.
    .EXAMPLE
        Set-RunUser -Run $run
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)][hashtable]$Run)

    $mainSteps = @($Run.Setting.steps | Where-Object { $_.when -eq 'Main' })
    $userSteps = @(@(Get-RunStep -Run $Run) + $mainSteps | Where-Object { Test-UserStep -Step $_ })
    $userRules = @($Run.Setting.detection | Where-Object { Test-UserRule -Rule $_ })
    if ($userSteps.Count -eq 0 -and $userRules.Count -eq 0) { return }

    if (-not $PSCmdlet.ShouldProcess('this run', 'Look up the signed-in user')) { return }
    $Run.OnlyUser = @($mainSteps | Where-Object { Test-UserStep -Step $_ }).Count -gt 0
    $Run.User = Get-SignedInUser
    if ($null -eq $Run.User) {
        throw (Get-PackageError -ExitCode 70022 -Message 'This package needs a signed-in user, and nobody is signed in')
    }
    $Run.UserSid = $Run.User.Sid
}

function Test-UserStep {
    <#
    .SYNOPSIS
        Says whether a step runs as the signed-in user, and not as the account that started the package.
    .PARAMETER Step
        The step from Package.json.
    .EXAMPLE
        Test-UserStep -Step $step
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param([Parameter(Mandatory)][object]$Step)

    return (Get-SettingValue -Setting $Step -Name 'runAs') -eq 'User'
}

function Assert-UserStart {
    <#
    .SYNOPSIS
        Stops with 70028 when Windows did not let the signed-in user start a program.
    .PARAMETER Run
        The details of this run.
    .PARAMETER Path
        The program.
    .PARAMETER ExitCode
        What the program returned, or Windows when it could not start it.
    .EXAMPLE
        Assert-UserStart -Run $run -Path 'D:\Package\Files\setup.exe' -ExitCode 740
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][hashtable]$Run,
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][int]$ExitCode
    )

    # Windows' own codes for "needs administrator rights" and "access denied". A scheduled task, which starts the
    # program, puts 0x8007 in front of them.
    $message = switch ($ExitCode) {
        { $_ -in 740, 0x800702E4 } {
            'needs administrator rights, which the signed-in user does not get here. Use an installer that its maker ' +
            'offers for one user, or a package that installs for the whole PC'
        }
        0x80070005 { "can't start, because the signed-in user may not open $Path" }
    }
    if ($message) { throw (Get-PackageError -ExitCode 70028 -Message "$($Run.CurrentStep) $message") }
}

function Invoke-StepProgram {
    <#
    .SYNOPSIS
        Runs a program for a step with its time limit and account, and returns its exit code. A dry run only logs it.
    .PARAMETER Step
        The step from Package.json.
    .PARAMETER Run
        The details of this run.
    .PARAMETER Command
        FilePath and Arguments.
    .EXAMPLE
        Invoke-StepProgram -Step $step -Run $run -Command $command
    #>
    [CmdletBinding()]
    [OutputType([int])]
    param(
        [Parameter(Mandatory)][object]$Step,
        [Parameter(Mandatory)][hashtable]$Run,
        [Parameter(Mandatory)][object]$Command
    )

    $asUser = Test-UserStep -Step $Step
    $text = "$($Command.FilePath) $($Command.Arguments)"
    if ($asUser) { $text += ' (as the signed-in user)' }
    if (-not $Run.Execute) {
        Write-PackageLog -Message "Would run: $text"
        return 0
    }

    if (-not $asUser) { Write-ProgramRight -Path $Command.FilePath -Run $Run }
    Write-PackageLog -Message "Running: $text"
    $processArguments = @{
        FilePath = $Command.FilePath; Arguments = $Command.Arguments
        TimeoutSeconds = [int]$Step.timeoutMinutes * 60
    }
    if ($asUser) {
        $result = Invoke-TimedProcessAsUser -User $Run.User @processArguments
    } else {
        $result = Invoke-TimedProcess @processArguments
    }
    if ($result.TimedOut) {
        $message = "$($Run.CurrentStep) passed its limit of $($Step.timeoutMinutes) minutes and was ended."
        if ($result.StillWorking) { $message += ' Windows Installer may still be working in the background.' }
        throw (Get-PackageError -ExitCode 70023 -Message $message)
    }
    Write-PackageLog -Message "$($Run.CurrentStep) returned $($result.ExitCode)"
    if ($asUser) { Assert-UserStart -Run $Run -Path $Command.FilePath -ExitCode $result.ExitCode }
    return $result.ExitCode
}

function Get-StepCode {
    <#
    .SYNOPSIS
        Turns a program's exit code into 0 or a restart code. Throws for a failure.
    .PARAMETER Step
        The step from Package.json.
    .PARAMETER Run
        The details of this run.
    .PARAMETER ExitCode
        The code the program returned.
    .PARAMETER IsMsi
        The program is Windows Installer.
    .EXAMPLE
        Get-StepCode -Step $step -Run $run -ExitCode 3010
    #>
    [CmdletBinding()]
    [OutputType([int])]
    param(
        [Parameter(Mandatory)][object]$Step,
        [Parameter(Mandatory)][hashtable]$Run,
        [Parameter(Mandatory)][int]$ExitCode,
        [switch]$IsMsi
    )

    $resultArguments = @{
        ExitCode = $ExitCode; IsMsi = $IsMsi
        SuccessCode = @(Get-SettingList -Setting $Step -Name 'successCodes')
        RestartCode = @(Get-SettingList -Setting $Step -Name 'restartCodes')
    }
    switch (Get-InstallerResult @resultArguments) {
        'Success' { return 0 }
        'Restart' {
            if ($ExitCode -eq 1641) { return 1641 }
            return 3010
        }
        'NotInstalled' {
            if ($Run.Action -eq 'Uninstall') {
                Assert-NothingLeft -Step $Step -Run $Run -ExitCode $ExitCode
                return 0
            }
        }
    }
    $message = "$($Run.CurrentStep) failed with code $ExitCode"
    if (Test-UserStep -Step $Step) {
        $message += '. It ran as the signed-in user without administrator rights, so it can only install for that user'
    }
    throw (Get-PackageError -ExitCode $ExitCode -Message $message)
}

function Assert-NothingLeft {
    <#
    .SYNOPSIS
        Accepts that there was nothing to remove, unless a main step missed an app that detection still finds.
    .PARAMETER Step
        The step from Package.json.
    .PARAMETER Run
        The details of this run.
    .PARAMETER ExitCode
        The code to return when the app is still there.
    .EXAMPLE
        Assert-NothingLeft -Step $step -Run $run -ExitCode 70025
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][object]$Step,
        [Parameter(Mandatory)][hashtable]$Run,
        [Parameter(Mandatory)][int]$ExitCode
    )

    if ($Step.when -eq 'Main') {
        $state = Get-CurrentState -Run $Run
        if ($state.Present) {
            $message = "$($Run.CurrentStep) found nothing to remove, but $(Get-StateText -State $state)"
            throw (Get-PackageError -ExitCode $ExitCode -Message $message)
        }
    }
    Write-PackageLog -Message 'The app was not installed, so there was nothing to remove'
}

function Get-InstallerLogPath {
    <#
    .SYNOPSIS
        Returns a new path for Windows Installer's own log: beside our log, or in the signed-in user's Temp folder.
    .PARAMETER Step
        The step from Package.json.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Get-InstallerLogPath -Step $step -Run $run
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][object]$Step, [Parameter(Mandatory)][hashtable]$Run)

    $Run.InstallerLogs++
    $suffix = '-msi'
    if ($Run.InstallerLogs -gt 1) { $suffix = "-msi-$($Run.InstallerLogs)" }
    $path = $Run.LogPath -replace '\.log$', "$suffix.log"
    if (-not (Test-UserStep -Step $Step)) { return $path }

    # The signed-in user can't write in the log folder, and Windows Installer stops when it can't open its log. The log
    # stays where it is: SYSTEM should not copy a file that the user can swap for a link to another one.
    $folder = Resolve-UserPath -Path '%LOCALAPPDATA%\Temp' -UserSid $Run.UserSid
    if (-not (Test-Path -LiteralPath $folder -PathType Container)) { return '' }
    $path = Join-Path -Path $folder -ChildPath (Split-Path -Path $path -Leaf)
    Write-PackageLog -Message "Windows Installer writes its log to $path"
    return $path
}

function Invoke-MsiStep {
    <#
    .SYNOPSIS
        Runs one MSI step. Returns 0 or a restart code, and throws for a failure.
    .PARAMETER Step
        The step from Package.json.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Invoke-MsiStep -Step $step -Run $run
    #>
    [CmdletBinding()]
    [OutputType([int])]
    param([Parameter(Mandatory)][object]$Step, [Parameter(Mandatory)][hashtable]$Run)

    $search = Get-SettingValue -Setting $Step -Name 'uninstall'
    if ($Run.Action -eq 'Uninstall' -and $null -ne $search) {
        return Invoke-SearchUninstall -Step $Step -Run $Run -Search $search
    }

    $files = Join-Path -Path $Run.PackageFolder -ChildPath 'Files'
    $msiArguments = @{
        Action = $Run.Action; Product = Join-Path -Path $files -ChildPath $Step.file
        LogPath = Get-InstallerLogPath -Step $Step -Run $Run
    }
    if ($Run.Action -eq 'Install') {
        $msiArguments.Transform = @(Get-SettingList -Setting $Step -Name 'transforms' | ForEach-Object { "$files\$_" })
        $msiArguments.Patch = @(Get-SettingList -Setting $Step -Name 'patches' | ForEach-Object { "$files\$_" })
        $msiArguments.Property = Get-StepProperty -Step $Step -Run $Run
    }
    $exitCode = Invoke-StepProgram -Step $Step -Run $Run -Command (Get-MsiCommand @msiArguments)
    return Get-StepCode -Step $Step -Run $Run -ExitCode $exitCode -IsMsi
}

function Get-StepProperty {
    <#
    .SYNOPSIS
        Returns the MSI properties for a step. A value from the command line replaces the one from Package.json.
    .PARAMETER Step
        The step from Package.json.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Get-StepProperty -Step $step -Run $run
    #>
    [CmdletBinding()]
    [OutputType([System.Collections.Specialized.OrderedDictionary])]
    param([Parameter(Mandatory)][object]$Step, [Parameter(Mandatory)][hashtable]$Run)

    $properties = [ordered]@{}
    $fromPackage = Get-SettingValue -Setting $Step -Name 'properties'
    if ($null -ne $fromPackage) {
        foreach ($property in $fromPackage.PSObject.Properties) { $properties[$property.Name] = $property.Value }
    }
    if ($Step.when -eq 'Main') {
        foreach ($name in $Run.Property.Keys) { $properties[$name] = $Run.Property[$name] }
        if ($Run.InstallPath) { $properties[$Step.installFolderProperty] = $Run.InstallPath }
    }
    return $properties
}

function Invoke-ExeStep {
    <#
    .SYNOPSIS
        Runs one EXE step. Returns 0 or a restart code, and throws for a failure.
    .PARAMETER Step
        The step from Package.json.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Invoke-ExeStep -Step $step -Run $run
    #>
    [CmdletBinding()]
    [OutputType([int])]
    param([Parameter(Mandatory)][object]$Step, [Parameter(Mandatory)][hashtable]$Run)

    $files = Join-Path -Path $Run.PackageFolder -ChildPath 'Files'
    if ($Run.Action -eq 'Uninstall') {
        if (Get-SettingValue -Setting $Step.uninstall -Name 'namePattern') {
            return Invoke-SearchUninstall -Step $Step -Run $Run -Search $Step.uninstall
        }
        $arguments = $Step.uninstall.arguments
        $bundled = Get-SettingValue -Setting $Step.uninstall -Name 'file'
        if ($bundled) {
            $path = Join-Path -Path $files -ChildPath $bundled
        } else {
            $path = $Step.uninstall.path
            if (Test-UserStep -Step $Step) { $path = Resolve-UserPath -Path $path -UserSid $Run.UserSid }
            $path = [System.Environment]::ExpandEnvironmentVariables($path)
            if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
                Write-PackageLog -Message "The uninstaller is not there: $path"
                Assert-NothingLeft -Step $Step -Run $Run -ExitCode 70025
                return 0
            }
        }
    } else {
        $path = Join-Path -Path $files -ChildPath $Step.file
        $arguments = [string](Get-SettingValue -Setting $Step.arguments -Name $Run.Action)
        if ($Step.when -eq 'Main') {
            $arguments = "$arguments $($Run.InstallerArguments)".Trim()
            # The folder goes last, because NSIS reads everything after /D= as the folder.
            if ($Run.InstallPath) {
                $arguments += ' ' + $Step.installFolderArgument.Replace('{path}', $Run.InstallPath)
            }
        }
    }
    # Some installers want another file by its full path, and only the PC knows where the package is.
    $arguments = $arguments.Replace('{files}', $files).Trim()
    $command = [PSCustomObject]@{ FilePath = $path; Arguments = $arguments }
    $exitCode = Invoke-StepProgram -Step $Step -Run $Run -Command $command
    return Get-StepCode -Step $Step -Run $Run -ExitCode $exitCode
}

function Invoke-SearchUninstall {
    <#
    .SYNOPSIS
        Finds an app by its name and removes it. Removes nothing when it is not certain what to do.
    .PARAMETER Step
        The step from Package.json.
    .PARAMETER Run
        The details of this run.
    .PARAMETER Search
        The uninstall settings: namePattern, and optionally publisher, highestVersion, arguments and removeEveryMatch.
    .PARAMETER ExceptKeyName
        Leave these apps alone.
    .EXAMPLE
        Invoke-SearchUninstall -Step $step -Run $run -Search $step.uninstall
    #>
    [CmdletBinding()]
    [OutputType([int])]
    param(
        [Parameter(Mandatory)][object]$Step,
        [Parameter(Mandatory)][hashtable]$Run,
        [Parameter(Mandatory)][object]$Search,
        [AllowNull()][AllowEmptyCollection()][string[]]$ExceptKeyName
    )

    $criteria = @{
        NamePattern = $Search.namePattern
        Publisher = Get-SettingValue -Setting $Search -Name 'publisher'
        HighestVersion = Get-SettingValue -Setting $Search -Name 'highestVersion'
        ExceptKeyName = $ExceptKeyName
    }
    # This user may not remove what is there for the whole PC, and SYSTEM must not run what a user registered.
    if (Test-UserStep -Step $Step) { $criteria += @{ UserSid = $Run.UserSid; OnlyUser = $true } }
    $apps = @(Find-InstalledApp @criteria)
    foreach ($app in $apps) { Write-PackageLog -Message "Found by name: $($app.Name), version $($app.Version)" }
    if ($apps.Count -eq 0) {
        Assert-NothingLeft -Step $Step -Run $Run -ExitCode 70025
        return 0
    }
    if ($apps.Count -gt 1 -and (Get-SettingValue -Setting $Search -Name 'removeEveryMatch') -ne $true) {
        $message = "$($apps.Count) apps match the name pattern, so nothing was removed"
        throw (Get-PackageError -ExitCode 70026 -Message $message)
    }

    # Every app needs a known silent way before the first one is touched.
    $silent = Get-SettingValue -Setting $Search -Name 'arguments'
    $commands = foreach ($app in $apps) { Get-AppCommand -App $app -Step $Step -Run $Run -SilentArguments $silent }
    $finalCode = 0
    foreach ($command in $commands) {
        $exitCode = Invoke-StepProgram -Step $Step -Run $Run -Command $command
        $code = Get-StepCode -Step $Step -Run $Run -ExitCode $exitCode -IsMsi:($command.Method -eq 'MSI')
        if ($code) { $finalCode = $code }
        if ($command.Method -eq 'MSI' -and $exitCode -eq 1605) { Assert-AppUnlisted -Criteria $criteria }
    }
    if ($Run.Execute) { Wait-AppRemoval -Criteria $criteria -NeedsRestart ($finalCode -ne 0) }
    return $finalCode
}

function Assert-AppUnlisted {
    <#
    .SYNOPSIS
        Stops with 70025 when Windows lists an app that Windows Installer doesn't know. Waiting would not help.
    .PARAMETER Criteria
        The arguments for Find-InstalledApp.
    .EXAMPLE
        Assert-AppUnlisted -Criteria $criteria
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Criteria)

    $left = @(Find-InstalledApp @Criteria)
    if ($left.Count -eq 0) { return }
    $message = "Windows lists $($left[0].Name), but Windows Installer doesn't know it for this account, so it was " +
    'not removed. It can be there for one user only'
    throw (Get-PackageError -ExitCode 70025 -Message $message)
}

function Get-AppCommand {
    <#
    .SYNOPSIS
        Returns the command that removes an app silently. Stops with 70026 when none is known.
    .PARAMETER App
        The app that was found.
    .PARAMETER Step
        The step from Package.json.
    .PARAMETER Run
        The details of this run.
    .PARAMETER SilentArguments
        Arguments the packager entered.
    .EXAMPLE
        Get-AppCommand -App $app -Step $step -Run $run
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][object]$App,
        [Parameter(Mandatory)][object]$Step,
        [Parameter(Mandatory)][hashtable]$Run,
        [AllowNull()][AllowEmptyString()][string]$SilentArguments
    )

    $logPath = ''
    if ($App.IsMsi) { $logPath = Get-InstallerLogPath -Step $Step -Run $Run }
    $command = Get-UninstallCommand -App $App -LogPath $logPath -SilentArguments $SilentArguments
    if ($null -eq $command) {
        $message = "No silent uninstall is known for $($App.Name), so nothing was removed. "
        $message += "The command it registered is: $($App.UninstallString)"
        throw (Get-PackageError -ExitCode 70026 -Message $message)
    }
    Write-PackageLog -Message "Uninstall method for $($App.Name): $($command.Method)"
    return $command
}

function Wait-AppRemoval {
    <#
    .SYNOPSIS
        Waits until a search finds nothing any more. Stops with 70025 when an app stays.
    .DESCRIPTION
        Some uninstallers start a copy of themselves and return before the work is done.
    .PARAMETER Criteria
        The arguments for Find-InstalledApp.
    .PARAMETER NeedsRestart
        The uninstaller asked for a restart, so an app that is still listed is no error.
    .EXAMPLE
        Wait-AppRemoval -Criteria $criteria -NeedsRestart $false
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Criteria, [Parameter(Mandatory)][bool]$NeedsRestart)

    $deadline = (Get-Date).AddSeconds($script:RemovalWaitSeconds)
    $left = @(Find-InstalledApp @Criteria)
    while ($left.Count -and -not $NeedsRestart -and (Get-Date) -lt $deadline) {
        Start-Sleep -Seconds 1
        $left = @(Find-InstalledApp @Criteria)
    }
    if ($left.Count -eq 0) { return }
    if ($NeedsRestart) {
        Write-PackageLog -Level Warning -Message 'The app is still listed. A restart is needed to finish.'
        return
    }
    $message = "The uninstaller reported success, but Windows still lists $($left[0].Name)"
    throw (Get-PackageError -ExitCode 70025 -Message $message)
}

function Invoke-OldVersionStep {
    <#
    .SYNOPSIS
        Removes earlier versions of an app, only those with a known silent uninstall. Returns 0 or a restart code.
    .PARAMETER Step
        The step from Package.json.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Invoke-OldVersionStep -Step $step -Run $run
    #>
    [CmdletBinding()]
    [OutputType([int])]
    param([Parameter(Mandatory)][object]$Step, [Parameter(Mandatory)][hashtable]$Run)

    $criteria = @{
        NamePattern = $Step.namePattern; BelowVersion = $Step.belowVersion
        Publisher = Get-SettingValue -Setting $Step -Name 'publisher'
    }
    if (Test-UserStep -Step $Step) { $criteria += @{ UserSid = $Run.UserSid; OnlyUser = $true } }
    $finalCode = 0
    $apps = @(Find-InstalledApp @criteria)
    if ($apps.Count -eq 0) { Write-PackageLog -Message "No version below $($Step.belowVersion) is installed" }
    foreach ($app in $apps) {
        Write-PackageLog -Message "Old version found: $($app.Name), version $($app.Version)"
        $command = Get-AppCommand -App $app -Step $Step -Run $Run
        $exitCode = Invoke-StepProgram -Step $Step -Run $Run -Command $command
        $code = Get-StepCode -Step $Step -Run $Run -ExitCode $exitCode -IsMsi:($command.Method -eq 'MSI')
        if ($code) { $finalCode = $code }
    }
    if ($Run.Execute -and $apps.Count) { Wait-AppRemoval -Criteria $criteria -NeedsRestart ($finalCode -ne 0) }
    return $finalCode
}

function Invoke-RemoveAppStep {
    <#
    .SYNOPSIS
        Removes another app that the main one installed and left behind. Returns 0 or a restart code.
    .DESCRIPTION
        Only takes an app that Windows Installer manages, so no command runs that nobody knows. What is there for one
        user only is removed as that user: now when they are signed in, and else when they sign in next.
    .PARAMETER Step
        The step from Package.json.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Invoke-RemoveAppStep -Step $step -Run $run
    #>
    [CmdletBinding()]
    [OutputType([int])]
    param([Parameter(Mandatory)][object]$Step, [Parameter(Mandatory)][hashtable]$Run)

    $publisher = Get-SettingValue -Setting $Step -Name 'publisher'
    $userApps = @(Get-UserApp -NamePattern $Step.namePattern -Publisher $publisher)
    # Windows can list those for the whole PC too, but SYSTEM can't remove them.
    $userKeys = @($userApps | ForEach-Object { $_.KeyName } | Sort-Object -Unique)
    $apps = @(Find-InstalledApp -NamePattern $Step.namePattern -Publisher $publisher -ExceptKeyName $userKeys)
    if ($apps.Count -eq 0 -and $userApps.Count -eq 0) {
        Write-PackageLog -Message "Nothing named like $($Step.namePattern) was left behind"
        return 0
    }
    $unknown = @($apps | Where-Object { -not $_.IsMsi })
    if ($unknown.Count) {
        $message = "Windows Installer doesn't manage $($unknown[0].Name), so it was not removed"
        throw (Get-PackageError -ExitCode 70026 -Message $message)
    }
    $code = 0
    if ($apps.Count) {
        $search = [PSCustomObject]@{ namePattern = $Step.namePattern; publisher = $publisher }
        $code = Invoke-SearchUninstall -Step $Step -Run $Run -Search $search -ExceptKeyName $userKeys
    }
    if ($userApps.Count) {
        $userCode = Invoke-UserAppRemoval -Step $Step -Run $Run -App $userApps
        if ($userCode) { $code = $userCode }
    }
    return $code
}

function Add-LaterRemoval {
    <#
    .SYNOPSIS
        Lets Windows remove apps of users who aren't signed in now, at their next sign-in.
    .PARAMETER Run
        The details of this run.
    .PARAMETER App
        The apps, from Get-UserApp.
    .EXAMPLE
        Add-LaterRemoval -Run $run -App $apps
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run, [AllowEmptyCollection()][object[]]$App)

    # One command does it for all users of the same version.
    foreach ($group in @($App | Group-Object -Property KeyName)) {
        $first = $group.Group[0]
        $text = "$($first.Name), version $($first.Version). Users who have it and aren't signed in: $($group.Count)"
        if (-not $Run.Execute) {
            Write-PackageLog -Message "Would be removed at the next sign-in: $text"
            continue
        }
        Register-UserAppRemoval -PackageId $Run.Setting.packageId -App $first
        Write-PackageLog -Message "Is removed at the next sign-in, and Windows can list it until then: $text"
    }
}

function Invoke-UserAppRemoval {
    <#
    .SYNOPSIS
        Removes apps that are there for one user only, as that user. Returns 0 or a restart code.
    .PARAMETER Step
        The step from Package.json.
    .PARAMETER Run
        The details of this run.
    .PARAMETER App
        The apps, from Get-UserApp.
    .EXAMPLE
        Invoke-UserAppRemoval -Step $step -Run $run -App $apps
    #>
    [CmdletBinding()]
    [OutputType([int])]
    param(
        [Parameter(Mandatory)][object]$Step,
        [Parameter(Mandatory)][hashtable]$Run,
        [Parameter(Mandatory)][object[]]$App
    )

    $user = Get-SignedInUser
    $sid = ''
    if ($user) { $sid = $user.Sid }
    # These come first, so a removal that fails now doesn't stop them.
    Add-LaterRemoval -Run $Run -App @($App | Where-Object { $_.Sid -ne $sid })

    # Only these programs run as the user. The steps after this one are still SYSTEM's.
    $userRun = $Run.Clone()
    $userRun.User = $user
    $userRun.UserSid = $sid
    $userStep = $Step | Select-Object -Property *
    $userStep | Add-Member -NotePropertyName 'runAs' -NotePropertyValue 'User' -Force
    $finalCode = 0
    foreach ($item in @($App | Where-Object { $_.Sid -eq $sid })) {
        Write-PackageLog -Message "Only there for the signed-in user: $($item.Name), version $($item.Version)"
        $command = Get-AppCommand -App $item -Step $userStep -Run $userRun
        $exitCode = Invoke-StepProgram -Step $userStep -Run $userRun -Command $command
        $code = Get-StepCode -Step $userStep -Run $userRun -ExitCode $exitCode -IsMsi
        if ($code) { $finalCode = $code }
        if (-not $Run.Execute -or $code) { continue }
        $left = @(Get-UserApp -NamePattern $Step.namePattern |
                Where-Object { $_.Sid -eq $sid -and $_.KeyName -eq $item.KeyName })
        if ($left.Count) {
            throw (Get-PackageError -ExitCode 70025 -Message "$($item.Name) is still there for the signed-in user")
        }
    }
    return $finalCode
}

function Invoke-CopyStep {
    <#
    .SYNOPSIS
        Copies a program that has no installer to its folder and lists it in Windows. Uninstall takes both away.
    .PARAMETER Step
        The step from Package.json.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Invoke-CopyStep -Step $step -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][object]$Step, [Parameter(Mandatory)][hashtable]$Run)

    $folder = Resolve-AppFolder -Path $Step.folder
    $isRemoval = $Run.Action -eq 'Uninstall'
    # A newer version with an installer was cut off, and then somebody went back to this one.
    if ($Run.Execute -and (Restore-CopiedApp -PackageId $Run.Setting.packageId)) {
        Write-PackageLog -Message 'Put back the program that a newer version had moved aside'
    }
    $earlier = Get-CopiedApp -PackageId $Run.Setting.packageId
    if ($isRemoval -and $null -eq $earlier) {
        Assert-NothingLeft -Step $Step -Run $Run -ExitCode 70025
        return
    }
    # Where it is now can differ from where this version of the package puts it.
    Assert-FolderClosed -Folder $folder, $(if ($earlier) { $earlier.Folder }) -Run $Run
    if ($isRemoval) {
        Remove-CopiedProgram -Folder $earlier.Folder -Run $Run
    } else {
        Add-CopiedProgram -Step $Step -Folder $folder -Run $Run
    }
}

function Assert-FolderClosed {
    <#
    .SYNOPSIS
        Stops with 70027 when a program runs from one of these folders. A dry run only says so.
    .PARAMETER Folder
        The folders. Empty ones don't count.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Assert-FolderClosed -Folder $folder -Run $run
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][AllowNull()][AllowEmptyString()][string[]]$Folder,
        [Parameter(Mandatory)][hashtable]$Run
    )

    $places = @($Folder | Where-Object { $_ } | Sort-Object -Unique)
    $open = @($places | ForEach-Object { Get-FolderProgram -Folder $_ }) -join ', '
    if (-not $open) { return }
    Stop-Unchanged -Run $Run -ExitCode 70027 -Reason "this is open: $open"
}

function Add-CopiedProgram {
    <#
    .SYNOPSIS
        Copies the program's files, lists it in Windows and updates the PATH.
    .PARAMETER Step
        The step from Package.json.
    .PARAMETER Folder
        Full path of the program's folder.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Add-CopiedProgram -Step $step -Folder $folder -Run $run
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][object]$Step,
        [Parameter(Mandatory)][string]$Folder,
        [Parameter(Mandatory)][hashtable]$Run
    )

    $packageId = $Run.Setting.packageId
    # A secret file is for the scripts in the package. It must not stay on the PC.
    $secrets = @(Get-SettingList -Setting $Run.Setting -Name 'removeAfterRun' | ForEach-Object { $_.file })
    $files = @($Run.Setting.files.PSObject.Properties | ForEach-Object { $_.Name } |
            Where-Object { $_ -like 'Files\*' -and $_ -notin $secrets } | ForEach-Object { $_.Substring(6) })
    $usesPath = (Get-SettingValue -Setting $Step -Name 'addToPath') -eq $true
    if (-not $Run.Execute) {
        Write-PackageLog -Message "Would copy $($files.Count) files to $Folder"
        if ($usesPath) { Write-PackageLog -Message "Would add $Folder to the PATH" }
        return
    }
    $earlier = Get-CopiedApp -PackageId $packageId
    $source = Join-Path -Path $Run.PackageFolder -ChildPath 'Files'
    Install-AppFolder -PackageId $packageId -Source $source -File $files -Folder $Folder
    Write-PackageLog -Message "Copied $($files.Count) files to $Folder"
    if ($earlier -and $earlier.Folder -and ($earlier.Folder -ne $Folder -or -not $usesPath)) {
        if (Update-MachinePath -Folder $earlier.Folder -Remove) {
            Write-PackageLog -Message "Took $($earlier.Folder) out of the PATH"
        }
    }
    if ($usesPath -and (Update-MachinePath -Folder $Folder)) {
        Write-PackageLog -Message "Added $Folder to the PATH, for windows that are opened from now on"
    }
    $entry = @{
        Name = $Step.name; Version = $Step.version; Program = Join-Path -Path $Folder -ChildPath $Step.file
        Publisher = Get-SettingValue -Setting $Step -Name 'publisher'
    }
    Register-CopiedApp -PackageId $packageId @entry
    Write-PackageLog -Message "Listed in Windows as $($Step.name), version $($Step.version)"
}

function Remove-CopiedProgram {
    <#
    .SYNOPSIS
        Removes the program's folder, its place in the PATH and its entry in Windows.
    .PARAMETER Folder
        Full path of the folder.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Remove-CopiedProgram -Folder $folder -Run $run
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)][AllowEmptyString()][string]$Folder, [Parameter(Mandatory)][hashtable]$Run)

    if (-not $Run.Execute) {
        Write-PackageLog -Message "Would remove $Folder with everything in it"
        return
    }
    if (-not $PSCmdlet.ShouldProcess($Folder, 'Remove')) { return }
    if ($Folder) {
        if (Update-MachinePath -Folder $Folder -Remove) { Write-PackageLog -Message "Took $Folder out of the PATH" }
        Remove-AppFolder -Folder $Folder
        Write-PackageLog -Message "Removed $Folder"
    }
    Unregister-CopiedApp -PackageId $Run.Setting.packageId
}

function Invoke-UserSettingStep {
    <#
    .SYNOPSIS
        Gives every user a value in their own part of the registry. Uninstall stops that for users who come later.
    .PARAMETER Step
        The step from Package.json.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Invoke-UserSettingStep -Step $step -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][object]$Step, [Parameter(Mandatory)][hashtable]$Run)

    $setting = @{ Key = $Step.key; ValueName = $Step.valueName; Value = $Step.value }
    if (-not $Run.Execute) {
        Write-PackageLog -Message "Would $($Run.Action.ToLowerInvariant()) for each user: $($Step.name)"
        return
    }
    if ($Run.Action -eq 'Uninstall') {
        $message = "Already gone: $($Step.name)"
        if (Unregister-UserSetting -PackageId $Run.Setting.packageId -Setting $setting) {
            $message = "Users who sign in later don't get this any more: $($Step.name)"
        }
        Write-PackageLog -Message $message
        return
    }
    Register-UserSetting -PackageId $Run.Setting.packageId -Name $Step.name -Setting $setting
    Write-PackageLog -Message "SYSTEM has this now, and each user when they sign in: $($Step.name)"
    $user = Get-SignedInUser
    if ($null -eq $user) { return }
    $command = Get-UserSettingCommand @setting
    $program = @{ FilePath = $command.FilePath; Arguments = $command.Arguments }
    $result = Invoke-TimedProcessAsUser -User $user @program -TimeoutSeconds 60
    if ($result.TimedOut -or $result.ExitCode -ne 0) {
        throw "The signed-in user could not get this now (exit code $($result.ExitCode)): $($Step.name)"
    }
    Write-PackageLog -Message "The signed-in user has it too: $($Step.name)"
}

function Invoke-UpdaterStep {
    <#
    .SYNOPSIS
        Turns off the app's own updater, or checks that Group Policy did. Uninstall takes back what the package set.
    .PARAMETER Step
        The step from Package.json.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Invoke-UpdaterStep -Step $step -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][object]$Step, [Parameter(Mandatory)][hashtable]$Run)

    $packageId = $Run.Setting.packageId
    $setsValue = $Step.mode -eq 'TurnOff' -and $Run.Execute
    foreach ($setting in $Step.values) {
        $text = "$($setting.name) = $($setting.value), to turn off the updater of $($Step.name)"
        if ($Run.Action -eq 'Uninstall') {
            if (-not $Run.Execute) {
                Write-PackageLog -Message "Would take back $text, if this package set it"
            } elseif (Reset-UpdaterValue -PackageId $packageId -Setting $setting) {
                Write-PackageLog -Message "Took back $text"
            } else {
                Write-PackageLog -Message "Not set by this package, so left alone: $text"
            }
            continue
        }
        $state = if ($setsValue) { Set-UpdaterValue -PackageId $packageId -Setting $setting } else {
            Get-UpdaterState -PackageId $packageId -Setting $setting
        }
        Write-UpdaterState -State $state -Text $text -Mode $Step.mode
    }
    if ($Run.Action -eq 'Uninstall' -or (Get-SettingValue -Setting $Step -Name 'onlyManaged') -ne $true) { return }
    if (-not (Test-ManagedPC)) {
        Write-PackageLog -Level Warning -Message ("$($Step.name) ignores this on a PC that is not in a domain and " +
            'not managed, so it still updates itself here')
    }
}

function Write-UpdaterState {
    <#
    .SYNOPSIS
        Writes in the log who decided about an updater.
    .PARAMETER State
        What Set-UpdaterValue or Get-UpdaterState returned.
    .PARAMETER Text
        The value, in words.
    .PARAMETER Mode
        TurnOff, or Check when Group Policy should do it.
    .EXAMPLE
        Write-UpdaterState -State 'Same' -Text 'Update = 0' -Mode 'Check'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$State,
        [Parameter(Mandatory)][string]$Text,
        [Parameter(Mandatory)][string]$Mode
    )

    switch ($State) {
        'Set' { Write-PackageLog -Message "Set and checked: $Text" }
        'Same' { Write-PackageLog -Message "Set already by somebody else, such as Group Policy, so it stays: $Text" }
        'Other' {
            Write-PackageLog -Level Warning -Message ('Somebody else, such as Group Policy, set another value, and ' +
                "that one stays. The app may still update itself. Wanted: $Text")
        }
        # Only when nothing is set now: a dry run, or a package that leaves it to Group Policy.
        'Own' { Write-PackageLog -Message "Set by an earlier run of this package: $Text" }
        'Missing' {
            if ($Mode -eq 'TurnOff') { Write-PackageLog -Message "Would set $Text"; return }
            Write-PackageLog -Level Warning -Message ('Group Policy has not set this yet, so the app may update ' +
                "itself: $Text")
        }
    }
}

function Set-ScriptVariable {
    <#
    .SYNOPSIS
        Tells the package's own scripts about this run, in environment variables of this process. Never throws.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Set-ScriptVariable -Run $run
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)][hashtable]$Run)

    if (-not $PSCmdlet.ShouldProcess('this process', 'Set the variables for scripts')) { return }
    $env:PACKAGING_ACTION = $Run.Action
    $env:PACKAGING_FILES = Join-Path -Path $Run.PackageFolder -ChildPath 'Files'
    $env:PACKAGING_VERSION = [string](Get-SettingValue -Setting $Run.Setting -Name 'version')
    # An empty value removes a variable, so a script sees nothing when nobody is signed in.
    $env:PACKAGING_USER = $env:PACKAGING_USER_SID = $env:PACKAGING_USER_FOLDER = ''
    try {
        $user = Get-RunUser -Run $Run
        if ($null -eq $user) { return }
        $folder = Resolve-UserPath -Path '%USERPROFILE%' -UserSid $user.Sid
        $env:PACKAGING_USER = $user.Name
        $env:PACKAGING_USER_SID = $user.Sid
        $env:PACKAGING_USER_FOLDER = $folder
    } catch {
        # Most scripts don't need the user, so they still run.
        Write-PackageLog -Level Warning -Message "The signed-in user is not known: $($_.Exception.Message)"
    }
}

function Invoke-ScriptStep {
    <#
    .SYNOPSIS
        Runs one of the package's own scripts. Returns 0 or a restart code, and throws for a failure.
    .PARAMETER Step
        The step from Package.json.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Invoke-ScriptStep -Step $step -Run $run
    #>
    [CmdletBinding()]
    [OutputType([int])]
    param([Parameter(Mandatory)][object]$Step, [Parameter(Mandatory)][hashtable]$Run)

    $scriptArguments = @{
        Path = Join-Path -Path $Run.PackageFolder -ChildPath "Scripts\$($Step.file)"
        Arguments = Get-SettingValue -Setting $Step -Name 'arguments'
        Hidden = Test-UserStep -Step $Step
    }
    # Windows doesn't pass these on to a script that runs as the signed-in user.
    if ($Run.Execute -and -not $scriptArguments.Hidden) { Set-ScriptVariable -Run $Run }
    $exitCode = Invoke-StepProgram -Step $Step -Run $Run -Command (Get-ScriptCommand @scriptArguments)
    return Get-StepCode -Step $Step -Run $Run -ExitCode $exitCode
}

function Invoke-FirewallStep {
    <#
    .SYNOPSIS
        Adds the package's firewall rules, or removes them on Uninstall.
    .PARAMETER Step
        The step from Package.json.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Invoke-FirewallStep -Step $step -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][object]$Step, [Parameter(Mandatory)][hashtable]$Run)

    $packageId = $Run.Setting.packageId
    $isRemoval = $Run.Action -eq 'Uninstall'
    foreach ($rule in @($Step.rules)) {
        $text = "firewall rule '$($rule.name)' ($($rule.direction), $($rule.action))"
        if (-not $isRemoval) {
            $replaces = (Get-SettingValue -Setting $Step -Name 'replaceOthers') -eq $true
            Add-StepRule -Rule $rule -Run $Run -Text $text -ReplaceOthers:$replaces
        } elseif (-not $Run.Execute) {
            Write-PackageLog -Message "Would remove $text"
        } elseif (Remove-PackageFirewallRule -PackageId $packageId -Name $rule.name) {
            Write-PackageLog -Message "Removed $text"
        } else {
            Write-PackageLog -Message "Already gone: $text"
        }
    }
}

function Get-RunUser {
    <#
    .SYNOPSIS
        Returns the signed-in user, or nothing. Windows is asked once in a run.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Get-RunUser -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run)

    if ($null -eq $Run.User) { $Run.User = Get-SignedInUser }
    return $Run.User
}

function Add-StepRule {
    <#
    .SYNOPSIS
        Adds one firewall rule. Fills in the package's version and the signed-in user's folder in its program.
    .PARAMETER Rule
        The rule from Package.json.
    .PARAMETER Run
        The details of this run.
    .PARAMETER Text
        What the log calls the rule.
    .PARAMETER ReplaceOthers
        Turns off the rules that others made for the same program. Complete-FirewallStep removes them later.
    .EXAMPLE
        Add-StepRule -Rule $rule -Run $run -Text "firewall rule 'Sample in'" -ReplaceOthers
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][object]$Rule,
        [Parameter(Mandatory)][hashtable]$Run,
        [Parameter(Mandatory)][string]$Text,
        [switch]$ReplaceOthers
    )

    $program = [string](Get-SettingValue -Setting $Rule -Name 'program')
    $sid = ''
    if ($program) {
        $program = $program.Replace('{version}', [string](Get-SettingValue -Setting $Run.Setting -Name 'version'))
        if ($program -match '%(LOCALAPPDATA|APPDATA|USERPROFILE)%') {
            $user = Get-RunUser -Run $Run
            if ($null -ne $user) { $sid = $user.Sid }
            $program = Resolve-UserPath -Path $program -UserSid $sid
        }
        $Rule = $Rule | Select-Object -Property *
        $Rule.program = $program
        $Text += " for $program"
    }
    if (-not $Run.Execute) {
        Write-PackageLog -Message "Would add $Text"
        return
    }
    $ruleArguments = @{ PackageId = $Run.Setting.packageId; Rule = $Rule; UserSid = $sid }
    $details = [PSCustomObject]@{ Name = $Rule.name; UserSid = $sid; Program = '' }
    if ($program) {
        $ownRule = @{ PackageId = $Run.Setting.packageId; Name = $Rule.name; UserSid = $sid }
        $details.Program = Get-PackageFirewallProgram @ownRule
    }
    if (Add-PackageFirewallRule @ruleArguments) {
        $Run.NewRules += $details
    } elseif ($details.Program -and $details.Program -ne $program) {
        $Run.MovedRules += $details
    }
    Write-PackageLog -Message "Added $Text"
    if (-not $ReplaceOthers -or -not $program) { return }
    $programArguments = @{ PackageId = $Run.Setting.packageId; Program = $program; Direction = $Rule.direction }
    # One by one, so after an error it is still known which ones are off.
    Suspend-ProgramFirewallRule @programArguments | ForEach-Object {
        $Run.PausedRules += $_
        Write-PackageLog -Message "Turned off another rule for the same program: $($_.Name) ($($_.Id))"
    }
}

function Complete-FirewallStep {
    <#
    .SYNOPSIS
        Removes the other rules for the same programs after an install that worked. Never throws.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Complete-FirewallStep -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run)

    foreach ($rule in $Run.PausedRules) {
        try {
            Remove-ProgramFirewallRule -Id $rule.Id
            Write-PackageLog -Message "Removed the other rule: $($rule.Name)"
        } catch {
            # It is turned off, so it can't get in the way.
            Write-PackageLog -Level Warning -Message "Still there, but off: $($rule.Name). $($_.Exception.Message)"
        }
    }
    $Run.PausedRules = @()
}

function Clear-LeftFirewallRule {
    <#
    .SYNOPSIS
        Removes the firewall rules of an earlier version that this version doesn't have. Never throws.
    .DESCRIPTION
        Otherwise a port stays open with no package left to close it. Runs after an install or uninstall that worked,
        because an older version that is still there needs its rules.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Clear-LeftFirewallRule -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run)

    if ($Run.Action -notin 'Install', 'Uninstall') { return }
    # Uninstall has removed its own rules by now. In a dry run they are in the log already.
    $steps = @(Get-RunStep -Run $Run | Where-Object { $_.kind -eq 'Firewall' })
    $names = @($steps | ForEach-Object { $_.rules } | ForEach-Object { $_.name })
    try {
        $left = @(Get-LeftFirewallRule -PackageId $Run.Setting.packageId -Keep $names)
    } catch {
        # Happens when Windows' firewall service is off, and then no rule does anything.
        $text = 'Not checked for firewall rules of an earlier version'
        Write-PackageLog -Level Warning -Message "${text}: $($_.Exception.Message)"
        return
    }
    foreach ($rule in $left) {
        $text = "firewall rule '$($rule.Name)' of an earlier version"
        if (-not $Run.Execute) {
            Write-PackageLog -Message "Would remove $text"
            continue
        }
        try {
            Remove-ProgramFirewallRule -Id $rule.Id
            Write-PackageLog -Message "Removed $text"
        } catch {
            Add-RunFailure -Run $Run -Name "Remove $text" -ExitCode 70020 -Message $_.Exception.Message
        }
    }
}

function Find-RunLeftover {
    <#
    .SYNOPSIS
        Keeps in the run what an earlier version gave the PC and this version doesn't have. Never throws.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Find-RunLeftover -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run)

    if ($Run.Action -notin 'Install', 'Uninstall') { return }
    try {
        $Run.Leftovers = @(Get-Leftover -PackageId $Run.Setting.packageId -Step $Run.Setting.steps |
                Where-Object { $_.Kind -ne 'UserAppRemoval' -or $Run.Action -eq 'Install' })
    } catch {
        # An app that can't be installed is worse than an old shortcut that stays.
        $text = 'Not checked for what an earlier version left behind'
        Write-PackageLog -Level Warning -Message "${text}: $($_.Exception.Message)"
    }
}

function Import-LeftoverModule {
    <#
    .SYNOPSIS
        Loads the module that removes a leftover. Returns false when this package doesn't have it.
    .DESCRIPTION
        The builder adds the modules that the package's earlier versions had. It can't when it doesn't have those.
    .PARAMETER Run
        The details of this run.
    .PARAMETER Leftover
        What an earlier version left behind.
    .EXAMPLE
        Import-LeftoverModule -Run $run -Leftover $item
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param([Parameter(Mandatory)][hashtable]$Run, [Parameter(Mandatory)][object]$Leftover)

    $path = Join-Path -Path $Run.PackageFolder -ChildPath "Modules\$($Leftover.Module).psm1"
    if (Test-Path -LiteralPath $path) {
        Import-PackagingModule -PackageFolder $Run.PackageFolder -Name $Leftover.Module
        return $true
    }
    $message = "An earlier version left this behind: $($Leftover.Kind) $($Leftover.Name). This package can't remove " +
    "it, because it was built without $($Leftover.Module). The earlier version's uninstall can"
    Write-PackageLog -Level Warning -Message $message
    return $false
}

function Clear-LeftProgram {
    <#
    .SYNOPSIS
        Takes away the program that an earlier version copied to the PC, when this version has an installer instead.
    .DESCRIPTION
        Runs before anything else, because the installer may use the same folder, and because detection could take the
        old program for the new one. Before an install it is only moved aside, so Complete-LeftProgram can put it back.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Clear-LeftProgram -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run)

    foreach ($item in @($Run.Leftovers | Where-Object { $_.Kind -eq 'Program' })) {
        if (-not (Import-LeftoverModule -Run $Run -Leftover $item)) { continue }
        Assert-FolderClosed -Folder $item.Name -Run $Run
        Write-PackageLog -Message "An earlier version of this package copied the program to $($item.Name)"
        $packageId = $Run.Setting.packageId
        if ($Run.Action -eq 'Uninstall') {
            # Set aside by an install that was cut off.
            if ($Run.Execute -and (Remove-SuspendedApp -PackageId $packageId)) {
                Write-PackageLog -Message 'Removed the copy that was moved aside'
            }
            if (Get-CopiedApp -PackageId $packageId) { Remove-CopiedProgram -Folder $item.Name -Run $Run }
        } elseif ($Run.Execute) {
            Suspend-CopiedApp -PackageId $packageId
            $Run.HasProgramAside = $true
            Write-PackageLog -Message "Moved it aside until the installer has worked: $($item.Name)"
        } else {
            Write-PackageLog -Message "Would move $($item.Name) aside, and remove it once the installer has worked"
        }
    }
}

function Complete-LeftProgram {
    <#
    .SYNOPSIS
        Removes the program that Clear-LeftProgram moved aside, or puts it back after a failed install. Never throws.
    .PARAMETER Run
        The details of this run.
    .PARAMETER Failed
        The installer didn't work.
    .EXAMPLE
        Complete-LeftProgram -Run $run -Failed
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run, [switch]$Failed)

    if (-not $Run.HasProgramAside) { return }
    $name = 'Remove the program of an earlier version'
    if ($Failed) { $name = 'Put back the program of an earlier version' }
    try {
        if ($Failed) {
            $null = Restore-CopiedApp -PackageId $Run.Setting.packageId
            Write-PackageLog -Message 'The program of the earlier version is back in its place'
        } else {
            $null = Remove-SuspendedApp -PackageId $Run.Setting.packageId
            Write-PackageLog -Message 'Removed the program of the earlier version'
        }
        $Run.HasProgramAside = $false
    } catch {
        Add-RunFailure -Run $Run -Name $name -ExitCode 70021 -Message $_.Exception.Message
    }
}

function Clear-Leftover {
    <#
    .SYNOPSIS
        Removes the shortcuts and values of an earlier version that this version doesn't have. Never throws.
    .DESCRIPTION
        Runs after an install or uninstall that worked, because an older version that is still there needs them.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Clear-Leftover -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run)

    foreach ($item in @($Run.Leftovers | Where-Object { $_.Kind -ne 'Program' })) {
        $text = "$($item.Kind) '$($item.Name)' of an earlier version"
        try {
            if (-not (Import-LeftoverModule -Run $Run -Leftover $item)) { continue }
            if ($Run.Execute) {
                Remove-Leftover -Run $Run -Leftover $item -Text $text
            } else {
                Write-PackageLog -Message "Would remove $text"
            }
        } catch {
            Add-RunFailure -Run $Run -Name "Remove $text" -ExitCode 70021 -Message $_.Exception.Message
        }
    }
}

function Remove-Leftover {
    <#
    .SYNOPSIS
        Removes one shortcut or value of an earlier version.
    .PARAMETER Run
        The details of this run.
    .PARAMETER Leftover
        What an earlier version left behind.
    .PARAMETER Text
        The same in words, for the log.
    .EXAMPLE
        Remove-Leftover -Run $run -Leftover $item -Text "Shortcut 'Sample' of an earlier version"
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Mandatory)][hashtable]$Run,
        [Parameter(Mandatory)][object]$Leftover,
        [Parameter(Mandatory)][string]$Text
    )

    if (-not $PSCmdlet.ShouldProcess($Text, 'Remove')) { return }
    $packageId = $Run.Setting.packageId
    $message = "Removed $Text"
    switch ($Leftover.Kind) {
        'Shortcut' {
            # The new version's installer may have put its own shortcut in the same place.
            if (Test-ShortcutRecord -PackageId $packageId -Name $Leftover.Name) {
                $null = Remove-DesktopShortcut -Name $Leftover.Name
            } else {
                $message = "Left alone, because it is gone or not the package's own any more: $Text"
            }
            Remove-ShortcutRecord -PackageId $packageId -Name $Leftover.Name
        }
        'UserShortcut' {
            if (Unregister-UserShortcut -PackageId $packageId) { Update-UserDesktop -Run $Run -IsRemoval }
        }
        'UserSetting' {
            $setting = @{ Key = $Leftover.Key; ValueName = $Leftover.ValueName }
            $null = Unregister-UserSetting -PackageId $packageId -Setting $setting
            $message = "Users who sign in later don't get this any more: $Text"
        }
        'UserAppRemoval' {
            Unregister-UserAppRemoval -PackageId $packageId
            $message = "Users who sign in later keep this, because the app is back: $($Leftover.Name)"
        }
        'Updater' {
            $setting = @{ key = $Leftover.Key; name = $Leftover.ValueName }
            if (-not (Reset-UpdaterValue -PackageId $packageId -Setting $setting)) {
                $message = "Left alone, because somebody changed it: $Text"
            }
        }
    }
    Write-PackageLog -Message $message
}

function Undo-FirewallStep {
    <#
    .SYNOPSIS
        Takes away the firewall rules that this run added before an install that failed, and turns on again what it
        turned off. Never throws.
    .DESCRIPTION
        A rule that was there before the run stays, because an older version of the app may still need it.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Undo-FirewallStep -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run)

    foreach ($rule in $Run.NewRules) {
        $name = $rule.Name
        try {
            $null = Remove-PackageFirewallRule -PackageId $Run.Setting.packageId -Name $name -UserSid $rule.UserSid
            Write-PackageLog -Message "Removed firewall rule '$name' again, because the install failed"
        } catch {
            $failure = @{ Name = "Remove firewall rule $name"; ExitCode = 70020; Message = $_.Exception.Message }
            Add-RunFailure -Run $Run @failure
        }
    }
    foreach ($rule in $Run.MovedRules) {
        try {
            $ownRule = @{ PackageId = $Run.Setting.packageId; Name = $rule.Name; UserSid = $rule.UserSid }
            Set-PackageFirewallProgram @ownRule -Program $rule.Program
            Write-PackageLog -Message "Firewall rule '$($rule.Name)' is for $($rule.Program) again"
        } catch {
            $failure = @{ Name = "Point back $($rule.Name)"; ExitCode = 70020; Message = $_.Exception.Message }
            Add-RunFailure -Run $Run @failure
        }
    }
    foreach ($rule in $Run.PausedRules) {
        try {
            Resume-ProgramFirewallRule -Id $rule.Id
            Write-PackageLog -Message "Turned on again: $($rule.Name)"
        } catch {
            $failure = @{ Name = "Turn on $($rule.Name)"; ExitCode = 70020; Message = $_.Exception.Message }
            Add-RunFailure -Run $Run @failure
        }
    }
    $Run.NewRules = @()
    $Run.MovedRules = @()
    $Run.PausedRules = @()
}

function Invoke-ShortcutStep {
    <#
    .SYNOPSIS
        Creates a desktop shortcut. Removes it on Uninstall, or when the step says so.
    .PARAMETER Step
        The step from Package.json.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Invoke-ShortcutStep -Step $step -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][object]$Step, [Parameter(Mandatory)][hashtable]$Run)

    $isRemoval = $Run.Action -eq 'Uninstall' -or (Get-SettingValue -Setting $Step -Name 'remove') -eq $true
    $isForEachUser = (Get-SettingValue -Setting $Step -Name 'desktop') -eq 'EachUser'
    $place = 'the public desktop'
    if ($isForEachUser) { $place = "each user's own desktop" }
    if (-not $Run.Execute) {
        $verb = 'create'
        if ($isRemoval) { $verb = 'remove' }
        Write-PackageLog -Message "Would $verb the desktop shortcut '$($Step.name)' on $place"
    } elseif (-not $isRemoval) {
        Add-StepShortcut -Step $Step -Run $Run -IsForEachUser $isForEachUser
    } else {
        if ($isForEachUser) {
            $isRemoved = Unregister-UserShortcut -PackageId $Run.Setting.packageId
            if ($isRemoved) { Update-UserDesktop -Run $Run -IsRemoval }
        } else {
            $isRemoved = Remove-DesktopShortcut -Name $Step.name
            Remove-ShortcutRecord -PackageId $Run.Setting.packageId -Name $Step.name
        }
        $message = "Already gone: the desktop shortcut '$($Step.name)'"
        if ($isRemoved) { $message = "Removed the desktop shortcut '$($Step.name)' from $place" }
        Write-PackageLog -Message $message
    }
}

function Get-ShortcutProgram {
    <#
    .SYNOPSIS
        Returns the program that a shortcut step opens. Finds it on the PC when the step only has the app's name.
    .PARAMETER Step
        The step from Package.json.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Get-ShortcutProgram -Step $step -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][object]$Step, [Parameter(Mandatory)][hashtable]$Run)

    $target = Get-SettingValue -Setting $Step -Name 'target'
    if ($target) {
        $target = [System.Environment]::ExpandEnvironmentVariables($target)
        $opens = "$target $(Get-SettingValue -Setting $Step -Name 'arguments')".Trim()
        return [PSCustomObject]@{ Path = ''; Target = $target; Opens = $opens }
    }
    $pattern = '^{0}( |$)' -f [regex]::Escape($Step.appName)
    $icons = @(Find-InstalledApp -NamePattern $pattern | ForEach-Object { $_.DisplayIcon })
    $program = Find-AppProgram -AppName $Step.appName -Since $Run.StartTime -Icon $icons
    Write-PackageLog -Message "Found the program for the shortcut: $($program.Opens)"
    return $program
}

function Add-StepShortcut {
    <#
    .SYNOPSIS
        Creates the shortcut of a step, on the public desktop or for each user.
    .PARAMETER Step
        The step from Package.json.
    .PARAMETER Run
        The details of this run.
    .PARAMETER IsForEachUser
        Each user gets their own shortcut.
    .EXAMPLE
        Add-StepShortcut -Step $step -Run $run -IsForEachUser $true
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][object]$Step,
        [Parameter(Mandatory)][hashtable]$Run,
        [Parameter(Mandatory)][bool]$IsForEachUser
    )

    $program = Get-ShortcutProgram -Step $Step -Run $Run
    $details = @{
        Target = $program.Target; CopyFrom = $program.Path
        Arguments = Get-SettingValue -Setting $Step -Name 'arguments'
    }
    $keep = $Step.name
    if ($IsForEachUser) {
        $keep = ''
        Save-Shortcut -Path (Initialize-UserShortcut -PackageId $Run.Setting.packageId) @details
        Register-UserShortcut -PackageId $Run.Setting.packageId -Name $Step.name -Opens $program.Opens
        Write-PackageLog -Message "Each user gets the shortcut '$($Step.name)' when they sign in"
        Update-UserDesktop -Run $Run
    } else {
        $own = @{ PackageId = $Run.Setting.packageId; Name = $Step.name }
        # A second run finds the package's own shortcut. Another one in this place belongs to the installer.
        $isOwn = Test-ShortcutRecord @own
        $path = Add-DesktopShortcut -Name $Step.name @details
        if ($isOwn -or $program.Path -ne $path) { Save-ShortcutRecord @own } else { Remove-ShortcutRecord @own }
        Write-PackageLog -Message "Created the shortcut $path"
    }
    if ((Get-SettingValue -Setting $Step -Name 'removeInstallerShortcut') -eq $true) {
        foreach ($name in @(Remove-InstallerShortcut -Target $program.Target -Keep $keep)) {
            Write-PackageLog -Message "Removed the installer's own shortcut '$name' from the public desktop"
        }
    }
}

function Update-UserDesktop {
    <#
    .SYNOPSIS
        Updates the desktop of the user who is signed in now, so they don't have to sign in again.
    .PARAMETER Run
        The details of this run.
    .PARAMETER IsRemoval
        The shortcut goes away, so also remove what nobody needs any more.
    .EXAMPLE
        Update-UserDesktop -Run $run
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)][hashtable]$Run, [switch]$IsRemoval)

    if (-not $PSCmdlet.ShouldProcess('the signed-in user', 'Update the desktop')) { return }
    $packageId = $Run.Setting.packageId
    $user = Get-SignedInUser
    $sid = ''
    if ($null -eq $user) {
        Write-PackageLog -Message 'Nobody is signed in, so every desktop is updated at the next sign-in'
    } else {
        $command = Get-UserShortcutCommand -PackageId $packageId
        $program = @{ FilePath = $command.FilePath; Arguments = $command.Arguments }
        $result = Invoke-TimedProcessAsUser -User $user @program -TimeoutSeconds 60
        if ($result.TimedOut -or $result.ExitCode -notin 0, 10) {
            throw "The signed-in user's desktop could not be updated (exit code $($result.ExitCode))"
        }
        $sid = $user.Sid
        $message = "Updated the signed-in user's own desktop"
        if ($result.ExitCode -eq 10) {
            $message = "Left the signed-in user's own desktop alone: they got this shortcut before"
            if ($IsRemoval) { $message = "Nothing to remove from the signed-in user's own desktop" }
        }
        Write-PackageLog -Message $message
    }
    if ($IsRemoval -and -not (Clear-UserShortcut -PackageId $packageId -DoneSid $sid)) {
        Write-PackageLog -Message 'Other users lose the shortcut when they sign in'
    }
}

function Invoke-Step {
    <#
    .SYNOPSIS
        Runs one step of any kind and counts it. Throws when it fails.
    .PARAMETER Step
        The step from Package.json.
    .PARAMETER Run
        The details of this run. A restart code is kept in it.
    .EXAMPLE
        Invoke-Step -Step $step -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][object]$Step, [Parameter(Mandatory)][hashtable]$Run)

    $label = @('file', 'name', 'namePattern' | ForEach-Object { Get-SettingValue -Setting $Step -Name $_ })
    $Run.CurrentStep = "$($Step.kind) $($label | Select-Object -First 1)".Trim()
    $code = 0
    switch ($Step.kind) {
        'Msi' { $code = Invoke-MsiStep -Step $Step -Run $Run }
        'Exe' { $code = Invoke-ExeStep -Step $Step -Run $Run }
        'Copy' { Invoke-CopyStep -Step $Step -Run $Run }
        'Script' { $code = Invoke-ScriptStep -Step $Step -Run $Run }
        'RemoveApp' { $code = Invoke-RemoveAppStep -Step $Step -Run $Run }
        'RemoveOldVersions' { $code = Invoke-OldVersionStep -Step $Step -Run $Run }
        'Firewall' { Invoke-FirewallStep -Step $Step -Run $Run }
        'Shortcut' { Invoke-ShortcutStep -Step $Step -Run $Run }
        'UserSetting' { Invoke-UserSettingStep -Step $Step -Run $Run }
        'Updater' { Invoke-UpdaterStep -Step $Step -Run $Run }
    }
    # 1641 means a restart has already started, so it is never replaced by 3010.
    if ($code -and $Run.RestartCode -ne 1641) { $Run.RestartCode = $code }
    if ($Run.Execute) { $Run.Done++ }
    $Run.CurrentStep = ''
}

function Add-RunFailure {
    <#
    .SYNOPSIS
        Logs a failure and keeps it for the end of the run.
    .PARAMETER Run
        The details of this run.
    .PARAMETER Name
        What failed.
    .PARAMETER ExitCode
        The code for it.
    .PARAMETER Message
        What went wrong.
    .PARAMETER IsStep
        It was one of the steps in Package.json.
    .EXAMPLE
        Add-RunFailure -Run $run -Name 'Firewall' -ExitCode 70020 -Message 'Access denied' -IsStep
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][hashtable]$Run,
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][int]$ExitCode,
        [Parameter(Mandatory)][string]$Message,
        [switch]$IsStep
    )

    Write-PackageLog -Level Error -Message "Failed: ${Name}: $Message"
    $Run.Failures += [PSCustomObject]@{ Name = $Name; ExitCode = $ExitCode; IsStep = [bool]$IsStep }
    $Run.CurrentStep = ''
}

function Invoke-SideStep {
    <#
    .SYNOPSIS
        Runs the Before or After steps. A failure is kept for the end and does not stop the run.
    .PARAMETER Run
        The details of this run.
    .PARAMETER When
        Before or After.
    .PARAMETER MainFailed
        The main step failed, so only the steps marked runIfMainFailed still run.
    .EXAMPLE
        Invoke-SideStep -Run $run -When After -MainFailed $false
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][hashtable]$Run,
        [Parameter(Mandatory)][ValidateSet('Before', 'After')][string]$When,
        [bool]$MainFailed = $false
    )

    foreach ($step in @(Get-RunStep -Run $Run -When $When)) {
        if ($MainFailed -and (Get-SettingValue -Setting $step -Name 'runIfMainFailed') -ne $true) { continue }
        try {
            Invoke-Step -Step $step -Run $Run
        } catch {
            $code = 70021
            if ($step.kind -eq 'Firewall') { $code = 70020 }
            $failure = @{ Name = $Run.CurrentStep; ExitCode = $code; Message = $_.Exception.Message }
            Add-RunFailure -Run $Run -IsStep @failure
        }
    }
}

function Invoke-MainStep {
    <#
    .SYNOPSIS
        Runs the main steps in order, then checks with detection. Throws at the first failure.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Invoke-MainStep -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run)

    $steps = @(Get-RunStep -Run $Run -When Main)
    if (-not $Run.Execute) {
        foreach ($step in $steps) { Invoke-Step -Step $step -Run $Run }
        return
    }
    $open = @(Get-OpenProgram)
    if ($Run.Action -eq 'Install') { $Run.AppsBefore = @(Get-ListedApp -Run $Run) }
    try {
        foreach ($step in $steps) { Invoke-Step -Step $step -Run $Run }
        Assert-AppState -Run $Run
    } finally {
        # Some installers close the app without asking, and then somebody may have lost work.
        $closed = @(Get-ClosedProgram -Before $open) -join ', '
        if ($closed) {
            Write-PackageLog -Level Warning -Message "These were open and closed during the $($Run.Action): $closed"
        }
    }
}

function Get-ListedApp {
    <#
    .SYNOPSIS
        Returns the name and version of every app that Windows lists for the PC or the signed-in user.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        $Run.AppsBefore = @(Get-ListedApp -Run $run)
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][hashtable]$Run)

    try {
        $apps = @(Find-InstalledApp -NamePattern '.' -UserSid $Run.UserSid)
        $apps | ForEach-Object { "$($_.Name) $($_.Version)".Trim() }
    } catch {
        # The list only helps to read the log, so the install goes on without it.
        Write-PackageLog -Level Warning -Message "Windows' list of apps could not be read: $($_.Exception.Message)"
    }
}

function Write-NewApp {
    <#
    .SYNOPSIS
        Writes in the log which apps Windows lists since the install began, for whoever has to correct the detection.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Write-NewApp -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run)

    $new = @(Get-ListedApp -Run $Run | Where-Object { $_ -notin $Run.AppsBefore } | Sort-Object -Unique)
    $message = "New in Windows' list of apps since the install began: nothing"
    if ($new.Count) {
        $names = ($new | ForEach-Object { "'$_'" }) -join ', '
        $message = "New in Windows' list of apps since the install began: $names. If one of them is this app, " +
        'the package looks for the wrong name'
    }
    Write-PackageLog -Level Warning -Message $message
}

function Assert-AppState {
    <#
    .SYNOPSIS
        Checks that the app is really there, or gone. Stops with 70025 when it is not.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Assert-AppState -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run)

    $Run.CurrentStep = 'Detection'
    $shouldBePresent = $Run.Action -ne 'Uninstall'
    $seconds = $script:DetectionWaitSeconds
    if (-not $shouldBePresent) { $seconds = $script:RemovalWaitSeconds }
    # There is no point in waiting for something that only a restart can finish.
    if ($Run.RestartCode) { $seconds = 0 }
    $waitArguments = @{
        Rule = @($Run.Setting.detection); ScriptFolder = Join-Path -Path $Run.PackageFolder -ChildPath 'Scripts'
        UserSid = $Run.UserSid; OnlyUser = $Run.OnlyUser
        Present = $shouldBePresent; TimeoutSeconds = $seconds
    }
    $state = Wait-AppState @waitArguments
    Write-PackageLog -Message "After: $(Get-StateText -State $state)"
    if ($state.Present -ne $shouldBePresent) {
        if (-not $Run.RestartCode) {
            if ($Run.Action -eq 'Install') { Write-NewApp -Run $Run }
            $message = "The $($Run.Action) step reported success, but $(Get-StateText -State $state)"
            throw (Get-PackageError -ExitCode 70025 -Message $message)
        }
        Write-PackageLog -Level Warning -Message 'Detection disagrees for now. A restart is still needed to finish.'
    }
    $Run.CurrentStep = ''
}

function Hide-SecretFile {
    <#
    .SYNOPSIS
        Takes the users' read access off the files marked removeAfterRun. Never throws.
    .DESCRIPTION
        The package can wait for an hour, or for the next try, and the files stay that long. A step that runs as the
        signed-in user may need to read them, so then they stay as they are.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Hide-SecretFile -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run)

    if (-not $Run.Execute) { return }
    $files = @(Get-SettingList -Setting $Run.Setting -Name 'removeAfterRun' | ForEach-Object { $_.file } |
            Where-Object { Test-Path -LiteralPath (Join-Path -Path $Run.PackageFolder -ChildPath $_) })
    if (-not $files.Count) { return }
    if (@(Get-RunStep -Run $Run | Where-Object { Test-UserStep -Step $_ }).Count) {
        $message = 'Users can read these files until they are removed, because a step runs as the signed-in user: '
        Write-PackageLog -Level Warning -Message ($message + ($files -join ', '))
        return
    }
    foreach ($file in $files) {
        try {
            Protect-SecretFile -Path (Join-Path -Path $Run.PackageFolder -ChildPath $file)
            Write-PackageLog -Message "From now on, only administrators can read this: $file"
        } catch {
            # The file goes away at the end, so this is no reason to leave the app out.
            $message = "Users may still be able to read $($file): $($_.Exception.Message)"
            Write-PackageLog -Level Warning -Message $message
        }
    }
}

function Remove-SecretFile {
    <#
    .SYNOPSIS
        Removes the files marked removeAfterRun and checks that they are gone. Never throws.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Remove-SecretFile -Run $run
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)][hashtable]$Run)

    foreach ($entry in @(Get-SettingList -Setting $Run.Setting -Name 'removeAfterRun')) {
        $path = Join-Path -Path $Run.PackageFolder -ChildPath $entry.file
        if (-not (Test-Path -LiteralPath $path)) { continue }
        if (-not $PSCmdlet.ShouldProcess($path, 'Remove')) { continue }
        $reason = 'it is still there'
        try {
            Invoke-FileAction -Action { Remove-Item -LiteralPath $path -Force -ErrorAction Stop }
        } catch {
            $reason = $_.Exception.Message
        }
        if (Test-Path -LiteralPath $path) {
            Add-RunFailure -Run $Run -Name "Remove $($entry.file)" -ExitCode 70021 -Message $reason
        } else {
            Write-PackageLog -Message "Removed from this PC as marked: $($entry.file)"
        }
    }
}

function Invoke-PackageAction {
    <#
    .SYNOPSIS
        Checks the package and the PC, then installs, uninstalls or repairs. Returns the exit code.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Invoke-PackageAction -Run $run
    #>
    [CmdletBinding()]
    [OutputType([int])]
    param([Parameter(Mandatory)][hashtable]$Run)

    if (@($Run.Setting.actions) -notcontains $Run.Action) {
        throw (Get-PackageError -ExitCode 70014 -Message "This package does not allow $($Run.Action)")
    }
    if (@(Get-RunStep -Run $Run -When Main).Count -eq 0) {
        throw (Get-PackageError -ExitCode 70001 -Message "Package.json has no main step for $($Run.Action)")
    }
    $Run.Total = @(Get-RunStep -Run $Run).Count
    Assert-RunTimeArgument -Run $Run
    if ($Run.Execute -and -not (Test-Administrator)) {
        throw (Get-PackageError -ExitCode 70005 -Message 'Administrator rights are needed')
    }

    $lock = Enter-PackageLock -PackageId $Run.Setting.packageId
    $triesAgain = $false
    try {
        Hide-SecretFile -Run $Run
        Invoke-EveryStep -Run $Run
    } catch {
        $triesAgain = (Get-ErrorCode -ErrorRecord $_) -in $script:TryAgainCodes
        throw
    } finally {
        # Also after a failure, so a secret does not stay on the PC. But the next try needs it.
        if ($Run.Execute -and -not $triesAgain) { Remove-SecretFile -Run $Run }
        $lock.ReleaseMutex()
        $lock.Dispose()
    }
    return Get-FinalCode -Run $Run
}

function Invoke-EveryStep {
    <#
    .SYNOPSIS
        Checks the files, then runs the before, main and after steps. Throws when the main step failed.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Invoke-EveryStep -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run)

    Write-PathLength -PackageFolder $Run.PackageFolder
    do {
        # Again after a wait: meanwhile somebody can have signed in, installed the app or changed the package.
        Assert-PackageFile -Run $Run
        Set-RunUser -Run $Run
        $state = Get-CurrentState -Run $Run
        Write-PackageLog -Message "Before: $(Get-StateText -State $state)"
        if (Test-InstallNeedless -Run $Run -State $state) {
            $Run.IsSkipped = $true
            return
        }
        Assert-PcReady -Run $Run
        Find-RunLeftover -Run $Run
    } while (Wait-RunReady -Run $Run)
    Clear-LeftProgram -Run $Run

    Invoke-SideStep -Run $Run -When Before
    $mainError = $null
    try {
        Invoke-MainStep -Run $Run
    } catch {
        $mainError = $_
        $failure = @{
            Name = $Run.CurrentStep; IsStep = $Run.CurrentStep -ne 'Detection'
            ExitCode = Get-ErrorCode -ErrorRecord $_; Message = Get-ErrorText -ErrorRecord $_
        }
        Add-RunFailure -Run $Run @failure
        $_.Exception.Data['IsLogged'] = $true
        Undo-FirewallStep -Run $Run
    }
    Complete-LeftProgram -Run $Run -Failed:($null -ne $mainError)
    Invoke-SideStep -Run $Run -When After -MainFailed ($null -ne $mainError)
    if ($mainError) { throw $mainError }
    Complete-FirewallStep -Run $Run
    Clear-LeftFirewallRule -Run $Run
    Clear-Leftover -Run $Run
}

function Test-InstallNeedless {
    <#
    .SYNOPSIS
        Says whether Install has nothing to do, because this version or a newer one is there already.
    .PARAMETER Run
        The details of this run.
    .PARAMETER State
        What detection found.
    .EXAMPLE
        Test-InstallNeedless -Run $run -State $state
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param([Parameter(Mandatory)][hashtable]$Run, [Parameter(Mandatory)][object]$State)

    $skipFrom = Get-SettingValue -Setting $Run.Setting -Name 'skipInstallFrom'
    if (-not $skipFrom -or $Run.Action -ne 'Install' -or -not $State.Present) { return $false }
    if (Test-MinimumVersion -Version $State.Version -Minimum $skipFrom) { return $true }
    if (-not $State.Version) {
        # An install too many is safer than an old version that stays.
        Write-PackageLog -Message 'Detection shows no version, so the install is not skipped'
    }
    return $false
}

function Assert-PcReady {
    <#
    .SYNOPSIS
        Stops with 70030 when the disk is too full and with 70031 when Windows needs a restart first.
    .DESCRIPTION
        Only for Install and Repair: an uninstall must still work on a full disk. A dry run only says so.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Assert-PcReady -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run)

    $checks = Get-SettingValue -Setting $Run.Setting -Name 'checks'
    if ($null -eq $checks -or $Run.Action -eq 'Uninstall') { return }

    $needed = Get-SettingValue -Setting $checks -Name 'freeSpaceMB'
    if ($needed) {
        # Installers unpack to the Windows drive, also when the app goes to another one.
        $roots = @("$env:SystemDrive\"; if ($Run.InstallPath) { [System.IO.Path]::GetPathRoot($Run.InstallPath) })
        foreach ($root in $roots | Sort-Object -Unique) {
            $free = Get-FreeSpace -Path $root
            if ($free -ge $needed) { continue }
            $message = "$root has $free MB free, and this package needs $needed MB"
            Stop-Unchanged -Run $Run -ExitCode 70030 -Reason $message
        }
    }

    $whenPending = Get-SettingValue -Setting $checks -Name 'pendingRestart'
    if (-not $whenPending) { return }
    $reason = @(Get-RestartReason) -join ', and '
    if (-not $reason) { return }
    $message = "Windows waits for a restart: $reason"
    if ($whenPending -eq 'Stop') {
        Stop-Unchanged -Run $Run -ExitCode 70031 -Reason $message
    } else {
        Write-PackageLog -Level Warning -Message $message
    }
}

function Stop-Unchanged {
    <#
    .SYNOPSIS
        Ends the run with a code before anything was changed. A dry run only says that it would.
    .PARAMETER Run
        The details of this run.
    .PARAMETER ExitCode
        The code.
    .PARAMETER Reason
        Why, in words.
    .EXAMPLE
        Stop-Unchanged -Run $run -ExitCode 70027 -Reason 'this is open: sample (1)'
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Mandatory)][hashtable]$Run,
        [Parameter(Mandatory)][int]$ExitCode,
        [Parameter(Mandatory)][string]$Reason
    )

    if ($Run.Execute -and $PSCmdlet.ShouldProcess('this run', "Stop with $ExitCode")) {
        throw (Get-PackageError -ExitCode $ExitCode -Message "Nothing was changed, because $Reason")
    }
    Write-PackageLog -Message "Would stop with $ExitCode, because $Reason"
}

function Get-OpenApp {
    <#
    .SYNOPSIS
        Returns what runs of the programs that must be closed first, such as "chrome (9)".
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Get-OpenApp -Run $run
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][hashtable]$Run)

    $open = @()
    $names = @(Get-SettingList -Setting $Run.Setting -Name 'refuseWhenOpen')
    if ($names.Count) { $open += @(Get-RunningProgram -Name $names) }
    $pattern = Get-SettingValue -Setting $Run.Setting -Name 'refuseWhenAppOpen'
    if ($pattern) {
        $list = @{}
        if ($Run.OnlyUser) { $list = @{ UserSid = $Run.UserSid; OnlyUser = $true } }
        $apps = @(Find-InstalledApp -NamePattern $pattern @list)
        $open += @(Get-AppFolder -App $apps | ForEach-Object { Get-FolderProgram -Folder $_ -OnlyDesktop })
    }
    $open | Sort-Object -Unique
}

function Get-CopyFolder {
    <#
    .SYNOPSIS
        Returns the folders of copied programs that this run replaces or removes.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Get-CopyFolder -Run $run
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][hashtable]$Run)

    $folders = @($Run.Leftovers | Where-Object { $_.Kind -eq 'Program' } | ForEach-Object { $_.Name })
    $step = @(Get-RunStep -Run $Run -When Main | Where-Object { $_.kind -eq 'Copy' })
    if ($step.Count) {
        $folders += Resolve-AppFolder -Path $step[0].folder
        $folders += @(Get-CopiedApp -PackageId $Run.Setting.packageId | ForEach-Object { $_.Folder })
    }
    $folders | Where-Object { $_ } | Sort-Object -Unique
}

function Get-BusyReason {
    <#
    .SYNOPSIS
        Returns why somebody should not be interrupted now, in words. Never names an app.
    .DESCRIPTION
        A check that does not work is not a reason to put off an install for ever, so it only leaves a warning.
    .PARAMETER Check
        Battery, Microphone or Presentation.
    .EXAMPLE
        Get-BusyReason -Check 'Battery'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Check)

    try {
        if ($Check -eq 'Battery') {
            if (Test-LowBattery) { return 'the battery is low and no charger is connected' }
            return
        }
        $user = Get-SignedInUser
        if ($null -eq $user) { return }
        if ($Check -eq 'Microphone' -and (Test-MicrophoneInUse -UserSid $user.Sid)) {
            return 'the microphone is in use'
        }
        if ($Check -eq 'Presentation' -and (Test-Presentation -User $user)) {
            return 'somebody presents or uses the full screen'
        }
    } catch {
        Write-PackageLog -Level Warning -Message "Could not check this: $Check. $($_.Exception.Message)"
    }
}

function Get-RunBlocker {
    <#
    .SYNOPSIS
        Returns what this run has to wait for now: a code, a reason in words, and whether it may go on all the same.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Get-RunBlocker -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run)

    $wait = Get-SettingValue -Setting $Run.Setting -Name 'wait'
    $canGoOn = (Get-SettingValue -Setting $wait -Name 'thenGoOn') -eq $true
    $open = @(Get-OpenApp -Run $Run) -join ', '
    if ($open) { [PSCustomObject]@{ Code = 70027; Reason = "this is open: $open"; CanGoOn = $canGoOn } }
    # Without a wait, the step itself stops: a script of the package can close the program before that.
    if (Get-SettingValue -Setting $wait -Name 'minutes') {
        $open = @(Get-CopyFolder -Run $Run | ForEach-Object { Get-FolderProgram -Folder $_ }) -join ', '
        # Windows does not let anybody replace a program that runs, so this can't go on.
        if ($open) { [PSCustomObject]@{ Code = 70027; Reason = "this is open: $open"; CanGoOn = $false } }
    }

    foreach ($check in @(Get-SettingList -Setting $wait -Name 'busy')) {
        $reason = Get-BusyReason -Check $check
        if (-not $reason) { continue }
        # A PC that switches off halfway is worse than an install that comes later.
        [PSCustomObject]@{ Code = 70029; Reason = $reason; CanGoOn = $canGoOn -and $check -ne 'Battery' }
    }
}

function Wait-RunReady {
    <#
    .SYNOPSIS
        Waits until the app is closed and nobody is busy. Returns whether time passed, so that the caller looks at the
        PC again.
    .DESCRIPTION
        Stops with 70027 or 70029 when something is still in the way after the time in the package. All reasons share
        that time. A dry run does not wait.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Wait-RunReady -Run $run
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param([Parameter(Mandatory)][hashtable]$Run)

    if ($Run.GoesOn) { return $false }
    $blockers = @(Get-RunBlocker -Run $Run)
    if (-not $blockers.Count) { return $false }
    $minutes = [int](Get-SettingValue -Setting (Get-SettingValue -Setting $Run.Setting -Name 'wait') -Name 'minutes')
    $reason = @($blockers.Reason) -join ', and '
    if (-not $Run.Execute) {
        if ($minutes) { Write-PackageLog -Message "Would wait up to $minutes minutes first" }
        Stop-Unchanged -Run $Run -ExitCode $blockers[0].Code -Reason $reason
        return $false
    }

    $now = Get-Date
    if ($null -eq $Run.WaitUntil) {
        $Run.WaitUntil = $now.AddMinutes($minutes)
        if ($minutes) { Write-PackageLog -Message "Waiting up to $minutes minutes, because $reason" }
    }
    while ($blockers.Count -and $now -lt $Run.WaitUntil) {
        $left = [math]::Ceiling(($Run.WaitUntil - $now).TotalSeconds)
        Start-Sleep -Seconds ([math]::Min($left, $script:WaitCheckSeconds))
        $blockers = @(Get-RunBlocker -Run $Run)
        $now = Get-Date
    }
    if (-not $blockers.Count) {
        Write-PackageLog -Message 'Nothing is in the way any more'
        return $true
    }

    $reason = @($blockers.Reason) -join ', and '
    $firm = @($blockers | Where-Object { -not $_.CanGoOn })
    if ($firm.Count) { Stop-Unchanged -Run $Run -ExitCode $firm[0].Code -Reason $reason }
    $Run.GoesOn = $true
    Write-PackageLog -Level Warning -Message "Goes on after $minutes minutes, although $reason"
    return $true
}

function Get-FinalCode {
    <#
    .SYNOPSIS
        Works out one exit code for a run whose main step worked.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Get-FinalCode -Run $run
    #>
    [CmdletBinding()]
    [OutputType([int])]
    param([Parameter(Mandatory)][hashtable]$Run)

    if (-not $Run.Execute) { return 70024 }
    # A needed restart must still happen, so it comes before a failed side step.
    if ($Run.RestartCode) { return $Run.RestartCode }
    $codes = @($Run.Failures | ForEach-Object { $_.ExitCode })
    if ($codes -contains 70020) { return 70020 }
    if ($codes.Count) { return 70021 }
    return 0
}

function Write-RunResult {
    <#
    .SYNOPSIS
        Writes the small result file for the log collector. A problem with it never changes how the run ends.
    .PARAMETER Run
        The details of this run.
    .PARAMETER ExitCode
        The code the wrapper returns.
    .EXAMPLE
        Write-RunResult -Run $run -ExitCode 0
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run, [Parameter(Mandatory)][int]$ExitCode)

    try {
        $failed = @($Run.Failures | ForEach-Object { $_.Name })
        if (-not $failed -and $Run.CurrentStep -and $ExitCode -notin 0, 1641, 3010) { $failed = @($Run.CurrentStep) }
        # Package.json may be what is damaged, and the version is optional.
        $version = if ($Run.Setting -and $Run.Setting.PSObject.Properties['version']) { $Run.Setting.version }
        $result = @{
            LogPath = $Run.LogPath; Package = $Run.Name; Version = [string]$version; Action = $Run.Action
            ExitCode = $ExitCode; FailedStep = $failed; Wrapper = $script:WrapperVersion
            Seconds = ((Get-Date) - $Run.StartTime).TotalSeconds
        }
        $null = Write-PackageResult @result
    } catch {
        Write-PackageLog -Level Warning -Message "The result file was not written: $($_.Exception.Message)"
    }
}

function Write-RunEnd {
    <#
    .SYNOPSIS
        Writes the last line of the log: result, code, duration and step counts.
    .PARAMETER Run
        The details of this run.
    .PARAMETER ExitCode
        The code the wrapper returns.
    .EXAMPLE
        Write-RunEnd -Run $run -ExitCode 0
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run, [Parameter(Mandatory)][int]$ExitCode)

    $result = 'Failed'
    $level = 'Error'
    if ($Run.IsSkipped -and $ExitCode -in 0, 70024) {
        $result = 'Already installed, nothing was changed'
        $level = 'Success'
    } elseif ($ExitCode -eq 70024) {
        $result = 'Dry run finished, nothing was changed'
        $level = 'Info'
    } elseif ($ExitCode -in 1641, 3010) {
        $result = 'Success, restart needed'
        $level = 'Success'
    } elseif ($ExitCode -in 70020, 70021) {
        $result = "$($Run.Action) worked, but something else failed"
    } elseif ($ExitCode -eq 0) {
        $result = 'Success'
        $level = 'Success'
    }

    $failedText = ''
    if ($Run.Failures.Count) {
        $failedText = " ($(@($Run.Failures | ForEach-Object { $_.Name }) -join ', '))"
        if ($level -ne 'Error') {
            $level = 'Warning'
            $result += ', but something failed'
        }
    }
    $failedSteps = @($Run.Failures | Where-Object { $_.IsStep }).Count
    $skipped = $Run.Total - $Run.Done - $failedSteps
    $seconds = [math]::Round(((Get-Date) - $Run.StartTime).TotalSeconds, 1)
    $message = "End: $result, exit code $ExitCode, $seconds seconds. "
    $message += "Steps done $($Run.Done), failed $($Run.Failures.Count)$failedText, skipped $skipped"
    Write-PackageLog -Level $level -Message $message
    if ($Run.Execute) { Write-RunResult -Run $Run -ExitCode $ExitCode }
    Close-PackageLog
}

function Get-DetectResult {
    <#
    .SYNOPSIS
        Returns 0 when the app is present and 1 when it is not. Writes no log file.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Get-DetectResult -Run $run
    #>
    [CmdletBinding()]
    [OutputType([int])]
    param([Parameter(Mandatory)][hashtable]$Run)

    # BMC may run detection on a schedule, so a log file per check would pile up on the PC.
    Set-RunUser -Run $Run
    $state = Get-CurrentState -Run $Run
    Write-PackageLog -Message "Detect: $(Get-StateText -State $state)"
    if ($state.Present) { return 0 }
    return 1
}

function Get-ErrorCode {
    <#
    .SYNOPSIS
        Returns the exit code that an error carries, or 70099 when it was not expected.
    .PARAMETER ErrorRecord
        The error that was caught.
    .EXAMPLE
        Get-ErrorCode -ErrorRecord $_
    #>
    [CmdletBinding()]
    [OutputType([int])]
    param([Parameter(Mandatory)][System.Management.Automation.ErrorRecord]$ErrorRecord)

    if ($ErrorRecord.Exception.Data.Contains('ExitCode')) { return $ErrorRecord.Exception.Data['ExitCode'] }
    return 70099
}

function Get-ErrorText {
    <#
    .SYNOPSIS
        Returns an error's message, with the place in the script when it was not expected.
    .PARAMETER ErrorRecord
        The error that was caught.
    .EXAMPLE
        Get-ErrorText -ErrorRecord $_
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][System.Management.Automation.ErrorRecord]$ErrorRecord)

    $message = $ErrorRecord.Exception.Message
    if ($ErrorRecord.Exception.Data.Contains('ExitCode')) { return $message }
    $place = Split-Path -Path "$($ErrorRecord.InvocationInfo.ScriptName)" -Leaf -ErrorAction SilentlyContinue
    return "Unexpected error: $message At $place line $($ErrorRecord.InvocationInfo.ScriptLineNumber)"
}

function Write-Failure {
    <#
    .SYNOPSIS
        Reports the error that ended the run, in the log where that is possible.
    .PARAMETER ErrorRecord
        The error that was caught.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Write-Failure -ErrorRecord $_ -Run $run
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][System.Management.Automation.ErrorRecord]$ErrorRecord,
        [Parameter(Mandatory)][hashtable]$Run
    )

    if ($ErrorRecord.Exception.Data.Contains('IsLogged')) { return }
    $message = Get-ErrorText -ErrorRecord $ErrorRecord
    # The modules may be what is missing, and a bad Package.json fails before the log is open.
    $canLog = [bool](Get-Command -Name Write-PackageLog -ErrorAction SilentlyContinue)
    if ($canLog -and -not $Run.LogPath -and $Run.Action -in $script:ChangeActions) { Write-RunStart -Run $Run }
    if ($canLog) {
        Write-PackageLog -Level Error -Message $message
    } else {
        Write-Warning $message
    }
}

function Write-RunStart {
    <#
    .SYNOPSIS
        Opens the log and writes its first line.
    .PARAMETER Run
        The details of this run.
    .EXAMPLE
        Write-RunStart -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run)

    $folder = Join-Path -Path $Run.LogRoot -ChildPath $Run.Name
    $name = "$($Run.Name)-HL-$($Run.Action)"
    $Run.LogPath = Open-PackageLog -Folder $folder -Name $name -Protected:(Test-Administrator)
    $account = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
    $message = "Start: Invoke-Package.ps1 $script:WrapperVersion, computer $env:COMPUTERNAME, account $account, "
    $message += "PowerShell $($PSVersionTable.PSVersion), Action=$($Run.Action), Execute=$($Run.Execute)"
    Write-PackageLog -Message $message
}

function Invoke-In64Bit {
    <#
    .SYNOPSIS
        Runs this script again in 64-bit PowerShell and returns its code.
    .DESCRIPTION
        BMC and Intune can start 32-bit PowerShell, which sees the wrong Program Files folder.
    .PARAMETER ArgumentList
        The arguments for the script.
    .EXAMPLE
        Invoke-In64Bit -ArgumentList '-Action', 'Detect'
    #>
    [CmdletBinding()]
    [OutputType([int])]
    param([Parameter(Mandatory)][string[]]$ArgumentList)

    # Sysnative is the name 32-bit programs use for the real System32 folder.
    $powerShell = Join-Path -Path $env:SystemRoot -ChildPath 'Sysnative\WindowsPowerShell\v1.0\powershell.exe'
    $fixed = '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', $PSCommandPath
    try {
        & $powerShell @fixed @ArgumentList | Out-Host
        return $LASTEXITCODE
    } catch {
        Write-Warning "Could not start 64-bit PowerShell: $($_.Exception.Message)"
        return 70006
    }
}

function Invoke-PackageRun {
    <#
    .SYNOPSIS
        Runs the whole package and returns its exit code. Never throws.
    .PARAMETER PackageFolder
        The package folder.
    .PARAMETER Action
        Install, Uninstall, Repair or Detect.
    .PARAMETER Execute
        Makes the changes.
    .PARAMETER LogRoot
        Folder that holds one log folder per package.
    .PARAMETER InstallPath
        Folder to install the app in.
    .PARAMETER InstallerArguments
        Extra arguments for the main installer.
    .PARAMETER DesktopShortcut
        Also creates the shortcut that the package only adds on request.
    .PARAMETER UnknownArgument
        Arguments that nobody asked for.
    .EXAMPLE
        Invoke-PackageRun -PackageFolder 'D:\Package' -Action Install -LogRoot 'D:\Logs'
    #>
    [CmdletBinding()]
    [OutputType([int])]
    param(
        [Parameter(Mandatory)][string]$PackageFolder,
        [AllowEmptyString()][string]$Action,
        [switch]$Execute,
        [Parameter(Mandatory)][string]$LogRoot,
        [AllowEmptyString()][string]$InstallPath = '',
        [AllowEmptyString()][string]$InstallerArguments = '',
        [switch]$DesktopShortcut,
        [AllowNull()][string[]]$UnknownArgument
    )

    # Use our own spelling, so a log name never depends on how the command was typed.
    $knownAction = $script:ChangeActions + 'Detect' | Where-Object { $_ -eq $Action }
    if ($knownAction) { $Action = $knownAction }

    $run = @{
        PackageFolder = $PackageFolder; Action = $Action; Execute = [bool]$Execute; LogRoot = $LogRoot
        Name = Split-Path -Path $PackageFolder -Leaf; LogPath = ''; Setting = $null; StartTime = Get-Date
        InstallPath = $InstallPath.Trim().TrimEnd('\'); InstallerArguments = $InstallerArguments.Trim(); Property = @{}
        DesktopShortcut = [bool]$DesktopShortcut
        User = $null; UserSid = ''; OnlyUser = $false; CurrentStep = ''; RestartCode = 0; InstallerLogs = 0
        Total = 0; Done = 0; Failures = @(); IsSkipped = $false; NewRules = @(); MovedRules = @(); PausedRules = @()
        HasProgramAside = $false
        Leftovers = @(); AppsBefore = @(); WaitUntil = $null; GoesOn = $false
    }
    try {
        if ($UnknownArgument) {
            throw (Get-PackageError -ExitCode 70003 -Message "Unknown argument: $($UnknownArgument -join ' ')")
        }
        if (-not $knownAction) {
            $message = "Action must be Install, Uninstall, Repair or Detect, not '$Action'"
            throw (Get-PackageError -ExitCode 70003 -Message $message)
        }
        Import-PackagingModule -PackageFolder $PackageFolder -Name $script:ModuleNames
        $run.Setting = Read-PackageSetting -PackageFolder $PackageFolder
        $run.Name = $run.Setting.packageId
        if ($Action -ne 'Detect') { Write-RunStart -Run $run }
        Assert-PackageRight -Run $run
        if ($Action -eq 'Detect') { return Get-DetectResult -Run $run }

        Import-PackagingModule -PackageFolder $PackageFolder -Name (Get-NeededModule -Setting $run.Setting)
        $exitCode = Invoke-PackageAction -Run $run
    } catch {
        $exitCode = Get-ErrorCode -ErrorRecord $_
        Write-Failure -ErrorRecord $_ -Run $run
    }
    if ($run.LogPath) { Write-RunEnd -Run $run -ExitCode $exitCode }
    return $exitCode
}

# Run only when started as a script, not when the tests load the functions.
if ($MyInvocation.InvocationName -ne '.') {
    if ([System.Environment]::Is64BitOperatingSystem -and -not [System.Environment]::Is64BitProcess) {
        # A path that ends in a backslash would swallow the quote after it.
        $sameArguments = @('-LogRoot', ($LogRoot -replace '(?<=[^:])\\+$', ''))
        if ($Action) { $sameArguments += '-Action', $Action }
        if ($Execute) { $sameArguments += '-Execute' }
        if ($InstallPath) { $sameArguments += '-InstallPath', $InstallPath.TrimEnd('\') }
        if ($InstallerArguments) {
            # PowerShell does not escape quotes for another program. The spaces keep a dash or a backslash at either
            # end from being read as something else.
            $escaped = $InstallerArguments.Trim() -replace '(\\*)"', '$1$1\"'
            $sameArguments += '-InstallerArguments', " $escaped "
        }
        if ($DesktopShortcut) { $sameArguments += '-DesktopShortcut' }
        $sameArguments += @($UnknownArgument | Where-Object { $_ })
        exit (Invoke-In64Bit -ArgumentList $sameArguments)
    }
    $runArguments = @{
        PackageFolder = $PSScriptRoot; Action = $Action; Execute = $Execute
        LogRoot = $LogRoot; InstallPath = $InstallPath; InstallerArguments = $InstallerArguments
        DesktopShortcut = $DesktopShortcut; UnknownArgument = $UnknownArgument
    }
    exit (Invoke-PackageRun @runArguments)
}
