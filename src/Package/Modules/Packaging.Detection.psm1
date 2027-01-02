#Requires -Version 5.1
<#
.SYNOPSIS
    Checks whether an app is on this PC.

.DESCRIPTION
    An app is present only when every detection rule is true. A rule looks at a file, a registry key, an MSI product
    code, the list of installed apps, the apps that Windows gives every user, or the exit code of a script.
#>
Set-StrictMode -Version Latest

Import-Module -Name (Join-Path -Path $PSScriptRoot -ChildPath 'Packaging.Process.psm1')

$script:DetectionScriptSeconds = 120
$script:UserFolderPattern = '%(LOCALAPPDATA|APPDATA|USERPROFILE)%'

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

    return ([string](Get-RuleValue -Rule $Rule -Name 'file') -match $script:UserFolderPattern -or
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

    if (-not $UserSid) { throw "Nobody is signed in, so this path is not known: $Path" }
    $key = "Registry::HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\$UserSid"
    $userFolder = ''
    if (Test-Path -LiteralPath $key) { $userFolder = [string](Get-Item -LiteralPath $key).GetValue('ProfileImagePath') }
    if (-not $userFolder) { throw "Windows lists no folder for the signed-in user, so this path is not known: $Path" }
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
    .PARAMETER UserSid
        The signed-in user, whose own list is searched too.
    .PARAMETER OnlyUser
        Only search that user's own list.
    .EXAMPLE
        Get-ProductState -Rule ([PSCustomObject]@{ productCode = '{00000000-0000-0000-0000-000000000000}' })
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][object]$Rule,
        [AllowNull()][AllowEmptyString()][string]$UserSid,
        [switch]$OnlyUser
    )

    $detail = "MSI product $($Rule.productCode)"
    foreach ($folder in @(Get-AppListFolder -UserSid $UserSid -OnlyUser:$OnlyUser)) {
        $path = "$folder\$($Rule.productCode)"
        if (Test-Path -LiteralPath $path) {
            $version = [string](Get-Item -LiteralPath $path).GetValue('DisplayVersion')
            $minimum = Get-RuleValue -Rule $Rule -Name 'minimumVersion'
            $isPresent = Test-MinimumVersion -Version $version -Minimum $minimum
            return [PSCustomObject]@{ Present = $isPresent; Version = $version; Detail = $detail }
        }
    }
    return [PSCustomObject]@{ Present = $false; Version = ''; Detail = "$detail is not installed" }
}

function Find-InstalledApp {
    <#
    .SYNOPSIS
        Returns the apps in Windows' list of installed apps whose name matches a pattern.

    .DESCRIPTION
        Leaves out what Windows hides from that list: parts of a bigger installer and updates.

    .PARAMETER NamePattern
        Regular expression for the name. Upper and lower case count as the same.

    .PARAMETER Publisher
        Only apps from exactly this publisher.

    .PARAMETER HighestVersion
        Only apps up to and including this version.

    .PARAMETER BelowVersion
        Only apps older than this version.

    .PARAMETER UserSid
        Also search the list of this signed-in user.

    .PARAMETER OnlyUser
        Only search that user's own list, and not the one of the whole PC.

    .PARAMETER ExceptKeyName
        Leave out the apps with these registry keys.

    .EXAMPLE
        Find-InstalledApp -NamePattern '^Sample App \d+$'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$NamePattern,
        [AllowNull()][AllowEmptyString()][string]$Publisher,
        [AllowNull()][AllowEmptyString()][string]$HighestVersion,
        [AllowNull()][AllowEmptyString()][string]$BelowVersion,
        [AllowNull()][AllowEmptyString()][string]$UserSid,
        [switch]$OnlyUser,
        [AllowNull()][AllowEmptyCollection()][string[]]$ExceptKeyName
    )

    foreach ($app in @(Get-InstalledApp -UserSid $UserSid -OnlyUser:$OnlyUser)) {
        if ($app.Name -notmatch $NamePattern -or $app.KeyName -in $ExceptKeyName) { continue }
        if ($Publisher -and $app.Publisher -ne $Publisher) { continue }
        if ($HighestVersion -or $BelowVersion) {
            $version = ConvertTo-FullVersion -Text $app.Version
            # An app without a readable version is never assumed to be old.
            if ($null -eq $version) { continue }
            if ($HighestVersion -and $version -gt (ConvertTo-FullVersion -Text $HighestVersion)) { continue }
            if ($BelowVersion -and $version -ge (ConvertTo-FullVersion -Text $BelowVersion)) { continue }
            # The package that copied a program to the PC replaces it itself.
            if ($BelowVersion -and $app.KeyName -like 'Packaging.*') { continue }
        }
        $app
    }
}

