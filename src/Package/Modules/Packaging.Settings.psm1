#Requires -Version 5.1
<#
.SYNOPSIS
    Checks the settings in Package.json before anything on the PC is touched.
#>
Set-StrictMode -Version Latest

$script:ActionNames = 'Install', 'Uninstall', 'Repair'
$script:BusyChecks = 'Presentation', 'Microphone', 'Battery'
$script:StepKinds = 'Msi', 'Exe', 'Copy', 'Script', 'Firewall', 'Shortcut', 'RemoveOldVersions', 'UserSetting',
'Updater', 'RemoveApp'

function Get-SettingValue {
    <#
    .SYNOPSIS
        Returns a named value from a settings object, or nothing when it is not there.
    .PARAMETER Setting
        The object that was read from Package.json.
    .PARAMETER Name
        The name to look for.
    .EXAMPLE
        Get-SettingValue -Setting $settings -Name 'packageId'
    #>
    [CmdletBinding()]
    param([AllowNull()][object]$Setting, [Parameter(Mandatory)][string]$Name)

    if ($null -eq $Setting) { return $null }
    $property = $Setting.PSObject.Properties[$Name]
    if ($null -eq $property) { return $null }
    return $property.Value
}

function Get-SettingList {
    <#
    .SYNOPSIS
        Returns a named list from a settings object, without empty entries.
    .PARAMETER Setting
        The object that was read from Package.json.
    .PARAMETER Name
        The name to look for.
    .EXAMPLE
        @(Get-SettingList -Setting $step -Name 'transforms')
    #>
    [CmdletBinding()]
    param([AllowNull()][object]$Setting, [Parameter(Mandatory)][string]$Name)

    return @(Get-SettingValue -Setting $Setting -Name $Name) | Where-Object { $null -ne $_ -and '' -ne $_ }
}

function Test-RelativePath {
    <#
    .SYNOPSIS
        Says whether a path stays inside the package folder.
    .PARAMETER Path
        The path from Package.json.
    .EXAMPLE
        Test-RelativePath -Path 'Files\sample.msi'
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param([AllowNull()][AllowEmptyString()][string]$Path)

    if ([string]::IsNullOrWhiteSpace($Path)) { return $false }
    # A drive or stream colon, a leading slash, or a step up to the parent folder.
    return -not ($Path -match ':|^[\\/]|(^|[\\/])\.\.([\\/]|$)')
}

function Test-ActionList {
    <#
    .SYNOPSIS
        Says whether a list holds at least one action and nothing but Install, Uninstall and Repair.
    .PARAMETER Name
        The actions from Package.json.
    .EXAMPLE
        Test-ActionList -Name 'Install', 'Uninstall'
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param([AllowNull()][AllowEmptyCollection()][AllowEmptyString()][string[]]$Name)

    $names = @($Name | Where-Object { $_ })
    $unknown = @($names | Where-Object { $_ -notin $script:ActionNames })
    return ($names.Count -gt 0 -and $unknown.Count -eq 0)
}

function Test-NamePattern {
    <#
    .SYNOPSIS
        Says whether a pattern is a valid regular expression that does not match every app.
    .PARAMETER Pattern
        The pattern for the app's name.
    .EXAMPLE
        Test-NamePattern -Pattern '^Sample App \d+$'
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param([AllowNull()][AllowEmptyString()][string]$Pattern)

    if ([string]::IsNullOrWhiteSpace($Pattern)) { return $false }
    try {
        # Neither an empty name nor a name that no app has may match.
        return -not ('' -match $Pattern -or 'zq no such app 0 zq' -match $Pattern)
    } catch {
        return $false
    }
}

