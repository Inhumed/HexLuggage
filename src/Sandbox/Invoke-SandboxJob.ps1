#Requires -Version 5.1
<#
.SYNOPSIS
    Does one job inside Windows Sandbox for the packaging tool: tests a package, asks an installer for its help,
    lets a maker's program download its files, or starts a program of a plugin.

.DESCRIPTION
    The tool starts Windows Sandbox with three folders, and Windows runs this script in it:
      Job     this script and Job.json, which says what to do. Read-only.
      Input   the package or the installer. Read-only.
      Result  Result.json, and the logs of a tested package. The tool waits for it.
      Files   only for a download: what the program downloaded.
    Test    Copies the package to C:\Install, as BMC does, and runs its actions. The sandbox stays open, so the
            packager can look at the app.
    Help    Starts the installer with /? and similar arguments, and reads the text it prints or shows. An installer may
            ignore them and start to install, so this must never run on a real PC. Then it closes the sandbox.
    Download
            Starts the maker's program with the arguments of a rule, and hands over the files it downloaded. This job
            always has internet. Then it closes the sandbox.
    Program
            Starts a program that came with the job, such as the one of a plugin that looks at what an installer
            changes. It works with the package and writes its own results. Then it closes the sandbox.
    The script refuses to run anywhere else than in Windows Sandbox.

.PARAMETER JobFolder
    The folder with Job.json. Without it, the folder of this script.

.PARAMETER InputFolder
    The folder with the package or the installer.

.PARAMETER ResultFolder
    The folder that gets the result.

.PARAMETER FilesFolder
    The folder that gets the downloaded files.

.EXAMPLE
    .\Invoke-SandboxJob.ps1

.NOTES
    Exit codes: 0 done, 2 could not run. Result.json has the details.
#>
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSReviewUnusedParameter', '',
    Justification = 'The functions use them.')]
[CmdletBinding()]
param(
    [string]$JobFolder,
    [string]$InputFolder = "$env:SystemDrive\Packager\Input",
    [string]$ResultFolder = "$env:SystemDrive\Packager\Result",
    [string]$FilesFolder = "$env:SystemDrive\Packager\Files"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Not as a default value: with powershell.exe -File, Windows PowerShell 5.1 fills in $PSScriptRoot only after those.
if (-not $JobFolder) { $JobFolder = $PSScriptRoot }

# The account that Windows Sandbox signs in with.
$script:SandboxUser = 'WDAGUtilityAccount'
$script:InstallRoot = "$env:SystemDrive\Install"
# Short, because these files can have very long names.
$script:DownloadFolder = "$env:SystemDrive\Download"
$script:ProgramFolder = "$env:SystemDrive\Packager\Program"
$script:HelpArguments = '/?', '/help', '-h', '--help'
$script:HelpSeconds = 20

function Write-Result {
    <#
    .SYNOPSIS
        Writes Result.json under another name first, so the tool never reads half a file.
    .PARAMETER Result
        What goes into it.
    .EXAMPLE
        Write-Result -Result @{ error = 'It did not start' }
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][object]$Result)

    $path = Join-Path $ResultFolder 'Result.json'
    ConvertTo-Json -InputObject $Result -Depth 6 | Set-Content -LiteralPath "$path.new" -Encoding UTF8
    Move-Item -LiteralPath "$path.new" -Destination $path -Force
}

function Get-InstalledApp {
    <#
    .SYNOPSIS
        Lists the apps that Windows shows as installed.
    .EXAMPLE
        Get-InstalledApp
    #>
    [CmdletBinding()]
    param()

    $places = 'HKLM:\SOFTWARE', 'HKLM:\SOFTWARE\WOW6432Node', 'HKCU:\SOFTWARE'
    foreach ($place in $places) {
        $path = "$place\Microsoft\Windows\CurrentVersion\Uninstall"
        if (-not (Test-Path -LiteralPath $path)) { continue }
        foreach ($key in Get-ChildItem -LiteralPath $path) {
            $name = [string]$key.GetValue('DisplayName')
            # Windows hides parts of a larger app in the same way.
            if (-not $name -or $key.GetValue('SystemComponent') -eq 1) { continue }
            [PSCustomObject]@{
                key = "$place\$($key.PSChildName)"; name = $name; version = [string]$key.GetValue('DisplayVersion')
                publisher = [string]$key.GetValue('Publisher')
            }
        }
    }
}

