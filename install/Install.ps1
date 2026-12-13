<#
.SYNOPSIS
    Configuration (install) script for the Contoso invoice demo on App Service Managed Instance.

.DESCRIPTION
    The platform runs this script with Administrator rights every time a plan instance starts,
    so every step must be idempotent. The zip package must contain these files at its root:

        Install.ps1                       (this file, entry point)
        settings.json                     (time zone and non-secret registry values, UTF-8)
        Fabrikam.ReportWriter.msi         (third-party CLI, vendor MSI)
        ContosoLegacy.TaxCalculator.dll   (in-house COM component)

    Secrets are NOT handled here. They come from Key Vault through the plan's registry adapters.
    The result of each step is written to C:\ContosoSetup\setup-status.json so that the web app
    can show it on the migration dashboard.

    Keep this file ASCII only: Windows PowerShell 5.1 reads BOM-less scripts with the ANSI code page.
#>
#Requires -RunAsAdministrator

$ErrorActionPreference = 'Stop'
$ScriptVersion = '1.2.0'
$SetupRoot = 'C:\ContosoSetup'
$StatusPath = Join-Path $SetupRoot 'setup-status.json'
$LogPath = Join-Path $SetupRoot 'install.log'
$Utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$Settings = [System.IO.File]::ReadAllText((Join-Path $PSScriptRoot 'settings.json'), [System.Text.Encoding]::UTF8) | ConvertFrom-Json

New-Item -ItemType Directory -Path $SetupRoot -Force | Out-Null
[System.IO.File]::WriteAllText($LogPath, '', $Utf8NoBom)

$Steps = New-Object System.Collections.ArrayList
# DateTimeOffset keeps the UTC offset of the moment, so times stay correct after 'Set time zone' runs.
$StartedAt = [DateTimeOffset]::Now

function Write-Log {
    param([string]$Message)
    $line = '{0:yyyy-MM-dd HH:mm:ss zzz} {1}' -f [DateTimeOffset]::Now, $Message
    Write-Host $line
    [System.IO.File]::AppendAllText($LogPath, $line + [Environment]::NewLine, $Utf8NoBom)
}

function Invoke-Step {
    param([string]$Name, [scriptblock]$Action)

    $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
    $status = 'Succeeded'
    $detail = ''
    try {
        $detail = (@(& $Action) | ForEach-Object { "$_" }) -join ' '
        if ($detail.StartsWith('SKIPPED:')) {
            $status = 'Skipped'
            $detail = $detail.Substring(8).Trim()
        }
        Write-Log ("[{0}] {1} - {2}" -f $status.ToUpperInvariant(), $Name, $detail)
    }
    catch {
        $status = 'Failed'
        $detail = $_.Exception.Message.Trim()
        Write-Log ("[FAILED] {0} - {1}" -f $Name, $detail)
    }

    [void]$Steps.Add([ordered]@{
        Name    = $Name
        Status  = $status
        Detail  = $detail
        Seconds = [math]::Round($stopwatch.Elapsed.TotalSeconds, 1)
    })
}

