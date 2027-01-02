#Requires -Version 5.1
<#
.SYNOPSIS
    Copies a program that has no installer to Program Files, and removes it again.

.DESCRIPTION
    The package registers the program in Windows' list of installed apps. That entry says which folder belongs to the
    package, so a folder that somebody else made is never replaced or removed.
#>
Set-StrictMode -Version Latest

Import-Module -Name (Join-Path -Path $PSScriptRoot -ChildPath 'Packaging.Process.psm1')

$script:AppList = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall'
# What the package needs to put a program back that waits in another folder while an installer runs.
$script:SetAside = 'HKLM:\SOFTWARE\Packaging\SetAside'
$script:MachineEnvironment = 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment'

function Resolve-AppFolder {
    <#
    .SYNOPSIS
        Returns the full path of the program's folder. Throws when it is not a folder inside Program Files.
    .PARAMETER Path
        The folder. Windows variables such as %ProgramFiles% are allowed.
    .EXAMPLE
        Resolve-AppFolder -Path '%ProgramFiles%\Sample App'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][AllowEmptyString()][string]$Path)

    # Only administrators can write there, so nobody else can change a program that others start.
    $start = "$env:ProgramFiles\"
    $folder = [System.Environment]::ExpandEnvironmentVariables($Path).TrimEnd('\')
    $isInside = $folder.StartsWith($start, [System.StringComparison]::OrdinalIgnoreCase)
    if (-not $isInside -or $folder.Substring($start.Length) -notmatch '^[^\\/:*?"<>|]+(\\[^\\/:*?"<>|]+)*$' -or
        $folder -match '\\\.{1,2}(\\|$)') {
        throw "The program's folder must be inside Program Files: $Path"
    }
    return $folder
}

function Get-CopiedApp {
    <#
    .SYNOPSIS
        Returns the Folder and Version that this package copied to the PC earlier, or nothing.
    .PARAMETER PackageId
        The package's name.
    .EXAMPLE
        Get-CopiedApp -PackageId 'Sample.App'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$PackageId)

    $path = "$script:AppList\Packaging.$PackageId"
    if (-not (Test-Path -LiteralPath $path)) { return }
    $key = Get-Item -LiteralPath $path
    return [PSCustomObject]@{
        Folder = [string]$key.GetValue('InstallLocation')
        Version = [string]$key.GetValue('DisplayVersion')
    }
}

function Copy-AppFile {
    <#
    .SYNOPSIS
        Copies files to a new folder and checks each copy.
    .PARAMETER Source
        The folder with the files.
    .PARAMETER File
        The files, as paths inside that folder.
    .PARAMETER Destination
        The new folder.
    .EXAMPLE
        Copy-AppFile -Source 'D:\Package\Files' -File 'sample.exe' -Destination 'D:\Apps\Sample'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Source,
        [Parameter(Mandatory)][string[]]$File,
        [Parameter(Mandatory)][string]$Destination
    )

    foreach ($name in $File) {
        $from = Join-Path -Path $Source -ChildPath $name
        $to = Join-Path -Path $Destination -ChildPath $name
        $null = New-Item -Path (Split-Path -Path $to -Parent) -ItemType Directory -Force -ErrorAction Stop
        Copy-Item -LiteralPath $from -Destination $to -Force -ErrorAction Stop
        # Windows marks downloaded files, and would ask every user before it opens them.
        Unblock-File -LiteralPath $to -ErrorAction Stop
        if ((Get-FileHash -LiteralPath $from).Hash -ne (Get-FileHash -LiteralPath $to).Hash) {
            throw "The copy is not the same as the file in the package: $to"
        }
    }
}

function Remove-AppFolder {
    <#
    .SYNOPSIS
        Removes a folder with everything in it, and the folders around it that are empty then.
    .PARAMETER Folder
        The folder, inside Program Files.
    .EXAMPLE
        Remove-AppFolder -Folder 'C:\Program Files\Sample App'
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)][string]$Folder)

    $path = Resolve-AppFolder -Path $Folder
    if (-not (Test-Path -LiteralPath $path)) { return }
    if (-not $PSCmdlet.ShouldProcess($path, 'Remove')) { return }
    Invoke-FileAction -Action { Remove-Item -LiteralPath $path -Recurse -Force -ErrorAction Stop }
    Remove-EmptyParent -Path $path
}

