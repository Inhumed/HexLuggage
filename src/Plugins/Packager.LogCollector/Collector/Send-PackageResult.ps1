#Requires -Version 5.1
<#
.SYNOPSIS
    Sends the results of the packages on this PC to a shared folder.

.DESCRIPTION
    Runs once a day as SYSTEM, sent out by BMC or Intune. Each package writes a small result file beside its log. This
    script puts the new ones together in one file, in <shared folder>\<this PC>\<date and time>\Results.json.

    For a failed run it adds the lines of our own log around the errors. Names of people, this PC, its domain and
    servers, user folders, account numbers (SID), email and network addresses are replaced first. The log of Windows
    Installer can hold license keys, so only the error number and the name of the action that failed are taken from it.

    The name of this PC is only the name of its folder. Nothing in the file holds it.

    Exit codes: 0 done or nothing new, 1 some results could not be read, 2 could not run, such as when the shared
    folder can't be reached. What was not sent is sent the next time.

.PARAMETER ResultFolder
    The shared folder.

.PARAMETER LogRoot
    The folder that holds one log folder per package.

.PARAMETER Days
    Results that are older are not sent.

.EXAMPLE
    .\Send-PackageResult.ps1 -ResultFolder '\\server.example.com\PackageResults'
#>
[CmdletBinding()]
param(
    [string]$ResultFolder,
    [ValidateNotNullOrEmpty()][string]$LogRoot = "$env:SystemDrive\Install\Logs",
    [ValidateRange(1, 365)][int]$Days = 30
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:Version = '1.0.2'
$script:OwnName = 'Packager.ResultCollector'
$script:LogPath = $null
$script:GoodCodes = 0, 1641, 1707, 3010
# One collection stays small, also after a long time without the shared folder. The rest goes with the next one.
$script:MostResults = 200
$script:MostLines = 40
$script:LongestLine = 500
$script:LargestLog = 20MB

function Write-CollectorLog {
    <#
    .SYNOPSIS
        Adds a line to the log and shows it on screen.
    .PARAMETER Message
        What happened.
    .PARAMETER Level
        Info, Success, Warning or Error.
    .EXAMPLE
        Write-CollectorLog -Message 'Nothing new'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Message,
        [ValidateSet('Info', 'Success', 'Warning', 'Error')][string]$Level = 'Info'
    )

    $oneLine = $Message -replace '\s*[\r\n]+\s*', ' '
    $line = '{0} [{1}] [Send-PackageResult] {2}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Level, $oneLine
    Write-Information -MessageData $line -InformationAction Continue
    if ($script:LogPath) { Add-Content -LiteralPath $script:LogPath -Value $line -Encoding UTF8 }
}

function Open-CollectorLog {
    <#
    .SYNOPSIS
        Starts a new log and deletes the oldest ones, because this script runs every day.
    .PARAMETER Folder
        The folder for the log.
    .PARAMETER Keep
        How many logs stay.
    .EXAMPLE
        Open-CollectorLog -Folder 'D:\Logs\Packager.ResultCollector'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Folder, [int]$Keep = 50)

    $null = New-Item -Path $Folder -ItemType Directory -Force
    $name = "$script:OwnName-HL-Send-$(Get-Date -Format 'yyyyMMdd_HHmmss').log"
    $script:LogPath = Join-Path -Path $Folder -ChildPath $name
    Write-CollectorLog -Message "Start: Send-PackageResult.ps1 $script:Version, PowerShell $($PSVersionTable.PSVersion)"
    Get-ChildItem -LiteralPath $Folder -Filter "$script:OwnName-HL-Send-*.log" |
        Sort-Object -Property Name -Descending | Select-Object -Skip $Keep | Remove-Item
}

