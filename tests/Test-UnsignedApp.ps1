<#
.SYNOPSIS
    Starts the unsigned test app from the places the wizard may live in, and checks what its window says.
.DESCRIPTION
    Runs on a throwaway machine with a desktop, because it makes a temporary network share. It can't show what a
    company's own policy does: that needs the steps in docs/unsigned-app-test.md.
.PARAMETER WorkFolder
    A folder for the copies and the pictures. It is created when it isn't there.
.PARAMETER ThrowawayMachine
    Confirms that this machine may be changed.
#>
[CmdletBinding()]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseCompatibleTypes', '',
    Justification = 'Add-Type below loads the Windows assemblies that hold these types.')]
param(
    [Parameter(Mandatory = $true)][string]$WorkFolder,
    [Parameter(Mandatory = $true)][switch]$ThrowawayMachine
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (-not $ThrowawayMachine) { throw 'Run this only on a machine you can throw away.' }

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, WindowsBase, System.Drawing

function Get-WindowFact {
    # Starts the program, reads the values in its window, saves a picture and closes it.
    param([string]$ProgramPath, [string]$PicturePath)

    # Without the Windows shell, so a warning about the download mark can't stop this unattended test.
    $start = New-Object System.Diagnostics.ProcessStartInfo $ProgramPath
    $start.UseShellExecute = $false
    $process = [System.Diagnostics.Process]::Start($start)
    try {
        $deadline = (Get-Date).AddSeconds(60)
        do {
            Start-Sleep -Milliseconds 500
            $process.Refresh()
            if ($process.HasExited) { throw "The app closed by itself with exit code $($process.ExitCode)." }
            if ((Get-Date) -gt $deadline) { throw 'No window opened within 60 seconds.' }
        } until ($process.MainWindowHandle -ne [IntPtr]::Zero)
        Start-Sleep -Seconds 2

        $window = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
        $frame = $window.Current.BoundingRectangle
        $picture = New-Object System.Drawing.Bitmap ([int]$frame.Width), ([int]$frame.Height)
        $graphics = [System.Drawing.Graphics]::FromImage($picture)
        $graphics.CopyFromScreen([int]$frame.X, [int]$frame.Y, 0, 0, $picture.Size)
        $picture.Save($PicturePath)
        $graphics.Dispose()
        $picture.Dispose()

        $everything = [System.Windows.Automation.Condition]::TrueCondition
        $facts = @{}
        foreach ($item in $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $everything)) {
            if ($item.Current.AutomationId) { $facts[$item.Current.AutomationId] = $item.Current.Name }
        }
        $facts
        $null = $process.CloseMainWindow()
        if (-not $process.WaitForExit(10000)) { throw 'The app did not close.' }
        if ($process.ExitCode -ne 0) { throw "The app ended with exit code $($process.ExitCode)." }
    } finally {
        if (-not $process.HasExited) { $process.Kill() }
    }
}

$source = Join-Path $PSScriptRoot 'unsigned-app\UnsignedAppTest.exe'
$signature = (Get-AuthenticodeSignature -FilePath $source).Status
if ($signature -ne 'NotSigned') { throw "The app must not be signed, but its signature is $signature." }

$name = Split-Path $source -Leaf
$local = Join-Path $WorkFolder 'local'
$download = Join-Path $WorkFolder 'download'
$null = New-Item -Path $local, $download -ItemType Directory -Force
Copy-Item -Path $source -Destination $local
Copy-Item -Path $source -Destination $download
Set-Content -Path (Join-Path $download $name) -Stream Zone.Identifier -Value '[ZoneTransfer]', 'ZoneId=3'
$everyone = (New-Object System.Security.Principal.SecurityIdentifier 'S-1-1-0').Translate(
    [System.Security.Principal.NTAccount]).Value
$share = New-SmbShare -Name 'UnsignedAppTest' -Path $local -ReadAccess $everyone

try {
    $cases = @(
        @{ Case = 'Local'; Path = "$local\$name"; From = 'Local drive*'; Mark = 'No' }
        @{ Case = 'Download'; Path = "$download\$name"; From = 'Local drive*'; Mark = 'Yes' }
        @{ Case = 'Share'; Path = "\\localhost\UnsignedAppTest\$name"; From = 'Network share'; Mark = 'No' }
    )
    $failed = 0
    foreach ($case in $cases) {
        $facts = Get-WindowFact -ProgramPath $case.Path -PicturePath (Join-Path $WorkFolder "$($case.Case).png")
        $checks = @(
            ($facts['Signature'] -eq 'Not signed')
            ($facts['Started from'] -like $case.From)
            ($facts['Download mark'] -eq $case.Mark)
            ($facts['Administrator rights'] -in 'Yes', 'No')
            ($facts['Windows build'] -match '^\d+\.\d+$')
        )
        $passed = $checks -notcontains $false
        if (-not $passed) { $failed++ }
        $shown = $facts.GetEnumerator() | Sort-Object Name | ForEach-Object { "$($_.Name): $($_.Value)" }
        [pscustomobject]@{ Case = $case.Case; Passed = $passed; Shown = $shown -join '; ' }
    }
    if ($failed) { throw "$failed of $($cases.Count) cases failed." }
} finally {
    $share | Remove-SmbShare -Force
}
