#Requires -Version 5.1
<#
.SYNOPSIS
    Tests the script that finds BMC's checksums, with folders that stand in for BMC's own.
#>
BeforeAll {
    Set-StrictMode -Version Latest
    $script:Script = Join-Path $PSScriptRoot '..\src\Bmc\Update-BmcChecksum.ps1'

    function Get-Md5 {
        # BMC names its checksums this way, and nothing here depends on it being safe.
        [Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingBrokenHashAlgorithms', '',
            Justification = 'BMC uses MD5')]
        param([string]$Path)

        (Get-FileHash -LiteralPath $Path -Algorithm MD5).Hash.ToLowerInvariant()
    }

    function Add-Zip {
        # Makes the zip that BMC would make, in a folder with this name.
        param([string]$Folder, [string]$Name, [string]$Text = 'content', [datetime]$Time = [datetime]::UtcNow)

        $source = Join-Path $TestDrive ([guid]::NewGuid())
        $null = New-Item -Path (Join-Path $source 'Files') -ItemType Directory
        Set-Content -LiteralPath (Join-Path $source 'Package.json') -Value $Text -Encoding ASCII
        Set-Content -LiteralPath (Join-Path $source 'Files/setup.exe') -Value ('x' * 3000) -Encoding ASCII
        $target = Join-Path $script:Bmc $Folder
        $null = New-Item -Path $target -ItemType Directory -Force
        $zip = Join-Path $target "$Name.zip"
        Compress-Archive -Path (Join-Path $source '*') -DestinationPath $zip -Force
        (Get-Item -LiteralPath $zip).LastWriteTimeUtc = $Time
        $zip
    }

    function Add-Request {
        # Asks for packages, like the packaging tool.
        param([string[]]$Name, [datetime]$Published = [datetime]::UtcNow.AddMinutes(-5))

        $packages = @($Name | ForEach-Object {
                @{ name = "$_.cst"; publishedUtc = $Published.ToString('yyyy-MM-ddTHH:mm:ssZ') }
            })
        ConvertTo-Json -InputObject @{ schemaVersion = '1.0.0'; packages = $packages } -Depth 4 |
            Set-Content -LiteralPath (Join-Path $script:Exchange 'BmcChecksumRequest.json') -Encoding UTF8
    }

    function Invoke-Script {
        & $script:Script -BmcFolder $script:Bmc -ExchangeFolder $script:Exchange @args 6> $null 3> $null
        $LASTEXITCODE
    }

    function Read-Answer {
        param([string]$Name)

        $file = Join-Path $script:Exchange 'BmcPackageChecksums.json'
        (Get-Content -LiteralPath $file -Raw -Encoding UTF8 | ConvertFrom-Json).packages.$Name
    }
}