function Get-PersonalName {
    <#
    .SYNOPSIS
        Returns the names that must not leave this PC: of people, of the PC and of its domain.
    .EXAMPLE
        Get-PersonalName
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param()

    $names = New-Object -TypeName System.Collections.Generic.List[string]
    foreach ($userProfile in Get-CimInstance -ClassName Win32_UserProfile | Where-Object { -not $_.Special }) {
        if ($userProfile.LocalPath) { $names.Add((Split-Path -Path $userProfile.LocalPath -Leaf)) }
        try {
            $sid = New-Object -TypeName System.Security.Principal.SecurityIdentifier -ArgumentList $userProfile.SID
            # DOMAIN\user
            $names.AddRange([string[]]($sid.Translate([System.Security.Principal.NTAccount]).Value -split '\\'))
        } catch {
            # A deleted account has no name any more. Its folder was added above.
            Write-Verbose "No account for the profile of $($userProfile.LocalPath)"
        }
    }
    foreach ($account in Get-CimInstance -ClassName Win32_UserAccount -Filter 'LocalAccount = TRUE') {
        $names.Add($account.FullName)
    }
    $signIn = Get-ItemProperty -ErrorAction SilentlyContinue -Path (
        'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\LogonUI')
    foreach ($value in 'LastLoggedOnDisplayName', 'LastLoggedOnUser', 'LastLoggedOnSAMUser') {
        $entry = if ($signIn) { $signIn.PSObject.Properties[$value] }
        if ($entry) { $names.AddRange([string[]]($entry.Value -split '\\')) }
    }
    $domain = [string](Get-CimInstance -ClassName Win32_ComputerSystem).Domain
    $names.AddRange([string[]]@($env:COMPUTERNAME, $domain, ($domain -split '\.')[0]))

    # These are the same on every PC, and replacing them would only make the text harder to read.
    $common = @('NT AUTHORITY', 'WORKGROUP', 'BUILTIN', 'SYSTEM', 'Public', 'Default'
        # Windows makes these accounts itself. The first one is also a word in our own logs.
        'Administrator', 'Guest', 'DefaultAccount', 'WDAGUtilityAccount')
    $names | Where-Object { $_ -and $_.Length -gt 1 -and $_ -notin $common } | Sort-Object -Unique |
        # The longest first, so that Sam does not cut Sample in two.
        Sort-Object -Property Length -Descending
}