function Get-AppListFolder {
    <#
    .SYNOPSIS
        Returns where Windows keeps its lists of installed apps: two for the whole PC, and one for each user.
    .PARAMETER UserSid
        The signed-in user whose own list counts too.
    .PARAMETER OnlyUser
        Leave out the lists of the whole PC.
    .EXAMPLE
        Get-AppListFolder -UserSid $user.Sid
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([AllowNull()][AllowEmptyString()][string]$UserSid, [switch]$OnlyUser)

    # Without this check the search would find nothing, which looks like an app that is not there.
    if ($OnlyUser -and -not $UserSid) { throw "Nobody is signed in, so the user's own apps are not known" }
    $list = 'Microsoft\Windows\CurrentVersion\Uninstall'
    if (-not $OnlyUser) {
        "Registry::HKEY_LOCAL_MACHINE\SOFTWARE\$list"
        "Registry::HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\$list"
    }
    if ($UserSid) { "Registry::HKEY_USERS\$UserSid\Software\$list" }
}

function Get-AppText {
    <#
    .SYNOPSIS
        Returns a text that an installer registered. In a user's own entry, variables mean that user's folders.
    .PARAMETER Key
        The app's registry key.
    .PARAMETER Name
        The name of the value.
    .PARAMETER UserSid
        The signed-in user.
    .EXAMPLE
        Get-AppText -Key $key -Name 'UninstallString' -UserSid $user.Sid
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)][object]$Key,
        [Parameter(Mandatory)][string]$Name,
        [AllowNull()][AllowEmptyString()][string]$UserSid
    )

    if ($Key.Name -notlike 'HKEY_USERS\*') { return [string]$Key.GetValue($Name) }
    # Windows would fill in the folders of the account that runs this, which is mostly SYSTEM.
    $text = [string]$Key.GetValue($Name, '', [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
    if ($text -match $script:UserFolderPattern) { $text = Resolve-UserPath -Path $text -UserSid $UserSid }
    return [System.Environment]::ExpandEnvironmentVariables($text)
}

function Get-InstalledApp {
    <#
    .SYNOPSIS
        Returns every app in Windows' list of installed apps, 64-bit and 32-bit.

    .PARAMETER UserSid
        Also read the list of this signed-in user.

    .PARAMETER OnlyUser
        Only read that user's own list.

    .EXAMPLE
        Get-InstalledApp
    #>
    [CmdletBinding()]
    param([AllowNull()][AllowEmptyString()][string]$UserSid, [switch]$OnlyUser)

    foreach ($path in @(Get-AppListFolder -UserSid $UserSid -OnlyUser:$OnlyUser)) {
        if (-not (Test-Path -LiteralPath $path)) { continue }
        foreach ($key in Get-ChildItem -LiteralPath $path) {
            $name = [string]$key.GetValue('DisplayName')
            if (-not $name -or $key.GetValue('SystemComponent') -eq 1 -or $key.GetValue('ParentKeyName')) { continue }
            [PSCustomObject]@{
                Name = $name
                Version = [string]$key.GetValue('DisplayVersion')
                Publisher = [string]$key.GetValue('Publisher')
                KeyName = $key.PSChildName
                IsMsi = $key.GetValue('WindowsInstaller') -eq 1 -and $key.PSChildName -match '^\{[0-9A-Fa-f-]{36}\}$'
                IsBundle = $null -ne $key.GetValue('BundleVersion')
                DisplayIcon = Get-AppText -Key $key -Name 'DisplayIcon' -UserSid $UserSid
                InstallLocation = Get-AppText -Key $key -Name 'InstallLocation' -UserSid $UserSid
                UninstallString = Get-AppText -Key $key -Name 'UninstallString' -UserSid $UserSid
                QuietUninstallString = Get-AppText -Key $key -Name 'QuietUninstallString' -UserSid $UserSid
            }
        }
    }
}

function Get-NameState {
    <#
    .SYNOPSIS
        Checks a name rule: Windows lists an app with a matching name.
    .PARAMETER Rule
        The rule.
    .PARAMETER UserSid
        The signed-in user, whose own list is searched too.
    .PARAMETER OnlyUser
        Only search that user's own list.
    .EXAMPLE
        Get-NameState -Rule ([PSCustomObject]@{ namePattern = '^Sample App( |$)' })
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][object]$Rule,
        [AllowNull()][AllowEmptyString()][string]$UserSid,
        [switch]$OnlyUser
    )

    $search = @{ NamePattern = $Rule.namePattern; UserSid = $UserSid; OnlyUser = $OnlyUser }
    $search.Publisher = Get-RuleValue -Rule $Rule -Name 'publisher'
    $minimum = Get-RuleValue -Rule $Rule -Name 'minimumVersion'
    $apps = @(Find-InstalledApp @search)
    if ($apps.Count -eq 0) {
        $detail = "no installed app is named like $($Rule.namePattern)"
        return [PSCustomObject]@{ Present = $false; Version = ''; Detail = $detail }
    }
    $highEnough = @($apps | Where-Object { Test-MinimumVersion -Version $_.Version -Minimum $minimum })
    $shown = @($highEnough + $apps)[0]
    return [PSCustomObject]@{ Present = $highEnough.Count -gt 0; Version = $shown.Version; Detail = $shown.Name }
}

