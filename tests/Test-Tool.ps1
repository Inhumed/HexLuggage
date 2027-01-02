#Requires -Version 5.1
<#
.SYNOPSIS
    Lets the C# tool turn real installers into packages, then installs and removes them as SYSTEM.

.DESCRIPTION
    Every check is tried; the script ends with 1 when any of them failed. It moves the tool and the Packages folder to
    the Windows drive halfway, so start with both on another drive. Never run it on a PC someone uses.

.PARAMETER ToolFolder
    Folder from tools\New-ToolFolder.ps1. It is moved.

.PARAMETER InstallerFolder
    Folder with chrome.msi, winmerge.exe (Inno Setup), dotnet.exe (WiX bundle), npp.exe (NSIS), bundle.exe (WiX bundle
    with one MSI), stored.exe, iexpress.exe, sevenzip.exe (one MSI inside), the folder patched (setup.ini, an
    MSI and its patch) and patched.exe with the same files.

.PARAMETER WorkFolder
    Folder for the packages. A space in its name is a good idea, because paths must be quoted everywhere.

.PARAMETER ThrowawayMachine
    Confirms that software on this machine may be installed and removed.

.EXAMPLE
    .\Test-Tool.ps1 -ToolFolder 'D:\Tool' -InstallerFolder 'D:\Installers' -WorkFolder 'D:\test 1' -ThrowawayMachine
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$ToolFolder,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$InstallerFolder,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$WorkFolder,
    [Parameter(Mandatory)][switch]$ThrowawayMachine
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (-not $ThrowawayMachine) { throw 'This installs and removes software. Run it only on a throwaway machine.' }

$script:Failed = 0
$script:Tool = Join-Path $ToolFolder 'packager.exe'
$script:Packages = Join-Path $WorkFolder 'Packages'
$runAsSystem = Join-Path $PSScriptRoot '..\tools\Invoke-PackageAsSystem.ps1'

function Assert-That {
    <#
    .SYNOPSIS
        Prints one check and counts it when it failed.
    .PARAMETER Name
        What should be true.
    .PARAMETER Actual
        What was found.
    .PARAMETER Expected
        What was expected.
    .EXAMPLE
        Assert-That -Name 'Install returns 0' -Actual $code -Expected 0
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Name, [AllowNull()][object]$Actual, [AllowNull()][object]$Expected = $true)

    if ("$Actual" -eq "$Expected") {
        Write-Output "PASS  $Name"
    } else {
        $script:Failed++
        Write-Output "FAIL  $Name (found '$Actual', expected '$Expected')"
    }
}

function Assert-ToolOutput {
    <#
    .SYNOPSIS
        Runs the tool, prints what it says and checks its exit code and that a line matches each pattern.
    .DESCRIPTION
        Every call of the tool goes through here. When somebody saves this script's output with *>, Windows PowerShell
        5.1 turns what the tool writes as an error into an error of its own, and Stop would end the whole test there.
    .PARAMETER Arguments
        The arguments for the tool.
    .PARAMETER Pattern
        Regular expressions. Each must match a line.
    .PARAMETER Code
        The exit code that is right.
    .EXAMPLE
        Assert-ToolOutput -Arguments 'inspect', 'D:\setup.exe' -Pattern 'Kind +NSIS'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string[]]$Arguments, [string[]]$Pattern = @(), [int]$Code = 0)

    $ErrorActionPreference = 'Continue'
    # A tool that doesn't start at all still ends the test. Otherwise the exit code would be the one before it.
    try { $lines = @(& $script:Tool @Arguments 2>&1 | ForEach-Object { "$_" }) } catch { throw }
    $found = $LASTEXITCODE
    $lines | ForEach-Object { "      $_" }
    $label = "$($Arguments[0]) $(Split-Path $Arguments[1] -Leaf)"
    Assert-That -Name "$label returns $Code" -Actual $found -Expected $Code
    foreach ($entry in $Pattern) {
        Assert-That -Name "$label says '$entry'" -Actual (@($lines -match $entry).Count -gt 0)
    }
}