function Get-SettingProblem {
    <#
    .SYNOPSIS
        Returns the first problem in the settings, or nothing when they are fine.
    .PARAMETER Setting
        The object that was read from Package.json.
    .EXAMPLE
        Get-SettingProblem -Setting $settings
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([AllowNull()][object]$Setting)

    if ((Get-SettingValue -Setting $Setting -Name 'schemaVersion') -ne 1) { return 'schemaVersion must be 1' }

    # Publisher, dot, product: letters, digits and hyphens only.
    if ([string](Get-SettingValue -Setting $Setting -Name 'packageId') -notmatch '^[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+$') {
        return 'packageId must look like Publisher.Product'
    }
    if (-not (Test-ActionList -Name (Get-SettingValue -Setting $Setting -Name 'actions'))) {
        return 'actions must list Install, Uninstall or Repair'
    }
    if ($null -eq (Get-SettingValue -Setting $Setting -Name 'files')) { return 'the files list is missing' }
    $skipFrom = Get-SettingValue -Setting $Setting -Name 'skipInstallFrom'
    if ($null -ne $skipFrom -and [string]$skipFrom -notmatch '^\d+(\.\d+){0,3}$') {
        return 'skipInstallFrom is not a version'
    }
    foreach ($name in @(Get-SettingList -Setting $Setting -Name 'refuseWhenOpen')) {
        if ($name -isnot [string] -or $name -notmatch '^[^\\/:*?"<>|]*[^\\/:*?"<>|\s]$') {
            return 'refuseWhenOpen needs names of programs, such as chrome'
        }
    }
    $problem = Get-ReadyProblem -Setting $Setting
    if ($problem) { return $problem }

    $rules = @(Get-SettingList -Setting $Setting -Name 'detection')
    if ($rules.Count -eq 0) { return 'detection is missing' }
    foreach ($rule in $rules) {
        $problem = Get-DetectionProblem -Rule $rule
        if ($problem) { return $problem }
    }
    foreach ($step in @(Get-SettingValue -Setting $Setting -Name 'steps')) {
        $problem = Get-StepProblem -Step $step
        if ($problem) { return $problem }
        # The name is in a command that Windows runs at sign-in, and Windows skips long ones without a word.
        $isForEachUser = (Get-SettingValue -Setting $step -Name 'desktop') -eq 'EachUser'
        if ($isForEachUser -and ([string]$Setting.packageId).Length -gt 60) {
            return "packageId can have 60 characters at most with a shortcut on each user's own desktop"
        }
    }
    foreach ($entry in @(Get-SettingList -Setting $Setting -Name 'removeAfterRun')) {
        $path = Get-SettingValue -Setting $entry -Name 'file'
        if (-not (Test-RelativePath -Path $path)) { return 'removeAfterRun needs a file inside the package' }
        if ($path -notmatch '^(Files|Scripts)\\') { return 'removeAfterRun only takes files in Files or Scripts' }
        $neededFor = Get-SettingValue -Setting $entry -Name 'neededFor'
        if (-not (Test-ActionList -Name $neededFor)) { return 'removeAfterRun must say which actions need the file' }
    }
}

function Get-ReadyProblem {
    <#
    .SYNOPSIS
        Returns the first problem in the settings that say when an install may begin, or nothing when they are fine.
    .PARAMETER Setting
        The object that was read from Package.json.
    .EXAMPLE
        Get-ReadyProblem -Setting $settings
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][object]$Setting)

    $pattern = Get-SettingValue -Setting $Setting -Name 'refuseWhenAppOpen'
    if ($null -ne $pattern -and -not (Test-NamePattern -Pattern $pattern)) {
        return 'refuseWhenAppOpen needs a pattern that is valid and does not match every app'
    }
    $wait = Get-SettingValue -Setting $Setting -Name 'wait'
    if ($null -ne $wait) {
        $minutes = Get-SettingValue -Setting $wait -Name 'minutes'
        # Nothing at all would become 0 as a number.
        $isNumber = $null -ne $minutes -and $null -ne ($minutes -as [int])
        if (-not $isNumber -or [int]$minutes -lt 0 -or [int]$minutes -gt 1380) {
            return 'minutes in wait must be from 0 to 1380'
        }
        $unknown = @(Get-SettingList -Setting $wait -Name 'busy' | Where-Object { $_ -cnotin $script:BusyChecks })
        if ($unknown.Count) { return "busy in wait can only list $($script:BusyChecks -join ', ')" }
    }
    $checks = Get-SettingValue -Setting $Setting -Name 'checks'
    if ($null -ne $checks) {
        $space = Get-SettingValue -Setting $checks -Name 'freeSpaceMB'
        if ($null -ne $space -and ($null -eq ($space -as [int]) -or [int]$space -lt 1)) {
            return 'freeSpaceMB in checks must be a number above 0'
        }
        $restart = Get-SettingValue -Setting $checks -Name 'pendingRestart'
        if ($null -ne $restart -and $restart -cnotin 'Warn', 'Stop') {
            return 'pendingRestart in checks must be Warn or Stop'
        }
        $open = Get-SettingValue -Setting $checks -Name 'openFolder'
        if ($null -ne $open -and $open -cnotin 'Warn', 'Stop', 'Protect') {
            return 'openFolder in checks must be Warn, Stop or Protect'
        }
    }
}

