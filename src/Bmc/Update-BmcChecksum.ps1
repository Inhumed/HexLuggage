#Requires -Version 5.1
<#
.SYNOPSIS
    Finds the checksums of the packages that BMC packed, for the packagers who asked for them.

.DESCRIPTION
    BMC packs every published package into a zip, and its rules need the MD5 of that zip. This script looks for it in
    BMC's own package folder. It only reads there. It exchanges three files with the packaging tool:
      BmcChecksumRequest.json         what the packagers asked for. Only read here.
      BmcPackageChecksums.json        the answers. Answers for other packages stay.
      BmcChecksumWatcher.status.json  when it last looked, so the tool can warn when it doesn't run.
    Let a scheduled task run it every few minutes, with an account that can read BMC's folder. Each run looks once. A
    zip that didn't change is not read again. It writes a log only when it has an answer to give.

    UNTESTED with a real BMC server. BMC doesn't document how its package folder is laid out, so this script searches
    all of it.

.PARAMETER BmcFolder
    BMC's package folder on the master server: data\Vision64Database\packages in the folder where BMC is installed.

.PARAMETER ExchangeFolder
    The folder with the three files. The tool shows it with: packager bmc-setup

.PARAMETER IntervalSeconds
    How often the scheduled task runs this script. The tool warns when three runs were missed.

.PARAMETER LogFolder
    Folder for the logs. The newest 50 stay.

.EXAMPLE
    .\Update-BmcChecksum.ps1 -BmcFolder 'D:\BMC\Master\data\Vision64Database\packages' -ExchangeFolder 'D:\Checksums'

.NOTES
    Exit codes: 0 every answer was found, 1 some were not found yet, 2 could not run.
#>
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingBrokenHashAlgorithms', '',
    Justification = 'BMC decides that it is MD5. It finds the package with it, and protects nothing.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSReviewUnusedParameter', 'IntervalSeconds',
    Justification = 'Write-Status uses it.')]
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$BmcFolder,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$ExchangeFolder,
    [ValidateRange(60, 86400)][int]$IntervalSeconds = 300,
    [string]$LogFolder = (Join-Path $ExchangeFolder 'Logs')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:ToolVersion = '2.0.0'
$script:LogName = 'BmcChecksum-HL-Update'
$script:LogsToKeep = 50

function Read-ExchangeFile {
    <#
    .SYNOPSIS
        Reads one of the three files. Returns nothing when it isn't there.
    .PARAMETER Name
        The name of the file.
    .EXAMPLE
        Read-ExchangeFile -Name 'BmcChecksumRequest.json'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Name)

    $path = Join-Path $ExchangeFolder $Name
    if (Test-Path -LiteralPath $path) { Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json }
}

function Write-ExchangeFile {
    <#
    .SYNOPSIS
        Writes one of the files under another name first, so nobody ever reads half a file.
    .PARAMETER Name
        The name of the file.
    .PARAMETER Content
        What goes into it.
    .EXAMPLE
        Write-ExchangeFile -Name 'BmcPackageChecksums.json' -Content $answers
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)][string]$Name, [Parameter(Mandatory)][object]$Content)

    $path = Join-Path $ExchangeFolder $Name
    if ($PSCmdlet.ShouldProcess($path, 'Write')) {
        ConvertTo-Json -InputObject $Content -Depth 5 | Set-Content -LiteralPath "$path.new" -Encoding UTF8
        Move-Item -LiteralPath "$path.new" -Destination $path -Force
    }
}

function Get-Value {
    <#
    .SYNOPSIS
        Returns a property of an object that was read from a file, or nothing when it has no such property.
    .PARAMETER InputObject
        The object. It can be empty.
    .PARAMETER Name
        The property.
    .EXAMPLE
        Get-Value -InputObject $entry -Name 'checksum'
    #>
    [CmdletBinding()]
    param([AllowNull()][object]$InputObject, [Parameter(Mandatory)][string]$Name)

    if ($InputObject -and $InputObject.PSObject.Properties[$Name]) { $InputObject.PSObject.Properties[$Name].Value }
}

function ConvertTo-UtcText {
    <#
    .SYNOPSIS
        Writes a time as text in UTC, in the form that all three files use.
    .PARAMETER Time
        A time, or a text that holds one.
    .EXAMPLE
        ConvertTo-UtcText -Time (Get-Date)
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][object]$Time)

    $utc = if ($Time -is [datetime]) { $Time.ToUniversalTime() } else {
        [datetime]::Parse($Time, [cultureinfo]::InvariantCulture, 'AdjustToUniversal, AssumeUniversal')
    }
    $utc.ToString('o', [cultureinfo]::InvariantCulture)
}

