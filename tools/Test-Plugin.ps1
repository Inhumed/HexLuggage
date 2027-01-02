#Requires -Version 5.1
<#
.SYNOPSIS
    Checks a plugin against the rules of docs\plugin-standard.md that a script can check.

.DESCRIPTION
    Reads the plugin's files and starts nothing. It returns an object for each problem, and nothing when all is well.
    The rest of the checklist, such as a run on the virtual machine, needs a person.
    PSScriptAnalyzer is used when it is installed. Without it, a warning says so.

.PARAMETER Path
    The plugin's folder.

.PARAMETER TestFolder
    The folder with its tests. Leave it out to skip that check.

.EXAMPLE
    .\tools\Test-Plugin.ps1 -Path .\src\Plugins\Packager.StatusReport -TestFolder .\tests

.NOTES
    Ends with 0 without a problem, 1 with problems, and 2 when it can't read the plugin.
#>
[CmdletBinding()]
[OutputType([pscustomobject])]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Path,
    [string]$TestFolder = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:Sections = 'What it does', 'What it needs', 'How to use it', 'What it reads, changes and sends', 'Messages',
'Known limits', 'Who helps'

function Get-Problem {
    <#
    .SYNOPSIS
        Returns one problem.
    .PARAMETER Place
        The file or the entry.
    .PARAMETER Text
        What is wrong, and what it should be.
    .EXAMPLE
        Get-Problem -Place 'README.md' -Text 'It is missing.'
    #>
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param([Parameter(Mandatory)][string]$Place, [Parameter(Mandatory)][string]$Text)

    [PSCustomObject]@{ Place = $Place; Problem = $Text }
}

function Get-Entry {
    <#
    .SYNOPSIS
        Returns an entry of Plugin.json, or nothing when it isn't there.
    .PARAMETER Data
        The object with the entry.
    .PARAMETER Name
        The entry.
    .EXAMPLE
        Get-Entry -Data $manifest -Name 'version'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][object]$Data, [Parameter(Mandatory)][string]$Name)

    $entry = $Data.PSObject.Properties[$Name]
    if ($null -ne $entry) { $entry.Value }
}

function Test-Manifest {
    <#
    .SYNOPSIS
        Checks names and numbers in Plugin.json. What the tool refuses anyway isn't repeated here.
    .PARAMETER Manifest
        Plugin.json as an object.
    .PARAMETER Folder
        The name of the plugin's folder.
    .EXAMPLE
        Test-Manifest -Manifest $manifest -Folder 'Sample.Starter'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][object]$Manifest, [Parameter(Mandatory)][string]$Folder)

    $place = 'Plugin.json'
    if ((Get-Entry $Manifest 'id') -cne $Folder) { Get-Problem $place 'The id must be the name of the folder.' }
    # A capital first, then one to four words.
    if ([string](Get-Entry $Manifest 'name') -cnotmatch '^[A-Z]\S*( \S+){0,3}$') {
        Get-Problem $place 'The name must have one to four words and start with a capital.'
    }
    foreach ($entry in 'version', 'minimumToolVersion') {
        if ([string](Get-Entry $Manifest $entry) -notmatch '^\d+\.\d+\.\d+$') {
            Get-Problem $place "$entry must have three numbers, such as 1.0.0."
        }
    }
    if ($null -eq $Manifest.PSObject.Properties['connectsTo']) {
        Get-Problem $place 'connectsTo is missing. Write an empty list when the plugin connects to nothing.'
    }
    foreach ($action in @(Get-Entry $Manifest 'actions')) {
        if ($action.title -cnotmatch '^[A-Z]') {
            Get-Problem $place "The action '$($action.title)' must start with a capital."
        }
        if ($action.title.Contains([string][char]0x2026)) {
            Get-Problem $place "The action '$($action.title)' must end with three dots, as in the menus of the tool."
        }
    }
}