function Hide-PersonalText {
    <#
    .SYNOPSIS
        Replaces what can point to a person, this PC or a server.
    .PARAMETER Text
        A line of a log.
    .PARAMETER Name
        The names from Get-PersonalName.
    .EXAMPLE
        Hide-PersonalText -Text 'Copied to C:\Users\sample\AppData' -Name 'sample'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)][AllowEmptyString()][string]$Text,
        [AllowEmptyCollection()][string[]]$Name = @()
    )

    # The folder of a user, up to the next backslash. A name can hold spaces.
    $notShared = '(?!Public\b|Default\b|\(user\))'
    $folder = "(?i)(\\(?:Users|Documents and Settings)\\)$notShared"
    $Text = $Text -replace "$folder[^\\/:*?`"<>|]+(?=[\\`"']|$)", '$1(user)'
    # A user's folder in the middle of a sentence ends at the next space.
    $Text = $Text -replace "$folder[^\\/:*?`"<>|\s]+", '$1(user)'
    # \\server\share, but not \\?\ and \\.\ which Windows uses for its own paths.
    $Text = $Text -replace '(?<![\w\\])\\\\(?![?.]\\)[^\s\\"]+\\[^\s\\"]+', '\\(server)\(share)'
    $Text = $Text -replace '(?i)(?<=\b(?:https?|ftp)://)[^/\s"]+', '(server)'
    $Text = $Text -replace '[\w.+-]+@[\w-]+(?:\.[\w-]+)+', '(email)'
    # The account number of a person. The short ones, such as S-1-5-18, are the same on every PC.
    $Text = $Text -replace '\bS-1-(?:5-21|12-1)(?:-\d+)+', '(account number)'
    # Six pairs with : or - between them
    $Text = $Text -replace '(?i)(?<![\w:-])[0-9a-f]{2}(?:[:-][0-9a-f]{2}){5}(?![\w:-])', '(network address)'
    # IPv6: at least three groups with : between them, or ::. A time such as 10:20:30 has only two digits in each.
    $longAddress = '(?i)(?<![\w:])(?=[0-9a-f:]*(?:::|[0-9a-f]{3}))(?:[0-9a-f]{0,4}:){2,7}[0-9a-f]{0,4}(?![\w:])'
    $Text = $Text -replace $longAddress, '(network address)'
    foreach ($entry in $Name) {
        $Text = $Text -replace "(?i)(?<![\p{L}\p{N}])$([regex]::Escape($entry))(?![\p{L}\p{N}])", '(name)'
    }
    # A version also has four numbers, so only the ones after a word for an address, and the private ones.
    $number = '(?:25[0-5]|2[0-4]\d|1?\d?\d)'
    $private = "(?:10\.$number|192\.168|172\.(?:1[6-9]|2\d|3[01])|169\.254)\.$number\.$number"
    $Text = $Text -replace "(?i)(?<=\b(?:ip|address|host|server)\b[^\d]{0,12})(?:$number\.){3}$number\b",
    '(network address)'
    $Text = $Text -replace "(?<![\w.])$private(?![\w.]*\d)(?<!version $private)", '(network address)'
    if ($Text.Length -gt $script:LongestLine) { $Text = $Text.Substring(0, $script:LongestLine) + '...' }
    $Text
}

function Test-PlainFile {
    <#
    .SYNOPSIS
        Returns true for a file that is no link and not too large. SYSTEM must not read what a link points to.
    .PARAMETER Path
        The file.
    .EXAMPLE
        Test-PlainFile -Path $log
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param([Parameter(Mandatory)][string]$Path)

    $file = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    if ($null -eq $file -or $file.PSIsContainer) { return $false }
    $isLink = [bool]($file.Attributes -band [System.IO.FileAttributes]::ReparsePoint)
    return -not $isLink -and $file.Length -le $script:LargestLog
}

function Get-LogExcerpt {
    <#
    .SYNOPSIS
        Returns the cleaned lines around the errors and warnings of a log.
    .PARAMETER Path
        The log.
    .PARAMETER Name
        The names from Get-PersonalName.
    .EXAMPLE
        Get-LogExcerpt -Path $log -Name $names
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Path, [AllowEmptyCollection()][string[]]$Name = @())

    if (-not (Test-PlainFile -Path $Path)) { return }
    # Only lines in the form that our packages write: time, [level], [component], text.
    $form = '^\d{4}-\d\d-\d\d \d\d[:]\d\d[:]\d\d \[(Info|Success|Warning|Error)\] \[[\w.-]+\] '
    $lines = @(Get-Content -LiteralPath $Path -Encoding UTF8 | Where-Object { $_ -match $form })
    $wanted = @(for ($number = 0; $number -lt $lines.Count; $number++) {
            if ($lines[$number] -match $form -and $Matches[1] -in 'Warning', 'Error') { ($number - 3)..($number + 1) }
        }) | Where-Object { $_ -ge 0 -and $_ -lt $lines.Count } | Sort-Object -Unique
    foreach ($number in $wanted | Select-Object -Last $script:MostLines) {
        Hide-PersonalText -Text $lines[$number] -Name $Name
    }
}

function Get-InstallerError {
    <#
    .SYNOPSIS
        Returns the error number and the failed action from Windows Installer's log, and nothing else from it.
    .PARAMETER LogPath
        Our own log. The one of Windows Installer is beside it.
    .EXAMPLE
        Get-InstallerError -LogPath $log
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][string]$LogPath)

    $found = @{ error = ''; action = '' }
    $folder = Split-Path -Path $LogPath -Parent
    # With more than one, the last one is from the step that ended the run.
    $name = [System.IO.Path]::GetFileNameWithoutExtension($LogPath)
    $installerLog = Get-ChildItem -LiteralPath $folder -Filter "$name-msi*.log" |
        Where-Object { Test-PlainFile -Path $_.FullName } | Sort-Object -Property Name | Select-Object -Last 1
    if (-not $installerLog) { return $found }
    # Get-Content finds out by itself that Windows Installer writes UTF-16.
    foreach ($line in Get-Content -LiteralPath $installerLog.FullName) {
        if (-not $found.error -and $line -match '\bError (\d{4,5})\.') { $found.error = $Matches[1] }
        # "Action ended 10:20:30: InstallFiles. Return value 3." The words differ with the language of Windows. Only a
        # name without spaces is taken, and the first one is the cause. The others contain it.
        if (-not $found.action -and $line -match '\d[:]\d\d[:]\d\d[:] ([A-Za-z_][\w.]{0,71})\. .{1,40} 3\.$') {
            $found.action = $Matches[1]
        }
    }
    $found
}