function Get-DetectionProblem {
    <#
    .SYNOPSIS
        Returns the first problem in one detection rule, or nothing when it is fine.
    .PARAMETER Rule
        One detection rule.
    .EXAMPLE
        Get-DetectionProblem -Rule $settings.detection
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([AllowNull()][object]$Rule)

    $kinds = @('file', 'registryKey', 'productCode', 'namePattern', 'provisionedApp', 'script' |
            Where-Object { Get-SettingValue -Setting $Rule -Name $_ })
    if ($kinds.Count -ne 1) {
        return 'a detection rule needs one of file, registryKey, productCode, namePattern, ' +
        'provisionedApp or script'
    }

    $value = [string](Get-SettingValue -Setting $Rule -Name $kinds[0])
    if ($kinds[0] -eq 'registryKey' -and $value -notmatch '^HK(LM|CU)\\.') {
        return 'registryKey must start with HKLM or HKCU'
    }
    if ($kinds[0] -eq 'productCode' -and $value -notmatch '^\{[0-9A-Fa-f-]{36}\}$') {
        return 'productCode is not valid'
    }
    if ($kinds[0] -eq 'namePattern' -and -not (Test-NamePattern -Pattern $value)) {
        return 'the namePattern in detection is not valid or matches every app'
    }
    if ($kinds[0] -eq 'provisionedApp' -and $value -notmatch '^[A-Za-z0-9.-]{3,50}$') {
        return 'provisionedApp must be the name in an app package, such as Sample.App'
    }
    if ($kinds[0] -eq 'script' -and -not (Test-RelativePath -Path $value)) {
        return 'a detection script must be inside the Scripts folder'
    }

    $minimum = Get-SettingValue -Setting $Rule -Name 'minimumVersion'
    if ($minimum -and [string]$minimum -notmatch '^\d+(\.\d+){0,3}$') { return 'minimumVersion is not a version' }
    if ($minimum -and $kinds[0] -eq 'script') { return 'a detection script checks the version itself' }
    $valueName = Get-SettingValue -Setting $Rule -Name 'valueName'
    $equals = Get-SettingValue -Setting $Rule -Name 'equals'
    if ($kinds[0] -eq 'registryKey' -and ($minimum -or $null -ne $equals) -and -not $valueName) {
        return 'a registry rule needs valueName to compare a value'
    }
}

