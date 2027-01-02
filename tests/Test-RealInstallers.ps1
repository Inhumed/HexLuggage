#Requires -Version 5.1
<#
.SYNOPSIS
    Runs packages with real MSI and EXE installers as SYSTEM, on a throwaway Windows machine.

.DESCRIPTION
    Builds small packages around the installers from tests\installers and Notepad++, then checks what each run really
    did to the machine. Every check is tried; the script ends with 1 when any of them failed. Never run it on a PC
    someone uses.

.PARAMETER InstallerFolder
    Folder with sample-1.exe, sample-2.exe, sample-hang.exe, sample.msi and npp.exe.

.PARAMETER WorkFolder
    Folder for the packages. A space in its name is a good idea, because paths must be quoted everywhere.

.PARAMETER ThrowawayMachine
    Confirms that software on this machine may be installed and removed.

.EXAMPLE
    .\Test-RealInstallers.ps1 -InstallerFolder 'D:\Installers' -WorkFolder 'D:\test output' -ThrowawayMachine
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$InstallerFolder,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$WorkFolder,
    [Parameter(Mandatory)][switch]$ThrowawayMachine
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (-not $ThrowawayMachine) { throw 'This installs and removes software. Run it only on a throwaway machine.' }

$script:Failed = 0
$script:LogRoot = Join-Path $env:SystemDrive 'Install\Logs'
$tools = Join-Path $PSScriptRoot '..\tools'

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

function New-Package {
    <#
    .SYNOPSIS
        Builds a package from settings and returns its folder.
    .PARAMETER Setting
        The contents of Package.json, without the files list.
    .PARAMETER Installer
        The installers from InstallerFolder.
    .PARAMETER Extra
        Other files for the package: relative path and text.
    .EXAMPLE
        New-Package -Setting $setting -Installer 'sample-1.exe'
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Mandatory)][hashtable]$Setting,
        [Parameter(Mandatory)][string[]]$Installer,
        [hashtable]$Extra = @{}
    )

    $id = $Setting.packageId
    $sample = Join-Path $WorkFolder "samples\$id"
    if (-not $PSCmdlet.ShouldProcess($id, 'Build')) { return }
    $null = New-Item -Path $sample -ItemType Directory -Force
    $Setting.schemaVersion = 1
    $Setting.files = @{}
    $Setting | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $sample 'Package.json') -Encoding UTF8
    foreach ($name in $Extra.Keys) {
        $path = Join-Path $sample $name
        $null = New-Item -Path (Split-Path $path) -ItemType Directory -Force
        Set-Content -LiteralPath $path -Value $Extra[$name] -Encoding ASCII
    }
    $paths = @($Installer | ForEach-Object { Join-Path $InstallerFolder $_ })
    $output = Join-Path $WorkFolder 'packages'
    & "$tools\New-TestPackage.ps1" -InstallerPath $paths -SampleFolder $sample -OutputFolder $output | Out-Null
    if ($LASTEXITCODE) { throw "The package $id could not be built" }
    return Join-Path $output $id
}

function Invoke-Test {
    <#
    .SYNOPSIS
        Runs a package as SYSTEM and checks its exit code.
    .PARAMETER Package
        The package folder.
    .PARAMETER Arguments
        The arguments for the package.
    .PARAMETER Expected
        The code it should return.
    .PARAMETER Use32Bit
        Starts 32-bit PowerShell.
    .EXAMPLE
        Invoke-Test -Package $package -Arguments '-Action Install -Execute' -Expected 0
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Package,
        [Parameter(Mandatory)][string]$Arguments,
        [Parameter(Mandatory)][int]$Expected,
        [switch]$Use32Bit
    )

    $options = @{ PackageFolder = $Package; Arguments = $Arguments; Use32Bit = $Use32Bit }
    & "$tools\Invoke-PackageAsSystem.ps1" @options | Out-Null
    $code = $LASTEXITCODE
    Assert-That -Name "$(Split-Path $Package -Leaf) $Arguments returns $Expected" -Actual $code -Expected $Expected
    if ($code -ne $Expected) { Get-LastLog -PackageId (Split-Path $Package -Leaf) }
}

