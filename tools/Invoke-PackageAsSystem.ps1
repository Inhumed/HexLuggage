#Requires -Version 5.1
<#
.SYNOPSIS
    Runs a finished package as SYSTEM, the account that BMC and Intune use, and returns the package's exit code.

.DESCRIPTION
    Uses a one-time scheduled task, so it needs administrator rights. The package shows no window; read its log.
    This is close to what BMC and Intune do, but it does not prove that either of them starts it the same way.

.PARAMETER PackageFolder
    The package folder that holds Invoke-Package.ps1.

.PARAMETER Arguments
    The arguments for the package, as one text.

.PARAMETER Use32Bit
    Starts 32-bit PowerShell, as some tools do. The package then switches to 64-bit by itself.

.EXAMPLE
    .\Invoke-PackageAsSystem.ps1 -PackageFolder 'C:\Test\Google.Chrome' -Arguments '-Action Install -Execute'
#>
[CmdletBinding()]
param(
    [ValidateNotNullOrEmpty()][string]$PackageFolder = '.',
    [ValidateNotNullOrEmpty()][string]$Arguments = '-Action Detect',
    [switch]$Use32Bit
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-StartCommand {
    <#
    .SYNOPSIS
        Returns the arguments for a PowerShell that starts a program, waits for it and saves its exit code in a file.
    .DESCRIPTION
        When the program does not start, the file holds the reason instead.
    .PARAMETER FilePath
        The program.
    .PARAMETER Arguments
        The program's arguments, as one text.
    .PARAMETER ResultPath
        The file for the exit code.
    .EXAMPLE
        Get-StartCommand -FilePath 'C:\Windows\System32\whoami.exe' -Arguments '/all' -ResultPath 'C:\Test\code.txt'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)][string]$FilePath,
        [Parameter(Mandatory)][string]$Arguments,
        [Parameter(Mandatory)][string]$ResultPath
    )

    $quoted = @($FilePath, $Arguments, $ResultPath | ForEach-Object { "'" + ($_ -replace "'", "''") + "'" })
    # Reading the handle first makes .NET keep the exit code. The rename makes the file appear with its text in it.
    $command = @"
`$ErrorActionPreference = 'Stop'
try {
    `$process = Start-Process -FilePath $($quoted[0]) -ArgumentList $($quoted[1]) -PassThru -WindowStyle Hidden
    `$null = `$process.Handle
    `$process.WaitForExit()
    `$answer = `$process.ExitCode
} catch { `$answer = `$_.Exception.Message }
Set-Content -LiteralPath ($($quoted[2]) + '.new') -Value `$answer -Encoding ASCII
Move-Item -LiteralPath ($($quoted[2]) + '.new') -Destination $($quoted[2])
"@
    $encoded = [System.Convert]::ToBase64String([System.Text.Encoding]::Unicode.GetBytes($command))
    return "-NoProfile -NonInteractive -EncodedCommand $encoded"
}

function Wait-ExitCode {
    <#
    .SYNOPSIS
        Waits for the file with the exit code and returns the code. Anything else than a whole number is an error.
    .PARAMETER ResultPath
        The file, from Get-StartCommand.
    .PARAMETER TaskName
        The task that writes it.
    .PARAMETER TimeoutMinutes
        How long to wait.
    .EXAMPLE
        Wait-ExitCode -ResultPath 'C:\Test\code.txt' -TaskName 'PackageTest' -TimeoutMinutes 90
    #>
    [CmdletBinding()]
    [OutputType([int])]
    param(
        [Parameter(Mandatory)][string]$ResultPath,
        [Parameter(Mandatory)][string]$TaskName,
        [Parameter(Mandatory)][int]$TimeoutMinutes
    )

    $deadline = (Get-Date).AddMinutes($TimeoutMinutes)
    $secondsEnded = 0
    while ($true) {
        # Asked before the file, so a file that appears in between is not missed.
        $last = (Get-ScheduledTaskInfo -TaskName $TaskName).LastTaskResult
        try {
            if (Test-Path -LiteralPath $ResultPath) {
                $text = "$(Get-Content -LiteralPath $ResultPath -Raw -ErrorAction Stop)".Trim()
                # [int] would turn an empty text into 0, which looks like success.
                if ($text -match '^-?\d+$') { return [int]$text }
                throw "The package gave no exit code. Instead: '$text'"
            }
        } catch [System.IO.IOException] {
            # A virus scanner can hold a new file for a moment.
            Write-Verbose -Message "Trying again: $($_.Exception.Message)"
        }
        # 267011 means it has not started yet, and 267009 that it is still running. Windows can be late with both.
        if ($last -in 267011, 267009) { $secondsEnded = 0 } else { $secondsEnded++ }
        if ($secondsEnded -gt 30) { throw "The task ended, but no exit code could be read. Its own result: $last" }
        if ((Get-Date) -gt $deadline) { throw "The package was still running after $TimeoutMinutes minutes" }
        Start-Sleep -Seconds 1
    }
}