function Get-StepProblem {
    <#
    .SYNOPSIS
        Returns the first problem in one step, or nothing when it is fine.
    .PARAMETER Step
        One entry from the steps list.
    .EXAMPLE
        Get-StepProblem -Step $settings.steps[0]
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([AllowNull()][object]$Step)

    $kind = Get-SettingValue -Setting $Step -Name 'kind'
    $when = Get-SettingValue -Setting $Step -Name 'when'
    if ($kind -notin $script:StepKinds) { return "unknown kind of step: '$kind'" }
    if ($when -notin 'Before', 'Main', 'After') { return 'when must be Before, Main or After' }
    if ($when -eq 'Main' -and $kind -notin 'Msi', 'Exe', 'Copy', 'Script') { return "$kind can't be a Main step" }
    if ($when -ne 'Main' -and $kind -eq 'Copy') { return 'a Copy step must be a Main step' }
    if (-not (Test-ActionList -Name (Get-SettingValue -Setting $Step -Name 'actions'))) {
        return 'each step must list Install, Uninstall or Repair'
    }
    $timeout = (Get-SettingValue -Setting $Step -Name 'timeoutMinutes') -as [int]
    if ($timeout -lt 1 -or $timeout -gt 1440) { return 'timeoutMinutes must be from 1 to 1440' }

    $runAs = Get-SettingValue -Setting $Step -Name 'runAs'
    if ($kind -ne 'Shortcut' -and $null -ne (Get-SettingValue -Setting $Step -Name 'onRequest')) {
        return 'only a shortcut step can have onRequest'
    }
    if ($runAs -and $runAs -notin 'System', 'User') { return 'runAs must be System or User' }
    if ($runAs -eq 'User' -and $kind -notin 'Msi', 'Exe', 'Script', 'RemoveOldVersions') {
        return "$kind can't run as the signed-in user"
    }

    switch ($kind) {
        'Msi' { return Get-MsiStepProblem -Step $Step }
        'Exe' { return Get-ExeStepProblem -Step $Step }
        'Copy' { return Get-CopyStepProblem -Step $Step }
        'UserSetting' { return Get-UserSettingProblem -Step $Step }
        'Updater' { return Get-UpdaterProblem -Step $Step }
        'Script' {
            if (-not (Test-RelativePath -Path (Get-SettingValue -Setting $Step -Name 'file'))) {
                return 'a script step needs a file inside the Scripts folder'
            }
        }
        'Firewall' { return Get-FirewallStepProblem -Step $Step }
        'Shortcut' { return Get-ShortcutStepProblem -Step $Step }
        'RemoveApp' {
            if (-not (Test-NamePattern -Pattern (Get-SettingValue -Setting $Step -Name 'namePattern'))) {
                return 'RemoveApp needs a namePattern that is valid and does not match every app'
            }
            if ($null -ne (Get-SettingValue -Setting $Step -Name 'belowVersion')) {
                return 'RemoveApp removes every version, so it has no belowVersion. Use RemoveOldVersions'
            }
        }
        'RemoveOldVersions' {
            if (-not (Test-NamePattern -Pattern (Get-SettingValue -Setting $Step -Name 'namePattern'))) {
                return 'RemoveOldVersions needs a namePattern that is valid and does not match every app'
            }
            if ([string](Get-SettingValue -Setting $Step -Name 'belowVersion') -notmatch '^\d+(\.\d+){0,3}$') {
                return 'RemoveOldVersions needs belowVersion'
            }
        }
    }
}

function Get-MsiStepProblem {
    <#
    .SYNOPSIS
        Returns the first problem that only an MSI step can have.
    .PARAMETER Step
        The step.
    .EXAMPLE
        Get-MsiStepProblem -Step $step
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][object]$Step)

    $files = @(Get-SettingValue -Setting $Step -Name 'file')
    $files += @(Get-SettingList -Setting $Step -Name 'transforms')
    $files += @(Get-SettingList -Setting $Step -Name 'patches')
    foreach ($file in $files) {
        if (-not (Test-RelativePath -Path $file)) { return 'an MSI step needs file paths inside the Files folder' }
    }

    $properties = Get-SettingValue -Setting $Step -Name 'properties'
    if ($null -ne $properties) {
        foreach ($property in $properties.PSObject.Properties) {
            if ($property.Name -cnotmatch '^[A-Z_][A-Z0-9_.]*$') {
                return "MSI property $($property.Name) is not valid"
            }
        }
    }
    $folderProperty = Get-SettingValue -Setting $Step -Name 'installFolderProperty'
    if ($folderProperty -and $folderProperty -cnotmatch '^[A-Z_][A-Z0-9_.]*$') {
        return 'installFolderProperty is not valid'
    }

    $uninstall = Get-SettingValue -Setting $Step -Name 'uninstall'
    if ($null -ne $uninstall) {
        if (-not (Test-NamePattern -Pattern (Get-SettingValue -Setting $uninstall -Name 'namePattern'))) {
            return 'uninstall needs a namePattern that is valid and does not match every app'
        }
    }
}

function Get-CopyStepProblem {
    <#
    .SYNOPSIS
        Returns the first problem that only a step that copies a program can have.
    .PARAMETER Step
        The step.
    .EXAMPLE
        Get-CopyStepProblem -Step $step
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][object]$Step)

    if (-not (Test-RelativePath -Path (Get-SettingValue -Setting $Step -Name 'file'))) {
        return 'a Copy step needs its main program inside the Files folder'
    }
    # Only administrators can write there, so nobody else can change a program that others start.
    $folder = [string](Get-SettingValue -Setting $Step -Name 'folder')
    if ($folder -notmatch '^%ProgramFiles%(\\[^\\/:*?"<>|%]*[^\\/:*?"<>|%. ])+$') {
        return 'a Copy step needs a folder that starts with %ProgramFiles%\'
    }
    if (-not (Get-SettingValue -Setting $Step -Name 'name')) { return "a Copy step needs the program's name" }
    if ([string](Get-SettingValue -Setting $Step -Name 'version') -notmatch '^\d+(\.\d+){0,3}$') {
        return "a Copy step needs the program's version"
    }
    $missing = @('Install', 'Uninstall' | Where-Object { @($Step.actions) -notcontains $_ })
    if ($missing.Count) { return 'a Copy step must list Install and Uninstall' }
    if (@($Step.actions) -contains 'Repair') { return "a Copy step can't repair. Install again does the same" }
}