function Get-LastLog {
    <#
    .SYNOPSIS
        Returns the lines of a package's newest log.
    .PARAMETER PackageId
        The package.
    .EXAMPLE
        Get-LastLog -PackageId 'Packaging.Exe'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$PackageId)

    $folder = Join-Path $script:LogRoot $PackageId
    if (-not (Test-Path -LiteralPath $folder)) { return }
    Get-ChildItem -LiteralPath $folder | Where-Object { $_.Name -notlike '*-msi*' } |
        Sort-Object LastWriteTime | Select-Object -Last 1 | Get-Content
}

function Get-StoredValue {
    <#
    .SYNOPSIS
        Returns what a sample installer wrote in the registry, or nothing.
    .PARAMETER App
        The sample: PackagingSample1, PackagingSample2 or PackagingSampleMsi.
    .PARAMETER Name
        Path or Extra.
    .EXAMPLE
        Get-StoredValue -App 'PackagingSample1' -Name 'Path'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$App, [Parameter(Mandatory)][string]$Name)

    $key = "HKLM:\SOFTWARE\$App"
    if (Test-Path -LiteralPath $key) { return ([string](Get-Item -LiteralPath $key).GetValue($Name)).TrimEnd('\') }
}

function Get-MainStep {
    <#
    .SYNOPSIS
        Returns a main step with the usual values, plus the ones given.
    .PARAMETER Value
        Values to add or replace.
    .EXAMPLE
        Get-MainStep -Value @{ kind = 'Msi'; file = 'sample.msi' }
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param([Parameter(Mandatory)][hashtable]$Value)

    $step = @{ when = 'Main'; actions = @('Install', 'Uninstall'); timeoutMinutes = 5 }
    foreach ($name in $Value.Keys) { $step[$name] = $Value[$name] }
    return $step
}

$samplePattern = '^Packaging Sample \d+$'
$target = Join-Path $env:SystemDrive 'Packaging Tests\My App'

Write-Output '== EXE made with Inno Setup, with every other kind of step'
$secretScript = @'
Import-Module "$PSScriptRoot\..\Modules\Packaging.Secrets.psm1"
$secret = Get-PackageSecret -Name 'Sample' -FilesFolder "$PSScriptRoot\..\Files"
if ($secret.Length -ne 12) { exit 9 }
exit 0
'@
$secretFolder = Join-Path $WorkFolder 'secret'
$null = New-Item -Path $secretFolder -ItemType Directory -Force
Import-Module (Join-Path $PSScriptRoot '..\src\Package\Modules\Packaging.Secrets.psm1')
New-PackageSecretKey -FilesFolder $secretFolder
$fakeSecret = New-Object -TypeName securestring
foreach ($letter in 'fake-value-1'.ToCharArray()) { $fakeSecret.AppendChar($letter) }
Set-PackageSecret -Name 'Sample' -Value $fakeSecret -FilesFolder $secretFolder
$secretFiles = @{
    'Files\Secrets.json' = Get-Content -LiteralPath (Join-Path $secretFolder 'Secrets.json') -Raw
    'Files\Secrets.key' = Get-Content -LiteralPath (Join-Path $secretFolder 'Secrets.key') -Raw
    'Scripts\Use-Secret.ps1' = $secretScript
}
$markedFiles = @('Files\Secrets.json', 'Files\Secrets.key' |
        ForEach-Object { @{ file = $_; neededFor = @('Install') } })
$exeStep = Get-MainStep -Value @{
    kind = 'Exe'; file = 'sample-1.exe'
    arguments = @{ Install = '/SP- /VERYSILENT /SUPPRESSMSGBOXES /NORESTART' }
    installFolderArgument = '/DIR="{path}"'; uninstall = @{ namePattern = $samplePattern }
}
$exeDetection = @{ registryKey = 'HKLM\SOFTWARE\PackagingSample1'; valueName = 'Path' }
$sideSteps = @(
    @{ kind = 'Script'; when = 'After'; actions = @('Install'); timeoutMinutes = 1; file = 'Use-Secret.ps1' }
    @{
        kind = 'Firewall'; when = 'After'; actions = @('Install', 'Uninstall'); timeoutMinutes = 1
        rules = @(@{ name = 'Packaging Sample in'; direction = 'Inbound'; action = 'Block'; localPort = '49998' })
    }
    @{
        kind = 'Shortcut'; when = 'After'; actions = @('Install', 'Uninstall'); timeoutMinutes = 1
        name = 'Packaging Sample'; target = '%SystemDrive%\Packaging Tests\My App\sample.exe'
    }
)
$exe = New-Package -Installer 'sample-1.exe' -Extra $secretFiles -Setting @{
    packageId = 'Packaging.Exe'; actions = @('Install', 'Uninstall'); detection = $exeDetection
    steps = @($exeStep) + $sideSteps; removeAfterRun = $markedFiles
}
$shortcut = Join-Path ([System.Environment]::GetFolderPath('CommonDesktopDirectory')) 'Packaging Sample.lnk'
$installLine = '-Action Install -Execute -InstallPath "{0}" -InstallerArguments "/EXTRA=abc"' -f $target

Invoke-Test -Package $exe -Arguments '-Action Install' -Expected 70024
Assert-That -Name 'a dry run installs nothing' -Actual (Get-StoredValue -App PackagingSample1 -Name Path) -Expected ''
Assert-That -Name 'a dry run keeps the secret files' -Actual (Test-Path -LiteralPath "$exe\Files\Secrets.key")
Invoke-Test -Package $exe -Arguments $installLine -Expected 0
$found = Get-StoredValue -App PackagingSample1 -Name Path
Assert-That -Name 'the install folder with a space reached the EXE' -Actual $found -Expected $target
$found = Get-StoredValue -App PackagingSample1 -Name Extra
Assert-That -Name 'the extra argument reached the EXE' -Actual $found -Expected 'abc'
Assert-That -Name 'the secret files are gone' -Actual (Test-Path -Path "$exe\Files\Secrets.*") -Expected $false
Assert-That -Name 'the shortcut is there' -Actual (Test-Path -LiteralPath $shortcut)
$rules = @(Get-NetFirewallRule -DisplayName 'Packaging Sample in' -ErrorAction SilentlyContinue)
Assert-That -Name 'the firewall rule is there' -Actual $rules.Count -Expected 1
Invoke-Test -Package $exe -Arguments '-Action Detect' -Expected 0
Invoke-Test -Package $exe -Arguments '-Action Install -Execute' -Expected 70010

$second = Join-Path $InstallerFolder 'sample-2.exe'
$null = Start-Process -FilePath $second -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait -PassThru
Invoke-Test -Package $exe -Arguments '-Action Uninstall -Execute' -Expected 70026
$both = (Get-StoredValue -App PackagingSample1 -Name Path) -and (Get-StoredValue -App PackagingSample2 -Name Path)
Assert-That -Name 'two matching apps are both left alone' -Actual ([bool]$both)
Start-Process -FilePath "$env:ProgramFiles\Packaging Sample 2\unins000.exe" -ArgumentList '/VERYSILENT' -Wait
Start-Sleep -Seconds 5

Invoke-Test -Package $exe -Arguments '-Action Uninstall -Execute' -Expected 0
Assert-That -Name 'the app is gone' -Actual (Get-StoredValue -App PackagingSample1 -Name Path) -Expected ''
Assert-That -Name 'the shortcut is gone' -Actual (Test-Path -LiteralPath $shortcut) -Expected $false
$rules = @(Get-NetFirewallRule -DisplayName 'Packaging Sample in' -ErrorAction SilentlyContinue)
Assert-That -Name 'the firewall rule is gone' -Actual $rules.Count -Expected 0
Invoke-Test -Package $exe -Arguments '-Action Uninstall -Execute' -Expected 0

Write-Output '== A step that fails'
$failing = New-Package -Installer 'sample-1.exe' -Setting @{
    packageId = 'Packaging.Failing'; actions = @('Install', 'Uninstall'); detection = $exeDetection
    steps = @(
        $exeStep
        @{ kind = 'Script'; when = 'After'; actions = @('Install'); timeoutMinutes = 1; file = 'Stop-Here.ps1' }
    )
    removeAfterRun = @(@{ file = 'Files\credentials.txt'; neededFor = @('Install') })
} -Extra @{ 'Scripts\Stop-Here.ps1' = 'exit 9'; 'Files\credentials.txt' = 'fake secret' }
Invoke-Test -Package $failing -Arguments '-Action Install -Execute' -Expected 70021
$lastLine = @(Get-LastLog -PackageId 'Packaging.Failing')[-1]
Assert-That -Name 'the log names the failed step' -Actual ($lastLine -like '*Script Stop-Here.ps1*')
$isLeft = Test-Path -LiteralPath "$failing\Files\credentials.txt"
Assert-That -Name 'the secret file is gone after a failure' -Actual $isLeft -Expected $false
Invoke-Test -Package $failing -Arguments '-Action Uninstall -Execute' -Expected 0

Write-Output '== MSI'
$msiStep = Get-MainStep -Value @{
    kind = 'Msi'; file = 'sample.msi'; actions = @('Install', 'Uninstall', 'Repair'); properties = @{ EXTRA = 'built' }
    installFolderProperty = 'INSTALLDIR'
}
$msi = New-Package -Installer 'sample.msi' -Setting @{
    packageId = 'Packaging.Msi'; actions = @('Install', 'Uninstall', 'Repair'); steps = @($msiStep)
    detection = @{ registryKey = 'HKLM\SOFTWARE\PackagingSampleMsi'; valueName = 'Path' }
}
# The quotes inside the text also have to survive the switch from 32-bit to 64-bit PowerShell.
$msiLine = '-Action Install -Execute -InstallPath "{0} MSI" -InstallerArguments "EXTRA=\"two words\""' -f $target
Invoke-Test -Package $msi -Arguments $msiLine -Expected 0 -Use32Bit
$found = Get-StoredValue -App PackagingSampleMsi -Name Path
Assert-That -Name 'the install folder with a space reached the MSI' -Actual $found -Expected "$target MSI"
$found = Get-StoredValue -App PackagingSampleMsi -Name Extra
Assert-That -Name 'the run-time property replaced the one in the package' -Actual $found -Expected 'two words'
Remove-Item -LiteralPath "$target MSI\sample.txt"
Invoke-Test -Package $msi -Arguments '-Action Repair -Execute' -Expected 0
Assert-That -Name 'repair put the file back' -Actual (Test-Path -LiteralPath "$target MSI\sample.txt")
Invoke-Test -Package $msi -Arguments '-Action Install -Execute -InstallerArguments "/qb"' -Expected 70003
Invoke-Test -Package $msi -Arguments '-Action Uninstall -Execute' -Expected 0

Write-Output '== NSIS: Notepad++, removed with only a name pattern'
$npp = New-Package -Installer 'npp.exe' -Setting @{
    packageId = 'Packaging.Npp'; actions = @('Install', 'Uninstall')
    detection = @{ registryKey = 'HKLM\SOFTWARE\Notepad++' }
    steps = @(Get-MainStep -Value @{
            kind = 'Exe'; file = 'npp.exe'; arguments = @{ Install = '/S' }; installFolderArgument = '/D={path}'
            uninstall = @{ namePattern = '^Notepad\+\+ ' }
        })
}
Invoke-Test -Package $npp -Arguments ('-Action Install -Execute -InstallPath "{0} NPP"' -f $target) -Expected 0
Assert-That -Name 'NSIS used the folder' -Actual (Test-Path -LiteralPath "$target NPP\notepad++.exe")
Invoke-Test -Package $npp -Arguments '-Action Uninstall -Execute' -Expected 0
$isLeft = Test-Path -LiteralPath "$target NPP\notepad++.exe"
Assert-That -Name 'Notepad++ is gone' -Actual $isLeft -Expected $false

Write-Output '== The Notepad++ sample from the repository'
$sampleInstaller = Join-Path $WorkFolder 'npp.8.9.9.1.Installer.x64.exe'
Copy-Item -LiteralPath (Join-Path $InstallerFolder 'npp.exe') -Destination $sampleInstaller
$sampleArguments = @{
    SampleFolder = Join-Path $PSScriptRoot '..\samples\NotepadPlusPlus.Editor'
    OutputFolder = Join-Path $WorkFolder 'packages'; InstallerPath = $sampleInstaller
}
& "$tools\New-TestPackage.ps1" @sampleArguments | Format-List
$editor = Join-Path $WorkFolder 'packages\NotepadPlusPlus.Editor'
foreach ($arguments in '-Action Install -Execute', '-Action Detect', '-Action Uninstall -Execute') {
    Invoke-Test -Package $editor -Arguments $arguments -Expected 0
}

Write-Output '== A step for the signed-in user'
$sample = Join-Path $PSScriptRoot '..\samples\Sample.SignedInUser'
& "$tools\New-TestPackage.ps1" -SampleFolder $sample -OutputFolder (Join-Path $WorkFolder 'packages') | Out-Null
$user = Join-Path $WorkFolder 'packages\Sample.SignedInUser'
if (Get-Process -Name explorer -ErrorAction SilentlyContinue) {
    Invoke-Test -Package $user -Arguments '-Action Install -Execute' -Expected 0
    $text = Get-Content -Path "$env:SystemDrive\Users\*\AppData\Local\PackagingSample\signed-in-user.txt" -Raw
    Write-Output "The file says: $text"
    Assert-That -Name 'the step did not run as SYSTEM' -Actual ($text -like '*SYSTEM*') -Expected $false
    Invoke-Test -Package $user -Arguments '-Action Uninstall -Execute' -Expected 0
} else {
    Invoke-Test -Package $user -Arguments '-Action Install -Execute' -Expected 70022
}

Write-Output '== Installers that hang'
$hungExeStep = $exeStep.Clone()
$hungExeStep.file = 'sample-hang.exe'
$hungExeStep.timeoutMinutes = 1
$hungExe = New-Package -Installer 'sample-hang.exe' -Setting @{
    packageId = 'Packaging.HungExe'; actions = @('Install', 'Uninstall'); steps = @($hungExeStep)
    detection = $exeDetection
}
Invoke-Test -Package $hungExe -Arguments '-Action Install -Execute' -Expected 70023
$left = @(Get-Process | Where-Object { $_.ProcessName -like 'sample-hang*' })
Assert-That -Name 'nothing of the hung EXE is still running' -Actual $left.Count -Expected 0

$hungMsiStep = $msiStep.Clone()
$hungMsiStep.properties = @{ HANG = '1' }
$hungMsiStep.timeoutMinutes = 1
$hungMsi = New-Package -Installer 'sample.msi' -Setting @{
    packageId = 'Packaging.HungMsi'; actions = @('Install', 'Uninstall', 'Repair'); steps = @($hungMsiStep)
    detection = @{ registryKey = 'HKLM\SOFTWARE\PackagingSampleMsi'; valueName = 'Path' }
}
Invoke-Test -Package $hungMsi -Arguments '-Action Install -Execute' -Expected 70023
Get-LastLog -PackageId 'Packaging.HungMsi'
$watch = [System.Diagnostics.Stopwatch]::StartNew()
while ((Get-Process -Name PING -ErrorAction SilentlyContinue) -and $watch.Elapsed.TotalSeconds -lt 60) {
    Start-Sleep -Seconds 2
}
Write-Output "The program that the MSI waited for ran for $([int]$watch.Elapsed.TotalSeconds) more seconds"
$left = @(Get-Process -Name PING -ErrorAction SilentlyContinue)
Assert-That -Name 'nothing of the hung MSI is still running' -Actual $left.Count -Expected 0
Invoke-Test -Package $hungMsi -Arguments '-Action Detect' -Expected 1
Invoke-Test -Package $msi -Arguments '-Action Install -Execute' -Expected 0
Invoke-Test -Package $msi -Arguments '-Action Uninstall -Execute' -Expected 0

Write-Output "$script:Failed checks failed"
if ($script:Failed) { exit 1 }
exit 0
