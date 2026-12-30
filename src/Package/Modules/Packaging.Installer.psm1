#Requires -Version 5.1
<#
.SYNOPSIS
    Knows how to call Windows Installer and EXE installers, and how to find and silently remove an installed app.
#>
Set-StrictMode -Version Latest

Import-Module -Name (Join-Path -Path $PSScriptRoot -ChildPath 'Packaging.Detection.psm1')

# These would show a window, change the action, load other files or force a restart.
$script:RefusedProperties = 'REBOOT', 'REBOOTPROMPT', 'REMOVE', 'REINSTALL', 'REINSTALLMODE', 'ACTION', 'ADVERTISE',
'TRANSFORMS', 'PATCH', 'MSIPATCHREMOVE', 'MSIDISABLERMRESTART'
$script:RefusedSwitches = 'passive', 'silent', 'forcerestart', 'promptrestart', 'restart', 'uninstall', 'repair',
'modify', 'layout', 'extract', 'help', 'log', 'd', 'dir', 'x', 'i', 'a', 'j', 'f', 'p', '?'

function Get-MsiCommand {
    <#
    .SYNOPSIS
        Returns the program and arguments that run an MSI silently, without a restart.

    .PARAMETER Action
        Install, Uninstall or Repair.

    .PARAMETER Product
        Full path of the MSI file, or the product code of an installed app.

    .PARAMETER LogPath
        Full path for Windows Installer's own detailed log. Empty for no log.

    .PARAMETER Transform
        Full paths of transforms.

    .PARAMETER Patch
        Full paths of patches.

    .PARAMETER Property
        MSI properties by name.

    .EXAMPLE
        Get-MsiCommand -Action Install -Product 'D:\Package\Files\sample.msi' -LogPath 'D:\Logs\sample-msi.log'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidateSet('Install', 'Uninstall', 'Repair')][string]$Action,
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Product,
        [AllowEmptyString()][string]$LogPath = '',
        [AllowNull()][AllowEmptyCollection()][string[]]$Transform,
        [AllowNull()][AllowEmptyCollection()][string[]]$Patch,
        [System.Collections.IDictionary]$Property = @{}
    )

    $switches = @{ Install = '/i'; Uninstall = '/x'; Repair = '/fomus' }
    $parts = @('{0} "{1}"' -f $switches[$Action], $Product)
    if ($Transform) { $parts += 'TRANSFORMS="{0}"' -f ($Transform -join ';') }
    if ($Patch) { $parts += 'PATCH="{0}"' -f ($Patch -join ';') }
    foreach ($name in $Property.Keys) {
        # Windows Installer reads two quotes inside a value as one.
        $parts += '{0}="{1}"' -f $name, ([string]$Property[$name] -replace '"', '""')
    }
    $parts += '/qn /norestart'
    if ($LogPath) { $parts += '/l*v "{0}"' -f $LogPath }
    return [PSCustomObject]@{
        FilePath = Join-Path -Path ([System.Environment]::SystemDirectory) -ChildPath 'msiexec.exe'
        Arguments = $parts -join ' '
    }
}

function Get-InstallerResult {
    <#
    .SYNOPSIS
        Says what an exit code means: Success, Restart, NotInstalled or Failed.

    .PARAMETER ExitCode
        The code the installer returned.

    .PARAMETER SuccessCode
        Other codes that mean success for this installer.

    .PARAMETER RestartCode
        Other codes that mean success with a restart needed.

    .PARAMETER IsMsi
        The code comes from Windows Installer, where 1605 means the app is not installed.

    .EXAMPLE
        Get-InstallerResult -ExitCode 3010
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)][int]$ExitCode,
        [AllowNull()][AllowEmptyCollection()][int[]]$SuccessCode,
        [AllowNull()][AllowEmptyCollection()][int[]]$RestartCode,
        [switch]$IsMsi
    )

    if ($ExitCode -in 1641, 3010 -or $RestartCode -contains $ExitCode) { return 'Restart' }
    if ($ExitCode -in 0, 1707 -or $SuccessCode -contains $ExitCode) { return 'Success' }
    if ($IsMsi -and $ExitCode -eq 1605) { return 'NotInstalled' }
    return 'Failed'
}