Describe 'Update-BmcChecksum' {
    BeforeEach {
        $folder = Join-Path $TestDrive ([guid]::NewGuid())
        $script:Bmc = Join-Path $folder 'packages'
        $script:Exchange = Join-Path $folder 'Checksums'
        $null = New-Item -Path $script:Bmc, $script:Exchange -ItemType Directory
    }

    It 'gives the checksum, the sizes and the number of files' {
        $zip = Add-Zip -Folder 'Sample.App.cst' -Name 'Sample.App'
        Add-Request -Name 'Sample.App'
        Invoke-Script | Should -Be 0
        $answer = Read-Answer -Name 'Sample.App.cst'
        $answer.status | Should -Be 'Found'
        $answer.checksum | Should -BeExactly (Get-Md5 -Path $zip)
        $answer.hashVerified | Should -BeTrue
        $answer.zipName | Should -Be 'Sample.App.zip'
        $answer.fileCount | Should -Be 2
        $answer.sizeKb | Should -Be 3
        $answer.compressedKb | Should -Be 1
    }

    It 'does not read a zip again when it did not change' {
        $null = Add-Zip -Folder 'a' -Name 'Sample.App'
        Add-Request -Name 'Sample.App'
        $null = Invoke-Script
        (Read-Answer -Name 'Sample.App.cst').cached | Should -BeFalse
        Invoke-Script | Should -Be 0
        $answer = Read-Answer -Name 'Sample.App.cst'
        $answer.cached | Should -BeTrue
        $answer.status | Should -Be 'Found'
        # The second run had nothing new to say.
        @(Get-ChildItem -LiteralPath (Join-Path $script:Exchange 'Logs')).Count | Should -Be 1
    }

    It 'closes its log, so that it can be moved or deleted' {
        $null = Add-Zip -Folder 'a' -Name 'Sample.App'
        Add-Request -Name 'Sample.App'
        Invoke-Script | Should -Be 0
        $log = Get-ChildItem -LiteralPath (Join-Path $script:Exchange 'Logs')
        # Only works when nobody else has the file open.
        { [System.IO.File]::Open($log.FullName, 'Open', 'Read', 'None').Dispose() } | Should -Not -Throw
    }

    It 'reads a zip again when only its <Change> changed' -ForEach @(@{ Change = 'time' }, @{ Change = 'size' }) {
        $time = [datetime]::UtcNow
        $zip = Add-Zip -Folder 'a' -Name 'Sample.App' -Text 'one' -Time $time
        $size = (Get-Item -LiteralPath $zip).Length
        Add-Request -Name 'Sample.App'
        $null = Invoke-Script
        if ($Change -eq 'time') {
            $zip = Add-Zip -Folder 'a' -Name 'Sample.App' -Text 'two' -Time $time.AddMinutes(1)
            (Get-Item -LiteralPath $zip).Length | Should -Be $size
        } else {
            $zip = Add-Zip -Folder 'a' -Name 'Sample.App' -Text ([guid]::NewGuid().ToString() * 3) -Time $time
        }
        $null = Invoke-Script
        (Read-Answer -Name 'Sample.App.cst').checksum | Should -BeExactly (Get-Md5 -Path $zip)
    }

    It 'keeps the newest 50 logs, and nothing of another program' {
        $logs = Join-Path $script:Exchange 'Logs'
        $null = New-Item -Path $logs -ItemType Directory
        1..51 | ForEach-Object {
            $name = 'BmcChecksum-HL-Update-20260101_{0:000000}.log' -f $_
            Set-Content -LiteralPath (Join-Path $logs $name) -Value 'x'
        }
        Set-Content -LiteralPath (Join-Path $logs 'Another.log') -Value 'x'
        Invoke-Script | Should -Be 0
        @(Get-ChildItem -LiteralPath $logs -Filter 'BmcChecksum-*').Count | Should -Be 50
        Join-Path $logs 'BmcChecksum-HL-Update-20260101_000001.log' | Should -Not -Exist
        Join-Path $logs 'Another.log' | Should -Exist
    }

    It 'uses the newest zip' {
        $null = Add-Zip -Folder 'old' -Name 'Sample.App' -Text 'old' -Time ([datetime]::UtcNow.AddDays(-1))
        $zip = Add-Zip -Folder 'new' -Name 'Sample.App' -Text 'new'
        Add-Request -Name 'Sample.App'
        $null = Invoke-Script
        (Read-Answer -Name 'Sample.App.cst').checksum | Should -Be (Get-Md5 -Path $zip)
    }

    It 'waits when the zip is older than the package' {
        $null = Add-Zip -Folder 'a' -Name 'Sample.App' -Time ([datetime]::UtcNow.AddDays(-1))
        Add-Request -Name 'Sample.App'
        Invoke-Script | Should -Be 1
        $answer = Read-Answer -Name 'Sample.App.cst'
        $answer.status | Should -Be 'Waiting'
        $answer.checksum | Should -BeNullOrEmpty
    }

    It 'refuses a zip that is not what its folder says' {
        $null = Add-Zip -Folder ('Sample.App.cst/' + ('0' * 32)) -Name 'Sample.App'
        Add-Request -Name 'Sample.App'
        Invoke-Script | Should -Be 1
        $answer = Read-Answer -Name 'Sample.App.cst'
        $answer.status | Should -Be 'Mismatch'
        $answer.hashVerified | Should -BeFalse
    }

    It 'reads a zip that was not right again, also when the zip itself did not change' {
        $zip = Add-Zip -Folder ('Sample.App.cst/' + ('0' * 32)) -Name 'Sample.App'
        Add-Request -Name 'Sample.App'
        Invoke-Script | Should -Be 1
        # BMC corrects the name of the folder. The size and the time of the zip stay the same.
        $checksum = Get-Md5 -Path $zip
        Rename-Item -LiteralPath (Split-Path $zip) -NewName $checksum
        Invoke-Script | Should -Be 0
        $answer = Read-Answer -Name 'Sample.App.cst'
        $answer.status | Should -Be 'Found'
        $answer.checksum | Should -BeExactly $checksum
        $answer.cached | Should -BeFalse
    }

    It 'does not trust a saved checksum that was never verified' {
        $zip = Add-Zip -Folder 'a' -Name 'Sample.App'
        Add-Request -Name 'Sample.App'
        $null = Invoke-Script
        $file = Join-Path $script:Exchange 'BmcPackageChecksums.json'
        $saved = Get-Content -LiteralPath $file -Raw -Encoding UTF8 | ConvertFrom-Json
        $saved.packages.'Sample.App.cst'.checksum = '0' * 32
        $saved.packages.'Sample.App.cst'.hashVerified = $false
        $saved | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $file -Encoding UTF8
        Invoke-Script | Should -Be 0
        (Read-Answer -Name 'Sample.App.cst').checksum | Should -BeExactly (Get-Md5 -Path $zip)
    }

    It 'keeps the answers for other packages' {
        $null = Add-Zip -Folder 'a' -Name 'Sample.App'
        Add-Request -Name 'Sample.App'
        $null = Invoke-Script
        Add-Request -Name 'Other.App'
        Invoke-Script | Should -Be 1
        (Read-Answer -Name 'Sample.App.cst').status | Should -Be 'Found'
        (Read-Answer -Name 'Other.App.cst').status | Should -Be 'NotFound'
    }

    It 'says that it ran when nobody asked for anything' {
        Invoke-Script -IntervalSeconds 600 | Should -Be 0
        $status = Get-Content -LiteralPath (Join-Path $script:Exchange 'BmcChecksumWatcher.status.json') -Raw |
            ConvertFrom-Json
        $status.intervalSeconds | Should -Be 600
        $status.exitCode | Should -Be 0
        Join-Path $script:Exchange 'BmcChecksumWatcher.lock' | Should -Not -Exist
    }

    It 'writes nothing with -WhatIf' {
        $null = Add-Zip -Folder 'a' -Name 'Sample.App'
        Add-Request -Name 'Sample.App'
        $null = Invoke-Script -WhatIf
        Join-Path $script:Exchange 'BmcPackageChecksums.json' | Should -Not -Exist
        Join-Path $script:Exchange 'BmcChecksumWatcher.status.json' | Should -Not -Exist
    }

    It 'reports a damaged request' {
        Set-Content -LiteralPath (Join-Path $script:Exchange 'BmcChecksumRequest.json') -Value '{ "packages": ['
        Invoke-Script | Should -Be 2
    }

    It 'stops when BMC''s folder is not there' {
        Remove-Item -LiteralPath $script:Bmc
        Invoke-Script | Should -Be 2
    }
}