function Invoke-PackageRun {
    <#
    .SYNOPSIS
        Runs one action of the package and compares its exit code with the ones that are right.
    .PARAMETER Title
        What the packager reads.
    .PARAMETER Folder
        The package on this PC.
    .PARAMETER Action
        Detect, Install, Uninstall or Repair.
    .PARAMETER Expected
        The exit codes that are right.
    .PARAMETER Execute
        Makes it a real run.
    .EXAMPLE
        Invoke-PackageRun -Title 'Install' -Folder 'C:\Install\A.B' -Action Install -Expected 0, 3010 -Execute
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Title,
        [Parameter(Mandatory)][string]$Folder,
        [Parameter(Mandatory)][string]$Action,
        [Parameter(Mandatory)][int[]]$Expected,
        [switch]$Execute
    )

    $arguments = '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File',
    "`"$Folder\Invoke-Package.ps1`"", '-Action', $Action
    if ($Execute) { $arguments += '-Execute' }
    $started = Get-Date
    # No time limit here: the package has its own, and the tool stops waiting at some point.
    $process = Start-Process -FilePath 'powershell.exe' -ArgumentList $arguments -Wait -PassThru -WindowStyle Hidden
    [PSCustomObject]@{
        title = $Title; exitCode = $process.ExitCode; passed = $process.ExitCode -in $Expected
        expected = $Expected -join ' or '; seconds = [int]((Get-Date) - $started).TotalSeconds
    }
}

function Test-Package {
    <#
    .SYNOPSIS
        Installs, detects, repairs and uninstalls the package, and returns what happened.
    .PARAMETER Job
        What Job.json holds: type, name and actions.
    .EXAMPLE
        Test-Package -Job $job
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][object]$Job)

    $folder = Join-Path $script:InstallRoot "$($Job.type)\$($Job.name)"
    $null = New-Item -Path $folder -ItemType Directory -Force
    Get-ChildItem -LiteralPath $InputFolder -Force | Copy-Item -Destination $folder -Recurse -Force
    $before = @(Get-InstalledApp | ForEach-Object { $_.key })
    $installed = 0, 1641, 1707, 3010

    $run = @{ Folder = $folder }
    $steps = @(
        Invoke-PackageRun @run -Title 'Not there before the test' -Action Detect -Expected 1
        Invoke-PackageRun @run -Title 'Dry run changes nothing' -Action Install -Expected 70024
        Invoke-PackageRun @run -Title 'Install' -Action Install -Expected $installed -Execute
    )
    $apps = @()
    if ($steps[-1].passed) {
        $apps = @(Get-InstalledApp | Where-Object { $_.key -notin $before } | Select-Object name, version, publisher)
        $steps += Invoke-PackageRun @run -Title 'Detected after the install' -Action Detect -Expected 0
        if ($Job.actions -contains 'Repair') {
            $steps += Invoke-PackageRun @run -Title 'Repair' -Action Repair -Expected $installed -Execute
        }
        if ($Job.actions -contains 'Uninstall') {
            $steps += Invoke-PackageRun @run -Title 'Uninstall' -Action Uninstall -Expected $installed -Execute
            $steps += Invoke-PackageRun @run -Title 'Gone after the uninstall' -Action Detect -Expected 1
        }
    }
    $logs = Join-Path $script:InstallRoot "Logs\$($Job.name)"
    if (Test-Path -LiteralPath $logs) {
        Copy-Item -LiteralPath $logs -Destination (Join-Path $ResultFolder 'Logs') -Recurse -Force
    }
    @{ error = ''; steps = $steps; apps = $apps }
}

function Get-ProcessTree {
    <#
    .SYNOPSIS
        Returns the id of a process and of everything it started that still runs.
    .PARAMETER Id
        The process that started the others.
    .EXAMPLE
        Get-ProcessTree -Id 1234
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][int]$Id)

    $all = @(Get-CimInstance -ClassName Win32_Process -Property ProcessId, ParentProcessId)
    $found = @($Id)
    for ($index = 0; $index -lt $found.Count; $index++) {
        $children = $all | Where-Object { $_.ParentProcessId -eq $found[$index] -and $_.ProcessId -notin $found }
        $found += @($children | ForEach-Object { [int]$_.ProcessId })
    }
    $found
}

function Get-WindowText {
    <#
    .SYNOPSIS
        Reads the text in the windows of these processes, the way a screen reader does.
    .PARAMETER Id
        The processes.
    .EXAMPLE
        Get-WindowText -Id 1234, 1240
    #>
    [Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseCompatibleTypes', '',
        Justification = 'Every Windows has them in .NET Framework, and Add-Type loads them first.')]
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][int[]]$Id)

    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
    $everything = [System.Windows.Automation.Condition]::TrueCondition
    $desktop = [System.Windows.Automation.AutomationElement]::RootElement
    $lines = foreach ($window in $desktop.FindAll([System.Windows.Automation.TreeScope]::Children, $everything)) {
        if ($window.Current.ProcessId -notin $Id) { continue }
        $window.Current.Name
        foreach ($part in $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $everything)) {
            $part.Current.Name
            $pattern = $null
            if ($part.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$pattern)) {
                $pattern.Current.Value
            }
        }
    }
    (@($lines) | Where-Object { $_ } | Select-Object -Unique) -join "`r`n"
}

function Test-HelpText {
    <#
    .SYNOPSIS
        Says whether a text names arguments, such as /S or --quiet. The first page of a setup program doesn't.
    .PARAMETER Text
        The text that the installer printed or showed.
    .EXAMPLE
        Test-HelpText -Text '/S installs without a window'
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param([AllowEmptyString()][string]$Text)

    # A space, bracket or quote, then / or - or --, then a letter. Not a date, a path or a web address.
    $Text -match '(?m)(^|[\s\[("''|])(/|--?)[A-Za-z][\w-]*(?![\w/\\])'
}

function Read-InstallerHelp {
    <#
    .SYNOPSIS
        Starts the installer with one argument and returns the text it prints or shows within the time limit.
    .PARAMETER Path
        The installer.
    .PARAMETER Argument
        The argument, such as /?.
    .EXAMPLE
        Read-InstallerHelp -Path 'C:\Packager\Input\setup.exe' -Argument '/?'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][string]$Argument)

    $start = New-Object System.Diagnostics.ProcessStartInfo -ArgumentList $Path, $Argument
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $process = [System.Diagnostics.Process]::Start($start)
    $printed = $process.StandardOutput.ReadToEndAsync(), $process.StandardError.ReadToEndAsync()
    $shown = ''
    $deadline = (Get-Date).AddSeconds($script:HelpSeconds)
    $family = @($process.Id)
    while ((Get-Date) -lt $deadline -and -not (Test-HelpText -Text $shown)) {
        Start-Sleep -Seconds 1
        # Many installers unpack another program first, and that one shows the window.
        $family = @($family + @($family | ForEach-Object { Get-ProcessTree -Id $_ }) | Select-Object -Unique)
        $running = @(Get-Process -Id $family -ErrorAction SilentlyContinue)
        if ($running.Count -eq 0) { break }
        $shown = Get-WindowText -Id $family
    }
    $exitCode = if ($process.HasExited) { $process.ExitCode } else { $null }
    Get-Process -Id $family -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    # The output ends when every program that could write to it is gone. Usually that is now.
    $texts = foreach ($task in $printed) { if ($task.Wait(5000)) { $task.Result.Trim() } }
    $text = (@($texts) + $shown | Where-Object { $_ }) -join "`r`n"
    [PSCustomObject]@{ argument = $Argument; text = $text; exitCode = $exitCode; isHelp = Test-HelpText -Text $text }
}

function Find-InstallerHelp {
    <#
    .SYNOPSIS
        Tries the usual arguments for help until the installer answers.
    .PARAMETER Job
        What Job.json holds: installer, the name of the file.
    .EXAMPLE
        Find-InstallerHelp -Job $job
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][object]$Job)

    # A copy, because some installers write beside themselves.
    $folder = Join-Path $script:InstallRoot 'Help'
    $null = New-Item -Path $folder -ItemType Directory -Force
    Copy-Item -LiteralPath (Join-Path $InputFolder $Job.installer) -Destination $folder -Force
    $tries = @()
    foreach ($argument in $script:HelpArguments) {
        $tries += Read-InstallerHelp -Path (Join-Path $folder $Job.installer) -Argument $argument
        if ($tries[-1].isHelp) { break }
    }
    @{ error = ''; tries = $tries }
}

function Copy-DownloadedFile {
    <#
    .SYNOPSIS
        Copies everything that was downloaded to the folder that the tool reads.
    .EXAMPLE
        Copy-DownloadedFile
    #>
    [CmdletBinding()]
    param()

    # Robocopy, because Copy-Item in Windows PowerShell 5.1 stops at long paths. /XJ leaves out links to other folders.
    $null = & robocopy.exe $script:DownloadFolder $FilesFolder /E /XJ /R:2 /W:5 /NP /NFL /NDL
    # From 8 on, something was not copied.
    if ($LASTEXITCODE -ge 8) { throw "The downloaded files could not be copied. Robocopy returned $LASTEXITCODE." }
}

function Save-Download {
    <#
    .SYNOPSIS
        Lets the maker's program download its files, and copies them out when it returned 0.
    .PARAMETER Job
        What Job.json holds: installer, the name of the file, and arguments, in which {folder} stands for the target.
        With isInFiles, the program needs the files that are there already, so it starts in a folder with them.
    .EXAMPLE
        Save-Download -Job $job
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][object]$Job)

    # A copy, because the program may write beside itself, and that folder is read-only.
    $folder = if ($Job.isInFiles) { $script:DownloadFolder } else { Join-Path $script:InstallRoot 'Download' }
    $null = New-Item -Path $folder, $script:DownloadFolder -ItemType Directory -Force
    $before = 0
    if ($Job.isInFiles) {
        Get-ChildItem -LiteralPath $FilesFolder -Force | Copy-Item -Destination $folder -Recurse -Force
        $before = @(Get-ChildItem -LiteralPath $folder -Recurse -Force).Count
    }
    Copy-Item -LiteralPath (Join-Path $InputFolder $Job.installer) -Destination $folder -Force
    $start = @{
        FilePath = Join-Path $folder $Job.installer
        ArgumentList = $Job.arguments.Replace('{folder}', $script:DownloadFolder)
        WorkingDirectory = $folder
    }
    # No time limit here: the tool stops waiting at some point.
    $process = Start-Process @start -Wait -PassThru
    if ($process.ExitCode -ne 0) {
        return @{ error = "$($Job.installer) could not download its files. It returned $($process.ExitCode)." }
    }
    if (@(Get-ChildItem -LiteralPath $script:DownloadFolder -Recurse -Force).Count -le $before) {
        return @{ error = "$($Job.installer) returned 0, but it downloaded nothing." }
    }
    Copy-DownloadedFile
    @{ error = '' }
}

function Invoke-JobProgram {
    <#
    .SYNOPSIS
        Starts the program in the folder Program of the job, and waits until it ends.
    .PARAMETER Job
        What Job.json holds: program, the name of the file.
    .EXAMPLE
        Invoke-JobProgram -Job $job
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][object]$Job)

    # A copy, because SYSTEM may have to start it too, and the folder of the job belongs to the packager's PC.
    $null = New-Item -Path $script:ProgramFolder -ItemType Directory -Force
    Get-ChildItem -LiteralPath (Join-Path $JobFolder 'Program') | Copy-Item -Destination $script:ProgramFolder -Recurse
    $start = @{
        FilePath = Join-Path $script:ProgramFolder $Job.program
        ArgumentList = (Join-Path $JobFolder 'Job.json'), $InputFolder, $ResultFolder | ForEach-Object { "`"$_`"" }
        RedirectStandardError = "$env:TEMP\Program.txt"
    }
    # Not Start-Process -Wait: that also waits for an app that the installer left open.
    $process = Start-Process @start -PassThru
    # Without this, Windows PowerShell 5.1 doesn't know the exit code later.
    $null = $process.Handle
    $process.WaitForExit()
    if ($process.ExitCode -eq 0) { return @{ error = '' } }
    $reason = (@(Get-Content -LiteralPath $start.RedirectStandardError) -join ' ').Trim()
    @{ error = "$($Job.program) stopped in Windows Sandbox with exit code $($process.ExitCode). $reason" }
}

# The tests load the functions without running a job.
if ($MyInvocation.InvocationName -eq '.') { return }

if ($env:USERNAME -ne $script:SandboxUser) {
    Write-Error 'This script only runs in Windows Sandbox, because it installs and removes apps.' -ErrorAction Continue
    exit 2
}
$job = $null
try {
    $job = Get-Content -LiteralPath (Join-Path $JobFolder 'Job.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $result = switch ($job.kind) {
        'Help' { Find-InstallerHelp -Job $job }
        'Download' { Save-Download -Job $job }
        'Program' { Invoke-JobProgram -Job $job }
        'Test' { Test-Package -Job $job }
        default { throw "This script doesn't know the job $($job.kind)." }
    }
    Write-Result -Result $result
    $exitCode = 0
} catch {
    Write-Result -Result @{ error = $_.Exception.Message }
    $exitCode = 2
}
if ($job -and $job.kind -in 'Help', 'Download', 'Program') { Stop-Computer -Force }
exit $exitCode