# Runs a native command through cmd.exe so that stderr does not turn into a terminating error.
function Invoke-Native {
    param([string]$FilePath, [string]$Arguments)
    $output = cmd.exe /c "`"$FilePath`" $Arguments 2>&1"
    return [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = (@($output) -join ' ').Trim() }
}

Write-Log ("Install.ps1 {0} started on {1} as {2}" -f $ScriptVersion, $env:COMPUTERNAME, [Security.Principal.WindowsIdentity]::GetCurrent().Name)
Write-Log ("Package folder: {0}" -f $PSScriptRoot)

# ---------------------------------------------------------------------------------------------
# 0. Server time zone. The on-premises server ran on JST, and the app formats dates with
#    DateTime.Now. WEBSITE_TIME_ZONE is not applied on Managed Instance, so set the OS time zone.
# ---------------------------------------------------------------------------------------------
Invoke-Step 'Set time zone' {
    $id = [string]$Settings.timeZone
    if (-not $id) { return 'SKIPPED: timeZone is not set in settings.json' }
    if ((Get-TimeZone).Id -eq $id) { return "SKIPPED: time zone is already $id" }

    Set-TimeZone -Id $id
    "time zone set to $id"
}

# ---------------------------------------------------------------------------------------------
# 1. Third-party command-line tool delivered as an MSI
# ---------------------------------------------------------------------------------------------
Invoke-Step 'Install Fabrikam ReportWriter CLI (MSI)' {
    $exe = Join-Path $env:ProgramFiles 'Fabrikam\ReportWriter\frwcli.exe'
    $installed = Get-ItemProperty -Path 'HKLM:\SOFTWARE\Fabrikam\ReportWriter' -ErrorAction SilentlyContinue
    if ($installed -and $installed.Version -eq '3.3.0' -and (Test-Path $exe)) {
        return 'SKIPPED: version 3.3.0 is already installed'
    }

    $msi = Join-Path $PSScriptRoot 'Fabrikam.ReportWriter.msi'
    $msiLog = Join-Path $SetupRoot 'msi-reportwriter.log'
    $msiArgs = @('/i', "`"$msi`"", '/qn', '/norestart', '/l*v', "`"$msiLog`"")
    $process = Start-Process -FilePath 'msiexec.exe' -ArgumentList $msiArgs -Wait -PassThru
    if ($process.ExitCode -ne 0 -and $process.ExitCode -ne 3010) {
        throw "msiexec exited with code $($process.ExitCode). See $msiLog"
    }

    "msiexec /i /qn finished with exit code $($process.ExitCode); installed $exe"
}

