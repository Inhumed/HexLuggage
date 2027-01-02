#Requires -Version 5.1
<#
    For the tests of plugins that are scripts: a complete copy of one, as the build makes it, and a real start of it.
#>

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function New-PluginCopy {
    <#
    .SYNOPSIS
        Copies a plugin from the repository and adds the shared module. Returns the full path of its script.
    .PARAMETER Plugin
        Its folder in the repository, such as samples\plugins\Sample.Starter.
    .PARAMETER Destination
        A folder for tests, such as $TestDrive.
    .EXAMPLE
        . (New-PluginCopy -Plugin 'samples\plugins\Sample.Starter' -Destination $TestDrive)
    #>
    [CmdletBinding(SupportsShouldProcess)]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Plugin, [Parameter(Mandatory)][string]$Destination)

    $root = Split-Path -Path $PSScriptRoot
    $folder = Join-Path $Destination (Split-Path -Path $Plugin -Leaf)
    if (-not $PSCmdlet.ShouldProcess($folder, 'Copy a plugin')) { return }
    Copy-Item -Path (Join-Path $root $Plugin) -Destination $folder -Recurse -Force
    Copy-Item -Path (Join-Path $root 'src\PluginModule\Packager.Plugin.psm1') -Destination $folder
    $manifest = Get-Content -LiteralPath (Join-Path $folder 'Plugin.json') -Raw | ConvertFrom-Json
    Join-Path $folder $manifest.run
}

function Invoke-PluginScript {
    <#
    .SYNOPSIS
        Starts a plugin's script the way the tool does, and returns its answers, its log and its exit code.
    .PARAMETER Path
        The script.
    .PARAMETER Question
        The question. A text goes to the plugin as it is.
    .EXAMPLE
        Invoke-PluginScript -Path $script -Question @{ protocol = 1; action = 'count'; step = 1 }
    #>
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][object]$Question)

    $text = if ($Question -is [string]) { $Question } else { $Question | ConvertTo-Json -Compress -Depth 8 }
    # The same one that runs the tests. PowerShell 7 is only for a quick look on another system.
    $shell = Join-Path $PSHOME 'powershell.exe'
    if (-not (Test-Path -LiteralPath $shell)) { $shell = (Get-Command -Name 'pwsh').Source }
    $start = New-Object -TypeName Diagnostics.ProcessStartInfo -Property @{
        FileName = $shell; UseShellExecute = $false; CreateNoWindow = $true
        Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File ""$Path"""
        RedirectStandardInput = $true; RedirectStandardOutput = $true; RedirectStandardError = $true
    }
    $process = [Diagnostics.Process]::Start($start)
    try {
        $process.StandardInput.Write($text)
        $process.StandardInput.Close()
        $log = $process.StandardError.ReadToEndAsync()
        $output = $process.StandardOutput.ReadToEnd()
        $process.WaitForExit()
        [PSCustomObject]@{
            Answers = @($output -split '\r?\n' | Where-Object { $_ } | ForEach-Object { $_ | ConvertFrom-Json })
            Log = $log.GetAwaiter().GetResult(); ExitCode = $process.ExitCode
        }
    } finally {
        $process.Dispose()
    }
}

function Get-LostValue {
    <#
    .SYNOPSIS
        Returns where an answer holds the result of a command that gave nothing. Windows PowerShell 5.1 writes that as
        {} and not as null, and then the tool refuses the answer. PowerShell 7 writes null, so only this finds it there.
    .PARAMETER Answer
        The answer, or a part of it.
    .PARAMETER Place
        Where that part is.
    .EXAMPLE
        Get-LostValue -Answer $page | Should -BeNullOrEmpty
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][AllowEmptyCollection()][object]$Answer, [string]$Place = 'answer')

    if ($Answer -is [string] -or $Answer -is [ValueType]) { return }
    $isTable = $Answer -is [Collections.IDictionary]
    $isList = -not $isTable -and $Answer -is [Collections.IList]
    $names = if ($isTable) { @($Answer.Keys) }
    elseif ($isList) { @(for ($index = 0; $index -lt $Answer.Count; $index++) { $index }) }
    else { @($Answer.PSObject.Properties | ForEach-Object { $_.Name }) }
    foreach ($name in $names) {
        # Not in a variable of its own or as an argument, because that can turn it into a real null.
        $isNothing = if ($isTable -or $isList) { @($Answer[$name]).Count -eq 0 -and $null -eq $Answer[$name] }
        else { @($Answer.$name).Count -eq 0 -and $null -eq $Answer.$name }
        if ($isNothing) { "$Place.$name" } else {
            $value = if ($isTable -or $isList) { , $Answer[$name] } else { , $Answer.$name }
            if ($null -ne $value) { Get-LostValue -Answer $value -Place "$Place.$name" }
        }
    }
}

Export-ModuleMember -Function New-PluginCopy, Invoke-PluginScript, Get-LostValue
