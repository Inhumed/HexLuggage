#Requires -Version 5.1
<#
.SYNOPSIS
    Checks the settings in Package.json before anything on the PC is touched.
#>
Set-StrictMode -Version Latest

$script:ActionNames = 'Install', 'Uninstall', 'Repair'
$script:StepKinds = 'Msi', 'Exe', 'Script', 'Firewall', 'Shortcut', 'RemoveOldVersions'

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

    $rules = @(Get-SettingList -Setting $Setting -Name 'detection')
    if ($rules.Count -eq 0) { return 'detection is missing' }
    foreach ($rule in $rules) {
        $problem = Get-DetectionProblem -Rule $rule
        if ($problem) { return $problem }
    }
    foreach ($step in @(Get-SettingValue -Setting $Setting -Name 'steps')) {
        $problem = Get-StepProblem -Step $step
        if ($problem) { return $problem }
    }
    foreach ($entry in @(Get-SettingList -Setting $Setting -Name 'removeAfterRun')) {
        $path = Get-SettingValue -Setting $entry -Name 'file'
        if (-not (Test-RelativePath -Path $path)) { return 'removeAfterRun needs a file inside the package' }
        if ($path -notmatch '^(Files|Scripts)\\') { return 'removeAfterRun only takes files in Files or Scripts' }
        $neededFor = Get-SettingValue -Setting $entry -Name 'neededFor'
        if (-not (Test-ActionList -Name $neededFor)) { return 'removeAfterRun must say which actions need the file' }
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

    $kinds = @('file', 'registryKey', 'productCode', 'script' |
            Where-Object { Get-SettingValue -Setting $Rule -Name $_ })
    if ($kinds.Count -ne 1) { return 'a detection rule needs one of file, registryKey, productCode or script' }

    $value = [string](Get-SettingValue -Setting $Rule -Name $kinds[0])
    if ($kinds[0] -eq 'registryKey' -and $value -notmatch '^HK(LM|CU)\\.') {
        return 'registryKey must start with HKLM or HKCU'
    }
    if ($kinds[0] -eq 'productCode' -and $value -notmatch '^\{[0-9A-Fa-f-]{36}\}$') {
        return 'productCode is not valid'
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
    if ($when -eq 'Main' -and $kind -notin 'Msi', 'Exe', 'Script') { return "$kind can't be a Main step" }
    if (-not (Test-ActionList -Name (Get-SettingValue -Setting $Step -Name 'actions'))) {
        return 'each step must list Install, Uninstall or Repair'
    }
    $timeout = (Get-SettingValue -Setting $Step -Name 'timeoutMinutes') -as [int]
    if ($timeout -lt 1 -or $timeout -gt 1440) { return 'timeoutMinutes must be from 1 to 1440' }

    $runAs = Get-SettingValue -Setting $Step -Name 'runAs'
    if ($runAs -and $runAs -notin 'System', 'User') { return 'runAs must be System or User' }
    if ($runAs -eq 'User' -and $kind -notin 'Msi', 'Exe', 'Script') { return "$kind can't run as the signed-in user" }

    switch ($kind) {
        'Msi' { return Get-MsiStepProblem -Step $Step }
        'Exe' { return Get-ExeStepProblem -Step $Step }
        'Script' {
            if (-not (Test-RelativePath -Path (Get-SettingValue -Setting $Step -Name 'file'))) {
                return 'a script step needs a file inside the Scripts folder'
            }
        }
        'Firewall' { return Get-FirewallStepProblem -Step $Step }
        'Shortcut' { return Get-ShortcutStepProblem -Step $Step }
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
    if (-not $target -and -not (Get-SettingValue -Setting $Step -Name 'remove')) {
        return 'a shortcut step needs a target'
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
    if ($Step.kind -notin 'Msi', 'Exe') { return }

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
        # The installer module also reads the exit codes of scripts.
        Script = 'Packaging.Installer'; Firewall = 'Packaging.Firewall'; Shortcut = 'Packaging.Shortcut'
    }
    $Setting.steps | ForEach-Object { $modules[$_.kind] } | Sort-Object -Unique
}

Export-ModuleMember -Function Get-NeededModule, Get-SettingValue, Get-SettingList, Test-RelativePath,
Get-SettingProblem, Get-StepFile