function Test-Document {
    <#
    .SYNOPSIS
        Checks README.md and CHANGELOG.md.
    .PARAMETER Path
        The plugin's folder.
    .PARAMETER Manifest
        Plugin.json as an object.
    .EXAMPLE
        Test-Document -Path $folder -Manifest $manifest
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][object]$Manifest)

    $readme = Join-Path $Path 'README.md'
    if (Test-Path -LiteralPath $readme) {
        $lines = @(Get-Content -LiteralPath $readme -Encoding UTF8)
        $headings = @($lines | Where-Object { $_ -like '## *' } | ForEach-Object { $_.Substring(3).Trim() })
        foreach ($section in $script:Sections | Where-Object { $_ -notin $headings }) {
            Get-Problem 'README.md' "The section '$section' is missing."
        }
        foreach ($address in @(Get-Entry $Manifest 'connectsTo' | Where-Object { $_ })) {
            if (-not ($lines -join ' ').Contains($address)) {
                Get-Problem 'README.md' "It doesn't name the address $address."
            }
        }
    } else { Get-Problem 'README.md' 'It is missing.' }

    $changes = Join-Path $Path 'CHANGELOG.md'
    if (Test-Path -LiteralPath $changes) {
        $first = Get-Content -LiteralPath $changes -Encoding UTF8 | Where-Object { $_ -like '## *' } |
            Select-Object -First 1
        $expected = '^## {0}, \d{{4}}-\d\d-\d\d$' -f [regex]::Escape([string](Get-Entry $Manifest 'version'))
        if ($first -notmatch $expected) {
            Get-Problem 'CHANGELOG.md' "The first heading must be '## $($Manifest.version), 2020-01-02', with its date."
        }
    } else { Get-Problem 'CHANGELOG.md' 'It is missing.' }
}

function Test-Script {
    <#
    .SYNOPSIS
        Checks one script: its name, its lines, the addresses in it, and whether it copies shared code.
    .PARAMETER File
        The script.
    .PARAMETER Address
        What Plugin.json says that it connects to.
    .PARAMETER Shared
        The names of the functions in the shared module.
    .EXAMPLE
        Test-Script -File $file -Address @() -Shared @('Write-PluginLog')
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][IO.FileInfo]$File,
        [Parameter(Mandatory)][AllowEmptyCollection()][string[]]$Address,
        [Parameter(Mandatory)][AllowEmptyCollection()][string[]]$Shared
    )

    $name = $File.Name
    $verb = $File.BaseName.Split('-')[0]
    if ($File.BaseName -notmatch '^[A-Za-z]+-[A-Za-z0-9]+$' -or -not (Get-Verb -Verb $verb)) {
        Get-Problem $name 'The name must be Verb-Noun.ps1, with a verb that Get-Verb lists.'
    }
    $number = 0
    foreach ($line in Get-Content -LiteralPath $File.FullName -Encoding UTF8) {
        $number++
        if ($line.Length -gt 120) { Get-Problem "${name}:$number" 'The line has more than 120 characters.' }
        foreach ($found in [regex]::Matches($line, '(?i)\b(https?)://([a-z0-9.-]+)')) {
            if ($found.Groups[1].Value -eq 'http') { Get-Problem "${name}:$number" 'The address is not encrypted.' }
            $server = $found.Groups[2].Value
            if (-not ($Address | Where-Object { ($_ -replace '^https://' -split '/')[0] -eq $server })) {
                Get-Problem "${name}:$number" "connectsTo in Plugin.json doesn't name $server."
            }
        }
    }
    $errors = $null
    $tree = [Management.Automation.Language.Parser]::ParseFile($File.FullName, [ref]$null, [ref]$errors)
    foreach ($problem in $errors) { Get-Problem "${name}:$($problem.Extent.StartLineNumber)" $problem.Message }
    $functions = $tree.FindAll({ $args[0] -is [Management.Automation.Language.FunctionDefinitionAst] }, $true)
    foreach ($function in $functions) {
        $place = "${name}:$($function.Extent.StartLineNumber)"
        if ($function.Name -in $Shared) { Get-Problem $place "$($function.Name) is in the shared module. Use that." }
        $help = $function.GetHelpContent()
        if ($null -eq $help -or -not $help.Synopsis) { Get-Problem $place "$($function.Name) has no help." }
    }
}

