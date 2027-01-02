#Requires -Version 5.1
<#
.SYNOPSIS
    Builds the C# tool and puts everything it needs in one folder, ready to copy to a packager's PC.

.DESCRIPTION
    Needs the .NET SDK. The folder holds the wizard, the command line, the wrapper, the script that finds
    BMC's checksums, and one library, Newtonsoft.Json.

.PARAMETER OutputFolder
    The folder to create. It must not exist yet.

.EXAMPLE
    .\New-ToolFolder.ps1 -OutputFolder 'D:\Packager'
#>
[CmdletBinding(SupportsShouldProcess)]
param([Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$OutputFolder)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (Test-Path -LiteralPath $OutputFolder) { throw "The folder is already there: $OutputFolder" }
if ($PSCmdlet.ShouldProcess($OutputFolder, 'Build the tool')) {
    foreach ($name in 'Packaging.Cli', 'Packaging.Wizard') {
        $project = Join-Path $PSScriptRoot "..\src\$name"
        dotnet build $project --configuration Release --output $OutputFolder --nologo --verbosity quiet
        if ($LASTEXITCODE) { throw "The build of $name failed: code $LASTEXITCODE" }
    }
    Get-Item -LiteralPath $OutputFolder
}
