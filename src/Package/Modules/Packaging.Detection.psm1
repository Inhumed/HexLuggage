#Requires -Version 5.1
<#
.SYNOPSIS
    Checks whether an app is on this PC.

.DESCRIPTION
    An app is present only when every detection rule is true. A rule looks at a file, a registry key, an MSI product
    code or the exit code of a script.
#>
Set-StrictMode -Version Latest

Import-Module -Name (Join-Path -Path $PSScriptRoot -ChildPath 'Packaging.Process.psm1')

$script:DetectionScriptSeconds = 120

function Get-RuleValue {
    <#
    .SYNOPSIS
        Returns one value from a rule, or nothing when it is not there.
    .PARAMETER Rule
        The rule.
    .PARAMETER Name
        The name to look for.
    .EXAMPLE
        Get-RuleValue -Rule $rule -Name 'minimumVersion'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][object]$Rule, [Parameter(Mandatory)][string]$Name)

    $property = $Rule.PSObject.Properties[$Name]
    if ($null -ne $property) { return $property.Value }
}

function ConvertTo-FullVersion {
    <#
    .SYNOPSIS
        Turns a text into a version with four parts, so 1.2 equals 1.2.0.0. Returns nothing when it holds no number.
    .PARAMETER Text
        The text, such as '1.2.3 build 4'.
    .EXAMPLE
        ConvertTo-FullVersion -Text '1.2'
    #>
    [CmdletBinding()]
    [OutputType([version])]
    param([AllowNull()][AllowEmptyString()][string]$Text)

    # Up to four numbers with dots between them, after any leading words such as 'v'.
    if ($Text -notmatch '^\D*(\d+(?:\.\d+){0,3})') { return $null }
    $parts = @($Matches[1] -split '\.') + '0', '0', '0'
    return ($parts[0..3] -join '.') -as [version]
}

function Test-MinimumVersion {
    <#
    .SYNOPSIS
        Says whether a version is high enough. No minimum means any version is fine.
    .PARAMETER Version
        The version that was found.
    .PARAMETER Minimum
        The lowest version that counts.
    .EXAMPLE
        Test-MinimumVersion -Version '1.10' -Minimum '1.9'
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param([AllowNull()][AllowEmptyString()][string]$Version, [AllowNull()][AllowEmptyString()][string]$Minimum)

    if (-not $Minimum) { return $true }
    $found = ConvertTo-FullVersion -Text $Version
    return ($null -ne $found -and $found -ge (ConvertTo-FullVersion -Text $Minimum))
}

function Test-UserRule {
    <#
    .SYNOPSIS
        Says whether a rule looks in the signed-in user's own files or registry.
    .PARAMETER Rule
        The rule.
    .EXAMPLE
        Test-UserRule -Rule $rule
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param([Parameter(Mandatory)][object]$Rule)

    return ([string](Get-RuleValue -Rule $Rule -Name 'file') -match '%(LOCALAPPDATA|APPDATA|USERPROFILE)%' -or
        [string](Get-RuleValue -Rule $Rule -Name 'registryKey') -like 'HKCU\*')
}

function Resolve-UserPath {
    <#
    .SYNOPSIS
        Fills in the signed-in user's folders in a path. The wrapper's own account has other ones.
    .PARAMETER Path
        The path, such as '%LOCALAPPDATA%\Sample\sample.exe'.
    .PARAMETER UserSid
        The signed-in user.
    .EXAMPLE
        Resolve-UserPath -Path '%APPDATA%\Sample\sample.exe' -UserSid $user.Sid
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Path, [AllowNull()][AllowEmptyString()][string]$UserSid)

    if (-not $UserSid) { throw "Nobody is signed in, so this path can't be checked: $Path" }
    $key = "Registry::HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\$UserSid"
    $userFolder = (Get-Item -LiteralPath $key).GetValue('ProfileImagePath')
    $folders = @{
        '%LOCALAPPDATA%' = Join-Path -Path $userFolder -ChildPath 'AppData\Local'
        '%APPDATA%' = Join-Path -Path $userFolder -ChildPath 'AppData\Roaming'
        '%USERPROFILE%' = $userFolder
    }
    foreach ($name in $folders.Keys) {
        $Path = [regex]::Replace($Path, $name, $folders[$name].Replace('$', '$$'), 'IgnoreCase')
    }
    return $Path
}

