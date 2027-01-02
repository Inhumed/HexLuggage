#Requires -Version 5.1
<#
.SYNOPSIS
    Makes the guide for AI assistants as one file that needs no other file.

.DESCRIPTION
    Takes docs\assistant\guide.md and replaces each line that ends with "put in: <name>" by what it names: a file beside
    the guide, the table of exit codes, or the text of "packager help". Run it again after a change to any of these.
    A test fails when the file is out of date.

.PARAMETER OutputPath
    The file to write. Without it, docs\assistant\guide-one-file.md in this repository.

.PARAMETER GuideFolder
    Folder with guide.md and the examples. Without it, docs\assistant in this repository.

.EXAMPLE
    .\New-AssistantGuide.ps1
#>
[CmdletBinding(SupportsShouldProcess)]
param([string]$OutputPath, [string]$GuideFolder)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Not as default values: with powershell.exe -File, Windows PowerShell 5.1 fills in $PSScriptRoot only after those.
$script:Repository = Split-Path -Path $PSScriptRoot -Parent
if (-not $GuideFolder) { $GuideFolder = Join-Path $script:Repository 'docs\assistant' }
if (-not $OutputPath) { $OutputPath = Join-Path $GuideFolder 'guide-one-file.md' }

function Get-TextLine {
    <#
    .SYNOPSIS
        Returns the lines of a UTF-8 file.
    .PARAMETER Path
        The file.
    .EXAMPLE
        Get-TextLine -Path '.\guide.md'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Path)

    if (-not (Test-Path -LiteralPath $Path)) { throw "The guide needs a file that is not there: $Path" }
    Get-Content -LiteralPath $Path -Encoding UTF8
}

function Get-HelpLine {
    <#
    .SYNOPSIS
        Returns what "packager help" prints, read from the code.
    .EXAMPLE
        Get-HelpLine
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param()

    $code = (Get-TextLine -Path (Join-Path $script:Repository 'src\Packaging.Cli\Help.cs')) -join "`n"
    # The text between @" and "; where "" stands for one quote.
    $found = [regex]::Match($code, 'Text = @"(?<text>(?:[^"]|"")*)";')
    if (-not $found.Success) { throw 'The help text was not found in Help.cs' }
    ($found.Groups['text'].Value -replace '""', '"').TrimEnd() -split "`n"
}

function Get-GuidePart {
    <#
    .SYNOPSIS
        Returns the lines that replace one "put in" line.
    .PARAMETER Name
        exit-codes, help, or the name of a file beside the guide.
    .PARAMETER Folder
        The guide's folder.
    .EXAMPLE
        Get-GuidePart -Name 'help' -Folder '.\docs\assistant'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Name, [Parameter(Mandatory)][string]$Folder)

    if ($Name -eq 'help') { return @('```text') + @(Get-HelpLine) + '```' }
    if ($Name -eq 'exit-codes') {
        # Without the title, because the guide has a heading of its own.
        return Get-TextLine -Path (Join-Path $script:Repository 'docs\exit-codes.md') | Select-Object -Skip 2
    }

    $lines = @(Get-TextLine -Path (Join-Path $Folder $Name))
    if ($Name -like '*.ps1') { return @('```powershell') + $lines + '```' }
    Expand-Guide -Line ($lines | Select-Object -Skip 2) -Folder $Folder
}

function Expand-Guide {
    <#
    .SYNOPSIS
        Returns lines of the guide with every "put in" line replaced.
    .PARAMETER Line
        The lines.
    .PARAMETER Folder
        The guide's folder.
    .EXAMPLE
        Expand-Guide -Line $lines -Folder '.\docs\assistant'
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][AllowEmptyString()][string[]]$Line, [Parameter(Mandatory)][string]$Folder)

    foreach ($text in $Line) {
        if ($text -match '<!-- put in: (?<name>\S+) -->$') {
            Get-GuidePart -Name $Matches['name'] -Folder $Folder
        } else {
            $text
        }
    }
}

$guide = @(Expand-Guide -Line (Get-TextLine -Path (Join-Path $GuideFolder 'guide.md')) -Folder $GuideFolder)
$text = ($guide -join "`n").TrimEnd() + "`n"
# A reader of the one file can't open a file beside it, so only web addresses and headings are left as links.
$broken = @([regex]::Matches($text, '\]\((?!https?://|#)[^)]*\)') | ForEach-Object { $_.Value })
if ($broken.Count) { throw "These links only work in the repository: $($broken -join ', ')" }

if ($PSCmdlet.ShouldProcess($OutputPath, 'Write the guide as one file')) {
    $fullPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
    $withoutMark = New-Object -TypeName System.Text.UTF8Encoding -ArgumentList $false
    [System.IO.File]::WriteAllText($fullPath, $text, $withoutMark)
    Write-Output "Wrote $fullPath"
}