function Remove-EmptyParent {
    <#
    .SYNOPSIS
        Removes the folders around a folder that is gone, as far as they are empty and inside Program Files.
    .PARAMETER Path
        The folder that is gone.
    .EXAMPLE
        Remove-EmptyParent -Path 'C:\Program Files\Sample\App'
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)][string]$Path)

    $parent = Split-Path -Path $Path -Parent
    if (-not $PSCmdlet.ShouldProcess($parent, 'Remove when empty')) { return }
    while ($parent -ne $env:ProgramFiles -and @(Get-ChildItem -LiteralPath $parent -Force).Count -eq 0) {
        Invoke-FileAction -Action { Remove-Item -LiteralPath $parent -Force -ErrorAction Stop }
        $parent = Split-Path -Path $parent -Parent
    }
}

function Switch-AppFolder {
    <#
    .SYNOPSIS
        Puts a new folder in the place of the program's folder. Puts the old one back when that fails.
    .PARAMETER New
        The complete new folder.
    .PARAMETER Path
        The program's folder.
    .PARAMETER Old
        Where the earlier folder waits until the new one is in its place.
    .EXAMPLE
        Switch-AppFolder -New "$path.packaging-new" -Path $path -Old "$path.packaging-old"
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Mandatory)][string]$New,
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$Old
    )

    if (-not $PSCmdlet.ShouldProcess($Path, 'Replace')) { return }
    if (-not (Test-Path -LiteralPath $New)) { throw "The new folder is missing: $New" }
    if (Test-Path -LiteralPath $Path) {
        Invoke-FileAction -Action { Move-Item -LiteralPath $Path -Destination $Old -ErrorAction Stop }
    }
    try {
        Invoke-FileAction -Action { Move-Item -LiteralPath $New -Destination $Path -ErrorAction Stop }
    } catch {
        if (Test-Path -LiteralPath $Old) {
            Invoke-FileAction -Action { Move-Item -LiteralPath $Old -Destination $Path -ErrorAction Stop }
        }
        throw
    }
    if (Test-Path -LiteralPath $Old) {
        Invoke-FileAction -Action { Remove-Item -LiteralPath $Old -Recurse -Force -ErrorAction Stop }
    }
}

function Install-AppFolder {
    <#
    .SYNOPSIS
        Puts the program in its folder. An earlier version is only replaced once the new one is complete.
    .PARAMETER PackageId
        The package's name.
    .PARAMETER Source
        The folder with the files.
    .PARAMETER File
        The files, as paths inside that folder.
    .PARAMETER Folder
        The program's folder, inside Program Files.
    .EXAMPLE
        Install-AppFolder -PackageId 'Sample.App' -Source $files -File 'sample.exe' -Folder '%ProgramFiles%\Sample App'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$PackageId,
        [Parameter(Mandatory)][string]$Source,
        [Parameter(Mandatory)][string[]]$File,
        [Parameter(Mandatory)][string]$Folder
    )

    $path = Resolve-AppFolder -Path $Folder
    $owned = Get-CopiedApp -PackageId $PackageId
    $isOwn = $null -ne $owned -and $owned.Folder -eq $path
    if (-not $isOwn -and (Test-Path -LiteralPath $path)) {
        if (-not (Test-Path -LiteralPath $path -PathType Container) -or
            @(Get-ChildItem -LiteralPath $path -Force).Count) {
            throw "There is already a folder that this package didn't make: $path"
        }
    }
    $new = "$path.packaging-new"
    $old = "$path.packaging-old"
    # Left over from a run that was cut off.
    foreach ($rest in $new, $old) {
        if (Test-Path -LiteralPath $rest) {
            Invoke-FileAction -Action { Remove-Item -LiteralPath $rest -Recurse -Force -ErrorAction Stop }
        }
    }
    try {
        Copy-AppFile -Source $Source -File $File -Destination $new
        Switch-AppFolder -New $new -Path $path -Old $old
    } finally {
        if (Test-Path -LiteralPath $new) { Remove-Item -LiteralPath $new -Recurse -Force }
    }
    $key = "$script:AppList\Packaging.$PackageId"
    if (-not (Test-Path -LiteralPath $key)) { $null = New-Item -Path $key -Force -ErrorAction Stop }
    Set-ItemProperty -LiteralPath $key -Name 'InstallLocation' -Value $path -ErrorAction Stop
    # An earlier version of the package used another folder.
    if ($null -ne $owned -and $owned.Folder -and -not $isOwn) { Remove-AppFolder -Folder $owned.Folder }
}