function Get-InstallerTrace {
    <#
    .SYNOPSIS
        Returns why Windows Installer stopped, and which installers and updaters are still running.
    .PARAMETER LogFolder
        The package's log folder.
    .EXAMPLE
        Get-InstallerTrace -LogFolder 'C:\Install\Logs\Google.Chrome'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$LogFolder)

    # Windows Installer writes this line for the action that failed. The reason is just above it.
    Get-ChildItem -Path $LogFolder -Filter '*-msi*.log' |
        Select-String -Pattern 'return value 3' -Context 15, 2 | Select-Object -First 2 | ForEach-Object { "$_" }
    # Chrome's own installer writes its reason in one of these.
    foreach ($folder in "$env:SystemRoot\Temp", "$env:SystemRoot\SystemTemp") {
        $log = Join-Path $folder 'chrome_installer.log'
        if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log -Tail 40 }
    }
    $log = Join-Path ${env:ProgramFiles(x86)} 'Google\GoogleUpdater\updater.log'
    if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log -Tail 40 }
    Get-CimInstance -ClassName Win32_Process | Where-Object { $_.Name -match 'setup|install|update|msiexec' } |
        ForEach-Object { "Still running: $($_.Name) since $($_.CreationDate): $($_.CommandLine)" }
}

function Wait-GoogleUpdater {
    <#
    .SYNOPSIS
        Waits until Google's updater has finished removing itself.
    .DESCRIPTION
        Removing Chrome starts the updater once more. When no Google app is left, it removes itself in the background.
        Installing Chrome during that fails with Google's own error 75044, seen on 2026-12-31.
    .PARAMETER TimeoutSeconds
        How long to wait.
    .EXAMPLE
        Wait-GoogleUpdater
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([int]$TimeoutSeconds = 180)

    $start = Get-Date
    $quiet = 0
    # A script does the last part, so there can be a moment between the two programs.
    while ($quiet -lt 5 -and ((Get-Date) - $start).TotalSeconds -lt $TimeoutSeconds) {
        $busy = @(Get-CimInstance -ClassName Win32_Process | Where-Object {
                $_.Name -eq 'updater.exe' -or ($_.Name -eq 'cmd.exe' -and $_.CommandLine -match 'uninstall') })
        $quiet++
        if ($busy.Count) {
            $quiet = 0
            "Waiting for: $($busy[0].CommandLine)"
        }
        Start-Sleep -Seconds 1
    }
    $folder = Join-Path ${env:ProgramFiles(x86)} 'Google\GoogleUpdater'
    $seconds = [int]((Get-Date) - $start).TotalSeconds
    Write-Output "Waited $seconds seconds. The updater's folder is still there: $(Test-Path -LiteralPath $folder)"
}

function Test-Package {
    <#
    .SYNOPSIS
        Installs a package as SYSTEM, detects it, removes it and detects again.
    .PARAMETER Name
        The package's name.
    .PARAMETER InstallArguments
        More arguments for the install.
    .PARAMETER Installed
        A check to run while the app is installed.
    .EXAMPLE
        Test-Package -Name 'WinMerge.WinMerge'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Name, [string]$InstallArguments = '', [scriptblock]$Installed = {})

    $folder = Join-Path $script:Packages "Generated\Applications\$Name\Build\$Name"
    if (-not (Test-Path -LiteralPath $folder)) {
        Assert-That -Name "$Name was built" -Actual $false
        return
    }
    $before = $script:Failed
    $logs = Join-Path $env:SystemDrive "Install\Logs\$Name"
    $install = "-Action Install -Execute $InstallArguments".Trim()
    foreach ($run in @('-Action Detect', 1), @($install, 0), @('-Action Detect', 0)) {
        & $runAsSystem -PackageFolder $folder -Arguments $run[0] | Out-Null
        Assert-That -Name "$Name $($run[0]) returns $($run[1])" -Actual $LASTEXITCODE -Expected $run[1]
        if ($LASTEXITCODE -ne $run[1] -and (Test-Path -LiteralPath $logs)) { Get-InstallerTrace -LogFolder $logs }
    }
    & $Installed
    foreach ($run in @('-Action Uninstall -Execute', 0), @('-Action Detect', 1)) {
        & $runAsSystem -PackageFolder $folder -Arguments $run[0] | Out-Null
        Assert-That -Name "$Name $($run[0]) returns $($run[1])" -Actual $LASTEXITCODE -Expected $run[1]
    }
    if ($script:Failed -gt $before) {
        Get-ChildItem -Path $logs |
            Where-Object { $_.Name -notlike '*-msi*' } | Get-Content
    }
}

