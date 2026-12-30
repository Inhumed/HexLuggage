#Requires -Version 5.1
<#
.SYNOPSIS
    Installs, uninstalls, repairs or detects the app in this package folder, as described in Package.json.

.DESCRIPTION
    This file is the same in every package. It shows what it would do and changes nothing unless -Execute is given.
    It returns one exit code; the package README lists what each one means.

    Files marked removeAfterRun are removed from the package folder at the end of every run with -Execute that got
    past the checks of the command, the administrator rights and the lock, whether it worked or failed.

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
    [Parameter(ValueFromRemainingArguments)][string[]]$UnknownArgument
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:WrapperVersion = '0.2.0'
# These are in every package. The others are loaded when a step in Package.json needs them.
$script:ModuleNames = 'Packaging.Logging', 'Packaging.Settings', 'Packaging.Process', 'Packaging.Detection'
$script:ChangeActions = 'Install', 'Uninstall', 'Repair'
$script:DetectionWaitSeconds = 30
# Some uninstallers return at once and keep working for a while.
$script:RemovalWaitSeconds = 300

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

    $scripts = Join-Path -Path $Run.PackageFolder -ChildPath 'Scripts'
    return Get-AppState -Rule @($Run.Setting.detection) -ScriptFolder $scripts -UserSid $Run.UserSid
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

    return $Run.Setting.steps | Where-Object { $_.actions -contains $Run.Action -and $_.when -in $When }
}