function Register-CopiedApp {
    <#
    .SYNOPSIS
        Lists the program in Windows as installed. Windows shows no button to remove it, because the package does that.
    .PARAMETER PackageId
        The package's name.
    .PARAMETER Name
        The program's name.
    .PARAMETER Version
        Its version.
    .PARAMETER Publisher
        Its maker.
    .PARAMETER Program
        Full path of the main program.
    .EXAMPLE
        Register-CopiedApp -PackageId 'Sample.App' -Name 'Sample App' -Version '2.0' -Program $path
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$PackageId,
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$Version,
        [AllowNull()][AllowEmptyString()][string]$Publisher,
        [Parameter(Mandatory)][string]$Program
    )

    $key = "$script:AppList\Packaging.$PackageId"
    $folder = (Get-CopiedApp -PackageId $PackageId).Folder
    $size = (Get-ChildItem -LiteralPath $folder -Recurse -Force |
            Where-Object { -not $_.PSIsContainer } | Measure-Object -Property Length -Sum).Sum
    $texts = @{ DisplayName = $Name; Publisher = [string]$Publisher; DisplayIcon = $Program }
    foreach ($text in $texts.GetEnumerator()) {
        Set-ItemProperty -LiteralPath $key -Name $text.Key -Value $text.Value -ErrorAction Stop
    }
    $numbers = @{ NoRemove = 1; NoModify = 1; NoRepair = 1; EstimatedSize = [int][math]::Ceiling($size / 1KB) }
    foreach ($number in $numbers.GetEnumerator()) {
        $value = @{ Name = $number.Key; Value = $number.Value; PropertyType = 'DWord' }
        $null = New-ItemProperty -LiteralPath $key @value -Force -ErrorAction Stop
    }
    # Last, because detection reads it as the proof that everything is there.
    Set-ItemProperty -LiteralPath $key -Name 'DisplayVersion' -Value $Version -ErrorAction Stop
}

function Unregister-CopiedApp {
    <#
    .SYNOPSIS
        Takes the program out of Windows' list of installed apps.
    .PARAMETER PackageId
        The package's name.
    .EXAMPLE
        Unregister-CopiedApp -PackageId 'Sample.App'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$PackageId)

    Remove-Item -LiteralPath "$script:AppList\Packaging.$PackageId" -Recurse -Force -ErrorAction Stop
}

function Copy-RegistryValue {
    <#
    .SYNOPSIS
        Copies the values of a registry key to another key, which it makes again from nothing.
    .PARAMETER From
        The key with the values.
    .PARAMETER To
        The other key.
    .PARAMETER Skip
        A value that stays out.
    .EXAMPLE
        Copy-RegistryValue -From 'HKLM:\SOFTWARE\Sample' -To 'HKLM:\SOFTWARE\Sample 2'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$From, [Parameter(Mandatory)][string]$To, [string]$Skip)

    if (Test-Path -LiteralPath $To) { Remove-Item -LiteralPath $To -Recurse -Force -ErrorAction Stop }
    $null = New-Item -Path $To -Force -ErrorAction Stop
    $key = Get-Item -LiteralPath $From -ErrorAction Stop
    foreach ($name in $key.GetValueNames()) {
        # The unnamed value is not one of ours.
        if (-not $name -or $name -eq $Skip) { continue }
        $value = @{ Name = $name; Value = $key.GetValue($name); PropertyType = $key.GetValueKind($name) }
        $null = New-ItemProperty -LiteralPath $To @value -Force -ErrorAction Stop
    }
}

function Get-SuspendedApp {
    <#
    .SYNOPSIS
        Returns the program that waits in another folder while an installer runs, or nothing: Folder, where it
        belongs, Aside, where it is, and WasInPath.
    .PARAMETER PackageId
        The package's name.
    .EXAMPLE
        Get-SuspendedApp -PackageId 'Sample.App'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$PackageId)

    $path = "$script:SetAside\$PackageId"
    if (-not (Test-Path -LiteralPath $path)) { return }
    $key = Get-Item -LiteralPath $path
    # Written last, so without it the rest may be missing too.
    $wasInPath = $key.GetValue('WasInPath')
    if ($null -eq $wasInPath) { return }
    $folder = [string]$key.GetValue('InstallLocation')
    return [PSCustomObject]@{
        Folder = $folder; WasInPath = $wasInPath -eq 1
        Aside = $(if ($folder) { "$(Resolve-AppFolder -Path $folder).packaging-aside" } else { '' })
    }
}