function Read-PackageResult {
    <#
    .SYNOPSIS
        Reads one result file and returns what may leave this PC. It throws when the file is damaged.
    .PARAMETER Path
        The result file.
    .PARAMETER Name
        The names from Get-PersonalName.
    .EXAMPLE
        Read-PackageResult -Path $file -Name $names
    #>
    [CmdletBinding()]
    [OutputType([System.Collections.Specialized.OrderedDictionary])]
    param([Parameter(Mandatory)][string]$Path, [AllowEmptyCollection()][string[]]$Name = @())

    if (-not (Test-PlainFile -Path $Path)) { throw 'It is a link, or too large' }
    $read = Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json
    # Only known entries in the right form, so nobody can put something else into the file and have SYSTEM send it.
    $forms = [ordered]@{
        package = '^[\w.-]{1,100}$'; version = '^[\w.+ -]{0,50}$'; action = '^(Install|Uninstall|Repair)$'
        exitCode = '^-?\d{1,10}$'; windows = '^[\d.]{1,40}$'; wrapper = '^[\d.]{1,20}$'
    }
    $result = [ordered]@{}
    foreach ($key in $forms.Keys) {
        $text = [string]$read.$key
        if ($text -notmatch $forms[$key]) { throw "The entry $key is missing or has a wrong form" }
        $result[$key] = $text
    }
    $result.exitCode = [int]$result.exitCode
    $result.seconds = [double]$read.seconds
    # PowerShell 7 already makes a date of it, and 5.1 does not.
    $time = if ($read.time -is [datetime]) { $read.time } else {
        [datetime]::Parse($read.time, [cultureinfo]::InvariantCulture, 'AdjustToUniversal')
    }
    $result.time = $time.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ', [cultureinfo]::InvariantCulture)
    $result.failedStep = Hide-PersonalText -Text ([string]$read.failedStep) -Name $Name
    if ($result.exitCode -notin $script:GoodCodes) {
        $log = $Path -replace '\.json$', '.log'
        $result.lines = [string[]]@(Get-LogExcerpt -Path $log -Name $Name)
        $installer = Get-InstallerError -LogPath $log
        $result.installerError = $installer.error
        $result.installerAction = Hide-PersonalText -Text $installer.action -Name $Name
    }
    $result
}

function Get-SentList {
    <#
    .SYNOPSIS
        Returns the result files that were sent earlier.
    .PARAMETER Path
        The list.
    .EXAMPLE
        Get-SentList -Path $list
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Path)

    if (Test-Path -LiteralPath $Path) { Get-Content -LiteralPath $Path -Encoding UTF8 | Where-Object { $_ } }
}

function Send-Collection {
    <#
    .SYNOPSIS
        Writes one collection into the folder of this PC. Its folder gets its name only when the file is complete.
    .PARAMETER Folder
        The folder of this PC on the shared folder.
    .PARAMETER Result
        The results.
    .EXAMPLE
        Send-Collection -Folder $ownFolder -Result $results
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Folder, [Parameter(Mandatory)][object[]]$Result)

    $name = Get-Date -Format 'yyyy-MM-dd_HHmmss'
    $half = Join-Path -Path $Folder -ChildPath "$name.part"
    $null = New-Item -Path $half -ItemType Directory
    $json = ConvertTo-Json -InputObject ([ordered]@{ schemaVersion = 1; results = $Result }) -Depth 5
    $file = Join-Path -Path $half -ChildPath 'Results.json'
    [System.IO.File]::WriteAllText($file, $json)
    if ((Get-Item -LiteralPath $file).Length -eq 0) { throw "The file '$file' is empty" }
    Rename-Item -LiteralPath $half -NewName $name
}