function Test-FileList {
    <#
    .SYNOPSIS
        Checks that only files of the plugin are in its folder, because an administrator approves all of them.
    .PARAMETER Path
        The plugin's folder.
    .PARAMETER Id
        The plugin's id. A sample may hold the empty checklist.
    .EXAMPLE
        Test-FileList -Path $folder -Id 'Sample.Starter'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][string]$Id)

    $strange = '*.Tests.ps1', '*.log', '*.pdb', '*.tmp', '*.bak', 'Thumbs.db', '.*'
    foreach ($file in Get-ChildItem -LiteralPath $Path -Recurse -File -Force) {
        $isStrange = @($strange | Where-Object { $file.Name -like $_ }).Count -gt 0
        $isList = $file.Name -eq 'CHECKLIST.md' -and $Id -notlike 'Sample.*'
        if ($isStrange -or $isList) { Get-Problem $file.Name "It doesn't belong in the plugin's folder." }
    }
}

function Test-Plugin {
    <#
    .SYNOPSIS
        Runs every check.
    .PARAMETER Path
        The plugin's folder.
    .PARAMETER TestFolder
        The folder with its tests, or an empty text.
    .EXAMPLE
        Test-Plugin -Path .\samples\plugins\Sample.Starter -TestFolder .\tests
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path, [AllowEmptyString()][string]$TestFolder = '')

    $folder = (Resolve-Path -LiteralPath $Path).ProviderPath.TrimEnd('\', '/')
    $manifest = Get-Content -LiteralPath (Join-Path $folder 'Plugin.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    Test-Manifest -Manifest $manifest -Folder (Split-Path -Path $folder -Leaf)
    Test-Document -Path $folder -Manifest $manifest
    Test-FileList -Path $folder -Id ([string](Get-Entry $manifest 'id'))

    $module = Join-Path $PSScriptRoot '..\src\PluginModule\Packager.Plugin.psm1'
    $shared = @(Select-String -LiteralPath $module -Pattern '^function (\S+)' |
            ForEach-Object { $_.Matches[0].Groups[1].Value })
    $address = @(Get-Entry $manifest 'connectsTo' | Where-Object { $_ })
    $scripts = @(Get-ChildItem -LiteralPath $folder -Recurse -File | Where-Object { $_.Extension -eq '.ps1' })
    foreach ($script in $scripts) { Test-Script -File $script -Address $address -Shared $shared }

    if ($TestFolder -and $manifest.run -like '*.ps1') {
        $test = [IO.Path]::GetFileNameWithoutExtension($manifest.run) + '.Tests.ps1'
        if (-not (Test-Path -LiteralPath (Join-Path $TestFolder $test))) { Get-Problem $test 'There are no tests.' }
    }
    if ($scripts.Count -eq 0) { return }
    if (-not (Get-Module -Name PSScriptAnalyzer -ListAvailable)) {
        Write-Warning 'PSScriptAnalyzer is not installed, so its rules were not checked.'
        return
    }
    $settings = Join-Path $PSScriptRoot '..\PSScriptAnalyzerSettings.psd1'
    foreach ($finding in Invoke-ScriptAnalyzer -Path $folder -Recurse -Settings $settings) {
        Get-Problem "$($finding.ScriptName):$($finding.Line)" "$($finding.RuleName): $($finding.Message)"
    }
}

# The tests load the functions with a dot, and then nothing should run.
if ($MyInvocation.InvocationName -eq '.') { return }
try { $problems = @(Test-Plugin -Path $Path -TestFolder $TestFolder) } catch {
    Write-Error -Message "The plugin can't be read: $_" -ErrorAction Continue
    exit 2
}
$problems
if ($problems.Count -gt 0) { exit 1 }
exit 0