function Suspend-CopiedApp {
    <#
    .SYNOPSIS
        Moves the program that this package copied out of the way, so an installer finds a clean PC. It can be put back.
    .DESCRIPTION
        What is needed for that is written down first. So a run that was cut off is finished by the next one, which
        calls this again.
    .PARAMETER PackageId
        The package's name.
    .EXAMPLE
        Suspend-CopiedApp -PackageId 'Sample.App'
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)][string]$PackageId)

    if (-not $PSCmdlet.ShouldProcess($PackageId, 'Move out of the way')) { return }
    $entry = "$script:AppList\Packaging.$PackageId"
    $record = "$script:SetAside\$PackageId"
    $app = Get-SuspendedApp -PackageId $PackageId
    if ($null -eq $app) {
        $folder = (Get-CopiedApp -PackageId $PackageId).Folder
        Copy-RegistryValue -From $entry -To $record
        $inPath = @{ Name = 'WasInPath'; Value = [int](Test-MachinePath -Folder $folder); PropertyType = 'DWord' }
        $null = New-ItemProperty -LiteralPath $record @inPath -ErrorAction Stop
        $app = Get-SuspendedApp -PackageId $PackageId
    }
    if ($app.Folder) {
        if (-not (Test-Path -LiteralPath $app.Aside) -and (Test-Path -LiteralPath $app.Folder)) {
            try {
                Invoke-FileAction -Action {
                    Move-Item -LiteralPath $app.Folder -Destination $app.Aside -ErrorAction Stop
                }
            } catch {
                # Nothing has changed yet.
                Remove-SuspendedRecord -PackageId $PackageId
                throw
            }
        }
        $null = Update-MachinePath -Folder $app.Folder -Remove
    }
    if (Test-Path -LiteralPath $entry) { Unregister-CopiedApp -PackageId $PackageId }
}

function Remove-SuspendedRecord {
    <#
    .SYNOPSIS
        Forgets a program that was out of the way, and takes along the keys that are empty then.
    .PARAMETER PackageId
        The package's name.
    .EXAMPLE
        Remove-SuspendedRecord -PackageId 'Sample.App'
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)][string]$PackageId)

    if (-not $PSCmdlet.ShouldProcess($PackageId, 'Forget')) { return }
    Remove-Item -LiteralPath "$script:SetAside\$PackageId" -Recurse -Force -ErrorAction Stop
    # Other packages write here too, so only an empty key goes.
    foreach ($level in $script:SetAside, (Split-Path -Path $script:SetAside -Parent)) {
        $item = Get-Item -LiteralPath $level
        if ($item.ValueCount -or $item.SubKeyCount) { break }
        Remove-Item -LiteralPath $level -ErrorAction Stop
    }
}

function Restore-CopiedApp {
    <#
    .SYNOPSIS
        Puts the program back that Suspend-CopiedApp moved out of the way. Returns whether there was one.
    .DESCRIPTION
        Throws when other files are in its folder now, and changes nothing then.
    .PARAMETER PackageId
        The package's name.
    .EXAMPLE
        Restore-CopiedApp -PackageId 'Sample.App'
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param([Parameter(Mandatory)][string]$PackageId)

    $app = Get-SuspendedApp -PackageId $PackageId
    if ($null -eq $app) { return $false }
    if ($app.Folder -and (Test-Path -LiteralPath $app.Aside)) {
        if (Test-Path -LiteralPath $app.Folder) {
            if (@(Get-ChildItem -LiteralPath $app.Folder -Force).Count) {
                throw "Other files are in $($app.Folder) now, so the earlier program stays in $($app.Aside)"
            }
            Remove-Item -LiteralPath $app.Folder -Force -ErrorAction Stop
        }
        # The installer may have removed a folder around it that was empty.
        $null = New-Item -Path (Split-Path -Path $app.Folder -Parent) -ItemType Directory -Force -ErrorAction Stop
        Invoke-FileAction -Action { Move-Item -LiteralPath $app.Aside -Destination $app.Folder -ErrorAction Stop }
    }
    if ($app.WasInPath) { $null = Update-MachinePath -Folder $app.Folder }
    $record = "$script:SetAside\$PackageId"
    Copy-RegistryValue -From $record -To "$script:AppList\Packaging.$PackageId" -Skip 'WasInPath'
    Remove-SuspendedRecord -PackageId $PackageId
    return $true
}