function Get-UpdaterProblem {
    <#
    .SYNOPSIS
        Returns the first problem that only a step for an app's own updater can have.
    .PARAMETER Step
        The step.
    .EXAMPLE
        Get-UpdaterProblem -Step $step
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][object]$Step)

    if (-not (Get-SettingValue -Setting $Step -Name 'name')) { return 'an Updater step needs a name' }
    $mode = Get-SettingValue -Setting $Step -Name 'mode'
    if ($mode -cnotin 'TurnOff', 'Check') { return 'mode of an Updater step must be TurnOff or Check' }
    $values = @(Get-SettingList -Setting $Step -Name 'values')
    if ($values.Count -eq 0) { return 'an Updater step needs values' }
    foreach ($entry in $values) {
        $key = [string](Get-SettingValue -Setting $entry -Name 'key')
        # Two levels at least, so that nothing of Windows itself is right there.
        if ($key -notmatch '^SOFTWARE(\\[A-Za-z0-9 ._{}-]+){2,}$' -or $key -like 'SOFTWARE\Microsoft\Windows*') {
            return 'a value of an Updater step needs a key such as SOFTWARE\Policies\Sample'
        }
        # The package writes down the key and the name with a bar between them.
        if ([string](Get-SettingValue -Setting $entry -Name 'name') -notmatch '^[A-Za-z0-9 ._{}-]+$') {
            return 'a value of an Updater step needs a name'
        }
        $value = Get-SettingValue -Setting $entry -Name 'value'
        $isNumber = $value -is [ValueType] -and $value -isnot [bool] -and $value -ge 0 -and $value -le 2147483647
        if (-not $isNumber -and $value -isnot [string]) {
            return 'the value of an Updater step must be a text or a whole number'
        }
    }
}

function Get-UserSettingProblem {
    <#
    .SYNOPSIS
        Returns the first problem that only a step with a value for every user can have.
    .PARAMETER Step
        The step.
    .EXAMPLE
        Get-UserSettingProblem -Step $step
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][object]$Step)

    if (-not (Get-SettingValue -Setting $Step -Name 'name')) { return 'a UserSetting step needs a name' }
    # The key and the value become part of a command, so only plain characters are allowed.
    if ([string](Get-SettingValue -Setting $Step -Name 'key') -notmatch '^Software(\\[A-Za-z0-9 ._-]+)+$') {
        return 'a UserSetting step needs a key that starts with Software\'
    }
    if ([string](Get-SettingValue -Setting $Step -Name 'valueName') -notmatch '^[A-Za-z0-9 ._-]+$') {
        return 'a UserSetting step needs a valueName'
    }
    # Windows skips a long command at sign-in without a word.
    if (([string]$Step.key).Length + ([string]$Step.valueName).Length -gt 160) {
        return 'the key and valueName of a UserSetting step can have 160 characters at most together'
    }
    $value = (Get-SettingValue -Setting $Step -Name 'value') -as [int]
    if ($null -eq $value -or $value -lt 0) { return 'a UserSetting step needs a whole number as its value' }
}