# ---------------------------------------------------------------------------------------------
# 2. In-house COM component (registered with RegAsm for both 64-bit and 32-bit callers)
# ---------------------------------------------------------------------------------------------
Invoke-Step 'Register COM component ContosoLegacy.TaxCalculator' {
    $target = Join-Path $env:ProgramFiles 'Contoso\LegacyComponents'
    New-Item -ItemType Directory -Path $target -Force | Out-Null
    $dll = Join-Path $target 'ContosoLegacy.TaxCalculator.dll'
    Copy-Item -Path (Join-Path $PSScriptRoot 'ContosoLegacy.TaxCalculator.dll') -Destination $dll -Force

    $registered = @()
    foreach ($framework in @('Framework64', 'Framework')) {
        $regasm = Join-Path $env:WINDIR "Microsoft.NET\$framework\v4.0.30319\RegAsm.exe"
        if (-not (Test-Path $regasm)) { throw "RegAsm not found: $regasm" }
        $result = Invoke-Native $regasm "`"$dll`" /codebase /nologo"
        if ($result.ExitCode -ne 0) {
            throw "RegAsm ($framework) failed with exit code $($result.ExitCode): $($result.Output)"
        }
        $registered += $framework
    }

    "RegAsm /codebase succeeded ($($registered -join ', ')); ProgID ContosoLegacy.TaxCalculator -> $dll"
}

# ---------------------------------------------------------------------------------------------
# 3. Windows feature: Message Queuing (MSMQ)
# ---------------------------------------------------------------------------------------------
Invoke-Step 'Enable Windows feature MSMQ-Server' {
    Import-Module ServerManager -ErrorAction SilentlyContinue
    if (Get-Command Get-WindowsFeature -ErrorAction SilentlyContinue) {
        $feature = Get-WindowsFeature -Name 'MSMQ-Server'
        if ($feature.Installed) {
            return 'SKIPPED: MSMQ-Server is already installed'
        }

        $result = Install-WindowsFeature -Name 'MSMQ-Server'
        if (-not $result.Success) {
            throw "Install-WindowsFeature MSMQ-Server failed (exit code $($result.ExitCode))"
        }

        return "Install-WindowsFeature MSMQ-Server succeeded (restart needed: $($result.RestartNeeded))"
    }

    $optional = Get-WindowsOptionalFeature -Online -FeatureName 'MSMQ-Server'
    if ($optional.State -eq 'Enabled') {
        return 'SKIPPED: MSMQ-Server is already enabled'
    }

    Enable-WindowsOptionalFeature -Online -FeatureName 'MSMQ-Server' -All -NoRestart | Out-Null
    'Enable-WindowsOptionalFeature MSMQ-Server succeeded'
}

Invoke-Step 'Create private queue contoso-invoice-events' {
    $service = Get-Service -Name 'MSMQ'
    if ($service.Status -ne 'Running') {
        Start-Service -Name 'MSMQ'
    }

    Add-Type -AssemblyName System.Messaging
    $path = '.\private$\contoso-invoice-events'
    $created = $false
    if ([System.Messaging.MessageQueue]::Exists($path)) {
        $queue = New-Object System.Messaging.MessageQueue($path)
    }
    else {
        $queue = [System.Messaging.MessageQueue]::Create($path, $false)
        $created = $true
    }

    try {
        $queue.Label = 'Contoso invoice events'
        # Grant access by well-known SID so that the web app worker identity can send and peek.
        $everyone = (New-Object System.Security.Principal.SecurityIdentifier('S-1-1-0')).Translate([System.Security.Principal.NTAccount]).Value
        $queue.SetPermissions($everyone, [System.Messaging.MessageQueueAccessRights]::FullControl, [System.Messaging.AccessControlEntryType]::Allow)
    }
    finally {
        $queue.Dispose()
    }

    if ($created) { "created $path and granted FullControl to $everyone" } else { "$path already exists; permissions refreshed for $everyone" }
}

# ---------------------------------------------------------------------------------------------
# 4. Non-secret registry values (secrets are written by the plan's registry adapters)
# ---------------------------------------------------------------------------------------------
Invoke-Step 'Write non-secret registry values' {
    $key = 'HKLM:\SOFTWARE\Contoso\InvoiceSystem'
    if (-not (Test-Path $key)) {
        New-Item -Path $key -Force | Out-Null
    }

    $names = @()
    foreach ($property in $Settings.registry.PSObject.Properties) {
        New-ItemProperty -Path $key -Name $property.Name -Value ([string]$property.Value) -PropertyType String -Force | Out-Null
        $names += $property.Name
    }

    New-ItemProperty -Path $key -Name 'ConfiguredBy' -Value ("Install.ps1 {0} on {1}" -f $ScriptVersion, $env:COMPUTERNAME) -PropertyType String -Force | Out-Null
    $names += 'ConfiguredBy'
    "wrote HKLM\SOFTWARE\Contoso\InvoiceSystem: $($names -join ', ')"
}

# ---------------------------------------------------------------------------------------------
# 5. Let the web app read the setup log and status
# ---------------------------------------------------------------------------------------------
Invoke-Step 'Grant read access to C:\ContosoSetup' {
    $result = Invoke-Native 'icacls.exe' "`"$SetupRoot`" /grant *S-1-1-0:(OI)(CI)RX /Q"
    if ($result.ExitCode -ne 0) {
        throw "icacls failed with exit code $($result.ExitCode): $($result.Output)"
    }

    'granted Everyone read access'
}

$failed = @($Steps | Where-Object { $_.Status -eq 'Failed' })
$status = [ordered]@{
    ScriptVersion = $ScriptVersion
    ComputerName  = $env:COMPUTERNAME
    StartedAt     = $StartedAt.ToLocalTime().ToString('yyyy-MM-dd HH:mm:ss zzz')
    CompletedAt   = [DateTimeOffset]::Now.ToString('yyyy-MM-dd HH:mm:ss zzz')
    Result        = $(if ($failed.Count -gt 0) { 'Failed' } else { 'Succeeded' })
    Steps         = @($Steps)
}
[System.IO.File]::WriteAllText($StatusPath, ($status | ConvertTo-Json -Depth 5), $Utf8NoBom)
Write-Log ("Install.ps1 finished: {0} ({1} failed step(s))" -f $status.Result, $failed.Count)

# Keep the platform's result consistent with the persisted diagnostic record.
if ($failed.Count -gt 0) { exit 1 }
exit 0