function New-SampleProgram {
    <#
    .SYNOPSIS
        Makes a small program without an installer, which writes "works" or waits when it gets an argument.
    .PARAMETER Folder
        The new folder for it.
    .PARAMETER Version
        Its version.
    .EXAMPLE
        New-SampleProgram -Folder 'D:\test\1.0' -Version '1.0.0.0'
    #>
    [CmdletBinding(SupportsShouldProcess)]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$Folder, [Parameter(Mandatory)][string]$Version)

    $path = Join-Path $Folder 'packagersample.exe'
    if (-not $PSCmdlet.ShouldProcess($path, 'Create')) { return }
    $null = New-Item -Path $Folder -ItemType Directory -Force
    # The maker's name starts like the one of a license that the tool knows.
    $code = @"
using System; using System.Reflection; using System.Threading;
[assembly: AssemblyProduct("Packager sample")] [assembly: AssemblyCompany("Sysinternals stand-in for this test")]
[assembly: AssemblyFileVersion("$Version")] [assembly: AssemblyVersion("$Version")]
static class Program$($Version -replace '\D') {
    static void Main(string[] arguments) {
        if (arguments.Length > 0) { Thread.Sleep(300000); }
        Console.Write("works");
    }
}
"@
    Add-Type -TypeDefinition $code -OutputAssembly $path -OutputType ConsoleApplication
    return $path
}

function Invoke-SignIn {
    <#
    .SYNOPSIS
        Lets Windows run Active Setup for this user, as it does at sign-in, and waits for it.
    .EXAMPLE
        Invoke-SignIn
    #>
    [CmdletBinding()]
    param()

    $process = Start-Process -FilePath 'runonce.exe' -ArgumentList '/AlternateShellStartup' -PassThru
    if (-not $process.WaitForExit(120000)) { $process.Kill() }
}

$null = New-Item -Path $WorkFolder -ItemType Directory -Force
Assert-ToolOutput -Arguments 'folder', $script:Packages, '--create'

Write-Output '== Recognizing'
$bundle = Join-Path $InstallerFolder 'bundle.exe'
Assert-ToolOutput -Arguments 'inspect', $bundle, '--unpacker', 'none' -Pattern 'Kind +WiX bundle',
'MSI inside: sample\.msi', 'Runs +sample\.msi'
# The test machine has 7-Zip. Most packagers' PCs may not, so these run without it.
foreach ($name in 'iexpress.exe', 'sevenzip.exe') {
    Assert-ToolOutput -Arguments 'inspect', (Join-Path $InstallerFolder $name), '--unpacker', 'none' -Pattern (
        'Runs +sample\.msi'), 'were not read'
}
$npp = Join-Path $InstallerFolder 'npp.exe'
Assert-ToolOutput -Arguments 'inspect', $npp, '--unpacker', 'none' -Pattern 'No MSI was found'
Assert-ToolOutput -Arguments 'inspect', $npp -Pattern 'The 7-Zip on this PC was used'
Assert-ToolOutput -Arguments 'inspect', (Join-Path $InstallerFolder 'patched') -Pattern 'Runs +sample\.msi',
'Version +1\.0\.1 +\(from the patch update\.msp\)'
Assert-ToolOutput -Arguments 'inspect', (Join-Path $InstallerFolder 'patched.exe'), '--unpacker', 'none' -Pattern (
    'Runs +sample\.msi'), 'Version +1\.0\.1 +\(from the patch update\.msp\)', 'Patch +update\.msp'
Assert-ToolOutput -Arguments 'arguments', (Join-Path $InstallerFolder 'patched\sample.msi') -Pattern 'EXTRA=none',
'ALLUSERS=1 +1 installs the app for every user'
Assert-ToolOutput -Arguments 'arguments', (Join-Path $InstallerFolder 'npp.exe') -Pattern '/S +no window'

Write-Output '== Building, with no installer arguments typed'
Assert-ToolOutput -Arguments 'build', (Join-Path $InstallerFolder 'chrome.msi') -Pattern 'Package +Google\.Chrome$',
'Signed by +Google LLC \(valid\)'
Assert-ToolOutput -Arguments 'build', (Join-Path $InstallerFolder 'winmerge.exe'), '--name', 'WinMerge.WinMerge',
'--desktop-shortcut', 'auto', '--shortcut-name', 'Compare (test)', '--shortcut-for-everyone', '--skip-if-installed'
Assert-ToolOutput -Arguments 'build', (Join-Path $InstallerFolder 'dotnet.exe'), '--name', 'Microsoft.DotNet10'
Assert-ToolOutput -Arguments 'build', (Join-Path $InstallerFolder 'npp.exe'), '--name', 'NotepadPlusPlus.Editor',
'--desktop-shortcut', 'auto', '--shortcut-name', 'Text editor (test)', '--shortcut-on-request'
Assert-ToolOutput -Arguments 'build', $bundle, '--name', 'Packaging.InnerMsi'
Assert-ToolOutput -Arguments 'build', (Join-Path $InstallerFolder 'patched.exe'), '--unpacker', 'none',
'--name', 'Packaging.PatchedExe'
$patched = Join-Path $script:Packages 'Generated\Applications\Packaging.PatchedExe\Build\Packaging.PatchedExe'
Assert-That -Name 'The package from the EXE brings the patch' -Expected 'update.msp' -Actual "$(
    (Get-Content -LiteralPath (Join-Path $patched 'Package.json') -Raw | ConvertFrom-Json).steps[0].patches)"