function Remove-SuspendedApp {
    <#
    .SYNOPSIS
        Removes the program that Suspend-CopiedApp moved out of the way. Returns whether there was one.
    .PARAMETER PackageId
        The package's name.
    .EXAMPLE
        Remove-SuspendedApp -PackageId 'Sample.App'
    #>
    [CmdletBinding(SupportsShouldProcess)]
    [OutputType([bool])]
    param([Parameter(Mandatory)][string]$PackageId)

    $app = Get-SuspendedApp -PackageId $PackageId
    if ($null -eq $app -or -not $PSCmdlet.ShouldProcess($app.Aside, 'Remove')) { return $false }
    if ($app.Folder) {
        if (Test-Path -LiteralPath $app.Aside) {
            Invoke-FileAction -Action { Remove-Item -LiteralPath $app.Aside -Recurse -Force -ErrorAction Stop }
        }
        Remove-EmptyParent -Path $app.Folder
    }
    Remove-SuspendedRecord -PackageId $PackageId
    return $true
}

function Get-ChangedPath {
    <#
    .SYNOPSIS
        Returns the text of the PATH variable with a folder added at the end, or without it.
    .PARAMETER Text
        The text now, with its variables.
    .PARAMETER Folder
        The folder.
    .PARAMETER Remove
        Take it out instead.
    .EXAMPLE
        Get-ChangedPath -Text '%SystemRoot%;D:\Apps' -Folder 'D:\Tools'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)][AllowEmptyString()][string]$Text,
        [Parameter(Mandatory)][string]$Folder,
        [switch]$Remove
    )

    $parts = $Text.Split(';')
    $others = @($parts | Where-Object {
            [System.Environment]::ExpandEnvironmentVariables($_).Trim(' "').TrimEnd('\') -ne $Folder
        })
    if ($Remove) {
        if ($others.Count -eq $parts.Count) { return $Text }
        return $others -join ';'
    }
    if ($others.Count -ne $parts.Count) { return $Text }
    if (-not $Text) { return $Folder }
    return "$($Text.TrimEnd(';'));$Folder"
}

function Get-MachinePath {
    <#
    .SYNOPSIS
        Returns the text of the PC's PATH, with its variables.
    .PARAMETER Key
        The open registry key that holds it.
    .EXAMPLE
        Get-MachinePath -Key $key
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][Microsoft.Win32.RegistryKey]$Key)

    # Without filling in the variables, or %SystemRoot% would be replaced for good.
    return [string]$Key.GetValue('Path', '', [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
}

function Test-MachinePath {
    <#
    .SYNOPSIS
        Says whether a folder is in the PATH of the PC.
    .PARAMETER Folder
        The folder.
    .EXAMPLE
        Test-MachinePath -Folder 'C:\Program Files\Sample App'
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param([Parameter(Mandatory)][AllowEmptyString()][string]$Folder)

    if (-not $Folder) { return $false }
    $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey($script:MachineEnvironment)
    if ($null -eq $key) { throw 'Windows has no place for the PATH of the PC' }
    try {
        $text = Get-MachinePath -Key $key
        return (Get-ChangedPath -Text $text -Folder $Folder -Remove) -ne $text
    } finally {
        $key.Dispose()
    }
}

function Update-MachinePath {
    <#
    .SYNOPSIS
        Adds a folder to the PATH of the PC, or takes it out. Returns whether that changed anything.
    .PARAMETER Folder
        The folder.
    .PARAMETER Remove
        Take it out instead.
    .EXAMPLE
        Update-MachinePath -Folder 'C:\Program Files\Sample App'
    #>
    [CmdletBinding(SupportsShouldProcess)]
    [OutputType([bool])]
    param([Parameter(Mandatory)][string]$Folder, [switch]$Remove)

    $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey($script:MachineEnvironment, $true)
    if ($null -eq $key) { throw 'Windows has no place for the PATH of the PC' }
    try {
        $text = Get-MachinePath -Key $key
        $changed = Get-ChangedPath -Text $text -Folder $Folder -Remove:$Remove
        if ($changed -eq $text) { return $false }
        if (-not $PSCmdlet.ShouldProcess('PATH', 'Update')) { return $false }
        $key.SetValue('Path', $changed, [Microsoft.Win32.RegistryValueKind]::ExpandString)
        if ((Get-MachinePath -Key $key) -ne $changed) { throw 'The PATH was not saved' }
    } finally {
        $key.Dispose()
    }
    # Removing a variable that is not there makes .NET tell every open window that the variables changed.
    [System.Environment]::SetEnvironmentVariable('PACKAGING_NOT_THERE', $null, 'Machine')
    return $true
}

Export-ModuleMember -Function Resolve-AppFolder, Get-CopiedApp, Install-AppFolder,
Remove-AppFolder, Register-CopiedApp, Unregister-CopiedApp, Get-SuspendedApp, Suspend-CopiedApp,
Restore-CopiedApp, Remove-SuspendedApp, Get-ChangedPath, Update-MachinePath