function Get-ZipFact {
    <#
    .SYNOPSIS
        Returns the MD5, the sizes and the number of files of a zip.
    .PARAMETER Zip
        The file.
    .EXAMPLE
        Get-ZipFact -Zip (Get-Item 'D:\packages\Sample.App.zip')
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][System.IO.FileInfo]$Zip)

    $archive = [System.IO.Compression.ZipFile]::OpenRead($Zip.FullName)
    try {
        # A folder in the zip has no name of its own.
        $files = @($archive.Entries | Where-Object { $_.Name })
        $size = ($files | Measure-Object -Property Length -Sum).Sum
    } finally {
        $archive.Dispose()
    }
    [PSCustomObject]@{
        Md5 = (Get-FileHash -LiteralPath $Zip.FullName -Algorithm MD5).Hash.ToLowerInvariant()
        FileCount = $files.Count
        SizeKb = [long][math]::Ceiling($size / 1KB)
        CompressedKb = [long][math]::Ceiling($Zip.Length / 1KB)
    }
}

function Get-FolderChecksum {
    <#
    .SYNOPSIS
        Returns the checksum that BMC itself used as the name of a folder above the zip, or nothing.
    .PARAMETER Zip
        The file.
    .EXAMPLE
        Get-FolderChecksum -Zip (Get-Item 'D:\packages\Sample.App.zip')
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][System.IO.FileInfo]$Zip)

    $Zip.DirectoryName -split '[\\/]' | Where-Object { $_ -match '^[0-9a-fA-F]{32}$' } | Select-Object -Last 1
}

function Find-Checksum {
    <#
    .SYNOPSIS
        Looks for the zip of one package, and returns the answer for the packager.
    .PARAMETER Request
        One entry of the request: the name of the package, and when it went live.
    .PARAMETER Known
        The answer that was given before, if any. It is used again when the zip is still the same.
    .PARAMETER Zips
        Every zip in BMC's folder.
    .EXAMPLE
        Find-Checksum -Request $request -Zips $zips
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][object]$Request, [AllowNull()][object]$Known, [AllowNull()][object[]]$Zips)

    $published = ConvertTo-UtcText -Time $Request.publishedUtc
    $answer = [ordered]@{ status = 'NotFound'; checksum = '' }
    $zipName = ($Request.name -replace '\.cst$') + '.zip'
    $zip = $Zips | Where-Object { $_.Name -eq $zipName } | Sort-Object LastWriteTimeUtc | Select-Object -Last 1
    if (-not $zip) {
        $answer.message = "BMC has no $zipName yet. Publish the package in BMC."
    } elseif ((ConvertTo-UtcText -Time $zip.LastWriteTimeUtc) -lt $published) {
        $answer.status = 'Waiting'
        $answer.message = "BMC's $zipName is older than the package. Publish the package in BMC again."
    } else {
        $isSame = (Get-Value $Known 'hashVerified') -and (Get-Value $Known 'zipLength') -eq $zip.Length
        $isSame = $isSame -and (Get-Value $Known 'zipLastWriteTicks') -eq $zip.LastWriteTimeUtc.Ticks
        if ($isSame) {
            foreach ($name in 'status', 'checksum', 'zipName', 'fileCount', 'sizeKb', 'compressedKb') {
                $answer[$name] = $Known.$name
            }
            $answer.message = 'Unchanged since the last check.'
        } else {
            $facts = Get-ZipFact -Zip $zip
            $expected = Get-FolderChecksum -Zip $zip
            $isRight = -not $expected -or $expected -eq $facts.Md5
            $answer.status = if ($isRight) { 'Found' } else { 'Mismatch' }
            $answer.checksum = if ($isRight) { $facts.Md5 } else { '' }
            $answer.zipName = $zip.Name
            $answer.fileCount = $facts.FileCount
            $answer.sizeKb = $facts.SizeKb
            $answer.compressedKb = $facts.CompressedKb
            $answer.message = if ($isRight) { 'The zip was read to work out its checksum.' } else {
                'The zip is not what BMC says it is. BMC may still be writing it.'
            }
        }
        $answer.zipLength = $zip.Length
        $answer.zipLastWriteTicks = $zip.LastWriteTimeUtc.Ticks
        $answer.hashVerified = $answer.status -eq 'Found'
        $answer.cached = [bool]$isSame
    }
    $answer.publishedUtc = $published
    $answer.scannedUtc = ConvertTo-UtcText -Time (Get-Date)
    [PSCustomObject]$answer
}