Assert-ToolOutput -Arguments 'build', (Join-Path $InstallerFolder 'stored.exe'), '--unpacker', 'none',
'--name', 'Packaging.StoredMsi' -Pattern 'Note +It holds one MSI'
$marker = Join-Path $env:ProgramData 'packager-marker.txt'
$setMarker = Join-Path $WorkFolder 'Set-Marker.ps1'
$removeMarker = Join-Path $WorkFolder 'Remove-Marker.ps1'
"Set-Content -LiteralPath '$marker' -Value 'here' -Encoding UTF8" | Set-Content -LiteralPath $setMarker -Encoding UTF8
"Remove-Item -LiteralPath '$marker'" | Set-Content -LiteralPath $removeMarker -Encoding UTF8
Assert-ToolOutput -Arguments 'build', (Join-Path $InstallerFolder 'patched'), '--name', 'Packaging.Patched',
'--remove-older', 'auto', '--script', "after install $setMarker", '--script', "before uninstall $removeMarker",
'--firewall', 'Allow in TCP 50080, 50090-50099', '--firewall',
'Block out %ProgramFiles%\Sample\sample.exe',
'--firewall-before-install', '--replace-firewall-rules' -Pattern 'Older versions', 'Scripts', 'Firewall rules'

Write-Output '== Moving the tool and the Packages folder to the Windows drive'
$newTool = Join-Path $env:SystemDrive 'Packager moved'
$newPackages = Join-Path $env:SystemDrive 'Packages moved'
Copy-Item -LiteralPath $ToolFolder -Destination $newTool -Recurse
Copy-Item -LiteralPath $script:Packages -Destination $newPackages -Recurse
Remove-Item -LiteralPath $ToolFolder, $script:Packages -Recurse -Force
$script:Tool = Join-Path $newTool 'packager.exe'
$script:Packages = $newPackages
Assert-ToolOutput -Arguments 'folder', $newPackages
$chrome = Join-Path $newPackages 'Generated\Applications\Google.Chrome\Build\Google.Chrome'
Assert-ToolOutput -Arguments 'check', $chrome -Pattern 'complete and unchanged'
Assert-ToolOutput -Arguments 'build', (Join-Path $InstallerFolder 'chrome.msi'), '--replace', '--desktop-shortcut',
'auto' -Pattern 'Built: C:'

Write-Output '== Installing and removing as SYSTEM'
$public = [System.Environment]::GetFolderPath('CommonDesktopDirectory')
$own = Join-Path ([System.Environment]::GetFolderPath('DesktopDirectory')) 'Text editor (test).lnk'
$shell = New-Object -ComObject WScript.Shell
Test-Package -Name 'WinMerge.WinMerge' -Installed {
    $shortcut = $shell.CreateShortcut((Join-Path $public 'Compare (test).lnk'))
    Assert-That -Name 'the public shortcut opens the program' -Actual ($shortcut.TargetPath -like '*\WinMergeU.exe')
    # A second install would make the shortcut again, so its absence shows that nothing ran.
    Remove-Item -LiteralPath (Join-Path $public 'Compare (test).lnk')
    $folder = Join-Path $script:Packages 'Generated\Applications\WinMerge.WinMerge\Build\WinMerge.WinMerge'
    & $runAsSystem -PackageFolder $folder -Arguments '-Action Install -Execute' | Out-Null
    Assert-That -Name 'an install over the same version returns 0' -Actual $LASTEXITCODE -Expected 0
    Assert-That -Name 'and changes nothing' -Actual (
        Test-Path -LiteralPath (Join-Path $public 'Compare (test).lnk')) -Expected $false
}
Assert-That -Name 'the public shortcut is gone' -Actual (
    Test-Path -LiteralPath (Join-Path $public 'Compare (test).lnk')) -Expected $false