function ConvertTo-MsiProperty {
    <#
    .SYNOPSIS
        Turns text such as 'LANG=1033 NAME="two words"' into MSI properties. Throws when anything else is in it.

    .PARAMETER Text
        The extra arguments from the command line.

    .EXAMPLE
        ConvertTo-MsiProperty -Text 'LANG=1033 DESKTOPICON=0'
    #>
    [CmdletBinding()]
    [OutputType([System.Collections.Specialized.OrderedDictionary])]
    param([AllowEmptyString()][string]$Text = '')

    $properties = [ordered]@{}
    $rest = $Text.Trim()
    # A name in capitals, an equals sign, then a quoted value (two quotes stand for one) or a value without spaces.
    $pattern = '^([A-Z_][A-Z0-9_.]*)=("(?:[^"]|"")*"|[^\s"]*)(?:\s+|$)'
    while ($rest) {
        if ($rest -cnotmatch $pattern) { throw "An MSI only takes extra arguments like NAME=value, not: $rest" }
        $name = $Matches[1]
        $value = $Matches[2]
        $length = $Matches[0].Length
        if ($name -in $script:RefusedProperties) { throw "The property $name can't be set at run time" }
        if ($value.StartsWith('"')) { $value = $value.Substring(1, $value.Length - 2) -replace '""', '"' }
        $properties[$name] = $value
        $rest = $rest.Substring($length)
    }
    return $properties
}

function Get-ArgumentProblem {
    <#
    .SYNOPSIS
        Returns why extra arguments for an EXE are refused, or nothing when no known problem is found.

    .DESCRIPTION
        It knows the common switches. An installer of an unknown kind can have others that it can't recognize.

    .PARAMETER Text
        The extra arguments from the command line.

    .EXAMPLE
        Get-ArgumentProblem -Text '/LANG=en'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([AllowEmptyString()][string]$Text = '')

    foreach ($word in ($Text -split '\s+')) {
        # One or two dashes or a slash, then the name of the switch up to = or :
        if ($word -match '^(?:/|--?)([^=:]+)') {
            $name = $Matches[1]
            if ($name -in $script:RefusedSwitches) { return "$word can't be used at run time" }
            # msiexec's window and log switches, such as /qb and /l*v.
            if ($name -match '^(q[bfrn].*|l\*.*)$') { return "$word can't be used at run time" }
        } elseif ($word -match '^([A-Za-z]+)=' -and $Matches[1] -in $script:RefusedProperties) {
            return "$word can't be used at run time"
        }
    }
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

    .EXAMPLE
        Find-InstalledApp -NamePattern '^Sample App \d+$'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$NamePattern,
        [AllowNull()][AllowEmptyString()][string]$Publisher,
        [AllowNull()][AllowEmptyString()][string]$HighestVersion,
        [AllowNull()][AllowEmptyString()][string]$BelowVersion,
        [AllowNull()][AllowEmptyString()][string]$UserSid
    )

    foreach ($app in @(Get-InstalledApp -UserSid $UserSid)) {
        if ($app.Name -notmatch $NamePattern) { continue }
        if ($Publisher -and $app.Publisher -ne $Publisher) { continue }
        if ($HighestVersion -or $BelowVersion) {
            $version = ConvertTo-FullVersion -Text $app.Version
            # An app without a readable version is never assumed to be old.
            if ($null -eq $version) { continue }
            if ($HighestVersion -and $version -gt (ConvertTo-FullVersion -Text $HighestVersion)) { continue }
            if ($BelowVersion -and $version -ge (ConvertTo-FullVersion -Text $BelowVersion)) { continue }
        }
        $app
    }
}

function Get-InstalledApp {
    <#
    .SYNOPSIS
        Returns every app in Windows' list of installed apps, 64-bit and 32-bit.

    .PARAMETER UserSid
        Also read the list of this signed-in user.

    .EXAMPLE
        Get-InstalledApp
    #>
    [CmdletBinding()]
    param([AllowNull()][AllowEmptyString()][string]$UserSid)

    $list = 'Microsoft\Windows\CurrentVersion\Uninstall'
    $folders = "HKEY_LOCAL_MACHINE\SOFTWARE\$list", "HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\$list"
    if ($UserSid) { $folders += "HKEY_USERS\$UserSid\Software\$list" }
    foreach ($folder in $folders) {
        $path = "Registry::$folder"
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
                UninstallString = [string]$key.GetValue('UninstallString')
                QuietUninstallString = [string]$key.GetValue('QuietUninstallString')
            }
        }
    }
}

