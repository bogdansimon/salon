<#
.SYNOPSIS
    Installs or upgrades Salon from this folder, or removes it. Run it through Install.cmd or
    Uninstall.cmd (double-click), which call it with -ExecutionPolicy Bypass.

.DESCRIPTION
    Install (no switches):
      1. Trusts this build's test certificate: removes older "CN=Salon Test" certificates from
         Local Machine > Trusted People and imports SalonTest.cer there. This is the only step that
         needs administrator rights, so only this step runs elevated, in a separate hidden
         PowerShell (one UAC prompt). It is skipped when the certificate is already trusted.
      2. Picks Salon_x64.msix or Salon_arm64.msix for this PC, stops a running Salon and installs the
         package with Add-AppxPackage. This runs NOT elevated, so Salon is installed for the account
         that double-clicked Install.cmd, even when an administrator's credentials were typed into the
         UAC prompt. An existing Salon is upgraded in place and keeps its settings and collection: the
         package name and publisher never change, even though every build has its own certificate.
      3. Starts Salon.

    -Uninstall: removes the Salon package for this account (and its data), then removes the
    "CN=Salon Test" certificates from Trusted People (elevated, one UAC prompt).

    -NoLaunch installs without starting Salon (used by CI).
    -Elevated Trust|Untrust is internal: the elevated half of the certificate step.
