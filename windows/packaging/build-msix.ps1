<#
.SYNOPSIS
    Builds Salon's MSIX packages (x64 and arm64), signs them with a throwaway test certificate and
    assembles the install folder: Salon-Windows-<version>-<shortsha>/.

.DESCRIPTION
    This is what the Windows workflow's "package" job runs; it also works on a PC with the .NET SDK
    (run it from PowerShell 7 or Windows PowerShell 5.1):

        ./windows/packaging/build-msix.ps1 -BuildNumber 0

    1. Generates a new self-signed code-signing certificate, subject "CN=Salon Test" (the manifest's
       Publisher), in Cert:\CurrentUser\My, and exports it to a temporary PFX with a random password.
       The PFX, its password and the private key are deleted at the end and never leave this machine.
       Only the public certificate is copied into the folder, as SalonTest.cer.
    2. Sets the manifest version to <Version from windows/Directory.Build.props>.<BuildNumber> for the
       build (the file is restored afterwards).
    3. Builds the MSIX for each platform with `dotnet build -p:GenerateAppxPackageOnBuild=true`,
       then signs it with signtool.
    4. Copies Salon_<platform>.msix, SalonTest.cer, Install.cmd, install.ps1, Uninstall.cmd and
       README.txt into <OutDir>/Salon-Windows-<version>-<shortsha>/.

    Under GitHub Actions it masks the password and writes the folder's name and path to
    $GITHUB_OUTPUT (name=..., path=...).
#>
[CmdletBinding()]
param(
    # The fourth part of the MSIX version: the CI run number. 0 for a local build.
    [ValidateRange(0, 65535)]
    [int]$BuildNumber = 0,

    # Where the install folder is created. Default: <repo>/artifacts.
    [string]$OutDir,

    [ValidateSet('x64', 'arm64')]
    [string[]]$Platforms = @('x64', 'arm64'),

    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$AppDir = Join-Path $RepoRoot 'windows\src\Salon.App'
$ManifestPath = Join-Path $AppDir 'Package.appxmanifest'
$PropsPath = Join-Path $RepoRoot 'windows\Directory.Build.props'
$Subject = 'CN=Salon Test'
if (-not $OutDir) { $OutDir = Join-Path $RepoRoot 'artifacts' }

function Write-Step([string]$Message) { Write-Host "==> $Message" -ForegroundColor Cyan }

function Find-SignTool {
    # Prefer the signtool in the Windows SDK build-tools package the app already restores (a pinned
    # version), then the newest installed Windows SDK.
    $nuget = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $HOME '.nuget\packages' }
    $roots = @(
        (Join-Path $nuget 'microsoft.windows.sdk.buildtools'),
        (Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin')
    )
    foreach ($root in $roots) {
        if (-not (Test-Path $root)) { continue }
        $found = Get-ChildItem -Path $root -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
            Where-Object { $_.Directory.Name -eq 'x64' } |
            Sort-Object FullName -Descending |
            Select-Object -First 1
        if ($found) { return $found.FullName }
    }
    throw 'signtool.exe not found (looked in the NuGet cache and the Windows SDK).'
}

function Get-PackagedManifest([string]$MsixPath) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [System.IO.Compression.ZipFile]::OpenRead($MsixPath)
    try {
        $entry = $zip.GetEntry('AppxManifest.xml')
        $reader = New-Object System.IO.StreamReader($entry.Open())
        try { return [xml]$reader.ReadToEnd() } finally { $reader.Dispose() }
    } finally { $zip.Dispose() }
}

# --- Version -----------------------------------------------------------------------------------
[xml]$props = Get-Content -LiteralPath $PropsPath -Raw
$baseVersion = $props.SelectSingleNode('//Version').InnerText.Trim()
if ($baseVersion -notmatch '^\d+\.\d+\.\d+$') { throw "Version in Directory.Build.props must be X.Y.Z, not '$baseVersion'." }
$version = "$baseVersion.$BuildNumber"

$sha = if ($env:GITHUB_SHA) { $env:GITHUB_SHA } else { (& git -C $RepoRoot rev-parse HEAD).Trim() }
$shortSha = $sha.Substring(0, 7)
$folderName = "Salon-Windows-$version-$shortSha"
$folder = Join-Path $OutDir $folderName
Write-Step "Salon $version ($shortSha) for $($Platforms -join ', ')"