function Invoke-PackageAsSystem {
    <#
    .SYNOPSIS
        Runs a package as SYSTEM through a one-time scheduled task and returns its exit code.
    .PARAMETER PackageFolder
        The package folder.
    .PARAMETER Arguments
        The arguments for the package, as one text.
    .PARAMETER Use32Bit
        Starts 32-bit PowerShell.
    .PARAMETER TimeoutMinutes
        How long to wait for the package.
    .EXAMPLE
        Invoke-PackageAsSystem -PackageFolder 'C:\Test\Google.Chrome' -Arguments '-Action Detect'
    #>
    [CmdletBinding()]
    [OutputType([int])]
    param(
        [Parameter(Mandatory)][string]$PackageFolder,
        [Parameter(Mandatory)][string]$Arguments,
        [switch]$Use32Bit,
        [int]$TimeoutMinutes = 90
    )

    $wrapper = Join-Path -Path (Get-Item -LiteralPath $PackageFolder).FullName -ChildPath 'Invoke-Package.ps1'
    if (-not (Test-Path -LiteralPath $wrapper)) { throw "There is no package here: $wrapper" }
    $folder = 'System32'
    if ($Use32Bit) { $folder = 'SysWOW64' }
    $place = 'WindowsPowerShell\v1.0\powershell.exe'
    $powerShell = Join-Path -Path $env:SystemRoot -ChildPath "$folder\$place"
    $text = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File `"$wrapper`" $Arguments"

    $name = "PackageTest-$([guid]::NewGuid())"
    # Not the task's own last result: that can still say 0 at the moment the package ends.
    $resultPath = Join-Path -Path ([System.IO.Path]::GetTempPath()) -ChildPath "$name.txt"
    $start = Get-StartCommand -FilePath $powerShell -Arguments $text -ResultPath $resultPath
    $action = New-ScheduledTaskAction -Execute (Join-Path $env:SystemRoot "System32\$place") -Argument $start
    $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
    $null = Register-ScheduledTask -TaskName $name -Action $action -Settings $settings -User 'SYSTEM' -RunLevel Highest
    try {
        Start-ScheduledTask -TaskName $name
        return Wait-ExitCode -ResultPath $resultPath -TaskName $name -TimeoutMinutes $TimeoutMinutes
    } finally {
        Unregister-ScheduledTask -TaskName $name -Confirm:$false
        # A file that is left in the Temp folder must not hide the result.
        try { if (Test-Path -LiteralPath $resultPath) { Remove-Item -LiteralPath $resultPath -ErrorAction Stop } }
        catch { Write-Warning "This file is left: $resultPath. $($_.Exception.Message)" }
    }
}

# Run only when executed, not when dot-sourced by tests.
if ($MyInvocation.InvocationName -ne '.') {
    $exitCode = Invoke-PackageAsSystem -PackageFolder $PackageFolder -Arguments $Arguments -Use32Bit:$Use32Bit
    Write-Output "Exit code: $exitCode"
    exit $exitCode
}
