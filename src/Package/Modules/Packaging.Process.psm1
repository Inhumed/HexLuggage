#Requires -Version 5.1
<#
.SYNOPSIS
    Runs a program or script with a time limit, as this account or as the signed-in user, and returns its exit code.
#>
Set-StrictMode -Version Latest

# How long Windows Installer gets to undo an install that was stopped.
$script:RollbackSeconds = 300

function Get-ScriptCommand {
    <#
    .SYNOPSIS
        Returns the program and arguments that run a script in Windows PowerShell 5.1.

    .PARAMETER Path
        Full path of the script.

    .PARAMETER Arguments
        Extra argument text for the script, already quoted where needed.

    .PARAMETER Hidden
        Hides the window, for a script that runs as the signed-in user.

    .EXAMPLE
        Get-ScriptCommand -Path 'D:\Package\Scripts\Set-Sample.ps1' -Arguments '-Mode Fast'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Path,
        [AllowNull()][AllowEmptyString()][string]$Arguments = '',
        [switch]$Hidden
    )

    $folder = Join-Path -Path ([System.Environment]::SystemDirectory) -ChildPath 'WindowsPowerShell\v1.0'
    $window = ''
    if ($Hidden) { $window = '-WindowStyle Hidden ' }
    $text = '-NoProfile -NonInteractive {0}-ExecutionPolicy Bypass -File "{1}" {2}' -f $window, $Path, $Arguments
    return [PSCustomObject]@{
        FilePath = Join-Path -Path $folder -ChildPath 'powershell.exe'
        Arguments = $text.Trim()
    }
}

function Invoke-TimedProcess {
    <#
    .SYNOPSIS
        Runs a program without a window, waits for it, and returns ExitCode, TimedOut and StillWorking.

    .DESCRIPTION
        When the time limit passes, the program and everything it started are ended, and ExitCode is empty. For
        msiexec, the work is done by a Windows service. There, only the programs that the install waits for are ended,
        so Windows Installer fails and undoes the install itself. StillWorking is true when it did not finish that.

    .PARAMETER FilePath
        Full path of the program.

    .PARAMETER Arguments
        The argument text, already quoted where needed.

    .PARAMETER TimeoutSeconds
        How long to wait.

    .EXAMPLE
        Invoke-TimedProcess -FilePath 'D:\Tools\setup.exe' -Arguments '/quiet' -TimeoutSeconds 600
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$FilePath,
        [AllowEmptyString()][string]$Arguments = '',
        [Parameter(Mandatory)][ValidateRange(1, 86400)][int]$TimeoutSeconds
    )

    $startInfo = New-Object -TypeName System.Diagnostics.ProcessStartInfo -ArgumentList $FilePath, $Arguments
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true

    $process = [System.Diagnostics.Process]::Start($startInfo)
    try {
        $finished = $process.WaitForExit($TimeoutSeconds * 1000)
        $exitCode = $null
        $stillWorking = $false
        if ($finished) {
            $exitCode = $process.ExitCode
        } else {
            if ((Split-Path -Path $FilePath -Leaf) -eq 'msiexec.exe') {
                $stillWorking = -not (Stop-Install -Process $process)
            }
            Close-ProcessTree -Process $process
        }
        return [PSCustomObject]@{ ExitCode = $exitCode; TimedOut = (-not $finished); StillWorking = $stillWorking }
    } finally {
        $process.Dispose()
    }
}

function Get-ChildProcessId {
    <#
    .SYNOPSIS
        Returns the ids of every program that a program started, and what those started, deepest last.

    .PARAMETER ProcessId
        The program to start from.

    .PARAMETER StartTime
        When that program started. Windows reuses ids, so an older program can't be its child.

    .EXAMPLE
        Get-ChildProcessId -ProcessId 1234 -StartTime $process.StartTime
    #>
    [CmdletBinding()]
    [OutputType([int])]
    param([Parameter(Mandatory)][int]$ProcessId, [Parameter(Mandatory)][datetime]$StartTime)

    $all = @(Get-CimInstance -ClassName Win32_Process -Property ProcessId, ParentProcessId, CreationDate)
    $found = New-Object -TypeName 'System.Collections.Generic.List[int]'
    $toCheck = New-Object -TypeName 'System.Collections.Generic.Queue[int]'
    $toCheck.Enqueue($ProcessId)
    while ($toCheck.Count -gt 0) {
        $parentId = $toCheck.Dequeue()
        foreach ($child in $all) {
            $isChild = $child.ParentProcessId -eq $parentId -and $child.CreationDate -ge $StartTime.AddSeconds(-1)
            if ($isChild -and $child.ProcessId -ne $ProcessId -and -not $found.Contains([int]$child.ProcessId)) {
                $found.Add([int]$child.ProcessId)
                $toCheck.Enqueue([int]$child.ProcessId)
            }
        }
    }
    return $found.ToArray()
}