function Get-FileState {
    <#
    .SYNOPSIS
        Checks a file rule.
    .PARAMETER Rule
        The rule. Windows variables such as %ProgramFiles% are allowed in its path.
    .PARAMETER UserSid
        The signed-in user, for paths such as %LOCALAPPDATA%.
    .EXAMPLE
        Get-FileState -Rule ([PSCustomObject]@{ file = '%ProgramFiles%\Sample\App\sample.exe' })
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][object]$Rule, [AllowNull()][AllowEmptyString()][string]$UserSid)

    $path = $Rule.file
    if (Test-UserRule -Rule $Rule) { $path = Resolve-UserPath -Path $path -UserSid $UserSid }
    $path = [System.Environment]::ExpandEnvironmentVariables($path)
    if ($path.Contains('%')) {
        throw "The detection path has a Windows variable that does not exist here: $($Rule.file)"
    }
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        return [PSCustomObject]@{ Present = $false; Version = ''; Detail = "$path does not exist" }
    }

    $info = (Get-Item -LiteralPath $path -Force).VersionInfo
    # The version text can hold anything, so the comparison uses the numbers behind it.
    $numbers = $info.FileMajorPart, $info.FileMinorPart, $info.FileBuildPart, $info.FilePrivatePart -join '.'
    $isPresent = Test-MinimumVersion -Version $numbers -Minimum (Get-RuleValue -Rule $Rule -Name 'minimumVersion')
    return [PSCustomObject]@{ Present = $isPresent; Version = [string]$info.FileVersion; Detail = $path }
}

function Get-RegistryState {
    <#
    .SYNOPSIS
        Checks a registry rule: the key, or one of its values, exists and has the expected content.
    .PARAMETER Rule
        The rule.
    .PARAMETER UserSid
        The signed-in user, for keys under HKCU.
    .EXAMPLE
        Get-RegistryState -Rule ([PSCustomObject]@{ registryKey = 'HKLM\SOFTWARE\Sample'; valueName = 'Version' })
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][object]$Rule, [AllowNull()][AllowEmptyString()][string]$UserSid)

    if ((Test-UserRule -Rule $Rule) -and -not $UserSid) {
        throw "Nobody is signed in, so this key can't be checked: $($Rule.registryKey)"
    }
    $hives = @{ HKLM = 'HKEY_LOCAL_MACHINE'; HKCU = "HKEY_USERS\$UserSid" }
    $path = "Registry::$($hives[$Rule.registryKey.Substring(0, 4)])$($Rule.registryKey.Substring(4))"
    $valueName = Get-RuleValue -Rule $Rule -Name 'valueName'
    $detail = "$($Rule.registryKey) $valueName".Trim()
    $missing = [PSCustomObject]@{ Present = $false; Version = ''; Detail = "$detail does not exist" }
    if (-not (Test-Path -LiteralPath $path)) { return $missing }
    if (-not $valueName) { return [PSCustomObject]@{ Present = $true; Version = ''; Detail = $detail } }

    $value = (Get-Item -LiteralPath $path).GetValue($valueName)
    if ($null -eq $value) { return $missing }
    $minimum = Get-RuleValue -Rule $Rule -Name 'minimumVersion'
    $equals = Get-RuleValue -Rule $Rule -Name 'equals'
    $isPresent = Test-MinimumVersion -Version ([string]$value) -Minimum $minimum
    if ($null -ne $equals -and [string]$value -ne [string]$equals) { $isPresent = $false }

    $version = ''
    if ($minimum) { $version = [string]$value }
    return [PSCustomObject]@{ Present = $isPresent; Version = $version; Detail = $detail }
}

function Get-ProductState {
    <#
    .SYNOPSIS
        Checks a product code rule: Windows lists an MSI with this code as installed.
    .PARAMETER Rule
        The rule.
    .EXAMPLE
        Get-ProductState -Rule ([PSCustomObject]@{ productCode = '{00000000-0000-0000-0000-000000000000}' })
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][object]$Rule)

    $detail = "MSI product $($Rule.productCode)"
    foreach ($root in 'SOFTWARE', 'SOFTWARE\WOW6432Node') {
        $path = "Registry::HKEY_LOCAL_MACHINE\$root\Microsoft\Windows\CurrentVersion\Uninstall\$($Rule.productCode)"
        if (Test-Path -LiteralPath $path) {
            $version = [string](Get-Item -LiteralPath $path).GetValue('DisplayVersion')
            $minimum = Get-RuleValue -Rule $Rule -Name 'minimumVersion'
            $isPresent = Test-MinimumVersion -Version $version -Minimum $minimum
            return [PSCustomObject]@{ Present = $isPresent; Version = $version; Detail = $detail }
        }
    }
    return [PSCustomObject]@{ Present = $false; Version = ''; Detail = "$detail is not installed" }
}