function Assert-RunTimeArgument {
    <#
    .SYNOPSIS
        Stops with 70003 when -InstallPath or -InstallerArguments can't be used here.
    .PARAMETER Run
        The details of this run. The checked MSI properties are added to it.
    .EXAMPLE
        Assert-RunTimeArgument -Run $run
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Run)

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
    .PARAMETER Run
        The details of this run. The user is added to it.
    .EXAMPLE
        Set-RunUser -Run $run
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)][hashtable]$Run)

    $userSteps = @(Get-RunStep -Run $Run | Where-Object { (Get-SettingValue -Setting $_ -Name 'runAs') -eq 'User' })
    $userRules = @($Run.Setting.detection | Where-Object { Test-UserRule -Rule $_ })
    if ($userSteps.Count -eq 0 -and $userRules.Count -eq 0) { return }

    if (-not $PSCmdlet.ShouldProcess('this run', 'Look up the signed-in user')) { return }
    $Run.User = Get-SignedInUser
    if ($null -eq $Run.User) {
        throw (Get-PackageError -ExitCode 70022 -Message 'This package needs a signed-in user, and nobody is signed in')
    }
    $Run.UserSid = $Run.User.Sid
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

    $asUser = (Get-SettingValue -Setting $Step -Name 'runAs') -eq 'User'
    $text = "$($Command.FilePath) $($Command.Arguments)"
    if ($asUser) { $text += ' (as the signed-in user)' }
    if (-not $Run.Execute) {
        Write-PackageLog -Message "Would run: $text"
        return 0
    }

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
    throw (Get-PackageError -ExitCode $ExitCode -Message "$($Run.CurrentStep) failed with code $ExitCode")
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
        Returns a new path for Windows Installer's own log, beside our log. Returns nothing for the signed-in user.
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

    # The signed-in user can't write in the log folder, and Windows Installer stops when it can't open its log.
    if ((Get-SettingValue -Setting $Step -Name 'runAs') -eq 'User') { return '' }
    $Run.InstallerLogs++
    $suffix = '-msi'
    if ($Run.InstallerLogs -gt 1) { $suffix = "-msi-$($Run.InstallerLogs)" }
    return $Run.LogPath -replace '\.log$', "$suffix.log"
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
            $path = [System.Environment]::ExpandEnvironmentVariables($Step.uninstall.path)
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
    $command = [PSCustomObject]@{ FilePath = $path; Arguments = $arguments.Trim() }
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
    .EXAMPLE
        Invoke-SearchUninstall -Step $step -Run $run -Search $step.uninstall
    #>
    [CmdletBinding()]
    [OutputType([int])]
    param(
        [Parameter(Mandatory)][object]$Step,
        [Parameter(Mandatory)][hashtable]$Run,
        [Parameter(Mandatory)][object]$Search
    )

    $criteria = @{
        NamePattern = $Search.namePattern
        Publisher = Get-SettingValue -Setting $Search -Name 'publisher'
        HighestVersion = Get-SettingValue -Setting $Search -Name 'highestVersion'
    }
    if ((Get-SettingValue -Setting $Step -Name 'runAs') -eq 'User') { $criteria.UserSid = $Run.UserSid }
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
    }
    if ($Run.Execute) { Wait-AppRemoval -Criteria $criteria -NeedsRestart ($finalCode -ne 0) }
    return $finalCode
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
        Hidden = (Get-SettingValue -Setting $Step -Name 'runAs') -eq 'User'
    }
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
    $verb = 'add'
    if ($isRemoval) { $verb = 'remove' }
    foreach ($rule in @($Step.rules)) {
        $text = "firewall rule '$($rule.name)' ($($rule.direction), $($rule.action))"
        if (-not $Run.Execute) {
            Write-PackageLog -Message "Would $verb $text"
        } elseif (-not $isRemoval) {
            Add-PackageFirewallRule -PackageId $packageId -Rule $rule
            Write-PackageLog -Message "Added $text"
        } elseif (Remove-PackageFirewallRule -PackageId $packageId -Name $rule.name) {
            Write-PackageLog -Message "Removed $text"
        } else {
            Write-PackageLog -Message "Already gone: $text"
        }
    }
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
    $verb = 'create'
    if ($isRemoval) { $verb = 'remove' }
    if (-not $Run.Execute) {
        Write-PackageLog -Message "Would $verb the desktop shortcut '$($Step.name)'"
    } elseif (-not $isRemoval) {
        $arguments = Get-SettingValue -Setting $Step -Name 'arguments'
        $path = Add-DesktopShortcut -Name $Step.name -Target $Step.target -Arguments $arguments
        Write-PackageLog -Message "Created the shortcut $path"
    } elseif (Remove-DesktopShortcut -Name $Step.name) {
        Write-PackageLog -Message "Removed the desktop shortcut '$($Step.name)'"
    } else {
        Write-PackageLog -Message "Already gone: the desktop shortcut '$($Step.name)'"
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
        'Script' { $code = Invoke-ScriptStep -Step $Step -Run $Run }
        'RemoveOldVersions' { $code = Invoke-OldVersionStep -Step $Step -Run $Run }
        'Firewall' { Invoke-FirewallStep -Step $Step -Run $Run }
        'Shortcut' { Invoke-ShortcutStep -Step $Step -Run $Run }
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

    foreach ($step in @(Get-RunStep -Run $Run -When Main)) { Invoke-Step -Step $step -Run $Run }
    if ($Run.Execute) { Assert-AppState -Run $Run }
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
        UserSid = $Run.UserSid; Present = $shouldBePresent; TimeoutSeconds = $seconds
    }
    $state = Wait-AppState @waitArguments
    Write-PackageLog -Message "After: $(Get-StateText -State $state)"
    if ($state.Present -ne $shouldBePresent) {
        if (-not $Run.RestartCode) {
            $message = "The $($Run.Action) step reported success, but $(Get-StateText -State $state)"
            throw (Get-PackageError -ExitCode 70025 -Message $message)
        }
        Write-PackageLog -Level Warning -Message 'Detection disagrees for now. A restart is still needed to finish.'
    }
    $Run.CurrentStep = ''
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
            Remove-Item -LiteralPath $path -Force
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
    try {
        Invoke-EveryStep -Run $Run
    } finally {
        # Also after a failure, so a secret does not stay on the PC.
        if ($Run.Execute) { Remove-SecretFile -Run $Run }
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
    Assert-PackageFile -Run $Run
    Set-RunUser -Run $Run
    Write-PackageLog -Message "Before: $(Get-StateText -State (Get-CurrentState -Run $Run))"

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
    }
    Invoke-SideStep -Run $Run -When After -MainFailed ($null -ne $mainError)
    if ($mainError) { throw $mainError }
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
    if ($ExitCode -eq 70024) {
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
    $Run.LogPath = Open-PackageLog -Folder $folder -Name "$($Run.Name)-HL-$($Run.Action)"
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
        [AllowNull()][string[]]$UnknownArgument
    )

    # Use our own spelling, so a log name never depends on how the command was typed.
    $knownAction = $script:ChangeActions + 'Detect' | Where-Object { $_ -eq $Action }
    if ($knownAction) { $Action = $knownAction }

    $run = @{
        PackageFolder = $PackageFolder; Action = $Action; Execute = [bool]$Execute; LogRoot = $LogRoot
        Name = Split-Path -Path $PackageFolder -Leaf; LogPath = ''; Setting = $null; StartTime = Get-Date
        InstallPath = $InstallPath.Trim().TrimEnd('\'); InstallerArguments = $InstallerArguments.Trim(); Property = @{}
        User = $null; UserSid = ''; CurrentStep = ''; RestartCode = 0; InstallerLogs = 0
        Total = 0; Done = 0; Failures = @()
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
        if ($Action -eq 'Detect') { return Get-DetectResult -Run $run }

        Write-RunStart -Run $run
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
        $sameArguments += @($UnknownArgument | Where-Object { $_ })
        exit (Invoke-In64Bit -ArgumentList $sameArguments)
    }
    $runArguments = @{
        PackageFolder = $PSScriptRoot; Action = $Action; Execute = $Execute
        LogRoot = $LogRoot; InstallPath = $InstallPath; InstallerArguments = $InstallerArguments
        UnknownArgument = $UnknownArgument
    }
    exit (Invoke-PackageRun @runArguments)
}
