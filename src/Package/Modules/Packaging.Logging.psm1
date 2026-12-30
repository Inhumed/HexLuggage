#Requires -Version 5.1
<#
.SYNOPSIS
    Writes one log file per run, in one fixed line format.

.DESCRIPTION
    Open-PackageLog creates the file, Write-PackageLog adds a line. Every line is also shown on screen.
    A log that cannot be written never stops the caller's work: it is reported as a warning instead.
#>
Set-StrictMode -Version Latest

$script:LogPath = $null

function Open-PackageLog {
    <#
    .SYNOPSIS
        Creates a new log file and returns its full path.

    .DESCRIPTION
        Falls back to the temp folder, with a warning, when the log folder cannot be used.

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
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Name
    )

    $baseName = '{0}-{1}' -f $Name, (Get-Date -Format 'yyyyMMdd_HHmmss')
    try {
        $script:LogPath = Add-LogFile -Folder $Folder -BaseName $baseName
    } catch {
        $fallback = [System.IO.Path]::GetTempPath()
        Write-Warning "Could not write a log in '$Folder': $($_.Exception.Message) Using '$fallback' instead."
        $script:LogPath = Add-LogFile -Folder $fallback -BaseName $baseName
    }
    return $script:LogPath
}

function Add-LogFile {
    <#
    .SYNOPSIS
        Creates an empty log file that does not overwrite an earlier one, and returns its path.

    .PARAMETER Folder
        Folder for the file.

    .PARAMETER BaseName
        File name without the extension.

    .EXAMPLE
        Add-LogFile -Folder 'D:\Logs' -BaseName 'Sample.App-HL-Install-20260102_030405'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)][string]$Folder,
        [Parameter(Mandatory)][string]$BaseName
    )

    $null = New-Item -Path $Folder -ItemType Directory -Force -ErrorAction Stop
    $path = Join-Path -Path $Folder -ChildPath "$BaseName.log"
    $number = 2
    while (Test-Path -LiteralPath $path) {
        $path = Join-Path -Path $Folder -ChildPath "$BaseName-$number.log"
        $number++
    }
    $null = New-Item -Path $path -ItemType File -ErrorAction Stop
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

    if ($script:LogPath) {
        try {
            Add-Content -LiteralPath $script:LogPath -Value $line -Encoding UTF8 -ErrorAction Stop
        } catch {
            Write-Warning "Could not write to the log: $($_.Exception.Message)"
        }
    }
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

    $script:LogPath = $null
}

Export-ModuleMember -Function Open-PackageLog, Write-PackageLog, Close-PackageLog