function Get-ProvisionedState {
    <#
    .SYNOPSIS
        Checks a rule for an app in Store format: Windows has it ready for every user.
    .DESCRIPTION
        Such an app has no entry in the list of installed apps. Each user gets a new version at the next sign-in, so
        what one user has now says nothing about the install.
    .PARAMETER Rule
        The rule.
    .EXAMPLE
        Get-ProvisionedState -Rule ([PSCustomObject]@{ provisionedApp = 'Sample.App'; minimumVersion = '1.2' })
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][object]$Rule)

    $name = $Rule.provisionedApp
    $minimum = Get-RuleValue -Rule $Rule -Name 'minimumVersion'
    # Without administrator rights, this stops with an error and never looks like an app that is not there.
    $apps = @(Get-AppxProvisionedPackage -Online -ErrorAction Stop | Where-Object { $_.DisplayName -eq $name })
    if ($apps.Count -eq 0) {
        $detail = "Windows has no app $name for every user"
        return [PSCustomObject]@{ Present = $false; Version = ''; Detail = $detail }
    }
    $highEnough = @($apps | Where-Object { Test-MinimumVersion -Version $_.Version -Minimum $minimum })
    $shown = @($highEnough + $apps)[0]
    return [PSCustomObject]@{
        Present = $highEnough.Count -gt 0; Version = [string]$shown.Version; Detail = "$name for every user"
    }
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

    .PARAMETER OnlyUser
        The app belongs to that user. Then only that user's own list of installed apps counts, and otherwise only the
        lists of the whole PC: a user can add anything to their own.

    .EXAMPLE
        Get-AppState -Rule $settings.detection -ScriptFolder 'D:\Package\Scripts'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][object[]]$Rule,
        [Parameter(Mandatory)][string]$ScriptFolder,
        [AllowNull()][AllowEmptyString()][string]$UserSid,
        [switch]$OnlyUser
    )

    $version = ''
    $details = @()
    $list = @{}
    if ($OnlyUser) { $list = @{ UserSid = $UserSid; OnlyUser = $true } }
    foreach ($entry in $Rule) {
        if (Get-RuleValue -Rule $entry -Name 'file') {
            $state = Get-FileState -Rule $entry -UserSid $UserSid
        } elseif (Get-RuleValue -Rule $entry -Name 'registryKey') {
            $state = Get-RegistryState -Rule $entry -UserSid $UserSid
        } elseif (Get-RuleValue -Rule $entry -Name 'productCode') {
            $state = Get-ProductState -Rule $entry @list
        } elseif (Get-RuleValue -Rule $entry -Name 'namePattern') {
            $state = Get-NameState -Rule $entry @list
        } elseif (Get-RuleValue -Rule $entry -Name 'provisionedApp') {
            $state = Get-ProvisionedState -Rule $entry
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

    .PARAMETER OnlyUser
        The app belongs to that user, as in Get-AppState.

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
        [switch]$OnlyUser,
        [Parameter(Mandatory)][bool]$Present,
        [Parameter(Mandatory)][ValidateRange(0, 600)][int]$TimeoutSeconds
    )

    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $search = @{ Rule = $Rule; ScriptFolder = $ScriptFolder; UserSid = $UserSid; OnlyUser = $OnlyUser }
    $state = Get-AppState @search
    while ($state.Present -ne $Present -and (Get-Date) -lt $deadline) {
        Start-Sleep -Seconds 1
        $state = Get-AppState @search
    }
    return $state
}

Export-ModuleMember -Function @(
    'Get-AppState', 'Wait-AppState', 'Test-UserRule', 'ConvertTo-FullVersion', 'Test-MinimumVersion'
    'Find-InstalledApp', 'Resolve-UserPath'
)