$work = Join-Path ([IO.Path]::GetTempPath()) ("salon-msix-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
if (Test-Path $folder) { Remove-Item -LiteralPath $folder -Recurse -Force }
New-Item -ItemType Directory -Path $folder | Out-Null

$originalManifest = [IO.File]::ReadAllText($ManifestPath)
$cert = $null
$pfx = Join-Path $work 'signing.pfx'
try {
    # --- Throwaway certificate -------------------------------------------------------------------
    Write-Step "Creating a throwaway code-signing certificate ($Subject)"
    $cert = New-SelfSignedCertificate -Type Custom -Subject $Subject -KeyUsage DigitalSignature `
        -FriendlyName 'Salon Test (throwaway CI signing certificate)' `
        -CertStoreLocation 'Cert:\CurrentUser\My' `
        -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}') `
        -NotAfter (Get-Date).AddYears(2)

    $bytes = New-Object byte[] 32
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    $plain = [Convert]::ToBase64String($bytes)
    if ($env:GITHUB_ACTIONS -eq 'true') { Write-Host "::add-mask::$plain" }
    $password = ConvertTo-SecureString -String $plain -AsPlainText -Force
    Export-PfxCertificate -Cert $cert -FilePath $pfx -Password $password | Out-Null
    Export-Certificate -Cert $cert -FilePath (Join-Path $folder 'SalonTest.cer') -Type CERT | Out-Null
    Write-Host "Thumbprint $($cert.Thumbprint), valid until $($cert.NotAfter.ToString('yyyy-MM-dd'))"

    # --- Manifest version ----------------------------------------------------------------------
    $pattern = '(?<=<Identity\b[^>]*\bVersion=")[^"]*(?=")'
    if ($originalManifest -notmatch $pattern) { throw 'Identity Version not found in Package.appxmanifest.' }
    [IO.File]::WriteAllText($ManifestPath, ([regex]::Replace($originalManifest, $pattern, $version)))

    $signtool = Find-SignTool
    Write-Host "signtool: $signtool"

    foreach ($platform in $Platforms) {
        # The project's platform names are x64 and ARM64; package and RID names are lower case.
        $msbuildPlatform = if ($platform -eq 'arm64') { 'ARM64' } else { 'x64' }
        $packageDir = Join-Path $work "packages\$platform\"

        Write-Step "Building the $platform MSIX"
        # No symbols package (.appxsym): a sideloaded test build doesn't need one. The packaging targets
        # still look for mspdbcmf.exe (a Visual Studio C++ tool) and warn when it is missing, which
        # -warnaserror turns into an error, so give them a path: the probe is skipped and, as the file
        # doesn't exist, so is the symbols package. The PDBs stay out of the MSIX either way.
        & dotnet build $AppDir -c $Configuration "-p:Platform=$msbuildPlatform" "-p:RuntimeIdentifier=win-$platform" `
            -warnaserror `
            -p:GenerateAppxPackageOnBuild=true `
            -p:AppxPackageSigningEnabled=false `
            -p:UapAppxPackageBuildMode=SideloadOnly `
            -p:AppxBundle=Never `
            -p:AppxSymbolPackageEnabled=false `
            -p:MsPdbCmfExeFullpath=no-symbols-package `
            "-p:AppxPackageDir=$packageDir"
        if ($LASTEXITCODE -ne 0) { throw "dotnet build failed for $platform (exit $LASTEXITCODE)." }

        $msix = @(Get-ChildItem -Path $packageDir -Recurse -Filter *.msix |
            Where-Object { $_.FullName -notmatch '\\Dependencies\\' })
        if ($msix.Count -ne 1) { throw "Expected one .msix for $platform under $packageDir, found $($msix.Count): $($msix.FullName -join ', ')" }
        $target = Join-Path $folder "Salon_$platform.msix"
        Copy-Item -LiteralPath $msix[0].FullName -Destination $target

        Write-Step "Signing Salon_$platform.msix"
        & $signtool sign /fd SHA256 /f $pfx /p $plain $target | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "signtool failed for $platform (exit $LASTEXITCODE)." }

        $signature = Get-AuthenticodeSignature -LiteralPath $target
        if (-not $signature.SignerCertificate -or $signature.SignerCertificate.Thumbprint -ne $cert.Thumbprint) {
            throw "Salon_$platform.msix is not signed with this run's certificate (status: $($signature.Status))."
        }

        $manifest = Get-PackagedManifest $target
        $identity = $manifest.Package.Identity
        Write-Host ("Packaged: Name={0} Publisher={1} Version={2} Arch={3}, {4:N1} MB" -f `
            $identity.Name, $identity.Publisher, $identity.Version, $identity.ProcessorArchitecture, ((Get-Item $target).Length / 1MB))
        if ($identity.Publisher -ne $Subject) { throw "Packaged Publisher is '$($identity.Publisher)', expected '$Subject'." }
        if ($identity.Version -ne $version) { throw "Packaged Version is '$($identity.Version)', expected '$version'." }
        if ($identity.ProcessorArchitecture -ne $platform) { throw "Packaged architecture is '$($identity.ProcessorArchitecture)', expected '$platform'." }
        $dependencies = @($manifest.GetElementsByTagName('PackageDependency') | ForEach-Object { "$($_.Name) >= $($_.MinVersion)" })
        Write-Host ("Package dependencies: " + $(if ($dependencies.Count) { $dependencies -join '; ' } else { 'none' }))
    }
} finally {
    [IO.File]::WriteAllText($ManifestPath, $originalManifest)
    if ($cert) { Remove-Item -LiteralPath "Cert:\CurrentUser\My\$($cert.Thumbprint)" -DeleteKey -ErrorAction SilentlyContinue }
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}

# --- Install folder ----------------------------------------------------------------------------
foreach ($file in 'Install.cmd', 'install.ps1', 'Uninstall.cmd', 'README.txt') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $folder
}
Write-Step "Assembled $folder"
Get-ChildItem -LiteralPath $folder | Format-Table Name, Length -AutoSize | Out-Host

if ($env:GITHUB_OUTPUT) {
    Add-Content -LiteralPath $env:GITHUB_OUTPUT -Value "name=$folderName"
    Add-Content -LiteralPath $env:GITHUB_OUTPUT -Value "path=$folder"
    Add-Content -LiteralPath $env:GITHUB_OUTPUT -Value "version=$version"
}