function Get-ExeStepProblem {
    <#
    .SYNOPSIS
        Returns the first problem that only an EXE step can have.
    .PARAMETER Step
        The step.
    .EXAMPLE
        Get-ExeStepProblem -Step $step
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][object]$Step)

    $actions = @($Step.actions)
    $arguments = Get-SettingValue -Setting $Step -Name 'arguments'
    foreach ($action in 'Install', 'Repair') {
        if ($actions -notcontains $action) { continue }
        if (-not (Test-RelativePath -Path (Get-SettingValue -Setting $Step -Name 'file'))) {
            return 'an EXE step needs a file inside the Files folder'
        }
        # An empty text is allowed, for a program that is silent by itself. A missing one is a mistake.
        if ($null -eq (Get-SettingValue -Setting $arguments -Name $action)) {
            return "an EXE step needs arguments for $action"
        }
    }

    $folderArgument = Get-SettingValue -Setting $Step -Name 'installFolderArgument'
    if ($folderArgument -and -not $folderArgument.Contains('{path}')) {
        return 'installFolderArgument must contain {path}'
    }
    foreach ($list in 'successCodes', 'restartCodes') {
        $bad = @(Get-SettingList -Setting $Step -Name $list | Where-Object { $null -eq ($_ -as [int]) })
        if ($bad.Count) { return "$list must be a list of numbers" }
    }
    if ($actions -contains 'Uninstall') {
        return Get-UninstallProblem -Uninstall (Get-SettingValue -Setting $Step -Name 'uninstall')
    }
}

function Get-UninstallProblem {
    <#
    .SYNOPSIS
        Returns the first problem in an EXE's uninstall settings, or nothing when they are fine.
    .PARAMETER Uninstall
        The uninstall settings.
    .EXAMPLE
        Get-UninstallProblem -Uninstall $step.uninstall
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([AllowNull()][object]$Uninstall)

    $ways = @('namePattern', 'path', 'file' | Where-Object { Get-SettingValue -Setting $Uninstall -Name $_ })
    if ($ways.Count -ne 1) { return 'an EXE step needs one uninstall way: namePattern, path or file' }
    if ($ways[0] -eq 'namePattern' -and -not (Test-NamePattern -Pattern $Uninstall.namePattern)) {
        return 'namePattern is not valid or matches every app'
    }
    if ($ways[0] -eq 'file' -and -not (Test-RelativePath -Path $Uninstall.file)) {
        return 'the uninstaller must be inside the Files folder'
    }
    if ($ways[0] -ne 'namePattern' -and $null -eq (Get-SettingValue -Setting $Uninstall -Name 'arguments')) {
        return 'uninstall needs arguments'
    }
    $highest = Get-SettingValue -Setting $Uninstall -Name 'highestVersion'
    if ($highest -and [string]$highest -notmatch '^\d+(\.\d+){0,3}$') { return 'highestVersion is not a version' }
}

function Get-FirewallStepProblem {
    <#
    .SYNOPSIS
        Returns the first problem that only a firewall step can have.
    .PARAMETER Step
        The step.
    .EXAMPLE
        Get-FirewallStepProblem -Step $step
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][object]$Step)

    $rules = @(Get-SettingList -Setting $Step -Name 'rules')
    if ($rules.Count -eq 0) { return 'a firewall step needs rules' }
    $names = @($rules | ForEach-Object { [string](Get-SettingValue -Setting $_ -Name 'name') })
    if (@($names | Where-Object { -not $_ }).Count) { return 'each firewall rule needs a name' }
    # Windows refuses this character in the id of a rule.
    if (@($names | Where-Object { $_.Contains('|') }).Count) { return "a firewall rule's name can't contain |" }
    if (@($names | Sort-Object -Unique).Count -ne $names.Count) { return 'two firewall rules have the same name' }
    foreach ($rule in $rules) {
        if ((Get-SettingValue -Setting $rule -Name 'direction') -notin 'Inbound', 'Outbound') {
            return 'a firewall rule needs direction Inbound or Outbound'
        }
        if ((Get-SettingValue -Setting $rule -Name 'action') -notin 'Allow', 'Block') {
            return 'a firewall rule needs action Allow or Block'
        }
        # A rule that limits nothing would open or close the whole PC.
        $limits = @('program', 'localPort', 'remotePort', 'remoteAddress' |
                Where-Object { Get-SettingValue -Setting $rule -Name $_ })
        if ($limits.Count -eq 0) { return 'a firewall rule needs a program, port or remote address' }
    }
}