function Stop-Install {
    <#
    .SYNOPSIS
        Ends the programs that a stuck MSI install waits for, and returns whether Windows Installer then finished.

    .DESCRIPTION
        Ending msiexec itself would leave the install running in the Windows Installer service, and block every other
        MSI on the PC. Windows runs one MSI at a time, so what the service started since then belongs to this install.

    .PARAMETER Process
        The msiexec that asked for the install.

    .EXAMPLE
        Stop-Install -Process $process
    #>
    [CmdletBinding(SupportsShouldProcess)]
    [OutputType([bool])]
    param([Parameter(Mandatory)][System.Diagnostics.Process]$Process)

    if (-not $PSCmdlet.ShouldProcess('Windows Installer', 'Stop the install')) { return $false }
    try {
        $service = Get-CimInstance -ClassName Win32_Service -Filter "Name = 'msiserver'"
        if ($service.ProcessId) {
            $children = @(Get-ChildProcessId -ProcessId $service.ProcessId -StartTime $Process.StartTime)
            foreach ($id in $children) { Stop-Process -Id $id -Force -ErrorAction SilentlyContinue }
        }
    } catch {
        Write-Warning "Could not end what the install waits for: $($_.Exception.Message)"
    }
    return $Process.WaitForExit($script:RollbackSeconds * 1000)
}

function Close-ProcessTree {
    <#
    .SYNOPSIS
        Ends a program that is still running, and every program it started.

    .PARAMETER Process
        The program to end.

    .EXAMPLE
        Close-ProcessTree -Process $process
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][System.Diagnostics.Process]$Process)

    if ($Process.HasExited) { return }
    try {
        $children = @(Get-ChildProcessId -ProcessId $Process.Id -StartTime $Process.StartTime)
        $Process.Kill()
        $null = $Process.WaitForExit(10000)
        foreach ($id in $children) { Stop-Process -Id $id -Force -ErrorAction SilentlyContinue }
    } catch {
        # It can finish by itself between the time limit and this call.
        Write-Warning "Could not end the program: $($_.Exception.Message)"
    }
}

function Get-SignedInUser {
    <#
    .SYNOPSIS
        Returns Name and Sid of the user who is signed in, or nothing. The user at the screen comes before remote ones.

    .EXAMPLE
        Get-SignedInUser
    #>
    [CmdletBinding()]
    param()

    # Everyone with a desktop has an Explorer, also over Remote Desktop.
    $desktops = @(Get-CimInstance -ClassName Win32_Process -Filter "Name = 'explorer.exe'")
    $users = foreach ($desktop in $desktops) {
        $owner = Invoke-CimMethod -InputObject $desktop -MethodName GetOwner
        $sid = Invoke-CimMethod -InputObject $desktop -MethodName GetOwnerSid
        if ($owner.User -and $sid.Sid) {
            [PSCustomObject]@{ Name = "$($owner.Domain)\$($owner.User)"; Sid = $sid.Sid }
        }
    }
    $atScreen = (Get-CimInstance -ClassName Win32_ComputerSystem).UserName
    return $users | Sort-Object -Property { $_.Name -ne $atScreen } | Select-Object -First 1
}

function Invoke-TimedProcessAsUser {
    <#
    .SYNOPSIS
        Runs a program as the signed-in user, without extra rights, and returns ExitCode, TimedOut and
        StillWorking.

    .DESCRIPTION
        Uses a one-time scheduled task, which needs administrator rights but not the user's password.

    .PARAMETER User
        The user, from Get-SignedInUser.

    .PARAMETER FilePath
        Full path of the program.

    .PARAMETER Arguments
        The argument text, already quoted where needed.

    .PARAMETER TimeoutSeconds
        How long to wait.

    .EXAMPLE
        Invoke-TimedProcessAsUser -User $user -FilePath 'D:\Tools\setup.exe' -Arguments '/S' -TimeoutSeconds 600
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][object]$User,
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$FilePath,
        [AllowEmptyString()][string]$Arguments = '',
        [Parameter(Mandatory)][ValidateRange(1, 86400)][int]$TimeoutSeconds
    )

    $actionArguments = @{ Execute = $FilePath }
    if ($Arguments) { $actionArguments.Argument = $Arguments }
    $taskArguments = @{
        TaskName = "Packaging-$([guid]::NewGuid())"
        Action = New-ScheduledTaskAction @actionArguments
        Principal = New-ScheduledTaskPrincipal -UserId $User.Sid -LogonType Interactive -RunLevel Limited
        Settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
    }
    $name = $taskArguments.TaskName
    $null = Register-ScheduledTask @taskArguments
    try {
        Start-ScheduledTask -TaskName $name
        $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
        do {
            Start-Sleep -Seconds 1
            $result = (Get-ScheduledTaskInfo -TaskName $name).LastTaskResult
            # 267011 means it has not started yet, and 267009 that it is still running.
            $isBusy = $result -in 267011, 267009
        } while ($isBusy -and (Get-Date) -lt $deadline)
        if ($isBusy) {
            Stop-ScheduledTask -TaskName $name
            return [PSCustomObject]@{ ExitCode = $null; TimedOut = $true; StillWorking = $false }
        }
        # The task reports an unsigned number, so a program's -1 arrives as 4294967295.
        $exitCode = [System.BitConverter]::ToInt32([System.BitConverter]::GetBytes([uint32]$result), 0)
        return [PSCustomObject]@{ ExitCode = $exitCode; TimedOut = $false; StillWorking = $false }
    } finally {
        Unregister-ScheduledTask -TaskName $name -Confirm:$false
    }
}

Export-ModuleMember -Function Get-ScriptCommand, Invoke-TimedProcess, Get-SignedInUser, Invoke-TimedProcessAsUser