function Split-CommandLine {
    <#
    .SYNOPSIS
        Splits a registered uninstall command into program and arguments. Returns nothing when the program is not there.

    .PARAMETER Text
        The command, such as '"D:\Apps\Sample\uninstall.exe" /remove'.

    .EXAMPLE
        Split-CommandLine -Text $app.UninstallString
    #>
    [CmdletBinding()]
    param([AllowNull()][AllowEmptyString()][string]$Text)

    $command = [System.Environment]::ExpandEnvironmentVariables([string]$Text).Trim()
    if ($command -match '^"([^"]+)"\s*(.*)$') {
        $candidates = @([PSCustomObject]@{ FilePath = $Matches[1]; Arguments = $Matches[2] })
    } else {
        # Without quotes, a folder with a space or even '.exe' in its name is ambiguous, so try each place it can end.
        $candidates = foreach ($end in [regex]::Matches($command, '\.exe(?=\s|$)', 'IgnoreCase')) {
            $length = $end.Index + $end.Length
            [PSCustomObject]@{
                FilePath = $command.Substring(0, $length); Arguments = $command.Substring($length).Trim()
            }
        }
    }
    foreach ($candidate in $candidates) {
        if (-not [System.IO.Path]::IsPathRooted($candidate.FilePath)) {
            $candidate.FilePath = Join-Path -Path ([System.Environment]::SystemDirectory) -ChildPath $candidate.FilePath
        }
        if (Test-Path -LiteralPath $candidate.FilePath -PathType Leaf) { return $candidate }
    }
}

function Test-NsisProgram {
    <#
    .SYNOPSIS
        Says whether a program was made with NSIS, from the name that NSIS writes inside it.

    .PARAMETER Path
        The program.

    .EXAMPLE
        Test-NsisProgram -Path 'D:\Apps\Sample\uninstall.exe'
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param([Parameter(Mandatory)][string]$Path)

    # The name is in the program part at the front, so a big installer does not have to be read to the end.
    $buffer = New-Object -TypeName 'byte[]' -ArgumentList 2MB
    $stream = [System.IO.File]::Open($Path, 'Open', 'Read', 'ReadWrite')
    try {
        $count = $stream.Read($buffer, 0, $buffer.Length)
    } finally {
        $stream.Dispose()
    }
    return [System.Text.Encoding]::ASCII.GetString($buffer, 0, $count).Contains('Nullsoft.NSIS.exehead')
}

function Get-UninstallCommand {
    <#
    .SYNOPSIS
        Returns Method, FilePath and Arguments that remove an app silently, or nothing when no silent way is known.

    .DESCRIPTION
        Uses the first of these that fits: MSI product code, Inno Setup, WiX bundle, the app's own quiet uninstall
        command, NSIS, and last the arguments that the packager entered.

    .PARAMETER App
        The app, from Find-InstalledApp.

    .PARAMETER LogPath
        Full path for Windows Installer's own log. Empty for no log.

    .PARAMETER SilentArguments
        Arguments the packager entered for the registered uninstaller.

    .EXAMPLE
        Get-UninstallCommand -App $app
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][object]$App,
        [AllowEmptyString()][string]$LogPath = '',
        [AllowNull()][AllowEmptyString()][string]$SilentArguments
    )

    if ($App.IsMsi) {
        $msi = Get-MsiCommand -Action Uninstall -Product $App.KeyName -LogPath $LogPath
        return [PSCustomObject]@{ Method = 'MSI'; FilePath = $msi.FilePath; Arguments = $msi.Arguments }
    }

    $registered = Split-CommandLine -Text $App.UninstallString
    $method = ''
    if ($registered) {
        # The quiet commands of Inno Setup and WiX bundles leave out /NORESTART, so their known arguments go first.
        if ($App.KeyName -like '*_is1') {
            $method = 'Inno Setup'
            $silent = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART'
        } elseif ($App.IsBundle) {
            $method = 'WiX bundle'
            $silent = '/quiet /norestart'
        }
    }
    if (-not $method) {
        $quiet = Split-CommandLine -Text $App.QuietUninstallString
        if ($quiet) {
            $quietMethod = "the app's quiet command"
            return [PSCustomObject]@{ Method = $quietMethod; FilePath = $quiet.FilePath; Arguments = $quiet.Arguments }
        }
        if (-not $registered) { return $null }
        if (Test-NsisProgram -Path $registered.FilePath) {
            $method = 'NSIS'
            $silent = '/S'
        } elseif ($SilentArguments) {
            $method = 'arguments from the package'
            $silent = $SilentArguments
        } else {
            return $null
        }
    }
    return [PSCustomObject]@{
        Method = $method; FilePath = $registered.FilePath; Arguments = "$($registered.Arguments) $silent".Trim()
    }
}

Export-ModuleMember -Function Get-MsiCommand, Get-InstallerResult, ConvertTo-MsiProperty, Get-ArgumentProblem,
Find-InstalledApp, Get-UninstallCommand