function Get-ShortcutStepProblem {
    <#
    .SYNOPSIS
        Returns the first problem that only a shortcut step can have.
    .PARAMETER Step
        The step.
    .EXAMPLE
        Get-ShortcutStepProblem -Step $step
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][object]$Step)

    $name = [string](Get-SettingValue -Setting $Step -Name 'name')
    if (-not $name -or $name -match '[\\/:*?"<>|]') { return 'a shortcut step needs a valid name' }
    $target = Get-SettingValue -Setting $Step -Name 'target'
    $isRemoval = Get-SettingValue -Setting $Step -Name 'remove'
    $appName = Get-SettingValue -Setting $Step -Name 'appName'
    if ($isRemoval) {
        if ($target -or $appName) { return "a shortcut step with remove can't have a target or an appName" }
    } elseif ([bool]$target -eq [bool]$appName) {
        return 'a shortcut step needs either a target or an appName'
    }
    $desktop = Get-SettingValue -Setting $Step -Name 'desktop'
    if ($null -ne $desktop -and $desktop -cnotin 'Everyone', 'EachUser') {
        return 'desktop in a shortcut step must be Everyone or EachUser'
    }
    if ((Get-SettingValue -Setting $Step -Name 'onRequest') -eq $true) {
        if ($isRemoval) { return "a shortcut step can't have both remove and onRequest" }
        # Without Uninstall, a shortcut that was asked for would stay behind.
        $missing = @('Install', 'Uninstall' | Where-Object { @($Step.actions) -notcontains $_ })
        if ($missing.Count) { return 'a shortcut step with onRequest must list Install and Uninstall' }
    }
}

function Get-StepFile {
    <#
    .SYNOPSIS
        Returns the package files that one step uses for an action, as paths inside the package.
    .PARAMETER Step
        The step.
    .PARAMETER Action
        Install, Uninstall or Repair.
    .EXAMPLE
        Get-StepFile -Step $step -Action Install
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][object]$Step, [Parameter(Mandatory)][string]$Action)

    if ($Step.kind -eq 'Script') { return "Scripts\$($Step.file)" }
    if ($Step.kind -eq 'Copy' -and $Action -eq 'Uninstall') { return }
    if ($Step.kind -notin 'Msi', 'Exe', 'Copy') { return }

    $uninstall = Get-SettingValue -Setting $Step -Name 'uninstall'
    if ($Action -eq 'Uninstall' -and $null -ne $uninstall) {
        $bundled = Get-SettingValue -Setting $uninstall -Name 'file'
        if ($bundled) { return "Files\$bundled" }
        return
    }
    $files = @($Step.file)
    if ($Action -eq 'Install') {
        $files += @(Get-SettingList -Setting $Step -Name 'transforms')
        $files += @(Get-SettingList -Setting $Step -Name 'patches')
    }
    foreach ($file in $files) { "Files\$file" }
}

function Get-NeededModule {
    <#
    .SYNOPSIS
        Returns the names of the modules that a package needs besides the ones in every package.
    .PARAMETER Setting
        The settings.
    .EXAMPLE
        Get-NeededModule -Setting $settings
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][object]$Setting)

    $modules = @{
        Msi = 'Packaging.Installer'; Exe = 'Packaging.Installer'; RemoveOldVersions = 'Packaging.Installer'
        RemoveApp = 'Packaging.Installer', 'Packaging.UserApp'
        # The installer module also reads the exit codes of scripts.
        Script = 'Packaging.Installer'; Shortcut = 'Packaging.Shortcut'
        Copy = 'Packaging.Copy'; UserSetting = 'Packaging.UserSetting'
        Updater = 'Packaging.Updater'
    }
    $needed = @($Setting.steps | ForEach-Object { $modules[$_.kind] })
    $needed += @($Setting.steps | Where-Object { (Get-SettingValue -Setting $_ -Name 'desktop') -eq 'EachUser' } |
            ForEach-Object { 'Packaging.UserShortcut' })
    $wait = Get-SettingValue -Setting $Setting -Name 'wait'
    $busy = @(Get-SettingList -Setting $wait -Name 'busy')
    if ($busy -contains 'Presentation') { $needed += 'Packaging.Presentation' }
    $isReadyNeeded = (Get-SettingValue -Setting $Setting -Name 'refuseWhenAppOpen') -or
    (Get-SettingValue -Setting $Setting -Name 'checks') -or $busy.Count
    if ($isReadyNeeded) { $needed += 'Packaging.Ready' }
    $needed | Sort-Object -Unique
}

Export-ModuleMember -Function Get-NeededModule, Get-SettingValue, Get-SettingList, Test-RelativePath,
Get-SettingProblem, Get-StepFile
