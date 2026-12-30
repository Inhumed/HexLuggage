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
    $powerShell = Join-Path -Path $env:SystemRoot -ChildPath "$folder\WindowsPowerShell\v1.0\powershell.exe"
    $text = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File `"$wrapper`" $Arguments"

    $name = "PackageTest-$([guid]::NewGuid())"
    $action = New-ScheduledTaskAction -Execute $powerShell -Argument $text
    $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
    $null = Register-ScheduledTask -TaskName $name -Action $action -Settings $settings -User 'SYSTEM' -RunLevel Highest
    try {
        Start-ScheduledTask -TaskName $name
        $deadline = (Get-Date).AddMinutes($TimeoutMinutes)
        # 267009 means running and 267011 means not started yet.
        do {
            Start-Sleep -Seconds 1
            $result = (Get-ScheduledTaskInfo -TaskName $name).LastTaskResult
        } while ($result -in 267009, 267011 -and (Get-Date) -lt $deadline)
        if ($result -in 267009, 267011) { throw "The package was still running after $TimeoutMinutes minutes" }
        # The task reports an unsigned number, so -1 arrives as 4294967295.
        return [System.BitConverter]::ToInt32([System.BitConverter]::GetBytes([uint32]$result), 0)
    } finally {
        Unregister-ScheduledTask -TaskName $name -Confirm:$false
    }
}

# Run only when executed, not when dot-sourced by tests.
if ($MyInvocation.InvocationName -ne '.') {
    $exitCode = Invoke-PackageAsSystem -PackageFolder $PackageFolder -Arguments $Arguments -Use32Bit:$Use32Bit
    Write-Output "Exit code: $exitCode"
    exit $exitCode
}