function Send-PackageResult {
    <#
    .SYNOPSIS
        Finds the new results, sends them and returns the exit code.
    .PARAMETER ResultFolder
        The shared folder.
    .PARAMETER LogRoot
        The folder that holds one log folder per package.
    .PARAMETER Days
        Results that are older are not sent.
    .EXAMPLE
        Send-PackageResult -ResultFolder $share -LogRoot $logs -Days 30
    #>
    [CmdletBinding()]
    [OutputType([int])]
    param(
        [Parameter(Mandatory)][string]$ResultFolder,
        [Parameter(Mandatory)][string]$LogRoot,
        [Parameter(Mandatory)][int]$Days
    )

    if (-not (Test-Path -LiteralPath $ResultFolder -PathType Container)) {
        throw "The shared folder '$ResultFolder' can't be reached. The next run sends what is new."
    }
    $ownFolder = Join-Path -Path $ResultFolder -ChildPath $env:COMPUTERNAME
    $null = New-Item -Path $ownFolder -ItemType Directory -Force

    $list = Join-Path -Path $LogRoot -ChildPath "$script:OwnName\Sent.txt"
    $sent = @(Get-SentList -Path $list)
    $after = (Get-Date).AddDays(-$Days)
    $files = @(Get-ChildItem -LiteralPath $LogRoot | Where-Object { $_.PSIsContainer } | ForEach-Object {
            Get-ChildItem -LiteralPath $_.FullName -Filter '*.json'
        } | Where-Object { $_.LastWriteTime -gt $after } | Sort-Object -Property LastWriteTime)
    $getKey = { param($File) "$($File.Directory.Name)\$($File.Name)" }
    $new = @($files | Where-Object { (& $getKey $_) -notin $sent })

    $names = @(if ($new.Count -gt 0) { Get-PersonalName })
    $failed = 0
    $results = New-Object -TypeName System.Collections.Generic.List[object]
    $done = New-Object -TypeName System.Collections.Generic.List[string]
    foreach ($file in $new | Select-Object -First $script:MostResults) {
        try {
            $results.Add((Read-PackageResult -Path $file.FullName -Name $names))
            $done.Add((& $getKey $file))
        } catch {
            # It may still be open. After a day it stays damaged, and nobody has to hear about it each day.
            if ($file.LastWriteTime -lt (Get-Date).AddDays(-1)) { $done.Add((& $getKey $file)) }
            $failed++
            Write-CollectorLog -Level Warning -Message "Left out $(& $getKey $file): $($_.Exception.Message)"
        }
    }
    if ($results.Count -gt 0) { Send-Collection -Folder $ownFolder -Result $results.ToArray() }
    # A PC without news says that it still reports. Otherwise silence would look like success.
    [System.IO.File]::WriteAllText((Join-Path -Path $ownFolder -ChildPath 'LastSeen.txt'),
        (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ', [cultureinfo]::InvariantCulture))

    # Only after it was sent. Files that are gone or too old leave the list.
    $still = @($files | ForEach-Object { & $getKey $_ } | Where-Object { $_ -in $sent -or $_ -in $done })
    Set-Content -LiteralPath $list -Value $still -Encoding UTF8
    $later = [math]::Max(0, $new.Count - $script:MostResults)
    $level = if ($failed) { 'Warning' } else { 'Success' }
    Write-CollectorLog -Level $level -Message "Sent $($results.Count), left out $failed, $later wait for the next run"
    if ($failed) { return 1 }
    return 0
}

# The tests load the functions with a dot, and then nothing should run.
if ($MyInvocation.InvocationName -ne '.') {
    $started = Get-Date
    $exitCode = 2
    try {
        Open-CollectorLog -Folder (Join-Path -Path $LogRoot -ChildPath $script:OwnName)
        if (-not $ResultFolder) { throw 'The argument -ResultFolder is missing' }
        $exitCode = Send-PackageResult -ResultFolder $ResultFolder -LogRoot $LogRoot -Days $Days
    } catch {
        Write-CollectorLog -Level Error -Message $_.Exception.Message
    }
    $seconds = [math]::Round(((Get-Date) - $started).TotalSeconds, 1)
    $level = ('Success', 'Warning', 'Error')[$exitCode]
    Write-CollectorLog -Level $level -Message "End: exit code $exitCode, $seconds seconds"
    exit $exitCode
}