#>
[CmdletBinding()]
param(
    [switch]$Uninstall,
    [switch]$NoLaunch,
    [ValidateSet('Trust', 'Untrust')]
    [string]$Elevated = '',
    [string]$LogPath
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$Subject = 'CN=Salon Test'
$PackageName = 'Salon'
$Store = 'Cert:\LocalMachine\TrustedPeople'
$CerPath = Join-Path $PSScriptRoot 'SalonTest.cer'

function Test-IsAdministrator {
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-SalonCertificates {
    return @(Get-ChildItem -Path $Store | Where-Object { $_.Subject -eq $Subject })
}

function Get-BuildCertificate {
    if (-not (Test-Path -LiteralPath $CerPath)) { throw "SalonTest.cer is missing from $PSScriptRoot. Unzip the whole folder and run Install.cmd from it." }
    return New-Object Security.Cryptography.X509Certificates.X509Certificate2($CerPath)
}

# The elevated half: certificate store changes only.
function Invoke-TrustChange([string]$Mode) {
    if ($Mode -eq 'Trust') {
        $thumbprint = (Get-BuildCertificate).Thumbprint
        foreach ($old in Get-SalonCertificates) {
            if ($old.Thumbprint -ne $thumbprint) { Remove-Item -LiteralPath $old.PSPath -Force }
        }
        if (-not (Test-Path -LiteralPath "$Store\$thumbprint")) {
            Import-Certificate -FilePath $CerPath -CertStoreLocation $Store | Out-Null
        }
    } else {
        foreach ($old in Get-SalonCertificates) { Remove-Item -LiteralPath $old.PSPath -Force }
    }
}

# Runs Invoke-TrustChange here when already elevated, otherwise in an elevated copy of this script.
function Invoke-Elevated([string]$Mode) {
    if (Test-IsAdministrator) { Invoke-TrustChange $Mode; return }

    $log = Join-Path ([IO.Path]::GetTempPath()) ("salon-cert-" + [guid]::NewGuid().ToString('N') + '.log')
    $arguments = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Elevated $Mode -LogPath `"$log`""
    try {
        $process = Start-Process -FilePath 'powershell.exe' -ArgumentList $arguments -Verb RunAs -WindowStyle Hidden -Wait -PassThru
    } catch {
        throw 'Administrator approval is needed to change the trusted test certificate. Run the script again and choose Yes when Windows asks.'
    }
    $detail = ''
    if (Test-Path -LiteralPath $log) { $detail = (Get-Content -LiteralPath $log -Raw).Trim(); Remove-Item -LiteralPath $log -Force }
    if ($process.ExitCode -ne 0) { throw "Changing the trusted test certificate failed (exit $($process.ExitCode)). $detail" }
}

function Get-PackageArchitecture {
    # A 32-bit PowerShell on a 64-bit PC (e.g. x86 emulation on Windows 10 on Arm) reports x86 in
    # PROCESSOR_ARCHITECTURE and the real one in PROCESSOR_ARCHITEW6432.
    $arch = if ($env:PROCESSOR_ARCHITEW6432) { $env:PROCESSOR_ARCHITEW6432 } else { $env:PROCESSOR_ARCHITECTURE }
    switch ($arch) {
        'AMD64' { return 'x64' }
        'ARM64' { return 'arm64' }
        default { throw "Salon needs a 64-bit PC (x64 or Arm64). This one reports '$arch'." }
    }
}

function Stop-Salon {
    Get-Process -Name $PackageName -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -and $_.Path -like '*\WindowsApps\*' } |
        Stop-Process -Force -ErrorAction SilentlyContinue
}

function Install-Salon {
    if ([Environment]::OSVersion.Version.Build -lt 17763) {
        throw 'Salon needs Windows 10 version 1809 (build 17763) or later.'
    }
    $arch = Get-PackageArchitecture
    $msix = Join-Path $PSScriptRoot "Salon_$arch.msix"
    if (-not (Test-Path -LiteralPath $msix)) { throw "Salon_$arch.msix is missing from $PSScriptRoot. Unzip the whole folder and run Install.cmd from it." }

    $build = Get-BuildCertificate
    $stale = @(Get-SalonCertificates | Where-Object { $_.Thumbprint -ne $build.Thumbprint })
    if ((Test-Path -LiteralPath "$Store\$($build.Thumbprint)") -and $stale.Count -eq 0) {
        Write-Host 'The test certificate of this build is already trusted.'
    } else {
        Write-Host 'Trusting the test certificate of this build (administrator approval)...'
        Invoke-Elevated 'Trust'
    }

    $installed = Get-AppxPackage -Name $PackageName | Select-Object -First 1
    if ($installed) { Write-Host "Upgrading Salon $($installed.Version) ($arch)..." } else { Write-Host "Installing Salon ($arch)..." }
    Stop-Salon
    try {
        # ForceUpdateFromAnyVersion: a build with a lower run number (e.g. a local build) installs too.
        Add-AppxPackage -Path $msix -ForceApplicationShutdown -ForceUpdateFromAnyVersion
    } catch {
        $message = $_.Exception.Message
        $hint = ''
        if ($message -match '0x800B0109|0x800B010A|0x800B0100') {
            $hint = 'Windows does not trust the package signature: the test certificate was not imported.'
        } elseif ($message -match '0x80073CFF|0x80073D2E|sideload|developer mode') {
            $hint = 'Sideloading is turned off: Settings > Privacy & security > For developers (Windows 11) or Update & Security > For developers (Windows 10), then allow installing apps from any source.'
        } elseif ($message -match '0x80073CF3|0x80073CFB') {
            $hint = 'A conflicting Salon package is installed. Run Uninstall.cmd, then Install.cmd again.'
        }
        throw ("Add-AppxPackage failed: $message" + $(if ($hint) { "`n$hint" } else { '' }) +
            "`nFor details, run in PowerShell: Get-AppxLog -All | Select-Object -Last 30")
    }

    $package = Get-AppxPackage -Name $PackageName | Select-Object -First 1
    if (-not $package) { throw 'Add-AppxPackage reported success, but Salon is not installed for this account.' }
    Write-Host "Salon $($package.Version) is installed."

    if (-not $NoLaunch) {
        $aumid = "$($package.PackageFamilyName)!App"
        Write-Host 'Starting Salon. Look for its icon in the notification area by the clock.'
        Start-Process -FilePath 'explorer.exe' -ArgumentList "shell:AppsFolder\$aumid"
    }
}

function Uninstall-Salon {
    Stop-Salon
    $packages = @(Get-AppxPackage -Name $PackageName)
    if ($packages.Count -eq 0) {
        Write-Host 'Salon is not installed for this account.'
    } else {
        foreach ($package in $packages) {
            Write-Host "Removing Salon $($package.Version)..."
            Remove-AppxPackage -Package $package.PackageFullName
        }
        Write-Host 'Salon and its data are removed.'
    }
    if (@(Get-SalonCertificates).Count -gt 0) {
        Write-Host 'Removing the Salon test certificates (administrator approval)...'
        Invoke-Elevated 'Untrust'
        Write-Host 'The test certificates are removed.'
    }
}

# --- Main --------------------------------------------------------------------------------------
if ($Elevated) {
    try { Invoke-TrustChange $Elevated; exit 0 }
    catch {
        if ($LogPath) { Set-Content -LiteralPath $LogPath -Value ($_ | Out-String) }
        exit 1
    }
}

try {
    if ($Uninstall) { Uninstall-Salon } else { Install-Salon }
    exit 0
} catch {
    Write-Host ''
    Write-Host $_.Exception.Message -ForegroundColor Red
    exit 1
}
