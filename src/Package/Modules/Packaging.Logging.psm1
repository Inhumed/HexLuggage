#Requires -Version 5.1
<#
.SYNOPSIS
    Writes one log file per run, in one fixed line format.

.DESCRIPTION
    Open-PackageLog creates the file, Write-PackageLog adds a line. Every line is also shown on screen.
    A log that cannot be written never stops the caller's work: it is reported as a warning instead.

    The file stays open until Close-PackageLog. While it is, Windows lets nobody rename or replace the folders above it.
#>
Set-StrictMode -Version Latest

Import-Module -Name (Join-Path -Path $PSScriptRoot -ChildPath 'Packaging.Rights.psm1')

$script:LogPath = $null
$script:LogWriter = $null
# What went wrong before there was a log. It follows the first line.
$script:Notes = @()

function Open-PackageLog {
    <#
    .SYNOPSIS
        Creates a new log file and returns its full path.

    .DESCRIPTION
        Falls back to the temp folder, with a warning, when the log folder cannot be used.

    .PARAMETER Protected
        Makes sure that only administrators can change the log folder. For a run with administrator rights: a user who
        can change it could make that run write somewhere else.

    .PARAMETER Folder
        Folder for the log. It is created if it is missing.

    .PARAMETER Name
        Start of the file name. The date and time are added to it.

    .EXAMPLE
        Open-PackageLog -Folder 'D:\Logs\Sample.App' -Name 'Sample.App-HL-Install'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Folder,
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Name,
        [switch]$Protected
    )

    Close-PackageLog
    $script:Notes = @()
    $baseName = '{0}-{1}' -f $Name, (Get-Date -Format 'yyyyMMdd_HHmmss')
    try {
        $script:LogPath = Add-LogFile -Folder $Folder -BaseName $baseName -Protected:$Protected
    } catch {
        $fallback = [System.IO.Path]::GetTempPath()
        # Every user can write in the temp folder of SYSTEM, so there the log needs a folder of its own.
        if ($Protected) { $fallback = Join-Path -Path $fallback -ChildPath "Packaging-$([guid]::NewGuid())" }
        $note = "Could not write a log in '$Folder': $($_.Exception.Message) Using '$fallback' instead."
        Write-Warning $note
        $script:Notes += $note
        $script:LogPath = Add-LogFile -Folder $fallback -BaseName $baseName -Protected:$Protected
    }
    return $script:LogPath
}

function Add-LogFile {
    <#
    .SYNOPSIS
        Creates and opens a log file that does not overwrite an earlier one, and returns its path.

    .PARAMETER Folder
        Folder for the file.

    .PARAMETER BaseName
        File name without the extension.

    .PARAMETER Protected
        Makes sure that only administrators can change the folder.

    .EXAMPLE
        Add-LogFile -Folder 'D:\Logs' -BaseName 'Sample.App-HL-Install-20260102_030405'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)][string]$Folder,
        [Parameter(Mandatory)][string]$BaseName,
        [switch]$Protected
    )

    if ($Protected) {
        $aside = Initialize-ProtectedFolder -Path $Folder
        if ($aside) {
            $script:Notes += "$Folder was a link, or was made by somebody without administrator rights. So a new one " +
            "was made, and the old one is now called $aside"
        }
    } else {
        $null = New-Item -Path $Folder -ItemType Directory -Force -ErrorAction Stop
    }
    # Windows Installer's own log gets the same name with -msi, so that one must be free too.
    $taken = @(Get-ChildItem -LiteralPath $Folder -Force -ErrorAction Stop | ForEach-Object { $_.Name })
    $name = $BaseName
    $number = 2
    while (@($taken | Where-Object { $_ -eq "$name.log" -or $_.StartsWith("$name-") }).Count) {
        $name = "$BaseName-$number"
        $number++
    }
    $path = Join-Path -Path $Folder -ChildPath "$name.log"
    $file = New-Object -TypeName System.IO.FileStream -ArgumentList $path, 'CreateNew', 'Write', 'Read'
    $encoding = New-Object -TypeName System.Text.UTF8Encoding -ArgumentList $true
    $script:LogWriter = New-Object -TypeName System.IO.StreamWriter -ArgumentList $file, $encoding
    $script:LogWriter.AutoFlush = $true
    if ($Protected) {
        # Again, because only the open file keeps the folders above it in their place.
        try { Assert-ProtectedFolder -Path $Folder } catch {
            Close-PackageLog
            throw
        }
    }
    return $path
}

function Write-PackageLog {
    <#
    .SYNOPSIS
        Adds one line to the open log and shows it on screen.

    .PARAMETER Message
        What happened. Line breaks become spaces, so one event stays on one line.

    .PARAMETER Level
        Info, Success, Warning or Error.

    .PARAMETER Component
        The script or function that reports it.

    .EXAMPLE
        Write-PackageLog -Message 'Detection: the app is present' -Component 'Invoke-Package'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][AllowEmptyString()][string]$Message,
        [ValidateSet('Info', 'Success', 'Warning', 'Error')][string]$Level = 'Info',
        [string]$Component = 'Invoke-Package'
    )

    $oneLine = $Message -replace '\s*[\r\n]+\s*', ' '
    $line = '{0} [{1}] [{2}] {3}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Level, $Component, $oneLine
    Write-Information -MessageData $line -InformationAction Continue

    if ($script:LogWriter) {
        try {
            $script:LogWriter.WriteLine($line)
        } catch {
            Write-Warning "Could not write to the log: $($_.Exception.Message)"
        }
    }
    $notes = $script:Notes
    $script:Notes = @()
    foreach ($note in $notes) { Write-PackageLog -Level Warning -Message $note -Component $Component }
}

function Close-PackageLog {
    <#
    .SYNOPSIS
        Stops writing to the current log file.

    .EXAMPLE
        Close-PackageLog
    #>
    [CmdletBinding()]
    param()

    if ($script:LogWriter) { $script:LogWriter.Dispose() }
    $script:LogWriter = $null
    $script:LogPath = $null
}

Export-ModuleMember -Function Open-PackageLog, Write-PackageLog, Close-PackageLog