Test-Package -Name 'Microsoft.DotNet10'

Write-Output '== A shortcut on the own desktop, for an app in another folder'
$editor = 'NotepadPlusPlus.Editor'
$install = "-DesktopShortcut -InstallPath `"$env:SystemDrive\Custom apps\Editor`""
Test-Package -Name $editor -InstallArguments $install -Installed {
    Invoke-SignIn
    Assert-That -Name 'the shortcut is on the own desktop' -Actual (Test-Path -LiteralPath $own)
    Assert-That -Name 'it opens the program in the other folder' -Actual (
        $shell.CreateShortcut($own).TargetPath) -Expected "$env:SystemDrive\Custom apps\Editor\notepad++.exe"
    Remove-Item -LiteralPath $own
    $folder = Join-Path $script:Packages "Generated\Applications\$editor\Build\$editor"
    & $runAsSystem -PackageFolder $folder -Arguments "-Action Install -Execute $install" | Out-Null
    Invoke-SignIn
    Assert-That -Name 'a deleted shortcut stays away after another install' -Actual (
        Test-Path -LiteralPath $own) -Expected $false
}
Test-Package -Name $editor -InstallArguments '-DesktopShortcut' -Installed {
    Invoke-SignIn
    Assert-That -Name 'a new install after an uninstall adds it again' -Actual (Test-Path -LiteralPath $own)
}
Invoke-SignIn
Assert-That -Name 'the shortcut is gone after the next sign-in' -Actual (Test-Path -LiteralPath $own) -Expected $false
Test-Package -Name 'Packaging.InnerMsi'
Test-Package -Name 'Packaging.StoredMsi'
Test-Package -Name 'Packaging.Patched' -Installed {
    Assert-That -Name 'the package ran its own script' -Actual (Test-Path -LiteralPath $marker)
    $rules = @(Get-NetFirewallRule -Group 'Packaging.Patched' | ForEach-Object { "$($_.Direction) $($_.Action)" })
    Assert-That -Name 'both firewall rules are there' -Actual (($rules | Sort-Object) -join ', ') -Expected (
        'Inbound Allow, Outbound Block')
}
Assert-That -Name 'the script before the uninstall ran' -Actual (Test-Path -LiteralPath $marker) -Expected $false
Assert-That -Name 'the firewall rules are gone' -Actual (
    @(Get-NetFirewallRule | Where-Object { $_.Group -eq 'Packaging.Patched' }).Count) -Expected 0

Write-Output '== A program without an installer'
$name = 'Packaging.SampleProgram'
$app = Join-Path $env:ProgramFiles 'Packager sample'
$folder = Join-Path $script:Packages "Generated\Applications\$name\Build\$name"
$programs = Join-Path $WorkFolder 'Programs'
$old = New-SampleProgram -Folder (Join-Path $programs '1.0') -Version '1.0.0.0'
'old' | Set-Content -LiteralPath (Join-Path $programs '1.0\only in 1.0.txt') -Encoding UTF8
$new = New-SampleProgram -Folder (Join-Path $programs '1.1') -Version '1.1.0.0'
$build = '--name', $name, '--copy-to', 'auto', '--add-to-path', '--accept-license', '--replace'
Assert-ToolOutput -Arguments (@('build', (Split-Path $old), '--main', 'packagersample.exe') + $build) -Pattern (
    'Copied to +%ProgramFiles%\\Packager sample'), 'License '
Test-Package -Name $name -Installed {
    $path = [System.Environment]::GetEnvironmentVariable('Path', 'Machine') -split ';'
    Assert-That -Name 'its folder is in the PATH once' -Actual @($path -eq $app).Count -Expected 1
    Assert-That -Name 'it starts' -Actual (& (Join-Path $app 'packagersample.exe')) -Expected 'works'
    Assert-That -Name 'it is marked as accepted for new users' -Actual (Test-Path -Path (
            "HKLM:\SOFTWARE\Microsoft\Active Setup\Installed Components\*$name*"))
    $running = Start-Process -FilePath (Join-Path $app 'packagersample.exe') -ArgumentList 'wait' -PassThru
    Assert-ToolOutput -Arguments (@('build', (Split-Path $new), '--main', 'packagersample.exe') + $build)
    & $runAsSystem -PackageFolder $folder -Arguments '-Action Install -Execute' | Out-Null
    Assert-That -Name 'an update while it runs returns 70027' -Actual $LASTEXITCODE -Expected 70027
    Assert-That -Name 'and changes nothing' -Actual (Test-Path -LiteralPath (Join-Path $app 'only in 1.0.txt'))
    $running.Kill()
    $running.WaitForExit()
    & $runAsSystem -PackageFolder $folder -Arguments '-Action Install -Execute' | Out-Null
    Assert-That -Name 'an update returns 0' -Actual $LASTEXITCODE -Expected 0
    Assert-That -Name 'the update leaves no old file' -Expected 'packagersample.exe' -Actual (
        Get-ChildItem -LiteralPath $app -Force | Select-Object -ExpandProperty Name)
}
Assert-That -Name 'the folder of the program is gone' -Actual (Test-Path -LiteralPath $app) -Expected $false
$path = [System.Environment]::GetEnvironmentVariable('Path', 'Machine') -split ';'
Assert-That -Name 'the PATH is as before' -Actual @($path -eq $app).Count -Expected 0

Write-Output '== The checks of step 1, with the Chrome package from the tool'
& (Join-Path $PSScriptRoot 'Test-ChromePackage.ps1') -PackageFolder $chrome -ThrowawayMachine

Write-Output '== Chrome, which puts its own shortcut on the public desktop'
Wait-GoogleUpdater
Test-Package -Name 'Google.Chrome' -Installed {
    Invoke-SignIn
    $desktops = $public, [System.Environment]::GetFolderPath('DesktopDirectory')
    $found = @($desktops | ForEach-Object { Test-Path -LiteralPath (Join-Path $_ 'Google Chrome.lnk') })
    Assert-That -Name 'only the own desktop has a Chrome shortcut' -Actual "$found" -Expected 'False True'
}

Write-Output '== Publishing the tested build, then a new one, and going back'
$name = 'Packaging.InnerMsi'
$place = '--packages', $script:Packages
Assert-ToolOutput -Arguments (@('publish', $name, '--note', 'Tested') + $place) -Pattern (
    'Live: .* 1\.0\.0-b1, Published')
$bundle = Join-Path $InstallerFolder 'bundle.exe'
Assert-ToolOutput -Arguments (@('build', $bundle, '--name', $name, '--timeout', '30') + $place)
Assert-ToolOutput -Arguments (@('publish', $name) + $place) -Pattern 'Live: .* 1\.0\.0-b2'
Assert-ToolOutput -Arguments (@('status', $name, '--to', 'Validated') + $place) -Pattern 'is now Validated'
Assert-ToolOutput -Arguments (@('rollback', $name, '--to', '1.0.0-b1') + $place) -Pattern 'Live: .* 1\.0\.0-b1'
Assert-ToolOutput -Arguments (@('list', $name) + $place) -Pattern '1\.0\.0-b2 +Validated', '1\.0\.0-b1 \* .*Tested'
Assert-ToolOutput -Arguments 'check', (Join-Path $script:Packages "Built\Applications\$name\Current\$name")

Write-Output '== Updating with a newer installer from Intake, and rebuilding'
$name = 'Packaging.Sample'
$old = Join-Path $InstallerFolder 'sample-1.0.0.msi'
Assert-ToolOutput -Arguments (@('build', $old, '--name', $name, '--property', 'EXTRA=kept') + $place)
Assert-ToolOutput -Arguments (@('publish', $name) + $place)
Copy-Item -LiteralPath $old, (Join-Path $InstallerFolder 'sample-1.0.1.msi') -Destination "$script:Packages\Intake"
Assert-ToolOutput -Arguments (@('updates') + $place) -Pattern "$name +1\.0\.0 -> 1\.0\.1"
$new = Join-Path $script:Packages 'Intake\sample-1.0.1.msi'
Assert-ToolOutput -Arguments (@('update', $name, $new) + $place) -Pattern 'Version +1\.0\.0 -> 1\.0\.1',
'Note +PCs that have 1\.0\.0 count as installed'
$settings = Join-Path $script:Packages "Generated\Applications\$name\Build\$name\Package.json"
$content = Get-Content -LiteralPath $settings -Raw | ConvertFrom-Json
Assert-That -Name 'The update keeps the property' -Actual $content.steps[0].properties.EXTRA -Expected 'kept'
Test-Package -Name $name
Assert-ToolOutput -Arguments (@('publish', $name) + $place) -Pattern 'Live: .* 1\.0\.1-b1'
$live = Join-Path $script:Packages "Built\Applications\$name\Current\$name\Package.json"
Assert-ToolOutput -Arguments (@('rebuild', $name) + $place)
# Not the whole file: its hashes also cover the change notes, which have the date.
$steps = $settings, $live | ForEach-Object {
    (Get-Content -LiteralPath $_ -Raw | ConvertFrom-Json).steps | ConvertTo-Json -Depth 8 -Compress
}
Assert-That -Name 'Rebuilding makes the same package' -Actual $steps[0] -Expected $steps[1]

Write-Output '== One person at a time'
$lockFile = Join-Path $script:Packages "Generated\Applications\$name.lock"
$lock = [System.IO.File]::Open($lockFile, 'OpenOrCreate', 'ReadWrite', 'Read')
try {
    # Somebody else has this build open, so the tool refuses.
    Assert-ToolOutput -Arguments (@('rebuild', $name, '--replace') + $place) -Code 2 -Pattern (
        ' is changing .* right now')
} finally {
    $lock.Dispose()
}

Write-Output '== Details, and choices that go to another Packages folder'
Assert-ToolOutput -Arguments (@('details', $name, '--download-address', 'https://example.com', '--latest-version',
        '1.2') + $place) -Pattern 'Latest version +1\.2, newer than'
Assert-ToolOutput -Arguments (@('list') + $place) -Pattern "$name .*1\.2 is out"
$choices = Join-Path $WorkFolder 'choices.json'
Assert-ToolOutput -Arguments (@('export', $name, $choices) + $place)
$second = '--packages', (Join-Path $WorkFolder 'Second Packages')
Assert-ToolOutput -Arguments 'folder', $second[1], '--create'
Assert-ToolOutput -Arguments (@('import', $choices, $new) + $second)
Assert-ToolOutput -Arguments (@('details', $name) + $second) -Pattern 'https://example\.com'
$copy = Join-Path $second[1] "Generated\Applications\$name\Build\$name\Package.json"
Assert-That -Name 'The other folder gets the same package' -Expected $steps[1] -Actual (
    (Get-Content -LiteralPath $copy -Raw | ConvertFrom-Json).steps | ConvertTo-Json -Depth 8 -Compress)
Assert-ToolOutput -Arguments 'folder', $script:Packages

Write-Output '== Updating several packages at once'
foreach ($entry in 'Packaging.First', 'Packaging.Second') {
    Assert-ToolOutput -Arguments (@('build', $old, '--name', $entry) + $place)
}
Assert-ToolOutput -Arguments (@('publish', 'Packaging.First') + $place)
# One of the two is skipped.
Assert-ToolOutput -Arguments (@('updates', '--build', 'Packaging.First', 'Packaging.Second') + $place) -Code 1
$versions = foreach ($entry in 'Packaging.First', 'Packaging.Second') {
    $definition = Join-Path $script:Packages "Generated\Applications\$entry\Definition.json"
    (Get-Content -LiteralPath $definition -Raw | ConvertFrom-Json).version
}
Assert-That -Name 'A build that is not published yet stays' -Actual "$versions" -Expected '1.0.1 1.0.0'

Write-Output '== A tool, and scripts without the wrapper'
# Not $tool: names ignore case, so that is $script:Tool.
$program = Join-Path $env:SystemRoot 'System32\where.exe'
Assert-ToolOutput -Arguments (@('build', $program, '--tool', '--name', 'Microsoft.Where') + $place)
Assert-ToolOutput -Arguments (@('publish', 'Microsoft.Where') + $place)
$copy = Join-Path $script:Packages 'Built\Tools\Microsoft.Where\Current\Microsoft.Where\where.exe'
Assert-That -Name 'The tool is unchanged' -Expected (Get-FileHash -LiteralPath $program).Hash -Actual (
    Get-FileHash -LiteralPath $copy).Hash

Write-Output "== The files for Intune, made with Microsoft's own program"
$name = 'WinMerge.WinMerge'
Assert-ToolOutput -Arguments (@('build', (Join-Path $InstallerFolder 'IntuneWinAppUtil.exe'), '--tool', '--name',
        'Microsoft.Win32ContentPrepTool') + $place)
Assert-ToolOutput -Arguments (@('publish', 'Microsoft.Win32ContentPrepTool') + $place)
Assert-ToolOutput -Arguments (@('publish', $name) + $place)
Assert-ToolOutput -Arguments (@('intune-settings', $name, '--set', 'owner=Packaging team', '--set',
        'dependencies=Packaging.Sample') + $place) -Pattern 'owner +Packaging team', 'publisher +\S\S'
Assert-ToolOutput -Arguments (@('intune', $name) + $place) -Pattern 'Made with +Microsoft\.Win32ContentPrepTool',
'-File Invoke-Package\.ps1 -Action Install -Execute$'
$current = Join-Path $script:Packages "Built\Applications\$name\Current"
$files = Join-Path $current "$($name)_intune"
$settings = Get-Content -LiteralPath (Join-Path $files 'Intune.json') -Raw -Encoding UTF8 | ConvertFrom-Json
Assert-That -Name 'The settings name the file' -Expected $settings.file.sha256 -Actual (
    Get-FileHash -LiteralPath (Join-Path $files "$name.intunewin")).Hash
Assert-That -Name 'Intune starts the wrapper' -Actual $settings.file.setupFilePath -Expected 'Invoke-Package.ps1'
$detect = Join-Path $files 'Detect.ps1'
foreach ($run in @('Uninstall', 1), @('Install', 0), @('Uninstall', 1)) {
    & $runAsSystem -PackageFolder (Join-Path $current $name) -Arguments "-Action $($run[0]) -Execute" | Out-Null
    Assert-That -Name "$($run[0]) returns 0" -Actual $LASTEXITCODE -Expected 0
    $found = powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $detect
    Assert-That -Name "The script for Intune returns $($run[1])" -Actual $LASTEXITCODE -Expected $run[1]
    # Intune wants both: the code and some text.
    Assert-That -Name 'It only writes something when the app is there' -Expected ($run[1] -eq 0) -Actual ([bool]$found)
}
Assert-ToolOutput -Arguments 'check', (Join-Path $current $name)

Write-Output '== The rules for BMC, with a folder and a zip that stand in for BMC'
$exchange = Join-Path $WorkFolder 'Checksum exchange'
$bmcFolder = Join-Path $WorkFolder 'BMC packages'
$null = New-Item -Path $exchange, (Join-Path $bmcFolder 'one') -ItemType Directory
$installFolder = Join-Path $env:SystemDrive 'Install test'
Assert-ToolOutput -Arguments (@('bmc-setup', '--install-folder', $installFolder, '--checksum-folder', $exchange) +
    $place) -Pattern 'Checksum exchange'
Assert-ToolOutput -Arguments (@('bmc', $name) + $place) -Code 1 -Pattern '^No rules were made', 'No script has looked'
Compress-Archive -Path (Join-Path $current "$name\*") -DestinationPath (Join-Path $bmcFolder "one\$name.zip")
$watcherPath = Join-Path (Split-Path $script:Tool) 'Bmc\Update-BmcChecksum.ps1'
$watcher = '-File', $watcherPath, '-BmcFolder', $bmcFolder, '-ExchangeFolder', $exchange
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass @watcher
Assert-That -Name 'The script finds the checksum' -Actual $LASTEXITCODE -Expected 0
Assert-ToolOutput -Arguments (@('bmc', $name) + $place) -Pattern '^\[Install\]', '^\[Uninstall\]', '^\[Detect\]'
# What BMC would do: put the package on the PC and run the rule's command.
$null = New-Item -Path "$installFolder\Applications" -ItemType Directory
Copy-Item -LiteralPath (Join-Path $current $name) -Destination "$installFolder\Applications" -Recurse
foreach ($run in @('Detect', 1), @('Install', 0), @('Detect', 0), @('Uninstall', 0)) {
    [xml]$rule = Get-Content -LiteralPath (Join-Path $current "$($name)_bmc\BMC-OpRule-$($run[0])-$name.xml") -Raw
    $command = @($rule.SelectNodes('//StepParamValue') | ForEach-Object InnerText) -match 'Invoke-Package\.ps1'
    Assert-That -Name "The $($run[0]) rule has one command" -Actual $command.Count -Expected 1
    # Called directly, Windows PowerShell 5.1 puts quotes of its own around a command with a quoted path with a space.
    $process = Start-Process -FilePath 'cmd.exe' -ArgumentList "/d /s /c `"$command`"" -NoNewWindow -Wait -PassThru
    Assert-That -Name "Its command returns $($run[1])" -Actual $process.ExitCode -Expected $run[1]
}

Write-Output "$script:Failed check(s) failed"
if ($script:Failed) { exit 1 }
# Without this, the last package's own code, 1 for not installed, becomes the result of this script.
exit 0