function Get-ScriptState {
    <#
    .SYNOPSIS
        Runs a detection script: 0 means present and 1 means not present. Anything else is an error.
    .PARAMETER Rule
        The rule.
    .PARAMETER ScriptFolder
        The package's Scripts folder.
    .EXAMPLE
        Get-ScriptState -Rule ([PSCustomObject]@{ script = 'Test-Sample.ps1' }) -ScriptFolder 'D:\Package\Scripts'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][object]$Rule, [Parameter(Mandatory)][string]$ScriptFolder)

    $command = Get-ScriptCommand -Path (Join-Path -Path $ScriptFolder -ChildPath $Rule.script)
    $runArguments = @{
        FilePath = $command.FilePath; Arguments = $command.Arguments; TimeoutSeconds = $script:DetectionScriptSeconds
    }
    $result = Invoke-TimedProcess @runArguments
    if ($result.TimedOut) { throw "The detection script $($Rule.script) took too long" }
    if ($result.ExitCode -notin 0, 1) {
        throw "The detection script $($Rule.script) returned $($result.ExitCode) instead of 0 or 1"
    }
    return [PSCustomObject]@{ Present = ($result.ExitCode -eq 0); Version = ''; Detail = "script $($Rule.script)" }
}

function Get-AppState {
    <#
    .SYNOPSIS
        Returns Present, Version and Detail for an app. Every rule must be true for the app to be present.

    .PARAMETER Rule
        The detection rules from Package.json.

    .PARAMETER ScriptFolder
        The package's Scripts folder.

    .PARAMETER UserSid
        The signed-in user, for rules that look in the user's own files or registry.

    .EXAMPLE
        Get-AppState -Rule $settings.detection -ScriptFolder 'D:\Package\Scripts'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][object[]]$Rule,
        [Parameter(Mandatory)][string]$ScriptFolder,
        [AllowNull()][AllowEmptyString()][string]$UserSid
    )

    $version = ''
    $details = @()
    foreach ($entry in $Rule) {
        if (Get-RuleValue -Rule $entry -Name 'file') {
            $state = Get-FileState -Rule $entry -UserSid $UserSid
        } elseif (Get-RuleValue -Rule $entry -Name 'registryKey') {
            $state = Get-RegistryState -Rule $entry -UserSid $UserSid
        } elseif (Get-RuleValue -Rule $entry -Name 'productCode') {
            $state = Get-ProductState -Rule $entry
        } else {
            $state = Get-ScriptState -Rule $entry -ScriptFolder $ScriptFolder
        }
        # The first rule that is not true decides, so the log can name it.
        if (-not $state.Present) { return $state }
        if (-not $version) { $version = $state.Version }
        $details += $state.Detail
    }
    return [PSCustomObject]@{ Present = $true; Version = $version; Detail = ($details -join '; ') }
}

function Wait-AppState {
    <#
    .SYNOPSIS
        Waits until the app is present, or gone, and returns its last state.

    .DESCRIPTION
        Some installers finish a few files just after they return, so one check right away can be wrong.

    .PARAMETER Rule
        The detection rules, as in Get-AppState.

    .PARAMETER ScriptFolder
        The package's Scripts folder.

    .PARAMETER UserSid
        The signed-in user, as in Get-AppState.

    .PARAMETER Present
        True to wait for the app to appear, false to wait for it to go.

    .PARAMETER TimeoutSeconds
        How long to keep checking.

    .EXAMPLE
        Wait-AppState -Rule $settings.detection -ScriptFolder 'D:\Package\Scripts' -Present $true -TimeoutSeconds 30
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][object[]]$Rule,
        [Parameter(Mandatory)][string]$ScriptFolder,
        [AllowNull()][AllowEmptyString()][string]$UserSid,
        [Parameter(Mandatory)][bool]$Present,
        [Parameter(Mandatory)][ValidateRange(0, 600)][int]$TimeoutSeconds
    )

    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $state = Get-AppState -Rule $Rule -ScriptFolder $ScriptFolder -UserSid $UserSid
    while ($state.Present -ne $Present -and (Get-Date) -lt $deadline) {
        Start-Sleep -Seconds 1
        $state = Get-AppState -Rule $Rule -ScriptFolder $ScriptFolder -UserSid $UserSid
    }
    return $state
}

Export-ModuleMember -Function Get-AppState, Wait-AppState, Test-UserRule, ConvertTo-FullVersion