function Write-Answer {
    <#
    .SYNOPSIS
        Adds the new answers to the file, and logs each one that says something new. Returns all new answers.
    .PARAMETER Requests
        What the packagers asked for.
    .EXAMPLE
        Write-Answer -Requests $request.packages
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)][object[]]$Requests)

    $file = 'BmcPackageChecksums.json'
    $before = Get-Value (Read-ExchangeFile -Name $file) 'packages'
    $packages = [ordered]@{}
    if ($before) { foreach ($entry in $before.PSObject.Properties) { $packages[$entry.Name] = $entry.Value } }
    $names = $Requests | ForEach-Object { ($_.name -replace '\.cst$') + '.zip' }
    $zips = @(Get-ChildItem -LiteralPath $BmcFolder -Filter '*.zip' -Recurse |
            Where-Object { $names -contains $_.Name })
    $isNew = $false
    foreach ($request in $Requests) {
        $known = Get-Value $before $request.name
        $answer = Find-Checksum -Request $request -Known $known -Zips $zips
        if ((Get-Value $known 'status') -ne $answer.status -or (Get-Value $known 'checksum') -ne $answer.checksum) {
            if (-not $isNew) { $null = Open-PackageLog -Folder $LogFolder -Name $script:LogName }
            $isNew = $true
            $level = if ($answer.status -eq 'Found') { 'Success' } else { 'Warning' }
            Write-PackageLog -Level $level -Component 'Update-BmcChecksum' -Message (
                "$($request.name): $($answer.status) $($answer.checksum). $($answer.message)")
        }
        $packages[$request.name] = $answer
        $answer
    }
    Write-ExchangeFile -Name $file -Content ([ordered]@{
            schemaVersion = '1.0.0'; updatedUtc = ConvertTo-UtcText -Time (Get-Date); toolVersion = $script:ToolVersion
            packages = $packages
        })
}

function Write-Status {
    <#
    .SYNOPSIS
        Writes down that the script ran, and how it ended.
    .PARAMETER ExitCode
        The code that the script ends with.
    .PARAMETER Result
        One line about it.
    .EXAMPLE
        Write-Status -ExitCode 0 -Result 'Found 1'
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)][int]$ExitCode, [Parameter(Mandatory)][string]$Result)

    Write-ExchangeFile -Name 'BmcChecksumWatcher.status.json' -Content ([ordered]@{
            schemaVersion = '1.0.0'; lastCheckUtc = ConvertTo-UtcText -Time (Get-Date); mode = 'Once'
            intervalSeconds = $IntervalSeconds; exitCode = $ExitCode; lastResult = $Result
            toolVersion = $script:ToolVersion
        })
}

$exitCode = 2
$lock = $null
try {
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    Import-Module (Join-Path $PSScriptRoot '..\Package\Modules\Packaging.Logging.psm1') -Force
    foreach ($folder in $BmcFolder, $ExchangeFolder) {
        if (-not (Test-Path -LiteralPath $folder -PathType Container)) { throw "The folder is not there: $folder" }
    }
    # Two runs at once would overwrite each other's answers. Windows removes the file when the script ends.
    $lockPath = Join-Path $ExchangeFolder 'BmcChecksumWatcher.lock'
    # Every type is written out. With plain text, Windows PowerShell 5.1 can't tell which version of this call is meant.
    $lock = [System.IO.FileStream]::new($lockPath, [System.IO.FileMode]::OpenOrCreate,
        [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None, 1, [System.IO.FileOptions]::DeleteOnClose)
    $requests = @(Get-Value (Read-ExchangeFile -Name 'BmcChecksumRequest.json') 'packages')
    $answers = @(if ($requests.Count) { Write-Answer -Requests $requests })
    $missing = @($answers | Where-Object { $_.status -ne 'Found' })
    $exitCode = [int]($missing.Count -gt 0)
    $counts = $answers | Group-Object status | ForEach-Object { "$($_.Name) $($_.Count)" }
    Write-Status -ExitCode $exitCode -Result $(if ($counts) { $counts -join ', ' } else { 'Nothing was asked' })
    if ($PSCmdlet.ShouldProcess($LogFolder, "Keep the newest $script:LogsToKeep logs")) {
        if (Test-Path -LiteralPath $LogFolder) {
            Get-ChildItem -LiteralPath $LogFolder -Filter "$script:LogName-*.log" | Sort-Object Name -Descending |
                Select-Object -Skip $script:LogsToKeep | Remove-Item
        }
    }
} catch {
    $exitCode = 2
    Write-Warning "The checksums were not looked up: $($_.Exception.Message)"
    # Only when this run is the one that may write.
    if ($lock) { Write-Status -ExitCode $exitCode -Result $_.Exception.Message }
} finally {
    # Without the module there is no log either.
    if (Get-Command -Name Close-PackageLog -ErrorAction SilentlyContinue) { Close-PackageLog }
    if ($lock) { $lock.Dispose() }
}
exit $exitCode
